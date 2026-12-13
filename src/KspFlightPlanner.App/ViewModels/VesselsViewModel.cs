using System.Collections.ObjectModel;
using System.ComponentModel;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A row in the vessels tree: a group (In flight, a body, Saved designs, VAB…), a vessel or a saved design.</summary>
public sealed class VesselTreeItem(string title, string subtitle, string glyph, SavedVessel? vessel = null, CraftFileInfo? craft = null)
    : ObservableObject
{
    private bool _isSelected;
    private bool _isExpanded = true;

    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public string Glyph { get; } = glyph;
    public SavedVessel? Vessel { get; } = vessel;
    public CraftFileInfo? Craft { get; } = craft;

    /// <summary>What stays the same when the tree is rebuilt: the vessel's id or the design's file.</summary>
    public string? Key => Vessel?.Id ?? Craft?.Path;
    public ObservableCollection<VesselTreeItem> Children { get; } = [];

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
}

/// <summary>
/// The Vessels pane: every vessel in the linked KSP save, grouped by the body it's at, with its remaining Δv and fuel;
/// and every saved design (.craft) with its stage-by-stage Δv. Reads straight from KSP's files, so it's always as
/// current as KSP's last write.
/// </summary>
public sealed class VesselsViewModel : ObservableObject
{
    private readonly SaveSync _sync;
    private readonly DesignLibrary _designs;
    private readonly VesselProfiles? _profiles;
    private object? _detail;
    private string? _selectedId;
    private bool _showAll;
    private string _search = "";
    private string _groupBy = GroupByBody;
    private string _roleFilter = AllRoles;
    private IReadOnlyList<string> _roleFilters = [AllRoles];
    private bool _keepDetail;

    public const string GroupByBody = "Body";
    public const string GroupByRole = "Role";
    public const string AllRoles = "All roles";

    /// <param name="profiles">The player's roles, notes and pictures; null leaves them out.</param>
    public VesselsViewModel(SaveSync sync, DesignLibrary designs, VesselProfiles? profiles = null)
    {
        _sync = sync;
        _designs = designs;
        _profiles = profiles;
        sync.PropertyChanged += OnSourceChanged;
        sync.Parts.PropertyChanged += OnSourceChanged;
        designs.PropertyChanged += OnSourceChanged;
        // A new role shows in the tree at once; the page being edited stays as it is.
        if (profiles is not null) profiles.Changed += _ =>
        {
            _keepDetail = true;
            try { Rebuild(); } finally { _keepDetail = false; }
        };
        Rebuild();
    }

    /// <summary>Only vessels whose name or role has this in it (and designs whose name has).</summary>
    public string Search { get => _search; set { if (SetProperty(ref _search, value ?? "")) Rebuild(); } }

    public IReadOnlyList<string> GroupByChoices { get; } = [GroupByBody, GroupByRole];

    /// <summary>The vessels grouped by the body they're at, or by role.</summary>
    public string GroupBy { get => _groupBy; set { if (SetProperty(ref _groupBy, value ?? GroupByBody)) Rebuild(); } }

    /// <summary>The roles in the save to filter on, "All roles" first.</summary>
    public IReadOnlyList<string> RoleFilters { get => _roleFilters; private set => SetProperty(ref _roleFilters, value); }

    public string RoleFilter { get => _roleFilter; set { if (SetProperty(ref _roleFilter, value ?? AllRoles)) Rebuild(); } }

    private string RoleOf(SavedVessel v) => _profiles?.RoleOf(v) ?? VesselProfiles.KspType(v);

    private bool Matches(SavedVessel v) =>
        (_roleFilter == AllRoles || string.Equals(RoleOf(v), _roleFilter, StringComparison.OrdinalIgnoreCase))
        && (_search.Trim() is not { Length: > 0 } text
            || v.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
            || RoleOf(v).Contains(text, StringComparison.OrdinalIgnoreCase));

    public ObservableCollection<VesselTreeItem> Tree { get; } = [];

    /// <summary>The right-hand panel: a <see cref="VesselDetailViewModel"/> or a <see cref="DesignDetailViewModel"/>.</summary>
    public object? Detail { get => _detail; private set => SetProperty(ref _detail, value); }

    /// <summary>Also list debris, asteroids, flags and surface experiments.</summary>
    public bool ShowAll { get => _showAll; set { if (SetProperty(ref _showAll, value)) Rebuild(); } }

    public string Empty => _sync.Save is null
        ? "No KSP save is linked. Choose your KSP folder and save in File › Settings."
        : _search.Trim().Length > 0 || _roleFilter != AllRoles
            ? "Nothing matches the search and role."
            : "No vessels here yet." + (ShowAll ? "" : " Tick \"Show debris, asteroids & flags\" to see everything in the save.");

    public bool IsEmpty => Tree.Count == 0;

    public string PartDataSummary => _sync.Parts.Summary;

    /// <summary>KSP's screenshot folder (F1 saves there), where Add picture… starts; null if the KSP folder isn't set.</summary>
    public string? ScreenshotsFolder => _sync.InstallPath is { } install ? System.IO.Path.Combine(install, "Screenshots") : null;

    /// <summary>A vessel's logged flights, newest first (set by the app; none without it).</summary>
    public Func<SavedVessel, IReadOnlyList<FlightLogSummary>> FlightsOf { get; set; } = _ => [];

    /// <summary>The Flight log should open this flight (picked on a vessel's page).</summary>
    public event Action<long>? OpenLogRequested;

    /// <summary>"Make a mission for it…": the New Mission wizard, as a mission this craft is already flying (its save id).</summary>
    public event Action<string>? MakeMissionRequested;

    /// <summary>Picks a vessel by its save pid, showing debris and the like if that's what it is. False if it isn't in the save.</summary>
    public bool SelectVessel(string id)
    {
        if (Find(Tree, id) is null && !ShowAll && _sync.Save?.Vessels.Any(v => v.Id == id) == true) ShowAll = true;
        if (Find(Tree, id) is not { } path) return false;
        foreach (var parent in path[..^1]) parent.IsExpanded = true;
        _selectedId = id;
        path[^1].IsSelected = true;
        Select(path[^1]);
        return true;
    }

    /// <summary>Shows the picked vessel again, e.g. once its flights have changed.</summary>
    public void RefreshDetail()
    {
        if (Detail is VesselDetailViewModel && Leaves(Tree).FirstOrDefault(i => i.Key == _selectedId) is { } item) Select(item);
    }

    /// <summary>The way down the tree to a vessel: its groups, then the vessel; null if it isn't shown.</summary>
    private static VesselTreeItem[]? Find(IEnumerable<VesselTreeItem> items, string id)
    {
        foreach (var item in items)
        {
            if (item.Vessel?.Id == id) return [item];
            if (Find(item.Children, id) is { } below) return [item, .. below];
        }
        return null;
    }

    /// <summary>Called by the view when the tree selection changes.</summary>
    public void Select(VesselTreeItem? item)
    {
        if (item?.Craft is { } craft)
        {
            _selectedId = craft.Path;
            Detail = _designs.Entries.FirstOrDefault(d => d.File.Path == craft.Path) is { Report: { } report }
                ? new DesignDetailViewModel(report, craft) : null;
            return;
        }
        if (item?.Vessel is not { } vessel) return;
        _selectedId = vessel.Id;
        var orbited = vessel.Orbit?.BodyName is { } body && _sync.StockBodies().TryGetValue(body, out var b) ? b : null;
        var radius = orbited?.EquatorialRadiusM;
        var stack = vessel.DockedInId is { } stackId ? _sync.FindVessel(stackId) : null;
        var piece = stack is null ? null : _sync.DockedIn(stack).FirstOrDefault(p => p.Craft.Id == vessel.Id);
        var docked = piece is null ? [] : _sync.DockedIn(vessel);
        Detail = new VesselDetailViewModel(vessel, _sync.Save!.Ut, _sync.Parts.Catalog, radius, FlightsOf(vessel), piece is null ? null : stack!.Name,
            _profiles, _sync.Save.Title)
        {
            OpenLogCommand = new RelayCommand<VesselFlightRow>(row => OpenLogRequested?.Invoke(row.Id)),
            BodyColor = orbited?.Color,
            MakeMissionCommand = vessel.Type is "Debris" or "Flag" or "SpaceObject" ? null : new RelayCommand(() => MakeMissionRequested?.Invoke(vessel.Id)),
            DockedNote = piece is not null
                ? $"Docked at {stack!.Name}. Its parts, fuel and engines are shown on their own, as they'll be once it undocks."
                : _sync.DockedIn(vessel) is { Count: > 0 } pieces
                    ? $"Docked here: {string.Join(", ", pieces.Select(p => p.Name))}. Shown as the whole stack, as KSP flies it."
                    : null,
            CountsAsChoices = piece is null ? [] : CountsAs(piece, stack!),
            CountsAs = piece is null ? null : CountsAs(piece, stack!).First(c => c.Choice == _sync.DockedChoice(piece.Name)),
            // After the pick is done: storing it rebuilds this page.
            SetCountsAs = piece is null ? null : choice => System.Windows.Application.Current.Dispatcher.BeginInvoke(() => _sync.SetDockedChoice(piece.Name, choice)),
        };
    }

    /// <summary>What a docked vessel can count as: the rule's pick, a craft of its own, or part of the stack.</summary>
    private static IReadOnlyList<CountsAsOption> CountsAs(DockedPiece piece, SavedVessel stack) =>
    [
        new($"Automatic ({(piece.IsCraftByDefault ? "its own craft" : $"part of {stack.Name}")})", null),
        new("Its own craft", true),
        new($"Part of {stack.Name}", false),
    ];

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Designs are rebuilt when the library has re-read them (it follows Crafts and the part catalog itself).
        if (e.PropertyName is nameof(SaveSync.Save) or nameof(PartData.Catalog) or nameof(DesignLibrary.Entries)) Rebuild();
        if (e.PropertyName is nameof(PartData.Summary)) OnPropertyChanged(nameof(PartDataSummary));
    }

    private void Rebuild()
    {
        Tree.Clear();
        var save = _sync.Save;
        var catalog = _sync.Parts.Catalog;
        if (save is not null)
        {
            var inFlight = new VesselTreeItem("In flight", "", "");
            var shown = save.Vessels.Where(v => ShowAll || SaveImport.IsUsuallyWanted(v)).ToList();
            var roles = shown.Concat(shown.SelectMany(v => _sync.DockedIn(v).Select(p => p.Craft))).Select(RoleOf)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            RoleFilters = [AllRoles, .. roles];
            if (_roleFilter != AllRoles && !roles.Contains(_roleFilter, StringComparer.OrdinalIgnoreCase))
            {
                _roleFilter = AllRoles;
                OnPropertyChanged(nameof(RoleFilter));
            }
            // A vessel is listed if it or one of the craft docked into it fits the search and role.
            var listed = shown.Where(v => Matches(v) || _sync.DockedIn(v).Any(p => Matches(p.Craft))).ToList();
            var byRole = _groupBy == GroupByRole;
            var groups = byRole
                ? listed.GroupBy(RoleOf, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                : listed.GroupBy(v => v.Orbit?.BodyName ?? "Unknown").OrderBy(g => BodyOrder(g.Key));
            foreach (var group in groups)
            {
                var head = new VesselTreeItem(group.Key, group.Count() == 1 ? "1 vessel" : $"{group.Count()} vessels", byRole ? "■" : "●");
                foreach (var v in byRole ? group.OrderBy(v => v.Name) : group.OrderBy(RoleOf).ThenBy(v => v.Name))
                {
                    var report = VesselAnalysis.Analyze(v, catalog);
                    var dv = report.Engines.Any(e => e.CountedForDeltaV) ? $" · {Units.Dv(report.DeltaVVacuum)}" : "";
                    var place = byRole ? $"{Situation(v.Situation)} {v.Orbit?.BodyName}".TrimEnd() : Situation(v.Situation);
                    var item = new VesselTreeItem(v.Name, $"{RoleOf(v)} · {place}{dv}", "◇", v);
                    // The vessels docked into it, each on its own: a craft of its own, or a part of the stack.
                    foreach (var piece in _sync.DockedIn(v))
                    {
                        var own = VesselAnalysis.Analyze(piece.Craft, catalog);
                        var pieceDv = own.Engines.Any(e => e.CountedForDeltaV) ? $" · {Units.Dv(own.DeltaVVacuum)}" : "";
                        var docked = piece.IsCraft(_sync.DockedChoice(piece.Name)) ? "docked craft" : "station part";
                        item.Children.Add(new VesselTreeItem(piece.Name, $"{RoleOf(piece.Craft)} · {docked}{pieceDv}", "⧉", piece.Craft));
                    }
                    head.Children.Add(item);
                }
                inFlight.Children.Add(head);
            }
            if (inFlight.Children.Count > 0) Tree.Add(inFlight);
        }

        if (_designs.Entries.Count > 0)
        {
            var designs = new VesselTreeItem("Saved designs", "Ships in the VAB and SPH", "");
            foreach (var facility in _designs.Entries.GroupBy(d => d.File.Facility))
            {
                var building = new VesselTreeItem(facility.Key, facility.Key == "VAB" ? "Vehicle Assembly Building" : "Spaceplane Hangar", "●");
                foreach (var design in facility)
                {
                    if (design.Report is not { } report) continue;
                    if (_search.Trim() is { Length: > 0 } text && !design.Title.Contains(text, StringComparison.OrdinalIgnoreCase)) continue;
                    var dv = report.Stages.Count > 0 ? $"{Units.Dv(report.TotalDeltaVVacuum)} · {StageCount(report)} · " : "";
                    building.Children.Add(new VesselTreeItem(design.Title, $"{dv}{Units.Tonnes(report.LaunchMassT)}", "◇", craft: design.File));
                }
                if (building.Children.Count > 0) designs.Children.Add(building);
            }
            if (designs.Children.Count > 0) Tree.Add(designs);
        }

        var leaves = Leaves(Tree).ToList();
        var selected = leaves.FirstOrDefault(i => i.Key == _selectedId) ?? leaves.FirstOrDefault();
        if (selected is not null)
        {
            selected.IsSelected = true;
            if (!(_keepDetail && selected.Key == _selectedId)) Select(selected);
        }
        else if (!_keepDetail) Detail = null;
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Empty));
        OnPropertyChanged(nameof(PartDataSummary));
    }

    private static string StageCount(DesignReport report) => report.Stages.Count == 1 ? "1 stage" : $"{report.Stages.Count} stages";

    private static IEnumerable<VesselTreeItem> Leaves(IEnumerable<VesselTreeItem> items) =>
        items.SelectMany(i => (i.Key is null ? [] : new[] { i }).Concat(Leaves(i.Children)));

    /// <summary>Stock bodies in KSP's order (Kerbol, Kerbin, Mun, …); anything else after.</summary>
    private static int BodyOrder(string body) =>
        Array.IndexOf(SavedOrbit.StockBodyOrder, body) is var i and >= 0 ? i : int.MaxValue;

    public static string Situation(string situation) => situation switch
    {
        "ORBITING" => "orbiting",
        "SUB_ORBITAL" => "sub-orbital",
        "PRELAUNCH" => "on the pad",
        _ => situation.ToLowerInvariant(),
    };
}

/// <summary>One fuel/resource row: amount, fill level and mass.</summary>
public sealed record ResourceRow(string Name, string Amount, double Fraction, string Percent, string Mass);

/// <summary>One engine row: count × part, thrust, limiter, Isp, what it burns.</summary>
public sealed record EngineRow(string Engine, string Thrust, string Limit, string Isp, string Propellants, bool Counted);

/// <summary>One of a vessel's logged flights, on its page: how it went, when, and the figures.</summary>
public sealed record VesselFlightRow(long Id, string Heading, string Day, string Figures, string Launched);

/// <summary>One thing a docked vessel can count as; <paramref name="Choice"/> null for the rule's pick.</summary>
public sealed record CountsAsOption(string Name, bool? Choice)
{
    public override string ToString() => Name;
}

/// <summary>One stage row of a design, in firing order.</summary>
public sealed record StageRow(string Stage, string DeltaVVacuum, string DeltaVSeaLevel, string Twr, string BurnTime, string Mass, string Engines);

/// <summary>A saved design: total Δv, launch mass and TWR, stage-by-stage table, what it carries and is built from.</summary>
public sealed class DesignDetailViewModel
{
    public DesignDetailViewModel(DesignReport report, CraftFileInfo file)
    {
        Title = report.Name;
        Subtitle = $"{(file.Facility == "SPH" ? "Spaceplane Hangar" : "Vehicle Assembly Building")} design · " +
                   (file.IsAutoSave ? $"open in the editor now (auto-saved {file.LastWriteTime:g})" : $"saved {file.LastWriteTime:g}");
        HasStages = report.Stages.Count > 0;
        DeltaV = HasStages ? Units.Dv(report.TotalDeltaVVacuum) : "—";
        DeltaVNote = HasStages
            ? $"in vacuum, over {report.Stages.Count} stage{(report.Stages.Count == 1 ? "" : "s")} · launch TWR {report.LaunchTwr:0.00} at sea level"
            : "no stage with an engine and fuel it can reach";

        Summary =
        [
            new("Mass at launch", Units.Tonnes(report.LaunchMassT)),
            new("Dry mass (all parts)", Units.Tonnes(report.DryMassT)),
            new("Parts", report.PartCount.ToString("N0")),
            new("File", System.IO.Path.GetFileName(file.Path)),
        ];
        Stages = report.Stages.Select(s => new StageRow(
            s.Stage.ToString(),
            Units.Dv(s.DeltaVVacuum),
            Units.Dv(s.DeltaVSeaLevel),
            $"{s.TwrSeaLevel:0.00} / {s.TwrVacuum:0.00}",
            Units.BurnTime(s.BurnTimeS),
            $"{Units.Tonnes(s.StartMassT)} → {Units.Tonnes(s.EndMassT)}",
            string.Join(", ", s.Engines.Select(e => e.Count == 1 ? e.Title : $"{e.Count} × {e.Title}")))).ToList();
        Resources = report.Resources
            .Select(r => new ResourceRow(r.DisplayName, $"{r.Amount:#,0.##} / {r.MaxAmount:#,0.##}", r.Fraction, $"{r.Fraction:0%}",
                r.MassT > 0 ? Units.Tonnes(r.MassT) : "—"))
            .ToList();
        Notes = report.Notes;
        Parts = report.Parts.Select(p => new Fact(p.Title, $"× {p.Count}")).ToList();
        PartsTitle = $"Parts ({report.PartCount})";
    }

    public string Title { get; }
    public string Subtitle { get; }
    public bool HasStages { get; }
    public string DeltaV { get; }
    public string DeltaVNote { get; }
    public IReadOnlyList<Fact> Summary { get; }
    public IReadOnlyList<StageRow> Stages { get; }
    public IReadOnlyList<ResourceRow> Resources { get; }
    public bool HasResources => Resources.Count > 0;
    public IReadOnlyList<string> Notes { get; }
    public bool HasNotes => Notes.Count > 0;
    public IReadOnlyList<Fact> Parts { get; }
    public string PartsTitle { get; }
}
