using KspFlightPlanner.App.Services;
using System.Collections.ObjectModel;
using KspFlightPlanner.Core;
using KspFlightPlanner.Data;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>A saved mission in the Missions list.</summary>
public sealed record SavedMissionItem(SavedMission Mission, string Route, string Saved, bool IsOpen)
{
    public string Name => Mission.Name;

    /// <summary>"JE III  Relays", or just the name without a number.</summary>
    public string Title => Mission.Info.Number is { } number ? $"{number}  {Mission.Name}" : Mission.Name;

    /// <summary>Records of past missions say so instead of a route.</summary>
    public string Detail => Mission.Info.IsRecord ? "Record" + (Mission.Info.Outcome is { } o ? ": " + o : "") : Route;
}

/// <summary>One mission in a program's overview.</summary>
public sealed record ProgramOverviewRow(string Number, string Name, string State, string Needs, string? Blocked)
{
    public bool IsBlocked => Blocked is not null;
}

/// <summary>A program (or "No program") in the Saved missions tree, with its missions grouped by state.</summary>
public sealed class ProgramNode(MissionProgram? program, string title, IReadOnlyList<StateNode> states) : ObservableObject
{
    private string _title = title;

    public MissionProgram? Program { get; internal set; } = program;
    public string Title { get => _title; internal set => SetProperty(ref _title, value); }
    public IReadOnlyList<StateNode> States { get; } = states;
    public bool IsExpanded { get; set; } = true;
}

/// <summary>"In flight (2)": one state's missions under a program.</summary>
public sealed record StateNode(MissionState State, string Title, IReadOnlyList<SavedMissionItem> Missions)
{
    public bool IsExpanded { get; set; } = State is not (MissionState.Done or MissionState.Failed);
}

/// <summary>
/// The mission as a document: which saved mission is open, its name and notes, whether it has unsaved changes, and
/// New / Open / Save / Save As / Delete. Unsaved changes are found by comparing what would be saved now with what was
/// saved (or opened) last.
/// </summary>
public sealed partial class MissionBuilderViewModel
{
    private const string DefaultName = "New mission";

    private readonly MissionRepository? _missions;
    private readonly SettingsRepository? _settings;
    private long? _missionId;
    private string _missionName = DefaultName;
    private string _notes = "";
    private string? _designPath;
    private string _savedName = DefaultName;
    private string _savedJson = "";
    private bool _isDirty;
    private SavedMissionItem? _selectedSavedMission;

    /// <summary>Set by the window: asks whether to save changes first. True = save, false = discard, null = cancel.</summary>
    public Func<string, bool?>? AskToSave { get; set; }

    /// <summary>Set by the window: a yes/no question.</summary>
    public Func<string, bool>? Confirm { get; set; }

    public RelayCommand NewMissionCommand { get; }
    public RelayCommand SaveMissionCommand { get; }
    public RelayCommand SaveMissionAsCommand { get; }
    public RelayCommand<SavedMissionItem> OpenMissionCommand { get; }
    public RelayCommand<SavedMissionItem> DeleteMissionCommand { get; }

    /// <summary>The open mission's database id; null until it's first saved.</summary>
    public long? MissionId => _missionId;

    public string MissionName
    {
        get => _missionName;
        set
        {
            if (!SetProperty(ref _missionName, value)) return;
            OnPropertyChanged(nameof(WindowTitle));
            OnPropertyChanged(nameof(ReportTitle));
            UpdateDirty();
        }
    }

    /// <summary>Free-form notes saved with the mission.</summary>
    public string Notes
    {
        get => _notes;
        set
        {
            if (SetProperty(ref _notes, value)) UpdateDirty();
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value)) OnPropertyChanged(nameof(WindowTitle));
        }
    }

    /// <summary>"Protogen — KSP Flight Planner 0.3.12": the linked save, and a note while the open mission has unsaved changes.</summary>
    public string WindowTitle =>
        (_sync?.SaveName is { Length: > 0 } save ? $"{save} — " : "") + $"KSP Flight Planner {BuildInfo.TitleVersion}" +
        (IsDirty && !CanAutosave ? $"  ·  {_missionName}: unsaved changes" : "");

    /// <summary>Every saved mission, most recently saved first.</summary>
    public ObservableCollection<SavedMissionItem> SavedMissions { get; } = [];

    /// <summary>The Saved missions tree: programs (and "No program"), each with its missions by state.</summary>
    public ObservableCollection<ProgramNode> MissionTree { get; } = [];

    private ProgramNode? _selectedProgramNode;

    /// <summary>The program picked in the tree (to edit it, or to add a mission to it); null for a mission or "No program".</summary>
    public ProgramNode? SelectedProgramNode
    {
        get => _selectedProgramNode;
        private set
        {
            if (!SetProperty(ref _selectedProgramNode, value)) return;
            foreach (var name in new[] { nameof(HasSelectedProgram), nameof(ProgramName), nameof(ProgramCode), nameof(ProgramNotes), nameof(ProgramOverview) })
                OnPropertyChanged(name);
        }
    }

    /// <summary>
    /// The picked program's missions in number order, one line each: "JE II   In flight   needs JE I", with "⚠" when a
    /// needed one isn't done or flying.
    /// </summary>
    public IReadOnlyList<ProgramOverviewRow> ProgramOverview
    {
        get
        {
            if (_selectedProgramNode?.Program is not { } program || _missions is null) return [];
            var all = _missions.GetAll();
            var infos = all.ToDictionary(m => m.Id, m => new MissionNeedInfo(m.Id, m.Info.Number ?? m.Name, m.Info.State));
            return all.Where(m => m.Info.ProgramId == program.Id)
                .OrderBy(m => m.Info.Number is null).ThenBy(m => NumberKey(m.Info.Number)).ThenBy(m => m.Name)
                .Select(m => new ProgramOverviewRow(m.Info.Number ?? "—", m.Name, MissionStateChoice.TextOf(m.Info.State),
                    MissionNeeds.List(m.Info.Needs, infos), m.Info.State is MissionState.Done or MissionState.Failed ? null : MissionNeeds.Unmet(m.Info.Needs, infos)))
                .ToList();
        }
    }

    public bool HasSelectedProgram => _selectedProgramNode?.Program is not null;

    // The program the tree's selection is in: a program node, or the program of a mission picked.
    private MissionProgram? _treeProgram;

    /// <summary>The tree's selection changed (set by the view: TreeView.SelectedItem can't be bound).</summary>
    public void TreeSelected(object? item)
    {
        SelectedSavedMission = item as SavedMissionItem;
        SelectedProgramNode = item as ProgramNode;
        _treeProgram = item switch
        {
            ProgramNode node => node.Program,
            SavedMissionItem mission => mission.Mission.Info.ProgramId is { } id ? _missions?.GetPrograms().FirstOrDefault(p => p.Id == id) : null,
            _ => _treeProgram,
        };
        // The Program report follows the program picked (or the program of the mission picked).
        if (_treeProgram is not null) ProgramReport?.Show(_treeProgram);
    }

    /// <summary>The program picked in Saved missions, or the open mission's, as a report (null without a missions store).</summary>
    public ProgramReportViewModel? ProgramReport { get; }

    /// <summary>The Program report saved its program: the tree and pickers show its new name and code.</summary>
    private void ProgramSavedFromReport(MissionProgram program)
    {
        if (MissionTree.FirstOrDefault(n => n.Program?.Id == program.Id) is { } node)
        {
            node.Program = program;
            node.Title = program.Name;
        }
        if (_treeProgram?.Id == program.Id) _treeProgram = program;
        if (_selectedProgramNode?.Program?.Id == program.Id)
            foreach (var name in new[] { nameof(ProgramName), nameof(ProgramCode), nameof(ProgramNotes) }) OnPropertyChanged(name);
        RefreshPrograms();
        HeaderChanged(); // the report's subtitle names the program
        LoadReport();    // what objectives can serve comes from the program
    }

    public string ProgramName
    {
        get => _selectedProgramNode?.Program?.Name ?? "";
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            EditProgram(p => p with { Name = value.Trim() });
        }
    }

    public string ProgramCode
    {
        get => _selectedProgramNode?.Program?.Code ?? "";
        set => EditProgram(p => p with { Code = (value ?? "").Trim().ToUpperInvariant() });
    }

    public string ProgramNotes
    {
        get => _selectedProgramNode?.Program?.Notes ?? "";
        set => EditProgram(p => p with { Notes = string.IsNullOrWhiteSpace(value) ? null : value.TrimEnd() });
    }

    private void EditProgram(Func<MissionProgram, MissionProgram> edit)
    {
        if (_selectedProgramNode is not { Program: { } program } node || _missions is null) return;
        var edited = edit(program);
        if (edited == program) return;
        _missions.UpdateProgram(edited);
        node.Program = edited;
        node.Title = edited.Name;
        _treeProgram = edited;
        RefreshPrograms();
        if (ProgramReport?.ProgramId == edited.Id) ProgramReport.Refresh();
    }

    public RelayCommand NewProgramCommand { get; private set; } = null!;
    public RelayCommand DeleteProgramCommand { get; private set; } = null!;
    public RelayCommand NewMissionInProgramCommand { get; private set; } = null!;
    public RelayCommand RecordMissionCommand { get; private set; } = null!;

    private void InitTree()
    {
        NewProgramCommand = new RelayCommand(() =>
        {
            if (_missions is null) return;
            if (ShowProgramWizard is not null)
            {
                NewProgramFromWizard();
                return;
            }
            var id = _missions.AddProgram("New program");
            RefreshPrograms();
            RefreshSavedMissions();
            TreeSelected(MissionTree.FirstOrDefault(n => n.Program?.Id == id));
            ProgramAdded?.Invoke(id);
        }, () => _missions is not null);
        DeleteProgramCommand = new RelayCommand(() =>
        {
            if (_selectedProgramNode?.Program is not { } program || _missions is null) return;
            if (Confirm is not null && !Confirm($"Delete the program “{program.Name}”? Its missions are kept, with no program.")) return;
            _missions.DeleteProgram(program.Id);
            if (_info.ProgramId == program.Id) _info = _info with { ProgramId = null }; // as stored now
            _treeProgram = null;
            SelectedProgramNode = null;
            RefreshPrograms();
            RefreshSavedMissions();
            HeaderChanged();
            MarkSaved();
        }, () => HasSelectedProgram);
        // A new mission in the program picked in the tree, numbered next in it.
        NewMissionInProgramCommand = new RelayCommand(() =>
        {
            if (!ConfirmDiscard()) return;
            if (!NewMissionFromWizard(_treeProgram?.Id)) NewMission(InfoInTreeProgram(new MissionInfo()));
        });
        // A past mission written up after the fact: done, its date and outcome typed in, vessels linked from the save.
        RecordMissionCommand = new RelayCommand(() =>
        {
            if (!ConfirmDiscard()) return;
            NewMission(InfoInTreeProgram(new MissionInfo(State: MissionState.Done, IsRecord: true)));
            MissionName = "Past mission";
        }, () => _missions is not null);
    }

    /// <summary>Set by the window: shows the New Program wizard; true when the user pressed Create.</summary>
    public Func<ProgramWizardViewModel, bool>? ShowProgramWizard { get; set; }

    /// <summary>
    /// The New Program wizard (docs/PROGRAMS-AND-MISSIONS.md): makes the program from what was filled in, picks it in
    /// the tree and, when asked, starts its first mission.
    /// </summary>
    private void NewProgramFromWizard()
    {
        if (_missions is null || ShowProgramWizard is null) return;
        var bodies = _bodies.Values.Where(b => b.ParentId is not null && !b.IsCustomLocation).Select(b => b.Name).ToList();
        var kerbals = _sync?.Save?.CrewTraits.Keys.OrderBy(k => k, StringComparer.CurrentCulture).ToList() ?? [];
        var wizard = new ProgramWizardViewModel(bodies, kerbals, _missions.GetPrograms().Select(p => p.Code).ToList());
        if (!ShowProgramWizard(wizard)) return;

        var id = _missions.AddProgram(wizard.ResultName, wizard.ResultCode, wizard.ResultOverview, wizard.ToReport());
        RefreshPrograms();
        RefreshSavedMissions();
        TreeSelected(MissionTree.FirstOrDefault(n => n.Program?.Id == id));
        if (wizard.FirstMissionNow) NewMissionInProgramCommand.Execute(null);
    }

    /// <summary>Set by the window: shows the New Mission wizard; true when the user pressed Create.</summary>
    public Func<MissionWizardViewModel, bool>? ShowMissionWizard { get; set; }

    /// <summary>
    /// The New Mission wizard: makes the mission as a Draft from what was filled in (rough route, vessels, report) and
    /// opens it. False when there's no wizard to show (tests, no map yet), so the caller makes a blank mission instead.
    /// </summary>
    private bool NewMissionFromWizard(long? programId, string? flyingCraftId = null)
    {
        if (_missions is null || _map is null || ShowMissionWizard is null) return false;
        var designs = DesignChoices.Where(c => c.Design is not null).Select(c => (c.Path, c.Title)).ToList();
        var craft = FlyingCraft();
        var wizard = new MissionWizardViewModel(_map, _missions.GetPrograms(), programId, p => _missions.NextNumber(p), _missions.GetAll(), designs, craft,
            _sync?.Now, flyingCraftId);
        if (!ShowMissionWizard(wizard)) return true; // cancelled: the open mission stays
        var id = _missions.Add(wizard.ResultName, wizard.ToDefinition(), wizard.ToInfo());
        if (_missions.Get(id) is not { } saved) return true;
        OpenMission(saved);
        SaveMission(); // keeps the default phases worked out on opening
        return true;
    }

    /// <summary>
    /// "Make a mission for it": the New Mission wizard, started as a mission already flown by this craft of the save. True
    /// when the wizard could be shown (the user may still cancel).
    /// </summary>
    public bool NewMissionForCraft(string vesselId)
    {
        if (!ConfirmDiscard()) return true;
        return NewMissionFromWizard(_treeProgram?.Id, vesselId);
    }

    /// <summary>
    /// A mission made elsewhere (the Asteroids pane's "Plan a mission to it"): saved as a Draft in the program picked in
    /// the tree, if any, and opened. False when there's nowhere to save it or the user kept the open mission.
    /// </summary>
    public bool NewMissionFrom(string name, MissionDefinition definition, MissionReport? report = null, double extraDv = 0)
    {
        if (_missions is null || !ConfirmDiscard()) return false;
        var id = _missions.Add(name, WithExtraDv(definition, extraDv), InfoInTreeProgram(new MissionInfo { Report = report ?? new() }));
        if (_missions.Get(id) is not { } saved) return false;
        OpenMission(saved);
        SaveMission(); // keeps the default phases worked out on opening
        RefreshSavedMissions();
        return true;
    }

    /// <summary>
    /// A new program with a Draft mission for each of <paramref name="missions"/>, numbered in order (the Asteroids pane's
    /// "Make a program…"). Its code comes from its name, kept clear of the codes in use. Returns the program's id.
    /// </summary>
    public long? NewProgramWith(string name, string? overview, ProgramReport report,
        IReadOnlyList<(string Name, MissionDefinition Definition, MissionReport Report, double ExtraDv)> missions)
    {
        if (_missions is null) return null;
        var used = _missions.GetPrograms().Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var code = ProgramCodes.FromName(name);
        for (var n = 2; used.Contains(code); n++) code = $"{ProgramCodes.FromName(name)}{n}";
        var programId = _missions.AddProgram(name, code, overview, report);
        var program = _missions.GetPrograms().First(p => p.Id == programId);
        foreach (var (missionName, definition, missionReport, extraDv) in missions)
            _missions.Add(missionName, WithExtraDv(definition, extraDv), new MissionInfo(programId, _missions.NextNumber(program)) { Report = missionReport });
        RefreshPrograms();
        RefreshSavedMissions();
        return programId;
    }

    /// <summary>
    /// The mission with its default phases (as opening it would give), the last carrying <paramref name="extraDv"/> on top
    /// of its legs: a capture's reach and catch (docs/ASTEROIDS.md). Unchanged when there's no extra, or its stops aren't
    /// all on the map.
    /// </summary>
    private MissionDefinition WithExtraDv(MissionDefinition definition, double extraDv)
    {
        if (extraDv <= 0 || _map is null || definition.Phases.Count > 0) return definition;
        if (!definition.Stops.All(s => _map.TryGet(s.NodeKey, out _))) return definition;
        var nodes = definition.Stops.Select(s => _map[s.NodeKey]).ToList();
        var defaults = MissionPlanner.DefaultPhases(Route(nodes), nodes, definition.UseAerobraking);
        if (defaults.Phases.Count == 0) return definition;
        var phases = defaults.Phases.ToList();
        phases[^1] = phases[^1] with { ExtraDv = phases[^1].ExtraDv + extraDv };
        return definition with
        {
            Phases = phases,
            Legs = defaults.Legs.Select(l => l with { IncludePlaneChange = definition.IncludePlaneChanges }).ToList(),
        };
    }

    /// <summary>The Δv map's climb from Kerbin's surface to low orbit; null before the map is read.</summary>
    public double? LaunchToLowOrbitDv =>
        _map is not null && _map.TryGet("kerbin.surface", out var pad) && _map.TryGet(AsteroidMissions.LowKerbinOrbit, out var low)
            ? _map.Route(pad, low).Sum(l => l.DeltaV) : null;

    /// <summary>Where a craft of the save is, for writing up a mission it's already flying; null for one not launched.</summary>
    /// <summary>The save's craft a mission can be flown by (no debris, flags or asteroids), with the mission already using each.</summary>
    private IReadOnlyList<MissionWizardViewModel.WizardCraft> FlyingCraft()
    {
        if (_missions is null) return [];
        var used = _missions.LinkedVessels();
        return _sync?.Save?.Vessels
            .Where(v => v.Id.Length > 0 && v.Type is not ("Debris" or "Flag" or "SpaceObject" or "Unknown"))
            .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new MissionWizardViewModel.WizardCraft(v.Id, v.Name, used.GetValueOrDefault(v.Id), CraftNowOf(v), v.LaunchUt))
            .ToList() ?? [];
    }

    private static CraftNow? CraftNowOf(SavedVessel v)
    {
        if (v.Orbit?.BodyName is not { } body) return null;
        var landed = v.Situation is "LANDED" or "SPLASHED" or "PRELAUNCH";
        return new CraftNow(v.Name, body, landed, !landed && v.Orbit.IsClosed);
    }

    /// <summary>A program was just added (its id), so the view can put the name box in front.</summary>
    public event Action<long>? ProgramAdded;

    private MissionInfo InfoInTreeProgram(MissionInfo info) =>
        _treeProgram is { } program && _missions is not null ? info with { ProgramId = program.Id, Number = _missions.NextNumber(program) } : info;

    public SavedMissionItem? SelectedSavedMission
    {
        get => _selectedSavedMission;
        set => SetProperty(ref _selectedSavedMission, value);
    }

    /// <summary>Nothing in the tree at all: no programs and no missions.</summary>
    public bool HasNoSavedMissions => MissionTree.Count == 0;

    /// <summary>What Save would store right now.</summary>
    /// <summary>Old imports to clean up, knowing which ones this mission and the saved ones use.</summary>
    public CleanUpImportsViewModel OldImports() => new(_sync!, _missions!.GetAll(), ToDefinition());

    public MissionDefinition ToDefinition() => new(
        Stops.Select(s => s.ToDefinition()).ToList(),
        Phases.Select(p => p.ToDefinition()).ToList(),
        Legs.Select(l => l.Setting(Phases)).ToList(),
        UseAerobraking,
        IncludePlaneChanges,
        Vessels.Count > 0 ? null : _designPath, // the vessels carry the design
        string.IsNullOrWhiteSpace(_notes) ? null : _notes.TrimEnd(),
        UsedPlaces(),
        VesselsForSave());

    /// <summary>
    /// Before something replaces the open mission (New, Open, closing the app): offers to save unsaved changes.
    /// False if the user cancelled.
    /// </summary>
    public bool ConfirmDiscard()
    {
        if (!IsDirty) return true;
        // A mission that's been saved keeps itself saved: no question, just save what's waiting.
        if (CanAutosave) return SaveMission();
        if (AskToSave is null) return true;
        switch (AskToSave($"Save changes to “{DisplayName}”?"))
        {
            case true: return SaveMission();
            case false: return true;
            default: return false;
        }
    }

    /// <summary>Picks up where the user left off in this save; otherwise a fresh mission on Kerbin.</summary>
    private void OpenLastMission()
    {
        if (_map is null) return;
        if (_settings?.LoadLastMissionId() is { } lastId && _missions?.Get(lastId) is { } last) OpenMission(last);
        else NewMission();
    }

    /// <summary>A fresh, unsaved mission: a clean slate on Kerbin's surface, waiting for its first stop.</summary>
    private void NewMission(MissionInfo? info = null)
    {
        Load(null, DefaultName, new MissionDefinition([new("kerbin.surface")], [], []), info);
    }

    private void OpenMission(SavedMission mission)
    {
        Load(mission.Id, mission.Name, mission.Definition, mission.Info);
        _settings?.SaveLastMissionId(mission.Id);
        // The Program report shows the open mission's program.
        if (mission.Info.ProgramId is { } programId && ProgramReport?.ProgramId != programId)
            ProgramReport?.Show(_missions?.GetPrograms().FirstOrDefault(p => p.Id == programId));
    }

    /// <summary>Shows a program in the Program report (from Mission Control); false if it no longer exists.</summary>
    public bool ShowProgramReport(long programId)
    {
        if (ProgramReport is null || _missions?.GetPrograms().FirstOrDefault(p => p.Id == programId) is not { } program) return false;
        ProgramReport.Show(program);
        return true;
    }

    /// <summary>Opens a saved mission by id (from the Program report's registry); false if it couldn't be opened.</summary>
    public bool OpenMissionById(long id)
    {
        if (SavedMissions.FirstOrDefault(m => m.Mission.Id == id) is not { } item || !OpenMissionCommand.CanExecute(item)) return false;
        OpenMissionCommand.Execute(item);
        return true;
    }

    private void Load(long? id, string name, MissionDefinition definition, MissionInfo? info = null)
    {
        if (_map is null) return;
        _missionId = id;
        LoadFlag();
        _missionName = name;
        _notes = definition.Notes ?? "";
        _useAerobraking = definition.UseAerobraking;
        _includePlaneChanges = definition.IncludePlaneChanges;
        _designPath = definition.AllVessels[0].DesignPath;
        _selectedDesign = SelectDesign(_designPath);
        SetPlaces(definition.Places ?? []);

        // Stops on locations deleted since the mission was saved are dropped; none left and it starts over.
        var stops = definition.Stops.Where(s => _map.TryGet(s.NodeKey, out _)).ToList();
        if (stops.Count == 0) stops = [new("kerbin.surface")];
        _suspend = true;
        Stops.Clear();
        foreach (var s in stops) Stops.Add(new StopViewModel(s, StopChanged, RefreshLegs));
        for (var i = 0; i < Stops.Count; i++) Stops[i].SetPosition(i, Stops.Count);
        _suspend = false;

        var nodes = Stops.Select(s => _map[s.NodeKey]).ToList();
        var segments = Route(nodes);
        var defaults = MissionPlanner.DefaultPhases(segments, nodes, _useAerobraking);
        // A mission without saved phases (a new one) gets the default split, like a route change does.
        IReadOnlyList<LegSetting> defaultLegs = defaults.Legs.Select(s => s with { IncludePlaneChange = _includePlaneChanges }).ToList();
        _defaultSplit = (defaults.Phases, defaultLegs);
        var (phases, settings) = definition.Phases.Count > 0
            ? (definition.Phases, definition.Legs)
            : (defaults.Phases, defaultLegs);
        LoadVessels(definition, info ?? new MissionInfo());
        Apply(segments, phases, settings);

        foreach (var property in new[] { nameof(MissionId), nameof(MissionName), nameof(Notes), nameof(UseAerobraking),
                     nameof(IncludePlaneChanges), nameof(SelectedDesign) })
            OnPropertyChanged(property);
        MarkSaved();
        RefreshSavedMissions();
        RouteChanged?.Invoke();
    }

    /// <summary>Saves over the open mission, or as a new one if it was never saved. False if there's nowhere to save.</summary>
    private bool SaveMission()
    {
        if (_missions is null || _map is null) return false;
        var name = DisplayName;
        var definition = ToDefinition();
        if (_missionId is not { } id || !_missions.Update(id, name, definition, _info)) _missionId = _missions.Add(name, definition, _info);
        if (_flagWaiting) _missions.SetMissionFlag(_missionId.Value, _flagPng);
        _flagWaiting = false;
        // The box keeps what's typed (a save mid-word mustn't eat a trailing space); a blank name becomes the saved one.
        if (string.IsNullOrWhiteSpace(_missionName))
        {
            _missionName = name;
            OnPropertyChanged(nameof(MissionName));
        }
        OnPropertyChanged(nameof(MissionId));
        _settings?.SaveLastMissionId(_missionId);
        _autosavePending = false;
        MarkSaved();
        RefreshSavedMissions();
        ProgramReport?.RefreshWorkedOut();
        return true;
    }

    /// <summary>Saves a copy under a new name and carries on editing the copy (rename it in the Mission pane).</summary>
    private void SaveMissionAs()
    {
        if (_missions is null || _map is null) return;
        _missionName = $"{DisplayName} (copy)";
        _missionId = null;
        SaveMission();
    }

    private void DeleteMission(SavedMissionItem item)
    {
        if (_missions is null) return;
        if (Confirm is not null && !Confirm($"Delete the mission “{item.Name}”? This can't be undone.")) return;
        _missions.Delete(item.Mission.Id);
        if (item.Mission.Id == _missionId)
        {
            // Keep what's on screen, now as an unsaved mission.
            _missionId = null;
            _savedJson = "";
            _settings?.SaveLastMissionId(null);
            OnPropertyChanged(nameof(MissionId));
            UpdateDirty();
        }
        RefreshSavedMissions();
    }

    private string DisplayName => string.IsNullOrWhiteSpace(_missionName) ? "Untitled mission" : _missionName.Trim();

    private void MarkSaved()
    {
        _savedName = _missionName;
        _savedJson = Snapshot();
        IsDirty = false;
        OnPropertyChanged(nameof(WindowTitle));
    }

    private void UpdateDirty()
    {
        if (_suspend) return;
        IsDirty = _missionName != _savedName || Snapshot() != _savedJson;
        if (IsDirty && CanAutosave) QueueAutosave();
    }

    private bool _autosavePending;
    private bool _autosaveHooked;

    /// <summary>
    /// A mission already saved saves its own changes. A new one waits for Ctrl+S (or the question when it's replaced), so
    /// trying something out doesn't fill the list. One with a single stop isn't saved on its own: it couldn't be read back
    /// (only records have no route).
    /// </summary>
    private bool CanAutosave => _missionId is not null && _missions is not null && _map is not null && (Stops.Count >= 2 || _info.IsRecord);

    /// <summary>
    /// Typing in a field: saved when you leave it (a pause mid-sentence doesn't save). Anything else (a stop added, a box
    /// ticked, a dropdown picked): saved straight after, once the change has settled.
    /// </summary>
    private void QueueAutosave()
    {
        if (System.Windows.Application.Current is not { } app) return; // tests: no dispatcher
        if (!_autosaveHooked)
        {
            _autosaveHooked = true;
            FieldFocus.Left += () => { if (_autosavePending) AutosaveNow(); };
        }
        if (_autosavePending) return;
        _autosavePending = true;
        if (!FieldFocus.Typing) app.Dispatcher.BeginInvoke(AutosaveNow, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void AutosaveNow()
    {
        _autosavePending = false;
        if (IsDirty && CanAutosave) SaveMission();
    }

    // What Save would store: the definition and the program, state and dates.
    private string Snapshot() => MissionRepository.Serialize(ToDefinition()) + "\n" + System.Text.Json.JsonSerializer.Serialize(_info);

    private DesignChoice SelectDesign(string? path) =>
        DesignChoices.FirstOrDefault(c => !c.IsNone && c.Path == path) ?? DesignChoices[0];

    private void RefreshSavedMissions()
    {
        if (_missions is null) return;
        var selectedId = _selectedSavedMission?.Mission.Id;
        SavedMissions.Clear();
        foreach (var m in _missions.GetAll())
            SavedMissions.Add(new SavedMissionItem(m, RouteText(m.Definition), $"Saved {m.UpdatedUtc.ToLocalTime():g}", m.Id == _missionId));
        _selectedSavedMission = SavedMissions.FirstOrDefault(i => i.Mission.Id == selectedId);
        OnPropertyChanged(nameof(SelectedSavedMission));
        RefreshTree();
        OnPropertyChanged(nameof(ProgramOverview));
        RefreshNeeds(); // the states of the missions it needs may have changed
    }

    // Programs in their order, then "No program" when any mission has none; in each, the missions by state (in flight
    // first), numbered ones in number order and the rest most recently saved first.
    private void RefreshTree()
    {
        MissionTree.Clear();
        var programs = _missions?.GetPrograms() ?? [];
        var known = programs.Select(p => p.Id).ToHashSet();
        foreach (var program in programs.Cast<MissionProgram?>().Append(null))
        {
            var missions = SavedMissions.Where(m => program is null
                ? m.Mission.Info.ProgramId is not { } id || !known.Contains(id)
                : m.Mission.Info.ProgramId == program.Id).ToList();
            if (program is null && missions.Count == 0) continue;
            var states = new[] { MissionState.InFlight, MissionState.Ready, MissionState.Draft, MissionState.Done, MissionState.Failed }
                .Select(state => (state, list: missions.Where(m => m.Mission.Info.State == state)
                    .OrderBy(m => m.Mission.Info.Number is null).ThenBy(m => NumberKey(m.Mission.Info.Number)).ToList()))
                .Where(g => g.list.Count > 0)
                .Select(g => new StateNode(g.state, $"{MissionStateChoice.TextOf(g.state)} ({g.list.Count})", g.list))
                .ToList();
            MissionTree.Add(new ProgramNode(program, program?.Name ?? "No program", states));
        }
        OnPropertyChanged(nameof(HasNoSavedMissions));
    }

    // "JE X" after "JE IX": sorts by the Roman numeral's value when the number ends in one.
    private static (string, int, string) NumberKey(string? number)
    {
        if (number is null) return ("", 0, "");
        var space = number.LastIndexOf(' ');
        var tail = space < 0 ? number : number[(space + 1)..];
        var value = RomanValue(tail);
        return value > 0 ? (number[..Math.Max(space, 0)], value, "") : ("", 0, number);
    }

    private static int RomanValue(string text)
    {
        var values = new Dictionary<char, int> { ['I'] = 1, ['V'] = 5, ['X'] = 10, ['L'] = 50, ['C'] = 100, ['D'] = 500, ['M'] = 1000 };
        var total = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (!values.TryGetValue(text[i], out var v)) return 0;
            total += i + 1 < text.Length && values.TryGetValue(text[i + 1], out var next) && next > v ? -v : v;
        }
        return total;
    }

    /// <summary>The route by stop names; a mission's own places (not on this mission's map) by their saved name.</summary>
    private string RouteText(MissionDefinition definition) => string.Join(" → ", definition.Stops.Select(s =>
        definition.Places?.FirstOrDefault(p => p.Key == s.NodeKey) is { } place ? $"{place.BodyName} — {place.Name} ({CustomLocations.AltitudeText(place)})"
        : _map is not null && _map.TryGet(s.NodeKey, out var node) ? node.DisplayName : s.NodeKey));
}
