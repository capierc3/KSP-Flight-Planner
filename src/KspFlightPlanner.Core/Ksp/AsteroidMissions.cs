using System.Globalization;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>
/// A draft mission for an asteroid: its route, its report (purpose, objectives, risks) and the objective it gives a program.
/// <paramref name="ExtraDv"/> is the capture's own Δv on top of the route (reach and catch, MATH.md §13.4), for the last
/// phase's extra; 0 when there's none.
/// </summary>
public sealed record AsteroidMission(string Name, MissionDefinition Definition, ProgramObjective Objective, MissionReport Report,
    double ExtraDv = 0);

/// <summary>The tug picked for a capture: a saved design (its title and .craft path).</summary>
public sealed record CaptureTug(string Title, string DesignPath);

/// <summary>
/// Draft missions made from the Asteroids pane (docs/ASTEROIDS.md "Plan a mission"). An asteroid that passes Kerbin (or
/// one of its moons) is met on the way by: the mission climbs to low Kerbin orbit and waits for the pass, with the
/// date, the closest and the burn that catches it in the stop's notes. Any other is met where it is: the mission's own
/// place at its orbit round the Sun, linked to it in the save. Either way it's a Draft, to plan in Mission Planning.
/// </summary>
public static class AsteroidMissions
{
    public const string LowKerbinOrbit = "kerbin.lo";

    /// <summary>Low Kerbin orbit's height on the Δv map, where a capture's reach starts.</summary>
    public const double LowOrbitAltitudeM = 80_000;

    public static AsteroidMission Plan(SavedVessel asteroid, BodyPass? pass, string saveName, IReadOnlyDictionary<string, CelestialBody> bodies,
        GameCalendar calendar, CaptureTug? tug = null)
    {
        IReadOnlyList<MissionVessel>? vessels = tug is null ? null : [new MissionVessel(MissionDefinition.FirstTag, tug.Title, tug.DesignPath)];
        var name = asteroid.Name;
        var home = bodies.Values.FirstOrDefault(b => b.IsDefault);
        bool AtHome(string body) =>
            home is not null && bodies.TryGetValue(body, out var b) && (b.Id == home.Id || b.ParentId == home.Id);

        var notes = new List<string> { Describe(asteroid) };
        if (asteroid.Discovery is { } d && Asteroids.SignalEndsUt(d) is { } ends)
            notes.Add($"It isn't tracked: it fades out {calendar.FormatDate(ends)} and KSP removes it. Press Start Tracking in the Tracking Station to keep it.");
        else if (asteroid.Discovery is { State: >= 0 })
            notes.Add("Keep it tracked until it's caught: KSP removes objects nobody tracks.");

        if (pass is { } p && bodies.TryGetValue(p.Body, out var passed))
        {
            var text = PassText(p, passed, calendar);
            notes.Insert(1, text);
            if (AtHome(p.Body) && p.CaptureDvMs is not null)
            {
                var grab = new StopEvent(StopEventKind.Task, MissionDefinition.FirstTag,
                    Note: $"Meet {name} as it passes and grab it" + (p.CaptureDvMs is { } dv ? $"; about {dv:#,0} m/s at its closest catches it" : ""));
                var wait = new MissionStop(LowKerbinOrbit, $"Wait for {name}: {text}") { Events = [grab] };
                // From low Kerbin orbit to it at its pass, and the catch: the budget's extra (MATH.md §13.4). Only for a pass
                // by Kerbin itself; a moon's is left to plan by hand.
                var extra = 0.0;
                if (p.Body == home!.Name && p.CaptureDvMs is { } catchDv)
                {
                    var reach = AsteroidCapture.ReachDv(home.EquatorialRadiusM + LowOrbitAltitudeM, p.PeriapsisM, p.VInfinityMs, home.Mu);
                    extra = Math.Round(reach + catchDv);
                    notes.Add($"Capture Δv on top of the launch: about {reach.ToString("#,0", CultureInfo.InvariantCulture)} m/s from low orbit to "
                        + $"meet it at its closest (best case: launched into the plane of its pass), then {catchDv.ToString("#,0", CultureInfo.InvariantCulture)} m/s "
                        + "for the catch, pushing the rock as well: the Asteroids pane says whether a tug can do that with the rock's mass. "
                        + $"Both are in the last phase's extra Δv ({extra.ToString("#,0", CultureInfo.InvariantCulture)} m/s).");
                }
                else notes.Add("The burns from low orbit onto its path aren't in the Δv budget: add them with a Δv margin.");
                return new AsteroidMission($"Capture {name}",
                    new MissionDefinition([new MissionStop("kerbin.surface"), wait], [], [], Notes: string.Join("\n\n", notes) + Footer,
                        Vessels: vessels),
                    new ProgramObjective($"Capture {name}", text),
                    new MissionReport
                    {
                        Type = MissionType.Other,
                        Purpose = $"Catch {name} as it passes {p.Body} on {Day(calendar, p.Ut)} and keep it in orbit there.",
                        Objectives =
                        [
                            new($"Be in low {home!.Name} orbit before {Day(calendar, p.Ut)}"),
                            new($"Meet {name} on its way past and grab it"),
                            new($"Catch it: about {p.CaptureDvMs!.Value.ToString("#,0", CultureInfo.InvariantCulture)} m/s at its closest"),
                        ],
                        Risks = Risks(asteroid, p.Ut, calendar),
                        SuccessCriteria = $"{name} in orbit round {p.Body}.",
                    },
                    extra);
            }
        }

        // Met where it is, round the Sun: the mission's own place, linked to the asteroid in the save.
        var import = SaveImport.Convert(asteroid, saveName, bodies);
        if (import.Location is { } location)
        {
            var place = location with { Id = CustomLocation.MissionPlaceIdBase + 1, Description = $"{name}, from the KSP save \"{saveName}\"." };
            notes.Add($"Met in its own orbit round the {location.BodyName}.");
            return new AsteroidMission($"Meet {name}",
                new MissionDefinition([new MissionStop("kerbin.surface"), new MissionStop(place.Key, $"Meet {name}")], [], [],
                    Notes: string.Join("\n\n", notes) + Footer, Places: [place], Vessels: vessels),
                new ProgramObjective($"Meet {name}", notes.Count > 1 ? notes[1] : null),
                new MissionReport
                {
                    Type = MissionType.Other,
                    Purpose = $"Meet {name} in its own orbit round the {location.BodyName}.",
                    Objectives = [new($"Meet {name}"), new($"Grab {name}")],
                    Risks = Risks(asteroid, double.MaxValue, calendar),
                    SuccessCriteria = $"A craft docked to {name}.",
                });
        }

        // Its orbit can't be a place (not a closed orbit): a mission with just the notes.
        return new AsteroidMission($"Meet {name}",
            new MissionDefinition([new MissionStop("kerbin.surface")], [], [], Notes: string.Join("\n\n", notes) + Footer),
            new ProgramObjective($"Meet {name}", import.Problem),
            new MissionReport { Type = MissionType.Other, Purpose = $"Meet {name}.", Risks = Risks(asteroid, double.MaxValue, calendar) });
    }

    private static string Day(GameCalendar calendar, double ut) => string.Join(",", calendar.FormatDate(ut).Split(',').Take(2));

    /// <summary>Not tracked, and fading out before <paramref name="byUt"/>: KSP removes it before it can be reached.</summary>
    private static IReadOnlyList<ProgramRisk> Risks(SavedVessel asteroid, double byUt, GameCalendar calendar) =>
        asteroid.Discovery is { } d && Asteroids.SignalEndsUt(d) is { } ends && ends < byUt
            ? [new ProgramRisk($"Not tracked: it fades out {Day(calendar, ends)} and KSP removes it", "Start Tracking it in the Tracking Station")]
            : [];

    private const string Footer = "\n\nMade from the Asteroids pane.";

    /// <summary>"Ast. TFF-207: class D, about 20.5 m across, 190.6 – 854 t (estimate)."</summary>
    public static string Describe(SavedVessel asteroid)
    {
        if (asteroid.Discovery is not { Size: >= 0 and <= 8 } d || !Asteroids.KnowsSize(asteroid)) return $"{asteroid.Name}.";
        var across = Asteroids.ClassSizeM[d.Size].ToString("#,0.#", CultureInfo.InvariantCulture);
        var mass = asteroid.AsteroidLoaded && asteroid.Parts.FirstOrDefault() is { MassT: > 0 } part
            ? $"{part.MassT.ToString("#,0.#", CultureInfo.InvariantCulture)} t"
            : Asteroids.MassRangeT(d.Size) is { } r
                ? $"{r.Low.ToString("#,0.#", CultureInfo.InvariantCulture)} – {r.High.ToString("#,0.#", CultureInfo.InvariantCulture)} t (estimate)"
                : $"over {Asteroids.HeaviestD.ToString("#,0", CultureInfo.InvariantCulture)} t (estimate)";
        return $"{asteroid.Name}: class {Asteroids.ClassLetter(d.Size)}, about {across} m across, {mass}.";
    }

    /// <summary>"Passes Kerbin Year 1, Day 288, 0:43:31: closest 2,693 km up, v∞ 185 m/s; about 66 m/s catches it."</summary>
    public static string PassText(BodyPass pass, CelestialBody body, GameCalendar calendar)
    {
        var up = pass.PeriapsisM - body.EquatorialRadiusM;
        var closest = pass.Hits ? $"it hits {body.Name}"
            : pass.InAir ? $"closest {Km(up)} up, in the air"
            : $"closest {Km(up)} up";
        var catchIt = pass.CaptureDvMs is { } dv ? $"; about {dv.ToString("#,0", CultureInfo.InvariantCulture)} m/s at its closest catches it" : "";
        return $"Passes {body.Name} {calendar.FormatDate(pass.Ut)}: {closest}, v∞ {pass.VInfinityMs.ToString("#,0", CultureInfo.InvariantCulture)} m/s{catchIt}.";
    }

    private static string Km(double m) => (m / 1000).ToString("#,0", CultureInfo.InvariantCulture) + " km";
}
