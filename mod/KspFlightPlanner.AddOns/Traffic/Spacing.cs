using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace KspFlightPlanner.Traffic
{
    /// <summary>Where one relay of a spacing job stands.</summary>
    internal enum SpacingState
    {
        /// <summary>Flying its trip to its slot.</summary>
        Flying,
        /// <summary>In its slot (trip done, or nothing to fly), waiting to be on rails to be locked.</summary>
        Parked,
        /// <summary>Locked on the shared orbit: it never drifts.</summary>
        Locked,
        /// <summary>Its trip stopped or went off course: not in its slot.</summary>
        Failed,
        /// <summary>Was locked, then flown off its slot (or too far off to lock).</summary>
        Moved,
        /// <summary>No longer in the game.</summary>
        Gone,
    }

    /// <summary>One relay in a spacing job: the orbit it's locked on (KSP's elements, round the job's body) and where it stands.</summary>
    internal sealed class SpacingMember
    {
        internal uint VesselId;
        internal string Name = "";
        /// <summary>Semi-major axis (m), eccentricity, inclination, LAN, argument of periapsis (°), mean anomaly at epoch (rad), epoch (s).</summary>
        internal double[] Lock = new double[7];
        internal SpacingState State;
        internal string Note = "";
        /// <summary>Back on rails after being loaded: checked against its lock next look.</summary>
        internal bool Recheck;
    }

    /// <summary>
    /// A relay spacing job (docs/RELAY-KEEPING.md, "Flying it and locking"), sent by the planner's Relay groups pane: each
    /// member's trip to its slot, then the lock that puts it on the exact shared orbit so it never drifts, and the check after
    /// a visit. Kept in the save with the routes; the job keeps going with the planner closed.
    /// </summary>
    internal sealed class SpacingJob
    {
        internal string Id = "";
        internal string Name = "";
        internal string Body = "";
        internal string Controller = "";
        internal double StartedUt;
        internal readonly List<SpacingMember> Members = new List<SpacingMember>();

        /// <summary>Flying while any member is; then spaced (locked) or needing spacing again.</summary>
        internal string State =>
            Members.Any(m => m.State == SpacingState.Flying || m.State == SpacingState.Parked) ? "spacing"
            : Members.All(m => m.State == SpacingState.Locked) ? "locked"
            : "needs spacing";

        internal bool Active => State == "spacing";

        internal void Save(ConfigNode node)
        {
            node.AddValue("id", Id);
            node.AddValue("name", Name);
            node.AddValue("body", Body);
            node.AddValue("controller", Controller);
            node.AddValue("startedUt", StartedUt.ToString("R", CultureInfo.InvariantCulture));
            foreach (var m in Members)
            {
                var n = node.AddNode("MEMBER");
                n.AddValue("vesselId", m.VesselId);
                n.AddValue("name", m.Name);
                n.AddValue("lock", string.Join(",", m.Lock.Select(x => x.ToString("R", CultureInfo.InvariantCulture)).ToArray()));
                n.AddValue("state", m.State.ToString());
                n.AddValue("note", m.Note);
            }
        }

        internal static SpacingJob Load(ConfigNode node)
        {
            var job = new SpacingJob
            {
                Id = node.GetValue("id") ?? "",
                Name = node.GetValue("name") ?? "",
                Body = node.GetValue("body") ?? "",
                Controller = node.GetValue("controller") ?? "",
                StartedUt = double.TryParse(node.GetValue("startedUt"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : 0,
            };
            foreach (var n in node.GetNodes("MEMBER"))
            {
                var m = new SpacingMember
                {
                    VesselId = uint.TryParse(n.GetValue("vesselId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0,
                    Name = n.GetValue("name") ?? "",
                    State = Enum.TryParse<SpacingState>(n.GetValue("state"), out var st) ? st : SpacingState.Failed,
                    Note = n.GetValue("note") ?? "",
                };
                var parts = (n.GetValue("lock") ?? "").Split(',');
                for (var i = 0; i < 7 && i < parts.Length; i++)
                    double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out m.Lock[i]);
                job.Members.Add(m);
            }
            return job;
        }
    }

    /// <summary>Starting, watching and locking relay spacing jobs.</summary>
    internal static class Spacing
    {
        /// <summary>
        /// A parked relay is locked only when this close to its slot: semi-major axis within this share, and within this share
        /// of the radius of where the lock would put it. Further off, the lock would be a manoeuvre, not a tidy-up.
        /// </summary>
        private const double LockSmaShare = 0.002, LockGapShare = 0.01;

        /// <summary>After a visit, a relay this close to its lock is locked again quietly (m/s of speed the gap is worth, and km).</summary>
        private const double RelockMs = 0.1, RelockGapM = 1000;

        private static List<SpacingJob> Jobs => TrafficScenario.Instance?.SpacingJobs ?? new List<SpacingJob>();

        /// <summary>The job a vessel is a member of, if any (the newest).</summary>
        internal static SpacingJob JobOf(uint vesselId) => Jobs.LastOrDefault(j => j.Members.Any(m => m.VesselId == vesselId));

        /// <summary>
        /// "Spacing KerbLink · KSC Traffic Controller": a controller holding a running job says so in their job title (the title
        /// still ends in "Traffic Controller", which is how controllers are recognised).
        /// </summary>
        internal static string Titled(string kerbal, string title)
        {
            if (string.IsNullOrEmpty(title) || !title.EndsWith(CrewRules.TrafficControllerJob)) return title;
            var job = Jobs.FirstOrDefault(j => j.Controller == kerbal && j.Active);
            return job != null ? "Spacing " + job.Name + " · " + title : title;
        }

        /// <summary>
        /// Starts a job from the planner's lines (PlannerTraffic.StartSpacing). Each line: vessel persistent id, then the seven
        /// lock elements, then each burn as three fields: game time, prograde Δv (m/s), title. A member with no burns is parked
        /// already (locked once on rails). Replaces the group's earlier job. Throws with the reason when it can't start.
        /// </summary>
        internal static string Start(string jobId, string name, string body, IList<string> lines)
        {
            var scenario = TrafficScenario.Instance ?? throw new InvalidOperationException("The traffic add-on isn't running in this scene.");
            var controller = CrewRules.ControllersFor(body).FirstOrDefault();
            if (TrafficSettings.Current.ControllerRules && controller == null)
                throw new ArgumentException("No Traffic Controller on duty covers " + body + ": put a pilot on duty in a station round it" +
                                            (body == FlightGlobals.GetHomeBodyName() ? ", or at KSC" : "") + ", then send it again.");
            var parsed = new List<KeyValuePair<Vessel, string[]>>();
            foreach (var line in lines)
            {
                var f = line.Split('\t');
                if (f.Length < 8 || (f.Length - 8) % 3 != 0) throw new ArgumentException("A member line didn't read: " + line);
                if (!uint.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) throw new ArgumentException("\"" + f[0] + "\" isn't a vessel id.");
                var v = Ships.Find(id) ?? throw new ArgumentException("Craft " + id + " isn't in the game any more.");
                if (v.orbit?.referenceBody?.bodyName != body || v.situation != Vessel.Situations.ORBITING)
                    throw new ArgumentException(v.vesselName + " isn't in orbit round " + body + " now.");
                parsed.Add(new KeyValuePair<Vessel, string[]>(v, f));
            }
            if (parsed.Count == 0) throw new ArgumentException("No relays to space.");

            // The old job's trips stop; its members are no longer locked unless they're in this one.
            var old = scenario.SpacingJobs.FirstOrDefault(j => j.Id == jobId);
            if (old != null)
            {
                foreach (var r in scenario.Routes.Where(r => r.SpacingJob == jobId && !r.Finished && r.State != RouteState.Stopped).ToList())
                    TrafficScenario.Stop(r, "replaced by a new spacing plan");
                scenario.SpacingJobs.Remove(old);
            }

            var job = new SpacingJob { Id = jobId, Name = name, Body = body, Controller = controller?.Kerbal ?? "", StartedUt = Planetarium.GetUniversalTime() };
            var started = 0;
            var problems = new List<string>();
            foreach (var kv in parsed)
            {
                var v = kv.Key;
                var f = kv.Value;
                double D(int i) => double.Parse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture);
                var m = new SpacingMember { VesselId = v.persistentId, Name = v.vesselName };
                for (var i = 0; i < 7; i++) m.Lock[i] = D(1 + i);
                var burns = new List<double>();
                var titles = new List<string>();
                for (var i = 8; i + 2 < f.Length; i += 3)
                {
                    burns.AddRange(new[] { D(i), D(i + 1), 0, 0 });
                    titles.Add(f[i + 2]);
                }
                if (burns.Count == 0)
                {
                    m.State = SpacingState.Parked;
                    m.Note = "already in its slot";
                }
                else
                    try
                    {
                        TrafficService.StartSpacingTrip(v, body, burns, titles, m.Lock, "Spacing " + name, jobId);
                        m.State = SpacingState.Flying;
                        m.Note = titles.Count + " burns to its slot";
                        started++;
                    }
                    catch (Exception e)
                    {
                        m.State = SpacingState.Failed;
                        m.Note = "not started: " + e.Message;
                        problems.Add(v.vesselName + ": " + e.Message);
                    }
                job.Members.Add(m);
            }
            scenario.SpacingJobs.Add(job);
            KerbinResources.KerbinResourcesScenario.Instance?.Duty.LookOver(job.StartedUt);
            var head = name + ": " + started + " relay" + (started == 1 ? "" : "s") + " flying to their slots" +
                       (job.Controller.Length > 0 ? " under " + job.Controller : "") + ".";
            ScreenMessages.PostScreenMessage(head, 8f, ScreenMessageStyle.UPPER_CENTER);
            Debug.Log("[KspFlightPlanner] Spacing " + head + (problems.Count > 0 ? " Not started: " + string.Join("; ", problems.ToArray()) : ""));
            return head + (problems.Count > 0 ? " Not started: " + string.Join("; ", problems.ToArray()) : "");
        }

        /// <summary>Stops a job: its trips stop where they are and its relays are no longer locked.</summary>
        internal static bool Cancel(string jobId)
        {
            var scenario = TrafficScenario.Instance;
            var job = scenario?.SpacingJobs.FirstOrDefault(j => j.Id == jobId);
            if (job == null) return false;
            foreach (var r in scenario.Routes.Where(r => r.SpacingJob == jobId && !r.Finished && r.State != RouteState.Stopped).ToList())
                TrafficScenario.Stop(r, "spacing cancelled from the planner");
            scenario.SpacingJobs.Remove(job);
            return true;
        }

        private static float _nextLook;

        /// <summary>Every couple of seconds (TrafficScenario.Update): members whose trips ended, parked ones to lock, visited ones to check.</summary>
        internal static void Watch()
        {
            if (Time.realtimeSinceStartup < _nextLook) return;
            _nextLook = Time.realtimeSinceStartup + 2f;
            var scenario = TrafficScenario.Instance;
            if (scenario == null) return;
            foreach (var job in scenario.SpacingJobs)
            foreach (var m in job.Members)
            {
                var v = Ships.Find(m.VesselId);
                if (v == null)
                {
                    if (m.State != SpacingState.Gone) Say(job, m, SpacingState.Gone, "no longer in the game");
                    continue;
                }
                switch (m.State)
                {
                    case SpacingState.Flying:
                        var route = scenario.Routes.LastOrDefault(r => r.VesselId == m.VesselId && r.SpacingJob == job.Id);
                        if (route == null) Say(job, m, SpacingState.Failed, "its trip is gone");
                        else if (route.State == RouteState.InOrbit) Say(job, m, SpacingState.Parked, "in its slot");
                        else if (route.State == RouteState.Stopped) Say(job, m, SpacingState.Failed, "its trip stopped: " + route.Log.LastOrDefault());
                        // Off course: the planner plans its trip again to the same slot (RouteWatch), like any trip; it stays flying.
                        else if (route.State == RouteState.OffCourse && m.Note != "off course: being planned again") m.Note = "off course: being planned again";
                        else if (route.State == RouteState.Flying && m.Note == "off course: being planned again") m.Note = "planned again";
                        break;
                    case SpacingState.Parked:
                        if (!v.loaded || v.packed) TryLock(job, m, v);
                        break;
                    case SpacingState.Locked:
                        if (m.Recheck && (!v.loaded || v.packed)) Recheck(job, m, v);
                        break;
                }
            }
        }

        /// <summary>A vessel went back on rails: if it's locked, it's checked against its lock at the next look.</summary>
        internal static void OnGoOnRails(Vessel v)
        {
            if (v == null) return;
            foreach (var job in Jobs)
            foreach (var m in job.Members)
                if (m.VesselId == v.persistentId && m.State == SpacingState.Locked) m.Recheck = true;
        }

        private static Orbit LockOrbit(SpacingJob job, SpacingMember m)
        {
            var body = FlightGlobals.Bodies?.FirstOrDefault(b => b.bodyName == job.Body);
            if (body == null) return null;
            var l = m.Lock;
            return new Orbit(l[2], l[1], l[0], l[3], l[4], l[5], l[6], body);
        }

        /// <summary>How far the vessel is from where its lock would put it now (m), and the speed its size difference is worth (m/s): v·Δa/2a.</summary>
        private static void Gap(Vessel v, Orbit lockOrbit, double now, out double gapM, out double smaShare, out double speedMs)
        {
            var o = v.orbitDriver.orbit;
            gapM = (o.getRelativePositionAtUT(now) - lockOrbit.getRelativePositionAtUT(now)).magnitude;
            smaShare = Math.Abs(o.semiMajorAxis - lockOrbit.semiMajorAxis) / lockOrbit.semiMajorAxis;
            speedMs = lockOrbit.getOrbitalSpeedAt(now) * smaShare / 2;
        }

        private static void TryLock(SpacingJob job, SpacingMember m, Vessel v)
        {
            var lockOrbit = LockOrbit(job, m);
            if (lockOrbit == null) return;
            var now = Planetarium.GetUniversalTime();
            Gap(v, lockOrbit, now, out var gap, out var sma, out _);
            if (sma > LockSmaShare || gap > LockGapShare * lockOrbit.semiMajorAxis)
            {
                Say(job, m, SpacingState.Moved, "too far from its slot to lock (" + (gap / 1000).ToString("0.0") + " km off): plan the group again in the planner");
                return;
            }
            try
            {
                Ships.PlaceOnOrbit(v, lockOrbit);
                Say(job, m, SpacingState.Locked, "locked on the shared orbit (it was " + (gap / 1000).ToString("0.00") + " km off)");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[KspFlightPlanner] Spacing " + job.Name + ": couldn't lock " + m.Name + ": " + e.Message);
            }
        }

        /// <summary>After a visit: a tiny nudge is locked again quietly; anything bigger takes it out of the lock.</summary>
        private static void Recheck(SpacingJob job, SpacingMember m, Vessel v)
        {
            m.Recheck = false;
            var lockOrbit = LockOrbit(job, m);
            if (lockOrbit == null) return;
            var now = Planetarium.GetUniversalTime();
            Gap(v, lockOrbit, now, out var gap, out _, out var speed);
            if (speed <= RelockMs && gap <= RelockGapM)
            {
                try { Ships.PlaceOnOrbit(v, lockOrbit); }
                catch (Exception e) { Debug.LogWarning("[KspFlightPlanner] Spacing " + job.Name + ": couldn't lock " + m.Name + " again: " + e.Message); }
                m.Note = "locked again after a visit";
            }
            else Say(job, m, SpacingState.Moved, "moved off its slot (" + (gap / 1000).ToString("0.0") + " km): plan the group again in the planner");
        }

        private static void Say(SpacingJob job, SpacingMember m, SpacingState state, string note)
        {
            m.State = state;
            m.Note = note;
            Debug.Log("[KspFlightPlanner] Spacing " + job.Name + ": " + m.Name + " " + note);
            if (state == SpacingState.Locked && job.Members.All(x => x.State == SpacingState.Locked))
                ScreenMessages.PostScreenMessage(job.Name + " is spaced and locked: it won't drift.", 8f, ScreenMessageStyle.UPPER_CENTER);
            else if (state == SpacingState.Failed || state == SpacingState.Moved || state == SpacingState.Gone)
                ScreenMessages.PostScreenMessage(job.Name + ": " + m.Name + " " + note, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>
        /// The jobs for the planner (PlannerTraffic.SpacingJobs), tab-separated lines: "J", job id, name, body, controller,
        /// state, started (game s); then for each member "M", job id, vessel persistent id, name, state, note.
        /// </summary>
        internal static IList<string> Report()
        {
            var lines = new List<string>();
            foreach (var job in Jobs)
            {
                lines.Add(string.Join("\t", new[] { "J", job.Id, job.Name, job.Body, job.Controller, job.State, job.StartedUt.ToString("R", CultureInfo.InvariantCulture) }));
                foreach (var m in job.Members)
                    lines.Add(string.Join("\t", new[] { "M", job.Id, m.VesselId.ToString(CultureInfo.InvariantCulture), m.Name, m.State.ToString(), m.Note.Replace('\t', ' ') }));
            }
            return lines;
        }
    }
}
