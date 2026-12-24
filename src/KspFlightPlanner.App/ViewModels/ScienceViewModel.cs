using System.Collections.ObjectModel;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A pick in the vessel box: a vessel from the save, or every experiment the game has.</summary>
public sealed record ScienceVesselChoice(SavedVessel? Vessel, string Title, string? BodyName)
{
    public override string ToString() => Title;
}

/// <summary>A pick in the map's situation box.</summary>
public sealed record ScienceSituationChoice(ScienceSituation Situation, string Title)
{
    public override string ToString() => Title;
}

/// <summary>A pick in the Results box: brought home, or transmitted.</summary>
public sealed record ScienceCountingChoice(ScienceCounting Counting, string Title)
{
    public override string ToString() => Title;
}

/// <summary>A pick in the experiment box: one experiment, or all of them (null).</summary>
public sealed record ScienceExperimentChoice(ScienceExperimentDef? Experiment, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One cell as the pane shows it: the science one run of each experiment would earn, with the breakdown as a tooltip.</summary>
public sealed record ScienceCellView(string Text, string Detail, bool Pays, bool Empty);

/// <summary>One row of the table.</summary>
public sealed record ScienceRowView(string Biome, string Total, IReadOnlyList<ScienceCellView> Cells, bool IsAnywhere);

/// <summary>One of the best spots to land at.</summary>
public sealed record ScienceSpotView(int Number, ScienceSpot Spot, string Where, string Value, string Landing, string Ground);

/// <summary>One experiment at the picked spot and what it earns.</summary>
public sealed record ScienceEntryView(string Title, string Value);

/// <summary>A mark on the map, in the map's own units.</summary>
public sealed record ScienceMarkView(double X, double Y, string Glyph, string Tip, bool IsPick);

/// <summary>One world on the "Where next?" list.</summary>
public sealed record ScienceWorldView(string Body, string Best, string All, string There, string Home);

/// <summary>One upcoming pass of the picked vessel: when, over where, and what a run pays then.</summary>
public sealed record SciencePassView(string When, string Value, string Where, string Experiments, bool IsNow, string Detail);

/// <summary>
/// Tools › Science (docs/SCIENCE.md): where a ship should go next for science. Picks real spots to land at from what's
/// still left to earn, and hands one to From here (Land here) or to a new mission. Read from the save's R&amp;D records and
/// the data vessels carry, with the game's experiment definitions fetched once through the planner's add-on.
/// </summary>
public sealed partial class ScienceViewModel : ObservableObject
{
    /// <summary>A cell pays when one run there earns at least this much.</summary>
    public const double PaysAtLeast = 1;

    private readonly ScienceRepository _repository;
    private readonly SaveSync _sync;
    private readonly KspLink _link;
    private ScienceCatalog? _catalog;
    private ScienceVesselChoice? _vessel;
    private string? _vesselId;
    private string? _body;
    private ScienceExperimentChoice? _experiment;
    private bool _refreshingChoices;
    private IReadOnlyList<string> _columns = [];
    private IReadOnlyList<ScienceRowView> _rows = [];
    private string _summary = "";
    private string _status = "";
    private bool _working;
    private bool _autoFetchTried;
    private readonly HashSet<string> _mapFetchTried = [];
    private ScienceGapTable? _table;
    private ScienceBiomeMap? _map;
    private ScienceSituationChoice? _mapSituation;
    private IReadOnlyDictionary<string, double> _mapValues = new Dictionary<string, double>();
    private System.Windows.Media.ImageSource? _mapImage;
    private string _mapLegend = "";
    private string _hoverText = "";
    private ScienceCountingChoice? _counting;
    private IReadOnlyList<SciencePassView> _passes = [];
    private string _passesNote = "";

    /// <param name="bake">A body's surface bake, when there is one: how steep the ground is, and where it's under water.</param>
    public ScienceViewModel(ScienceRepository repository, SaveSync sync, KspLink link, PlannerEvents events, Func<string, SurfaceBake?> bake)
    {
        _bakes = bake;
        LandHereCommand = new RelayCommand(LandHere, () => Way() is LandWay.Now or LandWay.Mission);
        events.SurfaceDataChanged += _ => { _bakeFor = null; Refresh(); };
        _repository = repository;
        _sync = sync;
        _link = link;
        FetchCommand = new RelayCommand(() => _ = FetchAsync(), () => !_working);
        FetchMapCommand = new RelayCommand(() => _ = FetchMapAsync(), () => !_working);
        sync.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SaveSync.Save)) Reload(); };
        link.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(KspLink.State)) return;
            OnPropertyChanged(nameof(NeedsCatalog));
            // Fetch on its own the first time the game is there and the catalog isn't.
            // A catalog from before surface features is read again too.
            if (_link.IsConnected && (_catalog is null || NeedsCatalog || _catalog.SurfaceFeatures.Count == 0) && !_autoFetchTried)
            {
                _autoFetchTried = true;
                _ = FetchAsync();
            }
            else AutoFetchMap();
        };
        Reload();
    }

    public ObservableCollection<ScienceVesselChoice> Vessels { get; } = [];
    public ObservableCollection<string> Bodies { get; } = [];
    public ObservableCollection<ScienceExperimentChoice> Experiments { get; } = [];

    public IReadOnlyList<ScienceCountingChoice> Countings { get; } =
    [
        new(ScienceCounting.Recovered, "Bring home"),
        new(ScienceCounting.Transmitted, "Transmit"),
    ];

    /// <summary>
    /// How results get home. A probe that never comes back only ever sends its data, which earns a share of the value
    /// (the part's transmit fraction), so picking a ship sets this: transmitted for an uncrewed one, brought home for a crewed one.
    /// </summary>
    public ScienceCountingChoice? Counting
    {
        get => _counting;
        set
        {
            if (_refreshingChoices || !SetProperty(ref _counting, value)) return;
            Refresh();
        }
    }

    private ScienceCounting CountingMode => _counting?.Counting ?? ScienceCounting.Recovered;

    /// <summary>The counting a vessel starts with: uncrewed probes only send; crewed craft may come home.</summary>
    private void DefaultCounting()
    {
        var mode = _vessel?.Vessel is { } v && !v.Crew.Any() ? ScienceCounting.Transmitted : ScienceCounting.Recovered;
        _counting = Countings.First(c => c.Counting == mode);
        OnPropertyChanged(nameof(Counting));
    }

    public ScienceVesselChoice? Vessel
    {
        get => _vessel;
        set
        {
            if (_refreshingChoices || !SetProperty(ref _vessel, value)) return;
            _vesselId = value?.Vessel?.Id;
            _vesselPicked = true;
            DefaultCounting();
            // Following a vessel moves the body to where it is.
            if (value?.BodyName is { } body && Bodies.Contains(body)) Body = body;
            RefreshExperiments();
            Refresh();
        }
    }

    public string? Body
    {
        get => _body;
        set
        {
            if (_refreshingChoices || !SetProperty(ref _body, value)) return;
            Refresh();
        }
    }

    public ScienceExperimentChoice? Experiment
    {
        get => _experiment;
        set
        {
            if (_refreshingChoices || !SetProperty(ref _experiment, value)) return;
            Refresh();
        }
    }

    /// <summary>Situation headings, after the biome column.</summary>
    public IReadOnlyList<string> Columns { get => _columns; private set => SetProperty(ref _columns, value); }

    public IReadOnlyList<ScienceRowView> Rows { get => _rows; private set => SetProperty(ref _rows, value); }

    /// <summary>"Mun Lander 2 can still earn 4,120 landing on Mun, in 12 of its 17 biomes".</summary>
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>The game's experiment data hasn't been fetched for this save yet (or was fetched before transmit fractions were).</summary>
    public bool NeedsCatalog => _catalog is null || _catalog.PartTransmit.Count == 0;

    public bool HasCatalog => _catalog is not null;

    public bool IsSandbox => _sync.Save?.Mode == "SANDBOX";

    public RelayCommand FetchCommand { get; }

    /// <summary>Situations the map can show (the table's columns).</summary>
    public ObservableCollection<ScienceSituationChoice> MapSituations { get; } = [];

    public ScienceSituationChoice? MapSituation
    {
        get => _mapSituation;
        set
        {
            if (_refreshingChoices || !SetProperty(ref _mapSituation, value)) return;
            DrawMap();
        }
    }

    /// <summary>The body flattened, north up and 180° W on the left: each biome coloured by what it pays in the picked situation.</summary>
    public System.Windows.Media.ImageSource? MapImage
    {
        get => _mapImage;
        private set { if (SetProperty(ref _mapImage, value)) OnPropertyChanged(nameof(HasMap)); }
    }

    public bool HasMap => MapImage is not null;

    /// <summary>"Red: Lowlands, 80 · grey: done".</summary>
    public string MapLegend { get => _mapLegend; private set => SetProperty(ref _mapLegend, value); }

    /// <summary>The biome under the mouse and what it pays.</summary>
    public string HoverText { get => _hoverText; private set => SetProperty(ref _hoverText, value); }

    /// <summary>The body has biomes but its map hasn't been fetched from the game yet.</summary>
    public bool NeedsBiomeMap => _catalog?.Body(_body ?? "") is { Biomes.Count: > 0 } && _map is null;

    public RelayCommand FetchMapCommand { get; }

    /// <summary>The picked vessel's next few orbits: the stretches over somewhere that still pays, in time order.</summary>
    public IReadOnlyList<SciencePassView> Passes
    {
        get => _passes;
        private set { if (SetProperty(ref _passes, value)) OnPropertyChanged(nameof(HasPasses)); }
    }

    public bool HasPasses => Passes.Count > 0;

    /// <summary>Why there are no passes, or what they cover.</summary>
    public string PassesNote { get => _passesNote; private set => SetProperty(ref _passesNote, value); }

    /// <summary>The mouse is over the map at a point (0–1 across, 0–1 down).</summary>
    public void HoverAt(double x, double y)
    {
        if (_map is null || x is < 0 or > 1 || y is < 0 or > 1) { HoverText = ""; return; }
        var lat = 90 - y * 180;
        var lon = -180 + x * 360;
        var biome = _map.BiomeAt(lat, lon);
        var cell = biome is null ? null : _table?.Rows.FirstOrDefault(r => r.Biome == biome)?.Cell(_mapSituation?.Situation ?? ScienceSituation.None);
        HoverText = biome is null ? "" : _mapValues.TryGetValue(biome, out var v) && cell is not null
            ? $"{biome} ({lat:0}°, {lon:0}°): {(v >= PaysAtLeast ? $"{Points(v)} still to earn" : "nothing left")}"
            : $"{biome}: nothing to run in this situation";
    }

    public void HoverEnd() => HoverText = "";

    private async Task FetchMapAsync()
    {
        if (_working || _body is not { } body) return;
        if (!_link.IsConnected)
        {
            Status = "Connect to KSP first (KSP › Connect to KSP); the biome map comes from the game once per body.";
            return;
        }
        SetWorking(true);
        Status = $"Fetching {body}'s biome map from the game…";
        try
        {
            var map = await _link.FetchScienceBiomeMapAsync(body);
            _repository.SaveBiomeMap(map);
            Status = $"{body}'s biome map is in.";
            if (_body == body) { _map = map; OnPropertyChanged(nameof(NeedsBiomeMap)); DrawMap(); if (_catalog?.Body(body) is { } b) { RefreshPasses(b); RefreshSpots(b); } }
        }
        catch (Exception ex) when (ex is InvalidOperationException or KRPC.Client.RPCException or ArgumentException)
        {
            Status = $"Couldn't fetch {body}'s biome map: {ex.Message}";
        }
        finally { SetWorking(false); }
    }

    /// <summary>Fetches the picked body's biome map on its own, once per body, while the game is there.</summary>
    private void AutoFetchMap()
    {
        if (_link.IsConnected && NeedsBiomeMap && !_working && _body is { } body && _mapFetchTried.Add(body))
            _ = FetchMapAsync();
    }

    private async Task FetchAsync()
    {
        if (_working) return;
        if (!_link.IsConnected)
        {
            Status = "Connect to KSP first (KSP › Connect to KSP); the experiment data comes from the game once per save.";
            return;
        }
        SetWorking(true);
        Status = "Fetching the game's experiments and bodies…";
        try
        {
            if (await _link.ScienceAddOnVersionAsync() is null)
            {
                Status = "The planner's add-on in KSP is older than this feature: build and install mod/KspFlightPlanner.AddOns again, then restart the game.";
                return;
            }
            var catalog = await _link.FetchScienceCatalogAsync();
            _repository.SaveCatalog(catalog);
            Status = $"Read {catalog.Experiments.Count} experiments and {catalog.Bodies.Count} bodies from the game.";
            Reload();
        }
        catch (Exception ex) when (ex is InvalidOperationException or KRPC.Client.RPCException or ArgumentException)
        {
            Status = $"Couldn't fetch the science data: {ex.Message}";
        }
        finally { SetWorking(false); }
    }

    private void SetWorking(bool working)
    {
        _working = working;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>KSP calls the star "Sun"; the save reader calls it Kerbol.</summary>
    private static string? ScienceName(string? body) => body == "Kerbol" ? "Sun" : body;

    /// <summary>The catalog and the save changed: rebuild the boxes, keeping the picks where they still exist.</summary>
    private void Reload()
    {
        _catalog = _repository.GetCatalog();
        OnPropertyChanged(nameof(NeedsCatalog));
        OnPropertyChanged(nameof(HasCatalog));
        OnPropertyChanged(nameof(IsSandbox));
        var save = _sync.Save;
        List<ScienceVesselChoice> vessels = [new ScienceVesselChoice(null, "Any ship (every experiment)", null)];
        if (_catalog is { } catalog && save is not null)
            vessels.AddRange(save.Vessels
                .Where(v => v.Type is not ("Debris" or "Flag" or "SpaceObject" or "DeployedScienceController" or "DeployedSciencePart"))
                .Where(v => ScienceGaps.Aboard(v, catalog).Count > 0)
                .OrderBy(v => v.Name, StringComparer.CurrentCulture)
                .Select(v => new ScienceVesselChoice(v, $"{v.Name} · {ScienceName(v.Orbit?.BodyName)}", ScienceName(v.Orbit?.BodyName))));
        // The ship being flown, until one is picked by hand.
        var active = _sync.ActiveStack?.Id;
        var followed = !_vesselPicked && active is not null && active != _vesselId && vessels.Any(v => v.Vessel?.Id == active);
        if (followed) _vesselId = active;
        var bodies = _catalog?.Bodies.Select(b => b.Name).ToList() ?? [];
        // The save changes often while live: the boxes are only refilled when their choices differ.
        _refreshingChoices = true;
        try
        {
            if (!Bodies.SequenceEqual(bodies))
            {
                Bodies.Clear();
                foreach (var b in bodies) Bodies.Add(b);
            }
            if (!Vessels.Select(v => (v.Vessel?.Id, v.Title)).SequenceEqual(vessels.Select(v => (v.Vessel?.Id, v.Title))))
            {
                Vessels.Clear();
                foreach (var v in vessels) Vessels.Add(v);
            }
        }
        finally { _refreshingChoices = false; }

        _vessel = Vessels.FirstOrDefault(v => v.Vessel?.Id == _vesselId && _vesselId is not null) ?? Vessels.FirstOrDefault();
        OnPropertyChanged(nameof(Vessel));
        if (_counting is null || followed) DefaultCounting();
        if (_body is null || followed || !Bodies.Contains(_body))
            _body = _vessel?.BodyName is { } at && Bodies.Contains(at) ? at : Bodies.Contains("Kerbin") ? "Kerbin" : Bodies.FirstOrDefault();
        OnPropertyChanged(nameof(Body));
        RefreshExperiments();
        Refresh();
    }

    /// <summary>The experiments the picked vessel carries (or every experiment), keeping the pick if it's still there.</summary>
    private void RefreshExperiments()
    {
        var current = CurrentExperiments();
        var all = _vessel?.Vessel is null ? "All experiments" : "Everything aboard";
        if (Experiments.Count > 0 && Experiments[0].Title == all && Experiments.Skip(1).Select(e => e.Experiment).SequenceEqual(current)) return;
        var keep = _experiment?.Experiment?.Id;
        _refreshingChoices = true;
        try
        {
            Experiments.Clear();
            Experiments.Add(new ScienceExperimentChoice(null, all));
            foreach (var e in current) Experiments.Add(new ScienceExperimentChoice(e, e.Title));
        }
        finally { _refreshingChoices = false; }
        _experiment = Experiments.FirstOrDefault(e => e.Experiment?.Id == keep && keep is not null) ?? Experiments[0];
        OnPropertyChanged(nameof(Experiment));
    }

    /// <summary>The picked ship as the save has it now (the choice in the box may be a few updates old).</summary>
    private SavedVessel? Ship => _vessel?.Vessel is { } v ? _sync.Save?.Vessels.FirstOrDefault(x => x.Id == v.Id) ?? v : null;

    private IReadOnlyList<ScienceExperimentDef> CurrentExperiments() =>
        _catalog is not { } catalog ? []
        : Ship is { } v ? ScienceGaps.Aboard(v, catalog)
        : catalog.Experiments.Where(e => !e.IsPerObject && !e.IsExtra).OrderBy(e => e.Title, StringComparer.CurrentCulture).ToList();

    private void Refresh()
    {
        var save = _sync.Save;
        if (_catalog is not { } catalog || save is null || _body is null || catalog.Body(_body) is not { } body)
        {
            Columns = [];
            Rows = [];
            _table = null;
            _map = null;
            OnPropertyChanged(nameof(NeedsBiomeMap));
            DrawMap();
            Passes = [];
            PassesNote = "";
            ClearSpots();
            Worlds = [];
            Summary = save is null ? "No KSP save is being followed (KSP › Follow a save)." : "";
            return;
        }

        var experiments = _experiment?.Experiment is { } one ? [one] : CurrentExperiments();
        var table = ScienceGaps.Table(body, experiments, save.ScienceSubjects, ScienceGaps.Carried(save),
            ScienceGaps.TransmitFractions(Ship, catalog), CountingMode);
        Columns = table.Situations.Select(ScienceGaps.Label).ToList();
        Rows = table.Rows.Select(r => new ScienceRowView(
            r.IsMiniBiome ? $"{r.Biome} (KSC)" : r.Biome,
            Points(r.NextRun),
            table.Situations.Select(s => CellView(r.Cell(s))).ToList(),
            r.Biome == ScienceGapTable.AnywhereRow)).ToList();

        var (biomes, anywhere) = ScienceSpots.LandedValues(table);
        var total = biomes.Values.Sum() + anywhere;
        var who = Ship?.Name ?? "A ship with every experiment";
        Summary = experiments.Count == 0 ? "Nothing to show: no experiments."
            : !body.HasSurface ? $"{body.Name} has nothing to land on: see From orbit below."
            : total < PaysAtLeast ? $"{who} has nothing left to earn landing on {body.Name}."
            : $"{who} can still earn {Points(total)} landing on {body.Name}, in {biomes.Count(b => b.Value >= PaysAtLeast)} of its {body.Biomes.Count} biomes, " +
              $"{(CountingMode == ScienceCounting.Transmitted ? "transmitting the results" : "bringing the results home")}.";

        _table = table;
        if (_map?.BodyName != body.Name) _map = _repository.GetBiomeMap(body.Name);
        OnPropertyChanged(nameof(NeedsBiomeMap));
        var keep = _mapSituation?.Situation;
        _refreshingChoices = true;
        try
        {
            MapSituations.Clear();
            foreach (var s in table.Situations) MapSituations.Add(new ScienceSituationChoice(s, ScienceGaps.Label(s)));
        }
        finally { _refreshingChoices = false; }
        var start = keep is { } k && table.Situations.Contains(k) ? k
            : table.Situations.Contains(ScienceSituation.SrfLanded) ? ScienceSituation.SrfLanded : ScienceMapping.BestSituation(table);
        _mapSituation = MapSituations.FirstOrDefault(c => c.Situation == start);
        OnPropertyChanged(nameof(MapSituation));
        DrawMap();
        RefreshPasses(body);
        RefreshSpots(body);
        RefreshWorlds();
        AutoFetchMap();
    }

    /// <summary>How many turns of its orbit the passes look ahead.</summary>
    private const int PassOrbits = 3;

    /// <summary>
    /// The picked vessel's upcoming passes over the picked body (docs/SCIENCE.md "Upcoming passes"): its orbit from the save,
    /// the biome map's rotation and the body's altitude lines.
    /// </summary>
    private void RefreshPasses(ScienceBody body)
    {
        Passes = [];
        if (Ship is not { } vessel) { PassesNote = "Pick a ship to see when it passes over somewhere that still pays."; return; }
        if (!vessel.IsOrbiting || vessel.Orbit is not { IsClosed: true } orbit)
        {
            PassesNote = $"{vessel.Name} isn't in orbit, so there are no passes to show.";
            return;
        }
        if (ScienceName(orbit.BodyName) != body.Name) { PassesNote = $"{vessel.Name} isn't orbiting {body.Name}."; return; }
        if (body.Biomes.Count > 0 && _map is null) { PassesNote = "Passes need the biome map (above)."; return; }
        var stock = _sync.StockBodies().GetValueOrDefault(orbit.BodyName ?? "");
        if (stock is null || _table is not { } table) { PassesNote = $"The planner doesn't know {body.Name}'s gravity."; return; }
        if (body.HasAtmosphere && body.AtmosphereHeightM <= 0) body = body with { AtmosphereHeightM = stock.AtmosphereHeightM };
        var map = _map ?? new ScienceBiomeMap(body.Name, 1, stock.EquatorialRadiusM, 0, 0, [], [], DateTime.UtcNow);

        var now = _sync.Now ?? _sync.Save?.Ut ?? 0;
        var passes = SciencePasses.Upcoming(orbit.ToElements(), stock.Mu, body, map, table, now, PassOrbits, PaysAtLeast);
        Passes = passes.Select(p => new SciencePassView(
            p.StartUt <= now + 1 ? $"now, for {Span(p.EndUt - now)}" : $"in {Span(p.StartUt - now)}, for {Span(p.EndUt - p.StartUt)}",
            Points(p.NextRun),
            $"{p.Biome ?? "anywhere"}, {ScienceGaps.Label(p.Situation).ToLowerInvariant()}",
            Top(p.Entries), p.StartUt <= now + 1, Breakdown(p.Entries))).ToList();
        PassesNote = passes.Count == 0
            ? $"Nothing aboard {vessel.Name} pays {PaysAtLeast:0} or more anywhere on its next {PassOrbits} orbits."
            : $"Next {PassOrbits} orbits of {vessel.Name}, from {(_sync.IsLive ? "the live game" : "the save")}. The game only runs experiments on the vessel you're flying, so switch to it in time.";
    }

    /// <summary>"45s", "12m", "1h 05m", "2d 3h" (Kerbin days).</summary>
    private static string Span(double seconds)
    {
        seconds = Math.Max(0, seconds);
        if (seconds < 60) return $"{seconds:0}s";
        if (seconds < 3600) return $"{Math.Floor(seconds / 60):0}m";
        var day = KspFlightPlanner.Core.GameCalendar.Kerbin.SecondsPerDay;
        if (seconds < day) return $"{Math.Floor(seconds / 3600):0}h {Math.Floor(seconds % 3600 / 60):00}m";
        return $"{Math.Floor(seconds / day):0}d {Math.Floor(seconds % day / 3600):0}h";
    }

    /// <summary>Colours each biome by what it pays in the picked situation: dark where nothing runs, grey where it's done.</summary>
    private void DrawMap()
    {
        if (_map is not { } map || _table is not { } table || _mapSituation is not { } pick)
        {
            MapImage = null;
            MapLegend = "";
            _mapValues = new Dictionary<string, double>();
            return;
        }
        _mapValues = ScienceMapping.BiomeValues(table, pick.Situation);
        var top = _mapValues.Values.DefaultIfEmpty(0).Max();
        int width = map.Columns, height = map.Rows;
        var pixels = new uint[width * height];
        for (var i = 0; i < map.Count; i++)
        {
            var row = height - 1 - i / width; // north at the top
            var color = MapColors.None;
            if (map.BiomeOf(i) is { } biome && _mapValues.TryGetValue(biome, out var value))
                color = value < PaysAtLeast ? 0xFF24272B : MapColors.Worth(value / top);
            pixels[row * width + i % width] = color;
        }
        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        bitmap.WritePixels(new System.Windows.Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        bitmap.Freeze();
        MapImage = bitmap;

        var done = _mapValues.Count(kv => kv.Value < PaysAtLeast);
        MapLegend = top < PaysAtLeast ? "Nothing left to earn in any biome in this situation."
            : $"Brighter: more still to earn (up to {Points(top)}). " + (done > 0 ? $"Near black: nothing left ({done} biome{(done == 1 ? "" : "s")}). " : "") +
              "▲ ships and bases, ⚑ flags. Click the map to look at a spot.";
    }

    private ScienceCellView CellView(ScienceGapCell? cell)
    {
        if (cell is null || cell.Entries.Count == 0) return new ScienceCellView("", "", false, true);
        var detail = string.Join("\n", cell.Entries.OrderByDescending(e => e.NextRun).Select(e =>
            $"{e.Title}: {Points(e.Recovered)} brought home, {Points(e.Sent)} transmitted · {Points(e.Left)} of {Points(e.Cap)} left" +
            (e.CarriedCopies > 0 ? $" · {e.CarriedCopies} cop{(e.CarriedCopies == 1 ? "y" : "ies")} aboard already" : "")));
        var pays = cell.NextRun >= PaysAtLeast;
        return new ScienceCellView(pays ? Points(cell.NextRun) : "✓", detail, pays, false);
    }

    /// <summary>The three experiments paying most, by name, and how many more: the full list is in <see cref="Breakdown"/>.</summary>
    private static string Top(IEnumerable<ScienceGapEntry> entries)
    {
        var paying = entries.Where(e => e.NextRun >= 0.05).OrderByDescending(e => e.NextRun).Select(e => e.Title).ToList();
        return string.Join(", ", paying.Take(3)) + (paying.Count > 3 ? $"  +{paying.Count - 3} more" : "");
    }

    /// <summary>Each paying experiment on its own line with its value, for the tooltip.</summary>
    private static string Breakdown(IEnumerable<ScienceGapEntry> entries) =>
        "Still to earn:\n" + string.Join("\n", entries.Where(e => e.NextRun >= 0.05).OrderByDescending(e => e.NextRun)
            .Select(e => $"{Points(e.NextRun)}  {e.Title}"));

    private static string Points(double value) => value >= 10 ? value.ToString("N0") : value.ToString("0.#");
}
