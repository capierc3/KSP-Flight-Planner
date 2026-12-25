using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using KspFlightPlanner.App.Services;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A row in the Tracking tree (a group, a relay group or a vessel) or the Designs tree (VAB, SPH or a saved design).</summary>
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

    /// <summary>The relays flying together under this row (docs/VESSELS.md "Relay groups"); null for any other row.</summary>
    public FleetRelayGroup? RelayGroup { get; init; }

    /// <summary>What stays the same when the tree is rebuilt: the vessel's id, the design's file, or a relay group's members.</summary>
    public string? Key => Vessel?.Id ?? Craft?.Path ?? (RelayGroup is { } g ? "relays:" + string.Join(",", g.Members.Select(v => v.Id)) : null);
    public ObservableCollection<VesselTreeItem> Children { get; } = [];

    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }
}

/// <summary>
/// The Vessels pane: every vessel in the linked KSP save, grouped by the body it's at, with its remaining Δv and fuel;
/// (saved designs are in Engineering's Designs pane). Reads straight from KSP's files, so it's always as
/// current as KSP's last write.
/// </summary>
public sealed class VesselsViewModel : ObservableObject, IReportHost
{
    private readonly SaveSync _sync;
    private readonly VesselProfiles? _profiles;
    private readonly RelayGroupRepository? _relayGroups;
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
    /// <param name="relayGroups">The relay groups (docs/RELAY-KEEPING.md), shown and named in the list; null groups relays by orbit only.</param>
    public VesselsViewModel(SaveSync sync, VesselProfiles? profiles = null, RelayGroupRepository? relayGroups = null)
    {
        _sync = sync;
        _profiles = profiles;
        _relayGroups = relayGroups;
        if (relayGroups is not null) relayGroups.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _keepDetail = true;
            try { Rebuild(); } finally { _keepDetail = false; }
        });
        sync.PropertyChanged += OnSourceChanged;
        sync.Parts.PropertyChanged += OnSourceChanged;
        // A new role shows in the tree at once; the page being edited stays as it is.
        if (profiles is not null) profiles.Changed += id =>
        {
            _keepDetail = true;
            try { Rebuild(); } finally { _keepDetail = false; }
            // A docked vessel's role can change what it counts as: the game's Refueler and every docked split follow.
            if (id.Contains('#') && _sync.Save?.FindVessel(id) is { DockedInId: { } stackId } && _sync.FindVessel(stackId) is { } stack
                && _sync.DockedIn(stack).FirstOrDefault(p => p.Craft.Id == id) is { } piece)
            {
                TellRefueler(piece, _sync.EffectiveDockedChoice(piece.Name));
                System.Windows.Application.Current.Dispatcher.BeginInvoke(_sync.RefreshDockedChoices);
            }
        };
        Rebuild();
    }

    /// <summary>Only vessels whose name or role has this in it.</summary>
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
            || Asteroids.DisplayName(v).Contains(text, StringComparison.OrdinalIgnoreCase)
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

    /// <summary>The live game link, for a station's refuelling (set by the app; none without it).</summary>
    public KspLink? Link { get; set; }

    /// <summary>Each kerbal's job on duty as last read from the game, for the reports' Crew section while not connected.</summary>
    public CrewDutyMemory? CrewDuty { get; init; }

    /// <summary>A vessel's logged flights, newest first (set by the app; none without it).</summary>
    public Func<SavedVessel, IReadOnlyList<FlightLogSummary>> FlightsOf { get; set; } = _ => [];

    /// <summary>The Flight log should open this flight (picked on a vessel's page).</summary>
    public event Action<long>? OpenLogRequested;

    /// <summary>A relay group's page asked for the Relay groups pane, at this body.</summary>
    public event Action<string>? OpenRelayGroupsRequested;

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

    /// <summary>Called by the view when the tree selection changes: the Report tab shows it.</summary>
    public void Select(VesselTreeItem? item)
    {
        if (item?.Key is not { } key) return;
        _selectedId = key;
        // One kept in a tab of its own isn't shown twice: the Report tab keeps what it had.
        if (_open.Any(d => d.Key == key)) return;
        Detail = BuildDetail(item);
        ReportTitle = TitleOf(item);
    }

    /// <summary>The Report tab's title: "KRS-01 Report", or "Report" with nothing picked.</summary>
    public string ReportTitle { get => _reportTitle; private set => SetProperty(ref _reportTitle, value); }

    public bool IsPreview => true;

    private static string TitleOf(VesselTreeItem item) => $"{item.Title} Report";

    /// <summary>
    /// A report asked to open in a tab of its own (the window adds the tab, or brings it forward). True: it's the one the
    /// Report tab shows, kept where it is, so the tab takes the Report tab's place and the Report tab steps aside until the
    /// next pick.
    /// </summary>
    public event Action<ReportDocument, bool>? OpenReportRequested;

    /// <summary>
    /// The player picked a row in Tracking. A row whose report is kept in a tab of its own brings that tab forward (true);
    /// any other shows in the Report tab (false).
    /// </summary>
    public bool Pick(VesselTreeItem? item)
    {
        if (item?.Key is { } key && _open.FirstOrDefault(d => d.Key == key) is { } kept)
        {
            OpenReportRequested?.Invoke(kept, false);
            return true;
        }
        Select(item);
        return false;
    }

    /// <summary>
    /// Keeps a row's report open in a tab of its own, so the next pick opens beside it and several can be compared (like a
    /// preview tab made permanent). The report showing in the Report tab is kept where it is. The tab is kept up to date as
    /// the save changes; once it's open, asking again brings it forward.
    /// </summary>
    public void OpenInNewTab(VesselTreeItem? item)
    {
        if (item?.Key is not { } key) return;
        var doc = _open.FirstOrDefault(d => d.Key == key);
        var inPlace = false;
        if (doc is null)
        {
            doc = new ReportDocument(key, ScreenshotsFolder) { Title = TitleOf(item), Detail = BuildDetail(item) };
            _open.Add(doc);
            inPlace = key == _selectedId && Detail is not null;
        }
        OpenReportRequested?.Invoke(doc, inPlace);
    }

    /// <summary>The picked row's report in a tab of its own.</summary>
    public void OpenSelectedInNewTab() =>
        OpenInNewTab(_selectedId is { } id ? Leaves(Tree).FirstOrDefault(i => i.Key == id) : null);

    /// <summary>A report tab was closed: it's no longer kept up to date.</summary>
    public void CloseReport(ReportDocument doc) => _open.Remove(doc);

    private readonly List<ReportDocument> _open = [];
    private string _reportTitle = "Report";

    /// <summary>The report for a row: a vessel's (its template by kind) or a relay group's; null for a heading.</summary>
    private object? BuildDetail(VesselTreeItem item)
    {
        if (item.RelayGroup is { } group)
        {
            var at = group.Members.Select(v => v.Orbit?.BodyName).FirstOrDefault(b => b is not null);
            var groupBody = at is not null && _sync.StockBodies().TryGetValue(at, out var gb) ? gb : null;
            var store = _relayGroups is not null;
            return new RelayGroupViewModel(group, groupBody, _sync.Save?.Ut ?? 0, StatusOf(group), Candidates(group),
                new RelayGroupActions(
                    id => SelectVessel(id),
                    store ? name => NameRelayGroup(group, name) : null,
                    store ? v => ChangeMembers(group, add: v) : null,
                    store ? v => ChangeMembers(group, remove: v) : null,
                    store && at is not null ? () => SpaceRelayGroup(group, at) : null));
        }
        if (item.Vessel is not { } vessel) return null;
        // A relay's report says which group it flies in, and where that stands.
        var relayRow = IsRelay(vessel) ? GroupRows(Tree).FirstOrDefault(g => g.RelayGroup!.Members.Any(m => m.Id == vessel.Id)) : null;
        var relayState = relayRow is null ? null : StatusOf(relayRow.RelayGroup!);
        var orbited = vessel.Orbit?.BodyName is { } body && _sync.StockBodies().TryGetValue(body, out var b) ? b : null;
        var radius = orbited?.EquatorialRadiusM;
        var stack = vessel.DockedInId is { } stackId ? _sync.FindVessel(stackId) : null;
        var piece = stack is null ? null : _sync.DockedIn(stack).FirstOrDefault(p => p.Craft.Id == vessel.Id);
        var docked = piece is null ? [] : _sync.DockedIn(vessel);
        // A station's figures are the station's own: its core and modules, not the craft parked there.
        var isStation = piece is null && StationLayout.IsStationLike(vessel);
        var stationOnly = isStation && _sync.DockedIn(vessel).Any(p => p.IsCraft(_sync.EffectiveDockedChoice(p.Name)))
            ? StationLayout.StationOnly(vessel, _sync.EffectiveDockedChoice) : null;
        return new VesselDetailViewModel(vessel, _sync.Save!.Ut, _sync.Parts.Catalog, radius, FlightsOf(vessel), piece is null ? null : stack!.Name,
            _profiles, _sync.Save.Title, stationOnly)
        {
            BuiltPads = orbited is null || vessel.DockedInId is not null ? [] : Landing.PadsOf(orbited, _sync.Save, vessel)
                .Select(p => new BuiltPadRow(p.Name, Units.LatLon(p.LandingPad!.LatitudeDeg, p.LandingPad.LongitudeDeg),
                    $"{Landing.SurfaceDistance(orbited.EquatorialRadiusM, p.LandingPad.LatitudeDeg, p.LandingPad.LongitudeDeg, vessel.LatitudeDeg, vessel.LongitudeDeg):#,0} m from the base · {PadState(p)}",
                    new RelayCommand(() => SelectVessel(p.Id)))).ToList(),
            OpenLogCommand = new RelayCommand<VesselFlightRow>(row => OpenLogRequested?.Invoke(row.Id)),
            RelayGroupName = relayRow?.Title,
            RelayGroupState = relayState is null ? null : $" · {relayState.Label}",
            RelayGroupReason = relayState?.Reason,
            OpenRelayGroupCommand = relayRow is null ? null : new RelayCommand(() => SelectGroup(relayRow.Key!)),
            BodyColor = orbited?.Color,
            Asteroid = Asteroids.IsSpaceObject(vessel) ? new AsteroidReportViewModel(vessel, _sync.Save.Ut, _sync.StockBodies()) : null,
            // Signal home and power through the night, where it is now (docs/VESSELS.md).
            Signal = SignalHome.Of(vessel, _sync.Save.Vessels, _sync.Parts.Catalog, _sync.StockBodies(), _sync.Save.CommNet),
            SignalLevel = _sync.Save.CommNet.TrackingStationLevel,
            Power = VesselPower.Of(vessel, (stationOnly ?? vessel).Parts, _sync.Parts.Catalog, _sync.StockBodies()),
            Station = isStation
                ? new StationViewModel(vessel, _sync.Parts.Catalog, _sync.EffectiveDockedChoice, Link,
                    (name, isCraft) => System.Windows.Application.Current.Dispatcher.BeginInvoke(() => _sync.SetDockedChoice(name, isCraft)), RoleOf)
                : null,
            Crew = vessel.Type is "Debris" or "Flag" or "SpaceObject" or "EVA" ? null : CrewOf(vessel, stack),
            // Balance RCS needs the ship loaded in the game; a piece docked into a stack is balanced as the stack.
            BalanceRcs = vessel.Parts.Any(p => p.ModuleNames.Any(m => m is "ModuleRCS" or "ModuleRCSFX"))
                ? () => Link is { } rcsLink ? rcsLink.BalanceRcsAsync(stack?.Id ?? vessel.Id) : Task.FromResult("Connect to KSP to balance its RCS.")
                : null,
            BalanceEngines = vessel.Parts.Count(p => p.ModuleNames.Any(m => m is "ModuleEngines" or "ModuleEnginesFX")) >= 2
                ? () => Link is { } engineLink ? engineLink.BalanceEnginesAsync(stack?.Id ?? vessel.Id) : Task.FromResult("Connect to KSP to balance its engines.")
                : null,
            CanAskGame = () => Link is { IsConnected: true },
            MakeMissionCommand = vessel.Type is "Debris" or "Flag" or "SpaceObject" ? null : new RelayCommand(() => MakeMissionRequested?.Invoke(vessel.Id)),
            DockedNote = PadBaseOf(vessel) is { } home ? $"One of {home.Name}'s landing pads · {PadState(vessel)}."
                : piece is not null
                ? $"Docked at {stack!.Name}. Its parts, fuel and engines are shown on their own, as they'll be once it undocks."
                : _sync.DockedIn(vessel) is { Count: > 0 } pieces
                    ? $"Docked here: {string.Join(", ", pieces.Select(p => p.Name))}. Shown as the whole stack, as KSP flies it."
                    : null,
            CountsAsChoices = piece is null ? [] : CountsAs(piece, stack!),
            CountsAs = piece is null ? null : CountsAs(piece, stack!).First(c => c.Choice == _sync.DockedChoice(piece.Name)),
            // After the pick is done: storing it rebuilds this page.
            SetCountsAs = piece is null ? null : choice =>
            {
                // The Refueler in the game keeps the same say (a station tank is part of the stack, not a craft).
                TellRefueler(piece, choice ?? _sync.AutomaticChoice(piece.Name));
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() => _sync.SetDockedChoice(piece.Name, choice));
            },
        };
    }

    /// <summary>
    /// The Crew section: who sits where from the save, each part named with the craft of the stack it came with. A piece
    /// docked into a stack lists its own seats; its crew is moved from the stack's report, where every part is a choice.
    /// </summary>
    private CrewAboardViewModel? CrewOf(SavedVessel vessel, SavedVessel? stack)
    {
        var pieces = stack is null ? _sync.DockedIn(vessel) : [];
        string? craftOf(string uid) => pieces.FirstOrDefault(p => p.Craft.Parts.Any(x => x.Uid == uid))?.Name;
        var parts = CrewAboard.FromSave(vessel, _sync.Parts.Catalog, _sync.Save?.CrewTraits, craftOf);
        if (parts.Count == 0) return null;
        // Ships parked at a station have their seats counted apart from the station's own (core and modules).
        var ships = stack is null
            ? StationLayout.Pieces(vessel, _sync.EffectiveDockedChoice).Where(p => p.IsCraft).Select(p => p.Name).ToHashSet()
            : [];
        return stack is null
            ? new CrewAboardViewModel(parts, vessel.Id, vessel.Name, Link, isShip: ships.Contains, memory: CrewDuty, now: () => _sync.Now,
                isStation: StationLayout.IsStationLike(vessel))
            : new CrewAboardViewModel(parts, null, vessel.Name, null, $"To move its crew, open {stack.Name}'s report: the whole stack's seats are choices there.");
    }

    /// <summary>The relay group rows anywhere in the tree.</summary>
    private static IEnumerable<VesselTreeItem> GroupRows(IEnumerable<VesselTreeItem> items) =>
        items.SelectMany(i => (i.RelayGroup is null ? [] : new[] { i }).Concat(GroupRows(i.Children)));

    /// <summary>Picks a relay group's row (its key), opening its report.</summary>
    private void SelectGroup(string key)
    {
        if (GroupRows(Tree).FirstOrDefault(g => g.Key == key) is not { } row) return;
        row.IsSelected = true;
        Select(row);
    }

    /// <summary>Tells the game's Refueler what a docked vessel counts as (a station tank or a craft), when connected.</summary>
    private void TellRefueler(DockedPiece piece, bool? choice)
    {
        if (Link is { IsConnected: true } link) _ = link.SetRefuelMarkAsync(piece.Name, !piece.IsCraft(choice)).ContinueWith(_ => { });
    }

    /// <summary>What a docked vessel can count as: automatic (its role, else the type rule), a craft of its own, or part of the stack.</summary>
    private IReadOnlyList<CountsAsOption> CountsAs(DockedPiece piece, SavedVessel stack)
    {
        var byRole = _sync.RoleChoice?.Invoke(piece.Name);
        var automatic = _sync.AutomaticChoice(piece.Name);
        var auto = piece.IsCraft(automatic) ? "its own craft" : $"part of {stack.Name}";
        return
        [
            new($"Automatic ({(byRole is not null ? "by its role: " : automatic is not null ? "as ticked in the game's Refueler: " : "")}{auto})", null),
            new("Its own craft", true),
            new($"Part of {stack.Name}", false),
        ];
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SaveSync.Save) && SameFile())
        {
            // Only the live game moved on (an orbit, the clock): leave the list and the open report alone, so the page
            // doesn't blink every few seconds; its live sections read the game themselves. A vessel that came, went or
            // landed redraws the list but keeps the report. The rest follows when KSP writes the save.
            if (!SameVessels())
            {
                _keepDetail = true;
                try { Rebuild(); } finally { _keepDetail = false; }
            }
        }
        else if (e.PropertyName is nameof(SaveSync.Save) or nameof(PartData.Catalog)) Rebuild();
        if (e.PropertyName is nameof(SaveSync.Save)) RememberSave();
        if (e.PropertyName is nameof(PartData.Summary)) OnPropertyChanged(nameof(PartDataSummary));
    }

    private KspSave? _builtFromFile;
    private IReadOnlyList<(string Id, string Situation)> _builtVessels = [];

    /// <summary>The save changed only by the live game over the same file read.</summary>
    private bool SameFile() => _sync.FromFile is { } file && ReferenceEquals(file, _builtFromFile);

    /// <summary>The same vessels, in the same situations, as when the list was last drawn.</summary>
    private bool SameVessels() => Vessels().SequenceEqual(_builtVessels);

    private List<(string Id, string Situation)> Vessels() => _sync.Save?.Vessels.Select(v => (v.Id, v.Situation.ToString())).ToList() ?? [];

    private void RememberSave()
    {
        _builtFromFile = _sync.FromFile;
        _builtVessels = Vessels();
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
            // A base's landing pads go under the base, not in the list on their own (docs/LANDING-PAD.md).
            var padsOf = shown.Where(v => v.LandingPad is not null).Select(v => (Pad: v, Base: PadBaseOf(v))).Where(x => x.Base is not null)
                .GroupBy(x => x.Base!.Id).ToDictionary(g => g.Key, g => g.Select(x => x.Pad).OrderBy(p => p.LandingPad!.Number).ToList());
            var joined = padsOf.Values.SelectMany(p => p).Select(p => p.Id).ToHashSet();
            var listed = shown.Where(v => !joined.Contains(v.Id) && (Matches(v) || _sync.DockedIn(v).Any(p => Matches(p.Craft))
                || padsOf.TryGetValue(v.Id, out var own) && own.Any(Matches))).ToList();
            var byRole = _groupBy == GroupByRole;
            var stored = _relayGroups?.GetAll() ?? [];
            var groups = byRole
                ? listed.GroupBy(RoleOf, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                : listed.GroupBy(v => v.Orbit?.BodyName ?? "Unknown").OrderBy(g => BodyOrder(g.Key));
            foreach (var group in groups)
            {
                var head = new VesselTreeItem(group.Key, group.Count() == 1 ? "1 vessel" : $"{group.Count()} vessels", byRole ? VesselProfiles.GlyphFor(group.Key) : "●");
                var ordered = (byRole ? group.OrderBy(v => v.Name) : group.OrderBy(RoleOf).ThenBy(v => v.Name)).ToList();
                // Relays flying the same orbit go under one row of their own, where the first of them would be.
                var relayGroups = RelayGroups.Find(ordered.Where(IsRelay).ToList(), StoredGroupOf(stored));
                var groupOf = relayGroups.SelectMany(g => g.Members.Select(m => (m.Id, Group: g))).ToDictionary(x => x.Id, x => x.Group);
                var groupRows = new Dictionary<FleetRelayGroup, VesselTreeItem>();
                foreach (var v in ordered)
                {
                    var parent = head;
                    if (groupOf.TryGetValue(v.Id, out var relays))
                    {
                        if (!groupRows.TryGetValue(relays, out parent))
                        {
                            parent = new VesselTreeItem(relays.Name ?? RelayGroups.SuggestedName(relays.Members) ?? "Relay network",
                                RelayGroupSubtitle(relays) + (StatusOf(relays) is { } state ? $" · {state.Label}" : ""), "◎") { RelayGroup = relays };
                            groupRows[relays] = parent;
                            head.Children.Add(parent);
                        }
                    }
                    var report = VesselAnalysis.Analyze(v, catalog);
                    var dv = report.Engines.Any(e => e.CountedForDeltaV) ? $" · {Units.Dv(report.DeltaVVacuum)}" : "";
                    var place = byRole ? $"{Situation(v.Situation)} {v.Orbit?.BodyName}".TrimEnd() : Situation(v.Situation);
                    var item = new VesselTreeItem(Asteroids.DisplayName(v),
                        AsteroidSubtitle(v) ?? $"{RoleOf(v)} · {place}{dv}", VesselProfiles.GlyphFor(RoleOf(v)), v);
                    // The vessels docked into it, each on its own: a craft of its own, or a part of the stack.
                    foreach (var piece in _sync.DockedIn(v))
                    {
                        var own = VesselAnalysis.Analyze(piece.Craft, catalog);
                        var pieceDv = own.Engines.Any(e => e.CountedForDeltaV) ? $" · {Units.Dv(own.DeltaVVacuum)}" : "";
                        var docked = piece.IsCraft(_sync.EffectiveDockedChoice(piece.Name)) ? "docked craft" : "station part";
                        item.Children.Add(new VesselTreeItem(piece.Name, $"{RoleOf(piece.Craft)} · {docked}{pieceDv}", VesselProfiles.GlyphFor(RoleOf(piece.Craft)), piece.Craft));
                    }
                    if (padsOf.TryGetValue(v.Id, out var pads))
                        foreach (var pad in pads) item.Children.Add(new VesselTreeItem(pad.Name, $"Landing pad · {PadState(pad)}", VesselProfiles.GlyphFor(RoleOf(pad)), pad));
                    parent.Children.Add(item);
                }
                inFlight.Children.Add(head);
            }
            if (inFlight.Children.Count > 0) Tree.Add(inFlight);
        }

        var leaves = Leaves(Tree).ToList();
        var selected = leaves.FirstOrDefault(i => i.Key == _selectedId) ?? GroupNowHolding(leaves) ?? leaves.FirstOrDefault(i => i.RelayGroup is null);
        if (selected is not null)
        {
            selected.IsSelected = true;
            if (!(_keepDetail && selected.Key == _selectedId)) Select(selected);
        }
        else if (!_keepDetail)
        {
            Detail = null;
            ReportTitle = "Report";
        }
        // Reports in tabs of their own follow the save too (not while one of them is being edited).
        if (!_keepDetail)
            foreach (var doc in _open)
                if (leaves.FirstOrDefault(i => i.Key == doc.Key) is { } row)
                {
                    doc.Detail = BuildDetail(row);
                    doc.Title = TitleOf(row);
                }
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Empty));
        OnPropertyChanged(nameof(PartDataSummary));
    }

    private CelestialBody? BodyOf(SavedVessel v) => v.Orbit?.BodyName is { } name && _sync.StockBodies().TryGetValue(name, out var body) ? body : null;

    /// <summary>The base a landing pad belongs to, or null.</summary>
    private SavedVessel? PadBaseOf(SavedVessel pad) => _sync.Save is { } save && BodyOf(pad) is { } body ? Landing.PadBase(body, save, pad) : null;

    /// <summary>"free", or who is on it, as of the last save.</summary>
    private string PadState(SavedVessel pad) =>
        _sync.Save is { } save && BodyOf(pad) is { } body && Landing.OnPad(body, save, pad) is { } on ? $"{on.Name} is on it" : "free";

    /// <summary>When a renamed relay group has taken in another (or lost one), the group now holding its relays.</summary>
    private VesselTreeItem? GroupNowHolding(IEnumerable<VesselTreeItem> leaves)
    {
        if (_selectedId?.StartsWith("relays:", StringComparison.Ordinal) != true) return null;
        var ids = _selectedId["relays:".Length..].Split(',').ToHashSet();
        return leaves.FirstOrDefault(i => i.RelayGroup?.Members.Any(m => ids.Contains(m.Id)) == true);
    }

    /// <summary>The stored relay group a vessel is in (by its persistent id, as the game knows it), or null.</summary>
    private static Func<SavedVessel, (long Id, string Name)?> StoredGroupOf(IReadOnlyList<Core.Models.RelayGroup> stored) => v =>
        v.PersistentId.Length > 0 && stored.FirstOrDefault(g => g.MemberIds.Contains(v.PersistentId)) is { } g ? (g.Id, g.Name) : null;

    /// <summary>
    /// Names a relay group: renames the stored one, or stores a group found by its orbits under that name (then it's in the
    /// Relay groups pane too). A blank name changes nothing: a stored group is deleted in the Relay groups pane.
    /// </summary>
    private string? NameRelayGroup(FleetRelayGroup group, string name)
    {
        if (_relayGroups is null || string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        if (group.StoredId is { } id)
        {
            if (_relayGroups.GetAll().FirstOrDefault(g => g.Id == id) is not { } existing) return "That relay group has gone.";
            if (existing.Name != name) _relayGroups.Update(existing with { Name = name });
            return null;
        }
        var ids = group.Members.Select(v => v.PersistentId).Where(p => p.Length > 0).ToList();
        if (ids.Count < group.Members.Count || group.Members.Select(v => v.Orbit?.BodyName).Distinct().Count() != 1
            || group.Members[0].Orbit?.BodyName is not { } body)
            return "Couldn't store it: the save doesn't say which craft these are in the game.";
        _relayGroups.Add(new Core.Models.RelayGroup { Name = name, BodyName = body, MemberIds = ids });
        return null;
    }

    /// <summary>Where a group stands, from Traffic Control's record in the save and the orbits; null round different bodies.</summary>
    private RelayGroupStatus? StatusOf(FleetRelayGroup group)
    {
        if (_sync.Save is not { } save || group.Members.Select(v => v.Orbit?.BodyName).Distinct().Count() != 1
            || group.Members[0].Orbit?.BodyName is not { } body || !_sync.StockBodies().TryGetValue(body, out var b)) return null;
        return RelayGroups.Status(group, save.SpacingJobs, save.Ut, b.Mu, GameCalendar.Kerbin.SecondsPerDay);
    }

    /// <summary>Relays that could join: round the same body, in the group's plane, not in it already.</summary>
    private IReadOnlyList<SavedVessel> Candidates(FleetRelayGroup group)
    {
        if (_sync.Save is not { } save || group.Members.FirstOrDefault(v => v.Orbit is { IsClosed: true }) is not { Orbit: { } plane }) return [];
        var inGroup = group.Members.Select(v => v.Id).ToHashSet();
        return save.Vessels.Where(v => !inGroup.Contains(v.Id) && IsRelay(v) && v.PersistentId.Length > 0
                && v.Orbit is { IsClosed: true } o && o.BodyName == plane.BodyName && RelayRing.SamePlane(o.ToElements(), plane.ToElements()))
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Adds a relay to a group or takes one out. A group found by its orbits is stored first, under the name it shows. A relay
    /// added is taken out of any other group (as in the Relay groups pane). Returns why it couldn't, or null.
    /// </summary>
    private string? ChangeMembers(FleetRelayGroup group, SavedVessel? add = null, SavedVessel? remove = null)
    {
        if (_relayGroups is null) return null;
        var members = group.Members.Where(v => v != remove).Append(add).OfType<SavedVessel>().ToList();
        var ids = members.Select(v => v.PersistentId).Where(p => p.Length > 0).Distinct().ToList();
        if (ids.Count < members.Count) return "Couldn't store it: the save doesn't say which craft these are in the game.";
        if (add is not null)
            foreach (var other in _relayGroups.GetAll().Where(g => g.Id != group.StoredId && g.MemberIds.Contains(add.PersistentId)).ToList())
                _relayGroups.Update(other with { MemberIds = other.MemberIds.Where(id => id != add.PersistentId).ToList() });
        if (group.StoredId is { } id)
        {
            if (_relayGroups.GetAll().FirstOrDefault(g => g.Id == id) is not { } existing) return "That relay group has gone.";
            _relayGroups.Update(existing with { MemberIds = ids });
            return null;
        }
        if (group.Members[0].Orbit?.BodyName is not { } body) return "Couldn't store it: its body isn't known.";
        _relayGroups.Add(new Core.Models.RelayGroup
        {
            Name = group.Name ?? RelayGroups.SuggestedName(group.Members) ?? "Relay network", BodyName = body, MemberIds = ids,
        });
        return null;
    }

    /// <summary>Opens the Relay groups pane at the group to plan and send its spacing, storing the group first if need be.</summary>
    private string? SpaceRelayGroup(FleetRelayGroup group, string body)
    {
        if (group.StoredId is null && ChangeMembers(group) is { } problem) return problem;
        OpenRelayGroupsRequested?.Invoke(body);
        return null;
    }

    private bool IsRelay(SavedVessel v) => string.Equals(RoleOf(v), "Relay", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Relay group · 3 relays · 1,273 km", the height when they all fly at about the same one.</summary>
    /// <summary>An asteroid's or comet's line in the tree: its class and its signal, as far as the player knows them (docs/ASTEROIDS.md).</summary>
    private string? AsteroidSubtitle(SavedVessel v)
    {
        if (!Asteroids.IsSpaceObject(v) || v.Discovery is not { } d || _sync.Save is not { } save) return null;
        var what = Asteroids.IsComet(v) ? "Comet" : "Asteroid";
        var size = Asteroids.KnowsSize(v) ? $" · class {Asteroids.ClassLetter(d.Size)}" : "";
        return Asteroids.TrackingOf(d, save.Ut) switch
        {
            AsteroidTracking.DetectedOnly => $"Not tracked · fades in {VesselDetailViewModel.ShortDuration(Asteroids.SignalEndsUt(d)!.Value - save.Ut)}",
            AsteroidTracking.Untracked => $"{what}{size} · not tracked · fades in {VesselDetailViewModel.ShortDuration(Asteroids.SignalEndsUt(d)!.Value - save.Ut)}",
            AsteroidTracking.SignalLost => $"{what}{size} · faded out",
            AsteroidTracking.Owned => $"{what}{size} · yours",
            _ => $"{what}{size} · tracked",
        };
    }

    private string RelayGroupSubtitle(FleetRelayGroup group)
    {
        var text = $"Relay group · {group.Members.Count} relay{(group.Members.Count == 1 ? "" : "s")}";
        var orbits = group.Members.Select(v => v.Orbit).OfType<SavedOrbit>().Where(o => o.IsClosed).ToList();
        if (orbits.Count == group.Members.Count && orbits.Select(o => o.BodyName).Distinct().Count() == 1
            && orbits[0].BodyName is { } body && _sync.StockBodies().TryGetValue(body, out var b)
            && orbits.Max(o => o.SemiMajorAxisM) - orbits.Min(o => o.SemiMajorAxisM) < 0.03 * orbits[0].SemiMajorAxisM)
            text += $" · {((orbits.Average(o => o.SemiMajorAxisM) - b.EquatorialRadiusM) / 1000).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} km";
        return text;
    }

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

    // Ships built from it (docs/DESIGNS.md), filled in by the Designs pane.
    private DesignShipChoice? _shipChoice;
    private IReadOnlyList<DesignShipChoice> _shipChoices = [];

    public IReadOnlyList<DesignShipRow> Ships { get; init; } = [];
    public bool HasShips => Ships.Count > 0;
    public string ShipsNote => HasShips
        ? "A mission's link comes from its vessel (Mission pane: the design and the save vessel it's flown as). Links made here are yours to undo."
        : "No ship in the save is linked to this design yet. Link one below, or fly it in a mission with this design and the save vessel picked.";

    public IReadOnlyList<DesignShipChoice> ShipChoices { get => _shipChoices; init => _shipChoices = value; }
    public bool HasShipChoices => ShipChoices.Count > 0;
    public DesignShipChoice? ShipChoice { get => _shipChoice; set => _shipChoice = value; }
    public DesignShipActions? ShipActions { get; init; }

    public ICommand LinkShipCommand => new RelayCommand(() => { if (_shipChoice is { } c) ShipActions?.Link(c.Vessel); });
}

/// <summary>What a report view needs from whatever holds it: the Tracking pane's Report tab, or a report's own tab.</summary>
public interface IReportHost
{
    object? Detail { get; }

    /// <summary>Where Add picture… starts; null if the KSP folder isn't set.</summary>
    string? ScreenshotsFolder { get; }

    /// <summary>The Report tab (it follows what's picked), not a report kept in its own tab.</summary>
    bool IsPreview { get; }
}

/// <summary>
/// A report open in a tab of its own (docs/VESSELS.md "Reports"): the row it's for (its key), the tab's title and the
/// report, kept up to date by the Tracking pane until the tab is closed.
/// </summary>
public sealed class ReportDocument(string key, string? screenshotsFolder) : ObservableObject, IReportHost
{
    private object? _detail;
    private string _title = "Report";

    public string Key { get; } = key;
    public string? ScreenshotsFolder { get; } = screenshotsFolder;
    public object? Detail { get => _detail; set => SetProperty(ref _detail, value); }
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public bool IsPreview => false;
}
