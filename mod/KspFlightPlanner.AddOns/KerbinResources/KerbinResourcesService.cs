using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KRPC.Service;
using KRPC.Service.Attributes;

namespace KspFlightPlanner.KerbinResources
{
    /// <summary>kRPC service "PlannerCrew": Kerbin Resources' flight log, duty roster and controller log, for the planner.</summary>
    [KRPCService(Name = "PlannerCrew", GameScene = GameScene.All)]
    public static partial class KerbinResourcesService
    {
        private const string Tab = "\t";

        private static string R(double d) => d.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>
        /// Every logged flight, oldest first, one line each, tab-separated: game time departed, game time arrived, from,
        /// to, craft, "autopilot" or "hand", then the crew as "name:trait" joined by "; ".
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Flights()
        {
            var log = KerbinResourcesScenario.Instance?.Log;
            if (log == null) return new List<string>();
            return log.Flights.Select(f => string.Join(Tab, new[]
            {
                R(f.DepartedUt), R(f.ArrivedUt), f.FromName, f.ToName, f.Vessel, f.Autopilot ? "autopilot" : "hand",
                string.Join("; ", f.Crew.Select(c => c.Name + ":" + c.Trait)),
            })).ToList();
        }

        /// <summary>Crewed craft that have left somewhere and not arrived yet, tab-separated: craft, from, game time departed.</summary>
        [KRPCProcedure]
        public static IList<string> OpenTrips()
        {
            var log = KerbinResourcesScenario.Instance?.Log;
            if (log == null) return new List<string>();
            return log.OpenTrips.Select(t => string.Join(Tab, new[] { t.VesselName, t.FromName, R(t.DepartedUt) })).ToList();
        }

        /// <summary>
        /// Every duty shift, oldest first, tab-separated: kerbal, post ("KSC" or a station's name), body, game time started,
        /// game time ended ("" while still on), why it ended, the craft they sit in, and "docked" if that's a ship docked
        /// to the post rather than the station's own parts, then the job now ("Awaiting orders" when none).
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Shifts()
        {
            var duty = KerbinResourcesScenario.Instance?.Duty;
            if (duty == null) return new List<string>();
            return duty.Shifts.Select(s => string.Join(Tab, new[]
            {
                s.Kerbal, s.PostName, s.Body, R(s.StartUt), s.OnNow ? "" : R(s.EndUt), s.EndReason, s.Seat, s.InDockedShip ? "docked" : "", s.JobTitle,
            })).ToList();
        }

        /// <summary>
        /// Every burn and hand-off a controller oversaw, oldest first, tab-separated: game time, kerbal, "burn" or "handoff",
        /// body, post, probe, then for a burn its kind, priority and length (s), for a hand-off the other controller, their
        /// body and "gave" or "took".
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Controllers()
        {
            var control = KerbinResourcesScenario.Instance?.Control;
            if (control == null) return new List<string>();
            return control.Entries.Select(e => string.Join(Tab, e.Kind != ControlEntry.HandOff
                ? new[] { R(e.Ut), e.Kerbal, e.Kind, e.Body, e.PostName, e.Vessel, e.BurnKind, e.Priority.ToString(CultureInfo.InvariantCulture), R(e.BurnSeconds) }
                : new[] { R(e.Ut), e.Kerbal, e.Kind, e.Body, e.PostName, e.Vessel, e.Other, e.OtherBody, e.Gave ? "gave" : "took" })).ToList();
        }

        /// <summary>Puts a kerbal on duty where they are now (KSC or their craft). Returns "" when done, otherwise why not.</summary>
        [KRPCProcedure]
        public static string PutOnDuty(string kerbal)
        {
            var duty = KerbinResourcesScenario.Instance?.Duty;
            if (duty == null) return "Kerbin Resources isn't running";
            return duty.PutOn(kerbal, Planetarium.GetUniversalTime(), out var why) == null ? why : "";
        }

        /// <summary>Takes a kerbal off duty.</summary>
        [KRPCProcedure]
        public static void TakeOffDuty(string kerbal) => KerbinResourcesScenario.Instance?.Duty.TakeOff(kerbal, Planetarium.GetUniversalTime());

        /// <summary>
        /// Who sits where aboard a craft (a docked stack counts as one), loaded or not, by its save id: one line per part
        /// with seats, the stack's own craft first, tab-separated: part persistent id, part title, the craft it came with,
        /// seats, flags ("command", "lab", joined by ","), then its crew as "name:trait:job" joined by "; " (job "" when
        /// off duty). Empty when the craft isn't in the game. docs/KERBIN-RESOURCES.md "Moving crew".
        /// </summary>
        [KRPCProcedure]
        public static IList<string> Aboard(string vesselId)
        {
            var id = Traffic.Ships.PersistentIdOf(vesselId);
            var view = id == 0 ? null : Traffic.StationView.Find(id);
            if (view == null) return new List<string>();
            var duty = KerbinResourcesScenario.Instance?.Duty;
            return view.Parts.Where(p => p.Seats > 0)
                .OrderBy(p => p.Craft == view.MainCraft ? 0 : 1)
                .Select(p => string.Join(Tab, new[]
                {
                    p.Id.ToString(CultureInfo.InvariantCulture), p.Title, p.Craft, p.Seats.ToString(CultureInfo.InvariantCulture),
                    string.Join(",", new[] { p.Command ? "command" : null, p.Lab ? "lab" : null }.Where(f => f != null).ToArray()),
                    string.Join("; ", p.Crew.Select(k => k + ":" + FlightLog.TraitOf(k) + ":" + (duty?.ShiftOf(k)?.JobTitle ?? "")).ToArray()),
                })).ToList();
        }

        /// <summary>
        /// Moves <paramref name="kerbal"/> into the part with persistent id <paramref name="toPartId"/> of the craft with
        /// save id <paramref name="vesselId"/> (a docked stack counts as one craft), as the Station window's Move… does.
        /// Returns "" when done, otherwise why not.
        /// </summary>
        [KRPCProcedure]
        public static string MoveCrew(string vesselId, string kerbal, string toPartId)
        {
            var id = Traffic.Ships.PersistentIdOf(vesselId);
            if (id == 0) return "That craft isn't in the game.";
            if (!uint.TryParse(toPartId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var part)) return "No such part.";
            var scenario = KerbinResourcesScenario.Instance;
            if (!CrewMove.Move(id, kerbal, part, scenario, out var why)) return "Can't move " + kerbal + ": " + why + ".";
            scenario?.Duty.LookOver(Planetarium.GetUniversalTime());
            return "";
        }
    }
}
