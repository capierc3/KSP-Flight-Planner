using KspFlightPlanner.App.Services;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// A program as its report (docs/PROGRAMS-AND-MISSIONS.md, "Report pages"): header, overview, objectives, milestones,
/// destinations, risks, success criteria and related programs edited in place; the mission registry and statistics worked
/// out from its missions. A program saves itself a moment after each edit.
/// </summary>
public sealed class ProgramReportViewModel : ObservableObject, IFlagOwner
{
    private static readonly GameCalendar Calendar = GameCalendar.Kerbin;
    private readonly MissionRepository _missions;
    private readonly Func<DeltaVMap?> _map;
    private readonly Func<double?> _now;
    private readonly DispatcherTimer _saveSoon = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private MissionProgram? _program;
    private bool _loading;
    private bool _pending;
    private string _establishedText = "";

    /// <param name="map">The Δv map, for each destination's status.</param>
    /// <param name="now">The game time, for "established" dates typed as "today".</param>
    /// <param name="installPath">The KSP folder, to send the flag to.</param>
    public ProgramReportViewModel(MissionRepository missions, Func<DeltaVMap?> map, Func<double?> now, Func<string?> installPath)
    {
        _installPath = installPath;
        _missions = missions;
        _map = map;
        _now = now;
        _saveSoon.Tick += (_, _) => SaveNow();
        FieldFocus.Left += SaveNow; // leaving a field saves what was typed in it
        AddObjectiveCommand = new RelayCommand(() => Objectives.Add(new ObjectiveLine(Edited)), () => HasProgram);
        RemoveObjectiveCommand = new RelayCommand<ObjectiveLine>(l => Remove(Objectives, l));
        AddMilestoneCommand = new RelayCommand(() => Milestones.Add(new MilestoneLine(Edited)), () => HasProgram);
        RemoveMilestoneCommand = new RelayCommand<MilestoneLine>(l => Remove(Milestones, l));
        AddDestinationCommand = new RelayCommand(() =>
        {
            Destinations.Add(new DestinationLine(Edited, Bodies.FirstOrDefault(b => Destinations.All(d => d.Body != b)) ?? ""));
            Edited();
        }, () => HasProgram);
        RemoveDestinationCommand = new RelayCommand<DestinationLine>(l => Remove(Destinations, l));
        AddRiskCommand = new RelayCommand(() => Risks.Add(new RiskLine(Edited)), () => HasProgram);
        RemoveRiskCommand = new RelayCommand<RiskLine>(l => Remove(Risks, l));
        AddRelatedCommand = new RelayCommand(() =>
        {
            Related.Add(new RelatedLine(Edited, OtherPrograms));
            Edited();
        }, () => HasProgram && OtherPrograms.Count > 0);
        RemoveRelatedCommand = new RelayCommand<RelatedLine>(l => Remove(Related, l));
        OpenMissionCommand = new RelayCommand<RegistryRow>(r => { if (r is not null) OpenMissionRequested?.Invoke(r.Id); }, r => r is not null);
    }

    /// <summary>A mission of the registry was opened (its id).</summary>
    public event Action<long>? OpenMissionRequested;

    /// <summary>The program was saved: the tree and pickers show its new name and code.</summary>
    public event Action<MissionProgram>? Saved;

    public RelayCommand AddObjectiveCommand { get; }
    public RelayCommand<ObjectiveLine> RemoveObjectiveCommand { get; }
    public RelayCommand AddMilestoneCommand { get; }
    public RelayCommand<MilestoneLine> RemoveMilestoneCommand { get; }
    public RelayCommand AddDestinationCommand { get; }
    public RelayCommand<DestinationLine> RemoveDestinationCommand { get; }
    public RelayCommand AddRiskCommand { get; }
    public RelayCommand<RiskLine> RemoveRiskCommand { get; }
    public RelayCommand AddRelatedCommand { get; }
    public RelayCommand<RelatedLine> RemoveRelatedCommand { get; }
    public RelayCommand<RegistryRow> OpenMissionCommand { get; }

    public bool HasProgram => _program is not null;
    public bool HasNoProgram => _program is null;
    public long? ProgramId => _program?.Id;

    public IReadOnlyList<ProgramStatus> Statuses { get; } = Enum.GetValues<ProgramStatus>();
    public IReadOnlyList<ProgramCrew> CrewChoices { get; } = Enum.GetValues<ProgramCrew>();
    public IReadOnlyList<string> Classifications => ProgramReport.Classifications;

    /// <summary>Bodies a destination can be, from the Δv map (home left out).</summary>
    public IReadOnlyList<string> Bodies => _map() is { } map
        ? map.Nodes.Where(n => !n.IsCustom && n.BodyName != map.Root.BodyName).Select(n => n.BodyName).Distinct().ToList()
        : [];

    public ObservableCollection<ObjectiveLine> Objectives { get; } = [];
    public ObservableCollection<MilestoneLine> Milestones { get; } = [];
    public ObservableCollection<DestinationLine> Destinations { get; } = [];
    public ObservableCollection<RiskLine> Risks { get; } = [];
    public ObservableCollection<RelatedLine> Related { get; } = [];
    public ObservableCollection<RegistryRow> Registry { get; } = [];

    /// <summary>The other programs a related one can be.</summary>
    public IReadOnlyList<ProgramOption> OtherPrograms { get; private set; } = [];

    // ---------------- Showing a program ----------------

    /// <summary>Shows a program (null: none). The one shown before is saved first if it had edits waiting.</summary>
    public void Show(MissionProgram? program)
    {
        if (_pending) SaveNow();
        if (program is not null && program == _program) { RefreshWorkedOut(); return; }
        _program = program;
        Reload();
    }

    /// <summary>The program was changed elsewhere (renamed in the tree): show it as stored now.</summary>
    public void Refresh()
    {
        if (_pending) return; // our own edits are about to be saved over it
        _program = _program is null ? null : _missions.GetPrograms().FirstOrDefault(p => p.Id == _program.Id);
        Reload();
    }

    private void Reload()
    {
        _loading = true;
        _flagPng = _program is null ? null : _missions.GetProgramFlag(_program.Id);
        _flagImage = Services.FlagImage.ToImage(_flagPng);
        var r = _program?.Report ?? new ProgramReport();
        OtherPrograms = _missions.GetPrograms().Where(p => p.Id != _program?.Id).Select(p => new ProgramOption(p.Id, p.Code.Length > 0 ? $"{p.Name} ({p.Code})" : p.Name)).ToList();
        _establishedText = r.EstablishedUt is { } ut ? Calendar.FormatDate(ut) : "";
        Objectives.Clear();
        foreach (var o in r.Objectives) Objectives.Add(new ObjectiveLine(Edited) { Title = o.Title, Description = o.Description ?? "", Done = o.Done });
        Milestones.Clear();
        foreach (var m in r.Milestones) Milestones.Add(new MilestoneLine(Edited, m) { Title = m.Title, Done = m.Done });
        Destinations.Clear();
        foreach (var d in r.Destinations) Destinations.Add(new DestinationLine(Edited, d.Body) { Focus = d.Focus ?? "" });
        Risks.Clear();
        foreach (var k in r.Risks) Risks.Add(new RiskLine(Edited) { Risk = k.Risk, Dependency = k.Dependency ?? "" });
        Related.Clear();
        foreach (var rel in r.Related) Related.Add(new RelatedLine(Edited, OtherPrograms, rel.ProgramId) { Relationship = rel.Relationship ?? "" });
        _loading = false;
        OnPropertyChanged(string.Empty); // every header field and list
        RefreshWorkedOut();
    }

    /// <summary>The registry, statistics and destination status, from the program's missions as stored now.</summary>
    public void RefreshWorkedOut()
    {
        Registry.Clear();
        if (_program is null || _map() is not { } map) { OnPropertyChanged(nameof(StatsText)); return; }
        var missions = ProgramDocument.Registry(_program, _missions.GetAll());
        foreach (var m in missions)
            Registry.Add(new RegistryRow(m.Id, m.Info.Number ?? "", m.Name, ProgramWizardViewModel.Words((m.Info.Report.Type ?? MissionType.Other).ToString()),
                MissionStateChoice.TextOf(m.Info.State), string.Join(", ", m.Definition.AllVessels.Select(v => v.Name)),
                m.Info.StartedUt is { } ut ? Calendar.FormatDate(ut) : "—",
                $"{m.Definition.Stops.Skip(1).Count(s => s.Done is not null)} of {Math.Max(0, m.Definition.Stops.Count - 1)}"));
        foreach (var d in Destinations) d.Status = ProgramDocument.StatusOf(d.Body, missions, map).ToString();
        var s = ProgramDocument.Stats(missions, map);
        StatsText = s.Missions == 0 ? "No missions yet: ＋ Mission in Saved missions (with this program picked) starts one."
            : $"{s.Missions} mission{(s.Missions == 1 ? "" : "s")}: {s.Drafts} planned, {s.InFlight} in flight, {s.Done} done, {s.Failed} failed  ·  " +
              $"{s.StopsFlown} stop{(s.StopsFlown == 1 ? "" : "s")} flown" + (s.BodiesVisited.Count > 0 ? $"  ·  visited {string.Join(", ", s.BodiesVisited)}" : "");
        OnPropertyChanged(nameof(StatsText));
    }

    public string StatsText { get; private set; } = "";

    // ---------------- Header ----------------

    public string Name
    {
        get => _program?.Name ?? "";
        set { if (!string.IsNullOrWhiteSpace(value)) Edit(p => p with { Name = value.Trim() }); }
    }

    public string Code
    {
        get => _program?.Code ?? "";
        set => Edit(p => p with { Code = (value ?? "").Trim().ToUpperInvariant() });
    }

    /// <summary>The overview (stored as the program's notes).</summary>
    public string Overview
    {
        get => _program?.Notes ?? "";
        set => Edit(p => p with { Notes = string.IsNullOrWhiteSpace(value) ? null : value.TrimEnd() });
    }

    public string Motto
    {
        get => _program?.Report.Motto ?? "";
        set => EditReport(r => r with { Motto = Text(value) });
    }

    public ProgramStatus Status
    {
        get => _program?.Report.Status ?? ProgramStatus.Proposed;
        set => EditReport(r => r with { Status = value });
    }

    public ProgramCrew Crew
    {
        get => _program?.Report.Crew ?? ProgramCrew.Uncrewed;
        set => EditReport(r => r with { Crew = value });
    }

    public string Classification
    {
        get => _program?.Report.Classification ?? "";
        set => EditReport(r => r with { Classification = Text(value) });
    }

    public string Director
    {
        get => _program?.Report.Director ?? "";
        set => EditReport(r => r with { Director = Text(value) });
    }

    public string SuccessCriteria
    {
        get => _program?.Report.SuccessCriteria ?? "";
        set => EditReport(r => r with { SuccessCriteria = Text(value) });
    }

    /// <summary>"Year 1, Day 12": when the program was set up.</summary>
    public string EstablishedText
    {
        get => _establishedText;
        set
        {
            _establishedText = value ?? "";
            if (MissionBuilderViewModel.TryParseDate(_establishedText, out var ut)) EditReport(r => r with { EstablishedUt = ut });
            OnPropertyChanged(nameof(DateError));
        }
    }

    public string? DateError => MissionBuilderViewModel.TryParseDate(_establishedText, out _) ? null : "A game date: Year 1, Day 12.";

    /// <summary>"FROST  ·  Active  ·  Uncrewed  ·  Science  ·  Director: Gene Kerman"</summary>
    public string Subtitle => _program is null ? "" : string.Join("  ·  ", new[]
    {
        ProgramWizardViewModel.Words(Status.ToString()), ProgramWizardViewModel.Words(Crew.ToString()), Classification,
        Director.Length > 0 ? "Director: " + Director : "",
    }.Where(t => t.Length > 0));

    // ---------------- Editing and saving ----------------

    private void Edit(Func<MissionProgram, MissionProgram> edit)
    {
        if (_loading || _program is null) return;
        var edited = edit(_program);
        if (edited == _program) return;
        _program = edited;
        OnPropertyChanged(nameof(Subtitle));
        SaveSoon();
    }

    private void EditReport(Func<ProgramReport, ProgramReport> edit) => Edit(p => p with { Report = edit(p.Report) });

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void Remove<T>(ObservableCollection<T> list, T? line)
    {
        if (line is not null && list.Remove(line)) Edited();
    }

    /// <summary>A list line was edited, added or removed: the report follows.</summary>
    private void Edited()
    {
        if (_loading) return;
        EditReport(r => r with
        {
            Objectives = Objectives.Where(o => o.Title.Trim().Length > 0).Select(o => new ProgramObjective(o.Title.Trim(), Text(o.Description), null, o.Done)).ToList(),
            Milestones = Milestones.Where(m => m.Title.Trim().Length > 0).Select(m => m.ToMilestone(_now())).ToList(),
            Destinations = Destinations.Where(d => d.Body.Length > 0).Select(d => new ProgramDestination(d.Body, Text(d.Focus))).ToList(),
            Risks = Risks.Where(k => k.Risk.Trim().Length > 0).Select(k => new ProgramRisk(k.Risk.Trim(), Text(k.Dependency))).ToList(),
            Related = Related.Where(l => l.Program is not null).Select(l => new RelatedProgram(l.Program!.Id, Text(l.Relationship))).ToList(),
        });
        RefreshWorkedOut();
    }

    /// <summary>Typing in a field: saved when you leave it. A click (a box ticked, a row added): saved a moment later.</summary>
    private void SaveSoon()
    {
        _pending = true;
        _saveSoon.Stop();
        if (!FieldFocus.Typing) _saveSoon.Start();
    }

    /// <summary>Saves edits waiting to be saved (also when the app closes).</summary>
    public void SaveNow()
    {
        _saveSoon.Stop();
        if (!_pending || _program is null) return;
        _pending = false;
        _missions.UpdateProgram(_program);
        Saved?.Invoke(_program);
    }

    // ---------------- Flag ----------------

    private readonly Func<string?> _installPath;
    private byte[]? _flagPng;
    private System.Windows.Media.ImageSource? _flagImage;

    public System.Windows.Media.ImageSource? FlagImage => _flagImage;
    public bool HasFlag => _flagPng is not null;
    public byte[]? FlagPng => _flagPng;
    public string? KspInstallPath => _installPath();
    public string FlagFileName => _program is null ? "Flag" : _program.Code.Length > 0 ? _program.Code : _program.Name;

    /// <summary>Stored at once.</summary>
    public void SetFlag(byte[]? png)
    {
        if (_program is null) return;
        _flagPng = png;
        _flagImage = Services.FlagImage.ToImage(png);
        _missions.SetProgramFlag(_program.Id, png);
        OnPropertyChanged(nameof(FlagImage));
        OnPropertyChanged(nameof(HasFlag));
    }

    // ---------------- Markdown ----------------

    /// <summary>The report as Markdown; null with no program.</summary>
    public string? Markdown()
    {
        if (_program is null || _map() is not { } map) return null;
        SaveNow();
        var programs = _missions.GetPrograms();
        return ProgramDocument.Markdown(_program, _missions.GetAll(), map, Calendar, id => programs.FirstOrDefault(p => p.Id == id)?.Name);
    }

    public string SuggestedFileName => _program is null ? "program.md" : (_program.Code.Length > 0 ? _program.Code : _program.Name) + ".md";

    // ---------------- Lines ----------------

    public sealed record ProgramOption(long Id, string Name)
    {
        public override string ToString() => Name;
    }

    public sealed record RegistryRow(long Id, string Number, string Name, string Type, string State, string Vessels, string Launched, string Stops);

    public sealed class ObjectiveLine(Action changed) : ObservableObject
    {
        private string _title = "";
        private string _description = "";
        private bool _done;
        public string Title { get => _title; set { if (SetProperty(ref _title, value ?? "")) changed(); } }
        public string Description { get => _description; set { if (SetProperty(ref _description, value ?? "")) changed(); } }
        public bool Done { get => _done; set { if (SetProperty(ref _done, value)) changed(); } }
    }

    public sealed class MilestoneLine(Action changed, ProgramMilestone? from = null) : ObservableObject
    {
        private string _title = "";
        private bool _done;
        private double? _doneUt = from?.DoneUt;
        public string Title { get => _title; set { if (SetProperty(ref _title, value ?? "")) changed(); } }
        public bool Done { get => _done; set { if (SetProperty(ref _done, value)) { if (!value) _doneUt = null; changed(); } } }

        /// <summary>A milestone picked as an event at a body: it will tick itself when the app sees it happen.</summary>
        public bool IsPicked => from?.IsPicked == true;
        public string Kind => IsPicked ? "ticks itself" : "by hand";
        public string DoneWhen => _done && _doneUt is { } ut ? Calendar.FormatDate(ut) : "";

        internal ProgramMilestone ToMilestone(double? now)
        {
            if (_done && _doneUt is null) _doneUt = now;
            return new ProgramMilestone(_title.Trim(), from?.Body, from?.Event, _done, _done ? _doneUt : null);
        }
    }

    public sealed class DestinationLine(Action changed, string body) : ObservableObject
    {
        private string _body = body;
        private string _focus = "";
        private string _status = "";
        public string Body { get => _body; set { if (SetProperty(ref _body, value ?? "")) changed(); } }
        public string Focus { get => _focus; set { if (SetProperty(ref _focus, value ?? "")) changed(); } }

        /// <summary>Proposed / Initiated / Visited, from the program's missions.</summary>
        public string Status { get => _status; internal set => SetProperty(ref _status, value); }
    }

    public sealed class RiskLine(Action changed) : ObservableObject
    {
        private string _risk = "";
        private string _dependency = "";
        public string Risk { get => _risk; set { if (SetProperty(ref _risk, value ?? "")) changed(); } }
        public string Dependency { get => _dependency; set { if (SetProperty(ref _dependency, value ?? "")) changed(); } }
    }

    public sealed class RelatedLine : ObservableObject
    {
        private readonly Action _changed;
        private ProgramOption? _program;
        private string _relationship = "";

        public RelatedLine(Action changed, IReadOnlyList<ProgramOption> choices, long? programId = null)
        {
            _changed = changed;
            Choices = choices;
            _program = programId is { } id ? choices.FirstOrDefault(c => c.Id == id) : choices.FirstOrDefault();
        }

        public IReadOnlyList<ProgramOption> Choices { get; }
        public ProgramOption? Program { get => _program; set { if (SetProperty(ref _program, value)) _changed(); } }
        public string Relationship { get => _relationship; set { if (SetProperty(ref _relationship, value ?? "")) _changed(); } }
    }
}
