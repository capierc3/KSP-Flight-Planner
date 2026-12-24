using System.Globalization;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>Science's landing spots (docs/SCIENCE.md "Where to land"): the list, the spot picked, Land here and Where next.</summary>
public sealed partial class ScienceViewModel
{
    /// <summary>The map's size in its own units; the view scales it.</summary>
    public const double MapWidth = 720, MapHeight = 360;

    private readonly Func<string, SurfaceBake?> _bakes;
    private bool _vesselPicked;
    private (string Body, SurfaceBake? Bake)? _bakeFor;
    private string? _spotsKey;
    private IReadOnlyList<ScienceSpotView> _spots = [];
    private string _spotsNote = "";
    private ScienceSpot? _pick;
    private string? _pickBody;
    private bool _pickedByHand;
    private string _landNote = "";
    private IReadOnlyList<ScienceWorldView> _worlds = [];
    private bool _showWorlds;

    /// <summary>The Δv map, for how far each world is and the way home.</summary>
    public Func<DeltaVMap?>? Map { get; set; }

    /// <summary>Plans landing a ship at a spot in From here; returns why it can't.</summary>
    public Func<SavedVessel, LandingTarget, string?>? LandRequested { get; set; }

    /// <summary>Makes and opens a mission.</summary>
    public Action<string, MissionDefinition, MissionReport>? MissionRequested { get; set; }

    public RelayCommand LandHereCommand { get; }

    // ---------------- The best spots ----------------

    public IReadOnlyList<ScienceSpotView> Spots
    {
        get => _spots;
        private set
        {
            if (!SetProperty(ref _spots, value)) return;
            OnPropertyChanged(nameof(HasSpots));
            OnPropertyChanged(nameof(SelectedSpot));
            OnPropertyChanged(nameof(Marks));
        }
    }

    public bool HasSpots => Spots.Count > 0;

    /// <summary>Why there are no spots, or how to read them.</summary>
    public string SpotsNote { get => _spotsNote; private set => SetProperty(ref _spotsNote, value); }

    public ScienceSpotView? SelectedSpot
    {
        get => Spots.FirstOrDefault(s => SamePlace(s.Spot, _pick));
        set
        {
            if (value is null || SamePlace(value.Spot, _pick)) return;
            _pickedByHand = true;
            SetPick(value.Spot);
        }
    }

    private static bool SamePlace(ScienceSpot a, ScienceSpot? b) =>
        b is not null && Math.Abs(a.LatitudeDeg - b.LatitudeDeg) < 1e-6 && Math.Abs(a.LongitudeDeg - b.LongitudeDeg) < 1e-6;

    private void ClearSpots()
    {
        _spotsKey = null;
        Spots = [];
        SpotsNote = "";
        SetPick(null);
    }

    private SurfaceBake? Bake(string body)
    {
        if (_bakeFor?.Body != body) _bakeFor = (body, _bakes(body));
        return _bakeFor?.Bake;
    }

    /// <summary>The orbit landings are priced from: the ship's own when it's around the body, else the map's low orbit there.</summary>
    private ScienceOrbit? OrbitAt(CelestialBody? stock)
    {
        if (stock is null) return null;
        if (Ship is { } ship && InOrbitOf(ship, stock.Name)) return new(ship.Orbit!.SemiMajorAxisM - stock.EquatorialRadiusM, ship.Orbit.InclinationDeg);
        return new(Map?.Invoke() is { } map && map.TryGet($"{stock.Name.ToLowerInvariant()}.lo", out var low) && low.AltitudeM is { } altitude
            ? altitude : stock.DefaultParkingAltitudeM, 0);
    }

    private static bool IsLanded(SavedVessel v) => v.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH";

    private static bool InOrbitOf(SavedVessel v, string body) => v.Orbit is { IsClosed: true } o && o.BodyName == body && !IsLanded(v);

    /// <summary>
    /// Finds the best spots again when something they depend on changed. It looks at every point of the map, so it's done
    /// off the UI thread; an answer that comes back after things changed again is dropped.
    /// </summary>
    private void RefreshSpots(ScienceBody body)
    {
        if (_table is not { } table) { ClearSpots(); return; }
        if (_pickBody != body.Name)
        {
            (_pickBody, _pickedByHand, _spotsKey) = (body.Name, false, null);
            Spots = [];
            SetPick(null);
        }
        if (!body.HasSurface || _map is not { } map)
        {
            ClearSpots();
            SpotsNote = !body.HasSurface ? $"{body.Name} has no ground to land on."
                : body.Biomes.Count == 0 ? $"{body.Name} has no biomes: every landing earns the same."
                : $"Landing spots need {body.Name}'s biome map from the game.";
            return;
        }
        var stock = _sync.StockBodies().GetValueOrDefault(body.Name);
        var orbit = OrbitAt(stock);
        var bake = Bake(body.Name);
        var (values, anywhere) = ScienceSpots.LandedValues(table);
        var key = string.Join("|", values.Select(v => $"{v.Key}={v.Value:0}")
            .Append($"{body.Name},{anywhere:0},{map.FetchedUtc.Ticks},{bake?.BakedUtc.Ticks}")
            .Append(orbit is null ? "" : $"{orbit.AltitudeM / 5_000:0},{orbit.InclinationDeg:0}"));
        RefreshPick();
        if (key == _spotsKey) return;
        _spotsKey = key;
        if (Spots.Count == 0) SpotsNote = "Looking for the best spots…";
        _ = FindSpotsAsync(key, map, body, stock, table, orbit, bake);
    }

    private async Task FindSpotsAsync(string key, ScienceBiomeMap map, ScienceBody body, CelestialBody? stock, ScienceGapTable table,
        ScienceOrbit? orbit, SurfaceBake? bake)
    {
        IReadOnlyList<ScienceSpot> found;
        try { found = await Task.Run(() => ScienceSpots.Best(map, body, stock, table, orbit, bake, PaysAtLeast)); }
        catch (Exception ex)
        {
            if (key == _spotsKey) SpotsNote = $"Couldn't work out the landing spots: {ex.Message}";
            return;
        }
        if (key != _spotsKey) return;
        Spots = found.Select((s, i) => new ScienceSpotView(i + 1, s, s.NextBiome is { } next ? $"{s.Biome} + {next}" : s.Biome, Points(s.Total),
            s.LandingDv is { } dv ? Format.Speed0(dv) : "", Ground(s.SlopeDeg))).ToList();
        SpotsNote = found.Count == 0 ? $"Nothing left to earn landing on {body.Name}."
            : "\"+\" is a second biome next door (within about 10 km, more on big worlds). Its science only counts if you go there and can run everything again: "
              + "Mystery Goo and Materials Bays run once unless a scientist resets them."
              + (bake is null ? $" Bake {body.Name}'s surface (KSP › Bake Surface Data) to put gentle ground first." : "");
        if (!_pickedByHand) SetPick(found.FirstOrDefault());
        else RefreshPick();
    }

    private static string Ground(double? slope) => slope switch
    {
        null => "",
        < 3 => "flat",
        <= ScienceSpots.SteepDeg => "gentle",
        _ => "steep",
    };

    // ---------------- The spot picked ----------------

    /// <summary>The map was clicked at a point (0–1 across, 0–1 down).</summary>
    public void PickAt(double x, double y)
    {
        if (x is < 0 or > 1 || y is < 0 or > 1 || SpotAt(90 - y * 180, -180 + x * 360) is not { } spot) return;
        _pickedByHand = true;
        SetPick(spot);
    }

    private ScienceSpot? SpotAt(double lat, double lon)
    {
        if (_map is not { } map || _table is not { } table || _catalog?.Body(_body ?? "") is not { HasSurface: true } body) return null;
        var stock = _sync.StockBodies().GetValueOrDefault(body.Name);
        return ScienceSpots.At(map, body, stock, table, lat, lon, OrbitAt(stock), Bake(body.Name));
    }

    /// <summary>The same place with today's numbers.</summary>
    private void RefreshPick()
    {
        if (_pick is { } p) SetPick(SpotAt(p.LatitudeDeg, p.LongitudeDeg));
        else NotifyPick();
    }

    private void SetPick(ScienceSpot? spot)
    {
        if (spot is null || !SamePlace(spot, _pick)) LandNote = "";
        _pick = spot;
        NotifyPick();
    }

    private void NotifyPick()
    {
        BuildPick();
        foreach (var name in new[]
                 {
                     nameof(HasPick), nameof(PickTitle), nameof(PickPlace), nameof(PickValue), nameof(PickEntries), nameof(PickNotes), nameof(SelectedSpot),
                     nameof(Marks), nameof(LandHereText), nameof(LandHereHint),
                 })
            OnPropertyChanged(name);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    public bool HasPick => _pick is not null;
    public string PickTitle => _pick?.Biome ?? "";
    public string PickPlace => _pick is { } p ? SurveyReports.LatLon(p.LatitudeDeg, p.LongitudeDeg) : "";
    public string PickValue => _pick is { } p ? p.Value < PaysAtLeast ? "nothing" : Points(p.Value) : "";
    public IReadOnlyList<ScienceEntryView> PickEntries { get; private set; } = [];

    /// <summary>Next door, the landing, the way home, and anything extra on the ground there.</summary>
    public IReadOnlyList<string> PickNotes { get; private set; } = [];

    private void BuildPick()
    {
        PickEntries = [];
        PickNotes = [];
        if (_pick is not { } p || _table is not { } table || _catalog is not { } catalog || _sync.Save is not { } save || catalog.Body(table.BodyName) is not { } body) return;
        PickEntries = table.Rows.Where(r => r.Biome == p.Biome || r.Biome == ScienceGapTable.AnywhereRow)
            .SelectMany(r => r.Cell(ScienceSituation.SrfLanded)?.Entries ?? [])
            .Where(e => e.NextRun >= 0.05).OrderByDescending(e => e.NextRun)
            .Select(e => new ScienceEntryView(e.Title, Points(e.NextRun))).ToList();

        var notes = new List<string>();
        if (p.NextBiome is { } next) notes.Add($"Next door: {next}, {p.NextDistanceM / 1000:0.#} km away, {Points(p.NextValue)} more.");
        if (p.SlopeDeg is { } slope) notes.Add($"Ground: {Ground(slope)}, about {slope:0}° overall (rocks and small craters aren't seen).");
        if (p.LandingDv is { } landing)
        {
            var there = Ship is { } s && InOrbitOf(s, body.Name);
            notes.Add($"Landing: about {Format.Speed0(landing)} from {(there ? "its orbit now" : "a low orbit")}.");
            var home = CountingMode == ScienceCounting.Recovered && Map?.Invoke() is { } map
                ? ScienceTrips.RouteDv(map, ScienceTrips.SurfaceKey(body.Name), map.Root.Key) : null;
            if (there && FuelNote(Ship!, landing, home) is { } fuel) notes.Add(fuel);
        }
        if (body.HasOcean && ScienceSpots.IsWater(p.Biome)) notes.Add("This is open water: you'd splash down, not land.");

        var extras = ScienceExtras.At(catalog, body, save.ScienceSubjects, ScienceGaps.Carried(save));
        static string List(IEnumerable<ScienceExtra> list) => string.Join(", ", list.Select(x => $"{x.Entry.Title} {Points(x.Entry.Recovered)}")) + ".";
        var features = extras.Where(x => x.IsSurfaceFeature && (x.Biomes.Count == 0 || x.Biomes.Contains(p.Biome))).ToList();
        if (features.Count > 0) notes.Add("Not counted above, if you find one: " + List(features));
        var deployed = extras.Where(x => !x.IsSurfaceFeature).ToList();
        if (deployed.Count > 0) notes.Add("Not counted above, from equipment set out on the ground: " + List(deployed));
        PickNotes = notes;
    }

    /// <summary>Whether the ship's fuel covers the landing and, bringing the results home, the trip back; null when its engines aren't known.</summary>
    private string? FuelNote(SavedVessel ship, double landing, double? home)
    {
        double left;
        try
        {
            if (VesselAnalysis.Analyze(ship, _sync.Parts.Catalog) is not { FullThrustKn: > 0 } report) return null;
            left = report.DeltaVVacuum;
        }
        catch (Exception) { return null; } // parts the planner doesn't know
        var spare = left - landing - (home ?? 0);
        return $"Fuel: {Format.Speed0(left)} aboard. " + (spare >= 0
            ? $"That covers {(home is { } h ? $"landing and getting home (about {Format.Speed0(h)})" : "the landing")} with about {Format.Speed0(spare)} spare."
            : left >= landing
                ? $"⚠ Enough to land, but about {Format.Speed0(-spare)} short of getting home (about {Format.Speed0(home ?? 0)}). Transmit, or plan to refuel or be picked up."
                : $"⚠ About {Format.Speed0(landing - left)} short of landing.");
    }

    // ---------------- Land here ----------------

    /// <summary>Why pressing Land here couldn't plan it.</summary>
    public string LandNote { get => _landNote; private set => SetProperty(ref _landNote, value); }

    private enum LandWay { None, Now, Mission, OnTheGround, NotCaptured, OffTheMap }

    /// <summary>What Land here does for the ship where it is now.</summary>
    private LandWay Way()
    {
        if (_pick is null || _body is not { } body) return LandWay.None;
        if (Ship is { Orbit: { } orbit } ship && orbit.BodyName == body)
            return IsLanded(ship) ? LandWay.OnTheGround : orbit.IsClosed ? LandWay.Now : LandWay.NotCaptured;
        if (Map?.Invoke() is not { } map || !map.TryGet(ScienceTrips.SurfaceKey(body), out _) || ScienceTrips.StartKey(Ship, map) is not { } start)
            return LandWay.OffTheMap;
        return start == ScienceTrips.SurfaceKey(body) ? LandWay.OnTheGround : LandWay.Mission;
    }

    public string LandHereText => Way() == LandWay.Mission ? "Plan a mission here" : "Land here";

    /// <summary>What the button will do, or why it can't.</summary>
    public string LandHereHint
    {
        get
        {
            var ship = Ship;
            switch (Way())
            {
                case LandWay.Now:
                    return "Plans the landing in From here (Flight). You choose the way down, then fly it or hand it to Traffic Control.";
                case LandWay.Mission:
                    return $"Makes a draft mission from {(ship is null ? "the launch pad" : $"where {ship.Name} is")} with this landing spot set.";
                case LandWay.OnTheGround when ship is null:
                    return $"You start on {_body}: pick a ship in orbit to plan a landing.";
                case LandWay.OnTheGround:
                    var away = _pick is { } p && _map is { } map && double.IsFinite(ship.LatitudeDeg) && double.IsFinite(ship.LongitudeDeg)
                        ? $", {Landing.SurfaceDistance(map.RadiusM, ship.LatitudeDeg, ship.LongitudeDeg, p.LatitudeDeg, p.LongitudeDeg) / 1000:N0} km from here" : "";
                    return $"{ship.Name} is already on the ground{away}. Hops across the ground aren't planned: drive there, or lift off into orbit first.";
                case LandWay.NotCaptured:
                    return $"{ship!.Name} is passing {_body}: capture into orbit first, then land.";
                case LandWay.OffTheMap:
                    return ship is null ? $"{_body} isn't on the Δv map." : $"A mission can't start from where {ship.Name} is now: get it into orbit around a body first.";
                default:
                    return "";
            }
        }
    }

    private void LandHere()
    {
        if (_pick is not { } p || _body is not { } body) return;
        var target = new LandingTarget($"{p.Biome} science", "Science", Math.Round(p.LatitudeDeg, 4), Math.Round(p.LongitudeDeg, 4));
        switch (Way())
        {
            case LandWay.Now:
                LandNote = LandRequested?.Invoke(Ship!, target) ?? "";
                break;
            case LandWay.Mission when Map?.Invoke() is { } map && ScienceTrips.StartKey(Ship, map) is { } start:
                var (name, definition, report) = ScienceTrips.Mission(body, p, target, Ship, start, map.Root.Key, CountingMode == ScienceCounting.Recovered);
                MissionRequested?.Invoke(name, definition, report);
                break;
        }
    }

    // ---------------- Marks on the map ----------------

    /// <summary>Landed ships and flags, the numbered spots, and the pick, in the map's own units.</summary>
    public IReadOnlyList<ScienceMarkView> Marks
    {
        get
        {
            if (_map is null || _sync.Save is not { } save) return [];
            static ScienceMarkView Mark(double lat, double lon, string glyph, string tip, bool pick = false) =>
                new(((lon + 180) % 360 + 360) % 360 / 360 * MapWidth, (90 - lat) / 180 * MapHeight, glyph, tip, pick);
            var marks = save.Vessels
                .Where(v => v.Orbit?.BodyName == _body && v.Situation is "LANDED" or "SPLASHED")
                .Where(v => v.Orbit?.BodyName == _body && v.Type is not ("Debris" or "DeployedSciencePart" or "DeployedScienceController" or "EVA")
                            && double.IsFinite(v.LatitudeDeg) && double.IsFinite(v.LongitudeDeg))
                .Select(v => Mark(v.LatitudeDeg, v.LongitudeDeg, v.Type == "Flag" ? "⚑" : "▲", v.Name)).ToList();
            marks.AddRange(Spots.Where(s => !SamePlace(s.Spot, _pick))
                .Select(s => Mark(s.Spot.LatitudeDeg, s.Spot.LongitudeDeg, s.Number.ToString(CultureInfo.CurrentCulture), $"{s.Where}: {s.Value} still to earn")));
            if (_pick is { } p) marks.Add(Mark(p.LatitudeDeg, p.LongitudeDeg, "◎", $"{p.Biome}: {PickValue}", pick: true));
            return marks;
        }
    }

    // ---------------- Where next? ----------------

    public IReadOnlyList<ScienceWorldView> Worlds { get => _worlds; private set => SetProperty(ref _worlds, value); }

    /// <summary>The Where next list is open: it's only worked out then.</summary>
    public bool ShowWorlds
    {
        get => _showWorlds;
        set { if (SetProperty(ref _showWorlds, value)) RefreshWorlds(); }
    }

    /// <summary>Picking a world on the list goes to it.</summary>
    public ScienceWorldView? SelectedWorld
    {
        get => Worlds.FirstOrDefault(w => w.Body == _body);
        set { if (value is not null) Body = value.Body; }
    }

    private void RefreshWorlds()
    {
        if (!_showWorlds || _catalog is not { } catalog || _sync.Save is not { } save) return;
        var map = Map?.Invoke();
        var experiments = _experiment?.Experiment is { } one ? [one] : CurrentExperiments();
        var start = map is null ? null : ScienceTrips.StartKey(Ship, map);
        static string Dv(double? dv) => dv is { } v ? Format.Speed0(v) : "–";
        var worlds = ScienceTrips.Worlds(catalog, experiments, save, ScienceGaps.TransmitFractions(Ship, catalog), CountingMode, map, start)
            .Select(w => new ScienceWorldView(w.BodyName, Points(w.BestLanding), Points(w.AllLandings), Dv(w.ThereDv), Dv(w.HomeDv))).ToList();
        if (!worlds.SequenceEqual(Worlds)) Worlds = worlds;
        OnPropertyChanged(nameof(SelectedWorld));
    }
}
