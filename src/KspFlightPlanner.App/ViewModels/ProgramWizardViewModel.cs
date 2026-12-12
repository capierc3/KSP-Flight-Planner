using System.Collections.ObjectModel;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// The New Program wizard (docs/PROGRAMS-AND-MISSIONS.md, "New Program wizard"): a high-level shell — identity,
/// destinations, overview and objectives, milestones — then whether to add the first mission now. Only the first page
/// is needed; the rest can be skipped and filled in later on the program's page.
/// </summary>
public sealed class ProgramWizardViewModel : ObservableObject
{
    public static readonly string[] PageTitles = ["Identity", "Destinations", "Overview & objectives", "Milestones", "Finish"];

    private int _page;
    private string _name = "";
    private string _code = "";
    private bool _codeTyped;
    private string _motto = "";
    private ProgramStatus _status = ProgramStatus.Proposed;
    private ProgramCrew _crew = ProgramCrew.Uncrewed;
    private string _classification = "";
    private string _director = "";
    private NumberStyle _numbering = NumberStyle.Roman;
    private string _overview = "";
    private string _successCriteria = "";
    private string? _milestoneBody;
    private MilestoneEvent _milestoneEvent = MilestoneEvent.Orbit;
    private string _writtenMilestone = "";
    private bool _firstMissionNow = true;

    /// <param name="bodies">Bodies a program can go to (planets and moons).</param>
    /// <param name="kerbals">The save's kerbals, offered as director.</param>
    /// <param name="takenCodes">Codes other programs already use (warned about, not refused).</param>
    public ProgramWizardViewModel(IReadOnlyList<string> bodies, IReadOnlyList<string> kerbals, IReadOnlyCollection<string> takenCodes)
    {
        Bodies = bodies;
        Kerbals = kerbals;
        _takenCodes = new HashSet<string>(takenCodes.Where(c => c.Length > 0), StringComparer.OrdinalIgnoreCase);
        _milestoneBody = bodies.FirstOrDefault();
        NextCommand = new RelayCommand(() => Page++, () => Page < PageTitles.Length - 1 && CanCreate);
        BackCommand = new RelayCommand(() => Page--, () => Page > 0);
        CreateCommand = new RelayCommand(() => Close?.Invoke(), () => CanCreate);
        AddDestinationCommand = new RelayCommand(() => Destinations.Add(new DestinationRow(this, Bodies.FirstOrDefault(b => Destinations.All(d => d.Body != b)) ?? "")));
        AddObjectiveCommand = new RelayCommand(() => Objectives.Add(new ObjectiveRow(this)));
        AddPickedMilestoneCommand = new RelayCommand(() =>
        {
            if (_milestoneBody is not { } body) return;
            AddMilestone(new ProgramMilestone(ProgramMilestone.TitleFor(_milestoneEvent, body), body, _milestoneEvent));
        }, () => _milestoneBody is not null);
        AddWrittenMilestoneCommand = new RelayCommand(() =>
        {
            AddMilestone(new ProgramMilestone(_writtenMilestone.Trim()));
            WrittenMilestone = "";
        }, () => !string.IsNullOrWhiteSpace(_writtenMilestone));
        SuggestMilestonesCommand = new RelayCommand(SuggestMilestones, () => Destinations.Any(d => d.Body.Length > 0));
    }

    private readonly HashSet<string> _takenCodes;

    /// <summary>Set by the window: closes it with OK.</summary>
    public Action? Close { get; set; }

    public IReadOnlyList<string> Bodies { get; }
    public IReadOnlyList<string> Kerbals { get; }
    public IReadOnlyList<string> Classifications => ProgramReport.Classifications;
    public IReadOnlyList<ProgramStatus> Statuses { get; } = Enum.GetValues<ProgramStatus>();
    public IReadOnlyList<ProgramCrew> CrewChoices { get; } = Enum.GetValues<ProgramCrew>();
    public IReadOnlyList<MilestoneEvent> Events { get; } = Enum.GetValues<MilestoneEvent>();
    public IReadOnlyList<string> Pages => PageTitles;

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand CreateCommand { get; }
    public RelayCommand AddDestinationCommand { get; }
    public RelayCommand AddObjectiveCommand { get; }
    public RelayCommand AddPickedMilestoneCommand { get; }
    public RelayCommand AddWrittenMilestoneCommand { get; }
    public RelayCommand SuggestMilestonesCommand { get; }

    // ---------------- Pages ----------------

    public int Page
    {
        get => _page;
        set
        {
            if (!SetProperty(ref _page, Math.Clamp(value, 0, PageTitles.Length - 1))) return;
            OnPropertyChanged(nameof(PageTitle));
            OnPropertyChanged(nameof(IsLastPage));
            OnPropertyChanged(nameof(Summary));
            // The milestone picker starts on the program's main destination.
            if (_page == 3 && Destinations.FirstOrDefault(d => d.Body.Length > 0) is { } main
                && !Destinations.Any(d => d.Body == MilestoneBody)) MilestoneBody = main.Body;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    public string PageTitle => $"Step {Page + 1} of {PageTitles.Length}: {PageTitles[Page]}";
    public bool IsLastPage => Page == PageTitles.Length - 1;

    /// <summary>A name is all a program needs.</summary>
    public bool CanCreate => !string.IsNullOrWhiteSpace(_name);

    // ---------------- Identity ----------------

    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value)) return;
            if (!_codeTyped) SetCode(ProgramCodes.FromName(value));
            OnPropertyChanged(nameof(NumberExample));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Follows the name's initials until typed over.</summary>
    public string Code
    {
        get => _code;
        set { _codeTyped = !string.IsNullOrWhiteSpace(value); SetCode(value.Trim().ToUpperInvariant()); }
    }

    private void SetCode(string code)
    {
        if (!SetProperty(ref _code, code, nameof(Code))) return;
        OnPropertyChanged(nameof(NumberExample));
        OnPropertyChanged(nameof(CodeWarning));
    }

    public string? CodeWarning => _takenCodes.Contains(_code) ? $"Another program already uses {_code}: their missions' numbers would look alike." : null;

    public string Motto { get => _motto; set => SetProperty(ref _motto, value); }
    public ProgramStatus Status { get => _status; set => SetProperty(ref _status, value); }
    public ProgramCrew Crew { get => _crew; set => SetProperty(ref _crew, value); }
    public string Classification { get => _classification; set => SetProperty(ref _classification, value); }
    public string Director { get => _director; set => SetProperty(ref _director, value); }

    public bool NumberedStyle
    {
        get => _numbering == NumberStyle.Numbered;
        set
        {
            if (!SetProperty(ref _numbering, value ? NumberStyle.Numbered : NumberStyle.Roman, nameof(NumberedStyle))) return;
            OnPropertyChanged(nameof(RomanStyle));
            OnPropertyChanged(nameof(NumberExample));
        }
    }

    public bool RomanStyle { get => !NumberedStyle; set => NumberedStyle = !value; }

    /// <summary>"Missions will be FROST-01, FROST-02…"</summary>
    public string NumberExample
    {
        get
        {
            var code = _code.Length > 0 ? _code : "CODE";
            return $"Missions will be numbered {ProgramCodes.Number(code, 1, _numbering)}, {ProgramCodes.Number(code, 2, _numbering)}…";
        }
    }

    // ---------------- Destinations ----------------

    public ObservableCollection<DestinationRow> Destinations { get; } = [];

    // ---------------- Overview & objectives ----------------

    public string Overview { get => _overview; set => SetProperty(ref _overview, value); }
    public string SuccessCriteria { get => _successCriteria; set => SetProperty(ref _successCriteria, value); }
    public ObservableCollection<ObjectiveRow> Objectives { get; } = [];

    // ---------------- Milestones ----------------

    public ObservableCollection<MilestoneRow> Milestones { get; } = [];
    public string? MilestoneBody { get => _milestoneBody; set => SetProperty(ref _milestoneBody, value); }
    public MilestoneEvent MilestoneEvent { get => _milestoneEvent; set => SetProperty(ref _milestoneEvent, value); }
    public string WrittenMilestone { get => _writtenMilestone; set => SetProperty(ref _writtenMilestone, value); }

    private void AddMilestone(ProgramMilestone milestone)
    {
        if (Milestones.Any(m => m.Milestone.Title.Equals(milestone.Title, StringComparison.OrdinalIgnoreCase))) return;
        Milestones.Add(new MilestoneRow(this, milestone));
    }

    /// <summary>The usual steps to each destination: reaching it, orbiting, and (crewed or mixed) landing and coming home.</summary>
    private void SuggestMilestones()
    {
        foreach (var body in Destinations.Select(d => d.Body).Where(b => b.Length > 0).Distinct())
        {
            AddMilestone(new(ProgramMilestone.TitleFor(MilestoneEvent.EnterSoi, body), body, MilestoneEvent.EnterSoi));
            AddMilestone(new(ProgramMilestone.TitleFor(MilestoneEvent.Orbit, body), body, MilestoneEvent.Orbit));
            AddMilestone(new(ProgramMilestone.TitleFor(MilestoneEvent.FirstScience, body), body, MilestoneEvent.FirstScience));
            if (_crew == ProgramCrew.Uncrewed) continue;
            AddMilestone(new(ProgramMilestone.TitleFor(MilestoneEvent.Land, body), body, MilestoneEvent.Land));
            AddMilestone(new(ProgramMilestone.TitleFor(MilestoneEvent.ReturnFrom, body), body, MilestoneEvent.ReturnFrom));
        }
    }

    // ---------------- Finish ----------------

    /// <summary>True: open the new mission wizard (for now a blank mission) in the program once it's made.</summary>
    public bool FirstMissionNow
    {
        get => _firstMissionNow;
        set { if (SetProperty(ref _firstMissionNow, value)) OnPropertyChanged(nameof(MissionsLater)); }
    }

    public bool MissionsLater { get => !FirstMissionNow; set => FirstMissionNow = !value; }

    /// <summary>What will be made, on the last page.</summary>
    public string Summary
    {
        get
        {
            var lines = new List<string> { $"{_name.Trim()}{(_code.Length > 0 ? $" ({_code})" : "")}" };
            if (_motto.Trim().Length > 0) lines.Add($"“{_motto.Trim()}”");
            lines.Add($"{Words(_status.ToString())} · {_crew} · {(_classification.Trim().Length > 0 ? _classification.Trim() : "no classification")}"
                      + (_director.Trim().Length > 0 ? $" · directed by {_director.Trim()}" : ""));
            var places = Destinations.Where(d => d.Body.Length > 0).Select(d => d.Body).Distinct().ToList();
            lines.Add(places.Count > 0 ? "Destinations: " + string.Join(", ", places) : "No destinations yet.");
            lines.Add($"{Count(Objectives.Count(o => o.Title.Trim().Length > 0), "objective")}, {Count(Milestones.Count, "milestone")}"
                      + (_overview.Trim().Length > 0 ? ", an overview" : ""));
            lines.Add(NumberExample);
            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    /// <summary>"OnHold" → "On hold".</summary>
    public static string Words(string pascal) =>
        string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

    // ---------------- Result ----------------

    public string ResultName => _name.Trim();
    public string ResultCode => _code.Trim();
    public string? ResultOverview => _overview.Trim().Length > 0 ? _overview.Trim() : null;

    public ProgramReport ToReport() => new()
    {
        Motto = Text(_motto),
        Status = _status,
        Crew = _crew,
        Classification = Text(_classification),
        Director = Text(_director),
        Numbering = _numbering,
        Destinations = Destinations.Where(d => d.Body.Length > 0).GroupBy(d => d.Body).Select(g => new ProgramDestination(g.Key, Text(g.First().Focus))).ToList(),
        Objectives = Objectives.Where(o => o.Title.Trim().Length > 0).Select(o => new ProgramObjective(o.Title.Trim(), Text(o.Description))).ToList(),
        Milestones = Milestones.Select(m => m.Milestone).ToList(),
        SuccessCriteria = Text(_successCriteria),
    };

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------------- Rows ----------------

    public sealed class DestinationRow(ProgramWizardViewModel owner, string body) : ObservableObject
    {
        private string _body = body;
        private string _focus = "";
        public string Body { get => _body; set => SetProperty(ref _body, value); }
        public string Focus { get => _focus; set => SetProperty(ref _focus, value); }
        public RelayCommand RemoveCommand => new(() => owner.Destinations.Remove(this));
    }

    public sealed class ObjectiveRow(ProgramWizardViewModel owner) : ObservableObject
    {
        private string _title = "";
        private string _description = "";
        public string Id => $"OBJ-{owner.Objectives.IndexOf(this) + 1:00}";
        public string Title { get => _title; set => SetProperty(ref _title, value); }
        public string Description { get => _description; set => SetProperty(ref _description, value); }
        public RelayCommand RemoveCommand => new(() =>
        {
            owner.Objectives.Remove(this);
            foreach (var row in owner.Objectives) row.OnPropertyChanged(nameof(Id));
        });
    }

    public sealed class MilestoneRow(ProgramWizardViewModel owner, ProgramMilestone milestone)
    {
        public ProgramMilestone Milestone { get; } = milestone;
        public string Title => Milestone.Title;
        public string Kind => Milestone.IsPicked ? "ticks itself" : "ticked by hand";
        public RelayCommand RemoveCommand => new(() => owner.Milestones.Remove(this));
    }
}
