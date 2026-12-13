using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A pass by Kerbin, as the asteroid report lists it.</summary>
public sealed record AsteroidPassRow(string Body, string When, string In, string Closest, string Speed, string Catch, string? Warning, bool Hits)
{
    public bool HasWarning => Warning is not null;
}

/// <summary>
/// An asteroid's or comet's report (docs/ASTEROIDS.md): what KSP lets the player know of it, its class and mass, and its
/// passes by Kerbin over the next year. Shows only what KSP shows: an object that's only detected keeps its name, class and
/// orbit hidden, though the save has them.
/// </summary>
public sealed class AsteroidReportViewModel
{
    private readonly GameCalendar _calendar = GameCalendar.Kerbin;

    public AsteroidReportViewModel(SavedVessel vessel, double ut, IReadOnlyDictionary<string, CelestialBody> bodies)
    {
        var d = vessel.Discovery;
        var comet = Asteroids.IsComet(vessel);
        What = comet ? "Comet" : "Asteroid";
        Tracking = d is null ? AsteroidTracking.Owned : Asteroids.TrackingOf(d, ut);
        KnowsSize = Asteroids.KnowsSize(vessel);
        KnowsOrbit = Asteroids.KnowsOrbit(vessel);
        var size = d?.Size ?? -1;
        var letter = Asteroids.ClassLetter(size);
        var across = size is >= 0 and <= 8 ? Asteroids.ClassSizeM[size] : double.NaN;

        // --- Tracking ---
        var ends = d is null ? null : Asteroids.SignalEndsUt(d);
        var left = ends is { } e ? e - ut : 0;
        var tracking = new List<Fact>
        {
            new("Known to you", Tracking switch
            {
                AsteroidTracking.Tracked => "Tracked: KSP shows its name, class and orbit, and keeps it",
                AsteroidTracking.DetectedOnly => "Detected only: an \"Unknown object\" in KSP, not tracked",
                AsteroidTracking.Untracked => "Not tracked (tracking was stopped): its orbit isn't shown",
                AsteroidTracking.SignalLost => "Not tracked, and its signal has run out",
                _ => "Yours: grabbed or docked",
            }),
        };
        if (ends is { } fadesAt)
        {
            tracking.Add(new("Signal", $"{Asteroids.SignalStrength(d!, ut):0%}"));
            tracking.Add(new(left > 0 ? "Fades out" : "Faded out", $"{_calendar.FormatDate(fadesAt)}"
                + (left > 0 ? $"  ({VesselDetailViewModel.ShortDuration(left)} from now)" : "")));
        }
        else if (Tracking == AsteroidTracking.Tracked)
            tracking.Add(new("Signal", "kept while it's tracked"));
        TrackingFacts = tracking;
        TrackingNote = Tracking switch
        {
            AsteroidTracking.DetectedOnly =>
                "KSP removes objects nobody tracks once their signal fades. Select it in the Tracking Station and press Start "
                + "Tracking to keep it; KSP then shows its name, class and orbit, and so does this report. (The save already "
                + "has them, but this report shows only what KSP shows you.)",
            AsteroidTracking.Untracked =>
                "KSP removes objects nobody tracks once their signal fades. Press Start Tracking in the Tracking Station to keep it.",
            AsteroidTracking.SignalLost =>
                "Its signal had run out when the save was written: KSP removes objects nobody tracks, so it's probably gone.",
            AsteroidTracking.Tracked =>
                "KSP keeps it as long as it's tracked. Pressing Stop Tracking in the Tracking Station lets it fade and be removed.",
            _ => "It's yours now: KSP keeps it.",
        };
        TrackingOk = Tracking is AsteroidTracking.Tracked or AsteroidTracking.Owned;

        // --- Class, size and mass ---
        var sizeFacts = new List<Fact>();
        if (KnowsSize && size >= 0)
        {
            sizeFacts.Add(new("Class", $"{letter}  (A smallest … I largest)"));
            sizeFacts.Add(new("Size", $"about {across:#,0.#} m across"));
        }
        else sizeFacts.Add(new("Class", "not known until tracked"));

        var part = vessel.Parts.FirstOrDefault();
        var massT = part?.MassT ?? double.NaN;
        if (vessel.AsteroidLoaded && double.IsFinite(massT) && massT > 0)
        {
            sizeFacts.Add(new("Mass", Units.Tonnes(massT)));
            if (vessel.OreAbundance is { } ore)
                sizeFacts.Add(new("Ore", $"{ore:0%} of its mass  (about {Units.Tonnes(massT * ore)})"));
            MassNote = "Its real mass: KSP worked it out when a ship first came near.";
        }
        else if (KnowsSize && size >= 0)
        {
            sizeFacts.Add(new("Mass", Asteroids.MassRangeT(size) is { } range
                ? $"{range.Low:#,0.#} – {range.High:#,0.#} t (estimate)"
                : $"over {Asteroids.HeaviestD:#,0} t (estimate)"));
            sizeFacts.Add(new("Ore", "80 – 95% of its mass (KSP's range for asteroids)"));
            MassNote = $"The save holds {Asteroids.PlaceholderMassT:0} t for every asteroid until KSP first loads it (a ship within physics range); "
                + "its real mass and ore are known from then on. Until then this is the KSP wiki's range for the class, which varies a lot.";
        }
        SizeFacts = sizeFacts;

        // --- Passes by Kerbin ---
        var home = bodies.Values.FirstOrDefault(b => b.IsDefault);
        var sun = home is null ? null : bodies.Values.FirstOrDefault(b => b.Id == home.ParentId);
        var aroundSun = sun is not null && vessel.Orbit is { } o && string.Equals(o.BodyName, sun.Name, StringComparison.OrdinalIgnoreCase);
        if (!KnowsOrbit)
            PassesNote = "Its orbit isn't known until it's tracked.";
        else if (!aroundSun)
            PassesNote = $"It orbits {vessel.Orbit?.BodyName ?? "?"}, not the Sun: passes by {home?.Name ?? "Kerbin"} are only worked out for objects round the Sun.";
        else
        {
            var year = OrbitMath.Period(sun!.Mu, home!.Orbit!.SemiMajorAxisM);
            var elements = vessel.Orbit!.ToElements();
            var passes = new PassFinder(sun, bodies.Values, ut, ut + year).Passes(elements);
            string? Warn(double passUt) => ends is { } end && end < passUt
                ? $"It fades out {VesselDetailViewModel.ShortDuration(passUt - end)} before this pass unless it's tracked." : null;
            Passes = passes.Select(p =>
            {
                var body = bodies[p.Body];
                var up = p.PeriapsisM - body.EquatorialRadiusM;
                var closest = p.Hits ? $"hits {body.Name}" : p.InAir ? $"{Units.Km(Math.Round((up) / 1000) * 1000)} (in the air)" : Units.Km(Math.Round((up) / 1000) * 1000);
                return new AsteroidPassRow(body.Name, _calendar.FormatDate(p.Ut), VesselDetailViewModel.ShortDuration(Math.Max(0, p.Ut - ut)),
                    closest, Units.Speed(p.VInfinityMs), p.CaptureDvMs is { } dv ? $"{dv:#,0} m/s" : "—", Warn(p.Ut), p.Hits);
            }).ToList();
            if (Passes.Count == 0 && Asteroids.Passes(elements, sun, home, ut, ut + year).FirstOrDefault() is { } far)
                Passes = [new AsteroidPassRow(home.Name, _calendar.FormatDate(far.Ut), VesselDetailViewModel.ShortDuration(Math.Max(0, far.Ut - ut)),
                    $"{far.MissM / 1e6:#,0} Mm away", Units.Speed(far.VInfinityMs), "—", null, false)];
            NextPass = passes.FirstOrDefault();
            if (NextPass is not null)
            {
                HomeName = NextPass.Body;
                HomeRadiusM = bodies[NextPass.Body].EquatorialRadiusM;
            }
            PassesNote = Passes.Count == 0 ? "No pass found in the next year."
                : NextPass is null ? $"It doesn't come inside any planet's or moon's sphere of influence in the next year; its closest to {home.Name} is shown."
                : "Worked out by stepping its orbit and every planet's and moon's round the Sun hour by hour, then bending its path with the "
                  + "body's gravity. KSP's map can miss an encounter when the two orbits nearly match, so a pass here may not show in game "
                  + "until it's close; trust the date here. Closest is the height above the surface; Catch is the burn at its closest that "
                  + "leaves it in an orbit reaching half the sphere of influence out.";
        }

        Stats =
        [
            new("CLASS", KnowsSize && size >= 0 ? letter : "?", KnowsSize && size >= 0 ? $"~{across:#,0} m across" : "not tracked"),
            new("SIGNAL", Tracking switch
            {
                AsteroidTracking.Owned => "yours",
                AsteroidTracking.Tracked => "tracked",
                _ when left <= 0 => "faded",
                _ => VesselDetailViewModel.ShortDuration(left),
            }, Tracking switch
            {
                AsteroidTracking.Owned => "kept",
                AsteroidTracking.Tracked => "kept while tracked",
                _ when left <= 0 => "probably removed",
                _ => "until it fades: track it",
            }),
            new("NEXT PASS", NextPass is { } next ? VesselDetailViewModel.ShortDuration(Math.Max(0, next.Ut - ut)) : "—",
                NextPass is { } n2 ? DayOf(n2.Ut) : KnowsOrbit ? "none this year" : "orbit unknown"),
            new("CLOSEST", NextPass is { } n4 ? n4.Hits ? "impact" : Units.Km(Math.Round((n4.PeriapsisM - HomeRadiusM) / 1000) * 1000) : "—",
                NextPass is null ? "" : NextPass.Hits ? $"it would hit {HomeName}" : $"above {HomeName}"),
            new("CATCH", NextPass?.CaptureDvMs is { } catchDv ? $"{catchDv:#,0} m/s" : "—",
                NextPass is null ? "" : NextPass.CaptureDvMs is null ? "too low to catch" : $"at its closest; v∞ {NextPass.VInfinityMs:#,0} m/s"),
        ];
    }

    public string What { get; }
    public AsteroidTracking Tracking { get; }
    public bool KnowsSize { get; }
    public bool KnowsOrbit { get; }

    public IReadOnlyList<StatTile> Stats { get; }

    public IReadOnlyList<Fact> TrackingFacts { get; }
    public string? TrackingNote { get; }
    public bool HasTrackingNote => TrackingNote is not null;
    /// <summary>Tracked with time to spare (or owned); false shows the tracking verdict as a caution.</summary>
    public bool TrackingOk { get; }

    public IReadOnlyList<Fact> SizeFacts { get; }
    public string? MassNote { get; }
    public bool HasMassNote => MassNote is not null;

    public IReadOnlyList<AsteroidPassRow> Passes { get; } = [];
    public bool HasPasses => Passes.Count > 0;
    public string? PassesNote { get; }
    public BodyPass? NextPass { get; }
    public string HomeName { get; } = "Kerbin";
    public double HomeRadiusM { get; }


    /// <summary>"Year 1, Day 306": a date without the time of day.</summary>
    private string DayOf(double ut) => string.Join(",", _calendar.FormatDate(ut).Split(',').Take(2));
}
