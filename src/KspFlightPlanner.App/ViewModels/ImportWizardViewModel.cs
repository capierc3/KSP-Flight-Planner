using System.Collections.ObjectModel;
using System.IO;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// The import wizard (docs/KSPMISSION-FORMAT.md, "The import wizard"): every page shows what the file holds for each
/// mission (route, objectives, vessels, details), editable, with what won't import as meant flagged ⚠ and its best
/// fix already picked. Nothing is saved until Import; <see cref="Result"/> is the package as edited.
/// </summary>
public sealed class ImportWizardViewModel : ObservableObject
{
    public static readonly string[] PageTitles = ["File", "Route", "Objectives", "Vessels & craft", "Details", "Review"];
    private const int FilePage = 0, ReviewPage = 5;

    private readonly MissionPackage _package;
    private readonly IReadOnlyList<SavedMission> _existing;
    private readonly string? _shipsFolder;
    private readonly string? _saveName;
    private readonly IReadOnlyList<CraftChoice> _saveCrafts;
    private readonly IReadOnlyList<CraftChoice> _flying;
    private int _page;
    private Target _target;
    private bool _copyCrafts;

    public ImportWizardViewModel(MissionPackage package, IReadOnlyList<MissionProgram> programs, IReadOnlyList<SavedMission> existing,
        DeltaVMap map, string? saveName, string? shipsFolder, IReadOnlyList<CraftFileInfo> saveCrafts, long? preferredProgramId = null,
        IReadOnlyList<MissionWizardViewModel.WizardCraft>? flying = null)
    {
        _package = package;
        _existing = existing;
        _saveName = saveName;
        _shipsFolder = shipsFolder;
        _copyCrafts = shipsFolder is not null && package.Crafts.Count > 0;
        _saveCrafts = saveCrafts.Where(c => !c.IsAutoSave)
            .Select(c => new CraftChoice(c.Path, $"{Path.GetFileNameWithoutExtension(c.Path)}  ({c.Facility}, in the save)")).ToList();
        // Craft already flying in the save: linking one makes the mission one already under way.
        _flying = (flying ?? []).Select(c => new CraftChoice(null, $"✈ {c.Name}  (in flight{Where(c.Now)}{(c.UsedBy is { } used ? $"; used by {used}" : "")})")
        {
            VesselId = c.Id, VesselName = c.Name, LaunchUt = c.LaunchUt, UsedBy = c.UsedBy,
        }).ToList();

        Targets =
        [
            .. package.Program is { } p ? [new Target(null, $"A new program: {p.Name}{(p.Code.Length > 0 ? $" ({p.Code})" : "")}", p.Report)] : Array.Empty<Target>(),
            .. programs.Select(x => new Target(x, $"{x.Name}{(x.Code.Length > 0 ? $" ({x.Code})" : "")}: numbered after its missions", x.Report)),
            new Target(null, "No program", null),
        ];
        _target = Targets.FirstOrDefault(t => preferredProgramId is not null && t.Program?.Id == preferredProgramId) ?? Targets[0];

        var placeOptions = map.Nodes.Where(n => !n.IsCustom).Select(n => new PlaceOption(n.Key, n.DisplayName)).ToList();
        var issues = ImportReview.Places(package, map);
        var unlisted = ImportReview.Vessels(package);
        for (var i = 0; i < package.Missions.Count; i++)
        {
            var m = package.Missions[i];
            var group = new MissionGroup(i, Label(i), m, Changed);
            // Route: every stop, the unknown ones with a fix (one per place, shared by its stops).
            var fixes = issues.Where(x => x.Mission == i).ToDictionary(x => x.Key, x => new PlaceRow(x,
                [.. x.Suggestions.Select(k => placeOptions.First(o => o.Key == k)), new PlaceOption(null, "(drop this stop)"),
                 .. placeOptions.Where(o => !x.Suggestions.Contains(o.Key!))], Changed));
            var tagName = (m.Definition?.AllVessels ?? []).ToDictionary(v => v.Tag, v => v.Name);
            string Name(string tag) => tagName.TryGetValue(tag, out var n) ? n : $"vessel {tag} (not listed)";
            if (m.Definition is { } d)
                for (var s = 0; s < d.Stops.Count; s++)
                {
                    var stop = d.Stops[s];
                    var known = placeOptions.FirstOrDefault(o => o.Key == stop.NodeKey);
                    group.Stops.Add(new StopLine(s, stop.NodeKey, known?.Text ?? stop.NodeKey, stop.Note,
                        s > 0 && stop.FlownBy is { } by ? $"flown by {Name(by)}" : null,
                        (stop.Events ?? []).Select(e => e.Title(Name)).ToList(), fixes.GetValueOrDefault(stop.NodeKey)));
                }
            group.PlaceFixes = fixes.Values.ToList();
            // Objectives: every one; serves checked against the program picked (RebuildLinks).
            for (var o = 0; o < m.Report.Objectives.Count; o++)
                group.Objectives.Add(new ObjectiveLine(o, m.Report.Objectives[o], Changed));
            // Vessels: every listed one (name, design); then tags steps name that aren't listed.
            foreach (var v in m.Definition?.AllVessels ?? [])
                group.Vessels.Add(new VesselLine(v, Changed));
            foreach (var issue in unlisted.Where(x => x.Mission == i))
                group.Unlisted.Add(new VesselRow(issue, [new VesselOption(null, "Add it as a vessel named:"),
                    .. (m.Definition?.AllVessels ?? []).Select(v => new VesselOption(v.Tag, $"Give its steps to {v.Tag} ({v.Name})"))], Changed));
            Missions.Add(group);
        }

        RebuildLinks();
        RebuildDesigns();
        RebuildNeeds();

        NextCommand = new RelayCommand(() => Page++, () => Page < ReviewPage);
        BackCommand = new RelayCommand(() => Page--, () => Page > FilePage);
    }

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }

    /// <summary>Each mission in the file, with what every page shows of it.</summary>
    public ObservableCollection<MissionGroup> Missions { get; } = [];

    // ---------------- Pages ----------------

    /// <summary>"Route  (2 ⚠)", "Objectives  ✓": what each page still flags.</summary>
    public IReadOnlyList<string> Pages =>
    [
        PageTitles[0],
        Counted(PageTitles[1], Missions.Sum(m => m.PlaceFixes.Count)),
        Counted(PageTitles[2], Missions.Sum(m => m.Objectives.Count(o => o.IsIssue))),
        Counted(PageTitles[3], Missions.Sum(m => m.Unlisted.Count + m.Vessels.Count(v => v.IsIssue))),
        Counted(PageTitles[4], Missions.Count(m => m.Gaps.Length > 0)),
        PageTitles[5],
    ];

    private static string Counted(string title, int n) => n == 0 ? $"{title}  ✓" : $"{title}  ({n} ⚠)";

    public int Page
    {
        get => _page;
        set
        {
            if (!SetProperty(ref _page, Math.Clamp(value, 0, PageTitles.Length - 1))) return;
            OnPropertyChanged(nameof(PageTitle));
            if (_page == ReviewPage) OnPropertyChanged(nameof(ReviewLines));
        }
    }

    public string PageTitle => PageTitles[_page];

    private string Label(int mission) => _package.Missions[mission].Number is { Length: > 0 } n ? $"{n}  {_package.Missions[mission].Name}" : _package.Missions[mission].Name;

    private void Changed() => OnPropertyChanged(nameof(Pages));

    // ---------------- File ----------------

    public string Summary => _package.Summary + (_package.AppVersion is { Length: > 0 } v ? $"  ·  made with version {v}" : "");

    public IReadOnlyList<Target> Targets { get; }

    /// <summary>The program the missions join: changing it rechecks what objectives serve and what missions can be needed.</summary>
    public Target SelectedTarget
    {
        get => _target;
        set
        {
            if (value is null || !SetProperty(ref _target, value)) return;
            RebuildLinks();
            RebuildNeeds();
            Changed();
        }
    }

    public bool HasCrafts => _package.Crafts.Count > 0;
    public bool CanCopyCrafts => _shipsFolder is not null;

    public string CopyCraftsText => CanCopyCrafts
        ? $"Copy {_package.Crafts.Count} craft file{(_package.Crafts.Count == 1 ? "" : "s")} into {_saveName}'s Ships folder (VAB/SPH; never over a craft there: a clash gets “(imported)”)"
        : "The file carries craft files: set the KSP folder and save in File › Settings to copy them in.";

    public bool CopyCrafts
    {
        get => _copyCrafts;
        set
        {
            if (!SetProperty(ref _copyCrafts, value && CanCopyCrafts)) return;
            RebuildDesigns();
            Changed();
        }
    }

    // ---------------- Objectives ----------------

    public string LinksNote => _target.Report is null
        ? "These missions join no program, so objectives serve nothing in particular. Titles can be edited."
        : $"What each objective serves in {(_target.Program?.Name ?? "the new program")}: one of its objectives or milestones, or a new milestone added to it. Titles can be edited.";

    private void RebuildLinks()
    {
        var report = _target.Report;
        var choices = ImportReview.ServesChoices(report).Select(c => new ServesOption(c, ImportReview.ServesText(report, c), false)).ToList();
        foreach (var group in Missions)
        {
            var issues = ImportReview.Serves(_package, report).Where(x => x.Mission == group.Index).ToDictionary(x => x.Objective);
            foreach (var line in group.Objectives)
            {
                var written = line.Written;
                var issue = issues.GetValueOrDefault(line.Index);
                List<ServesOption> options =
                [
                    .. issue is not null && report is not null ? [new ServesOption(written, $"Add “{written}” to the program as a milestone", true)] : Array.Empty<ServesOption>(),
                    .. choices,
                    new ServesOption(null, "(nothing in particular)", false),
                ];
                var pick = issue is null ? options.FirstOrDefault(o => o.Serves == written && !o.AddsMilestone) ?? options[^1]
                    : issue.Suggestion is { } s ? options.First(o => o.Serves == s && !o.AddsMilestone) : options[0];
                line.Relink(options, pick, issue is not null);
            }
        }
        OnPropertyChanged(nameof(LinksNote));
    }

    // ---------------- Vessels & craft ----------------

    private void RebuildDesigns()
    {
        var carried = _copyCrafts ? _package.Crafts.Select(c => $"{c.Editor}/{c.FileName}").ToList() : [];
        foreach (var line in Missions.SelectMany(m => m.Vessels))
        {
            var written = line.Written;
            List<CraftChoice> choices = [new CraftChoice(null, "(no design: pick one in the Rocket pane later)")];
            // A craft flying under this vessel's name comes first: it's most likely the one already flying it.
            var sameName = _flying.Where(f => f.UsedBy is null && f.VesselName!.Equals(line.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            choices.AddRange(sameName);
            if (written is not null && carried.Contains(written, StringComparer.OrdinalIgnoreCase)) choices.Add(new CraftChoice(written, $"{written}  (from the file)"));
            choices.AddRange(_flying.Except(sameName));
            choices.AddRange(_saveCrafts);
            // The file's own craft (copied in), else the craft in the save at that name: found. A craft of the same
            // name elsewhere in the save is picked but flagged; nothing at all leaves no design, flagged.
            var inSave = written is null || _shipsFolder is null ? null : Path.Combine(_shipsFolder, written.Replace('/', Path.DirectorySeparatorChar));
            var stem = written is null ? null : Path.GetFileNameWithoutExtension(written);
            var found = written is null ? (sameName.Count > 0 ? null : choices[0])
                : choices.FirstOrDefault(c => c.Path == written)
                  ?? choices.FirstOrDefault(c => c.Path is not null && inSave is not null && c.Path.Equals(inSave, StringComparison.OrdinalIgnoreCase));
            var likely = found is null ? choices.FirstOrDefault(c => c.Path is not null && Path.GetFileNameWithoutExtension(c.Path).Equals(stem, StringComparison.OrdinalIgnoreCase)) : null;
            var pick = sameName.FirstOrDefault() ?? found ?? likely ?? choices[0];
            var issue = found is null && sameName.Count == 0;
            line.SetChoices(choices, pick, issue);
        }
    }

    // ---------------- Details ----------------

    public IReadOnlyList<MissionType?> TypeChoices { get; } = [null, .. Enum.GetValues<MissionType>().Cast<MissionType?>()];

    private void RebuildNeeds()
    {
        var mine = _target.Program is { } program ? ProgramDocument.Registry(program, _existing) : [];
        foreach (var m in Missions)
            m.SetNeedsChoices(mine.Select(x => new NeedChoice(x.Id, (x.Info.Number is { Length: > 0 } n ? n + "  " : "") + x.Name, Changed)).ToList());
    }

    // ---------------- Review and result ----------------

    public IReadOnlyList<string> ReviewLines
    {
        get
        {
            var lines = new List<string>
            {
                $"{_package.Missions.Count} mission{(_package.Missions.Count == 1 ? "" : "s")} as Drafts into {(_target.Program?.Name ?? (_target.Report is null ? "no program" : "a new program"))}.",
            };
            foreach (var m in Missions)
            {
                lines.Add($"{m.Name}: {m.Stops.Count(s => s.Fix?.Choice?.Key is not null || s.Fix is null)} stops, {m.Objectives.Count} objectives, " +
                          $"{m.Vessels.Count + m.Unlisted.Count(u => u.IsAdding)} vessel{(m.Vessels.Count + m.Unlisted.Count(u => u.IsAdding) == 1 ? "" : "s")}" +
                          (m.PickedNeeds.Count > 0 ? $", needs {string.Join(", ", m.Needs.Where(n => n.IsChecked).Select(n => n.Text.Trim()))} first" : ""));
                lines.AddRange(m.PlaceFixes.Select(p => $"    {p.Key} → {(p.Choice?.Key is null ? "dropped" : p.Choice.Text)}"));
                lines.AddRange(m.Objectives.Where(o => o.IsIssue).Select(o => $"    “{o.Title}” serves {(o.Choice?.Serves is null ? "nothing in particular" : o.Choice.AddsMilestone ? $"a new milestone “{o.Choice.Serves}”" : o.Choice.Text)}"));
                lines.AddRange(m.Unlisted.Select(v => $"    vessel {v.Tag} " + (v.Choice?.Tag is { } to ? $"steps given to {to}" : $"added as {v.Name}")));
                lines.AddRange(m.Vessels.Where(v => v.IsIssue && v.Choice?.IsFlying != true).Select(v => $"    {v.Tag} {v.Name} design → {(v.Choice?.Path is null ? "none" : v.Choice.Text)}"));
                var linked = m.Vessels.Where(v => v.Choice?.IsFlying == true).ToList();
                lines.AddRange(linked.Select(v => $"    {v.Tag} {v.Name} linked to {v.Choice!.VesselName}, already flying"
                                                  + (v.Choice.UsedBy is { } used ? $" (also linked to {used})" : "")));
                if (linked.Count > 0) lines.Add("    comes in as In flight: tick the stops it has already flown in the Mission pane");
                if (m.Gaps.Length > 0) lines.Add($"    still to fill in later: {m.Gaps}");
            }
            if (_copyCrafts) lines.Add($"{_package.Crafts.Count} craft file{(_package.Crafts.Count == 1 ? "" : "s")} copied into {_saveName}'s Ships folder.");
            return lines;
        }
    }

    /// <summary>The program picked (null: a new one from the file, or none).</summary>
    public MissionProgram? IntoProgram => _target.Program;

    /// <summary>The ships folder to copy craft files into, or null when they aren't copied.</summary>
    public string? CopyCraftsTo => _copyCrafts ? _shipsFolder : null;

    /// <summary>The package as edited, every fix applied, ready to import.</summary>
    public MissionPackage Result()
    {
        var p = _package;
        // Without a program to join, a new one from the file is dropped: the missions come in loose.
        if (_target.Program is null && _target.Report is null && p.Program is not null)
            p = new MissionPackage { Level = p.Level, AppVersion = p.AppVersion, Program = null, Missions = p.Missions, Crafts = p.Crafts };
        foreach (var m in Missions)
        {
            var i = m.Index;
            foreach (var fix in m.PlaceFixes) p = ImportReview.ReplacePlace(p, i, fix.Key, fix.Choice?.Key);
            foreach (var o in m.Objectives)
            {
                p = ImportReview.SetObjectiveTitle(p, i, o.Index, o.Title);
                p = ImportReview.SetServes(p, i, o.Index, o.Choice?.Serves);
                if (o.Choice is { AddsMilestone: true, Serves: { } title }) p = p.WithMilestone(title);
            }
            foreach (var v in m.Unlisted)
                p = v.Choice?.Tag is { } to ? ImportReview.ReassignVessel(p, i, v.Tag, to) : ImportReview.AddVessel(p, i, v.Tag, v.Name);
            foreach (var v in m.Vessels)
            {
                p = ImportReview.RenameVessel(p, i, v.Tag, v.Name);
                p = v.Choice is { VesselId: { } vesselId } craft ? ImportReview.LinkCraft(p, i, v.Tag, vesselId, craft.LaunchUt)
                    : ImportReview.SetDesign(p, i, v.Tag, v.Choice?.Path);
            }
            p = ImportReview.RenameMission(p, i, m.Name);
            p = ImportReview.SetDetails(p, i, m.Type, m.Purpose, m.SuccessCriteria);
            p = ImportReview.SetExistingNeeds(p, i, m.PickedNeeds);
        }
        return p;
    }

    // ---------------- Rows ----------------

    public sealed record Target(MissionProgram? Program, string Text, ProgramReport? Report)
    {
        public override string ToString() => Text;
    }

    public sealed record PlaceOption(string? Key, string Text)
    {
        public override string ToString() => Key is null ? Text : $"{Text}  ({Key})";
    }

    public sealed record ServesOption(string? Serves, string Text, bool AddsMilestone)
    {
        public override string ToString() => Text;
    }

    public sealed record VesselOption(string? Tag, string Text)
    {
        public override string ToString() => Text;
    }

    /// <summary>A design: a craft file (<see cref="Path"/>), a craft flying in the save (<see cref="VesselId"/>), or none.</summary>
    public sealed record CraftChoice(string? Path, string Text)
    {
        public string? VesselId { get; init; }
        public string? VesselName { get; init; }
        public double LaunchUt { get; init; }
        public string? UsedBy { get; init; }
        public bool IsFlying => VesselId is not null;
        public override string ToString() => Text;
    }

    private static string Where(CraftNow? now) => now is null ? "" : now.Landed ? $", landed on {now.BodyName}"
        : now.ClosedOrbit ? $", orbiting {now.BodyName}" : $", passing {now.BodyName}";

    /// <summary>A row with one choice picked from a list; the page counts update as it changes.</summary>
    public abstract class ChoiceRow<T>(Action changed, T? choice) : ObservableObject
    {
        private T? _choice = choice;
        public T? Choice { get => _choice; set { if (SetProperty(ref _choice, value)) { OnChoice(); changed(); } } }
        protected virtual void OnChoice() { }
        protected void Changed() => changed();
    }

    /// <summary>A mission in the file: its name and details, and what each page lists of it.</summary>
    public sealed class MissionGroup : ObservableObject
    {
        private readonly Action _changed;
        private string _name;
        private MissionType? _type;
        private string _purpose;
        private string _successCriteria;

        public MissionGroup(int index, string label, PackageMission m, Action changed)
        {
            Index = index;
            Label = label;
            _changed = changed;
            _name = m.Name;
            _type = m.Report.Type;
            _purpose = m.Report.Purpose ?? "";
            _successCriteria = m.Report.SuccessCriteria ?? "";
            HasNoRoute = m.Definition is null;
            Risks = m.Report.Risks.Select(r => r.Dependency is { Length: > 0 } dep ? $"{r.Risk}  (depends on: {dep})" : r.Risk).ToList();
        }

        public int Index { get; }

        /// <summary>"DAWN III  Gateway", as in the file.</summary>
        public string Label { get; }

        public bool HasNoRoute { get; }
        public ObservableCollection<StopLine> Stops { get; } = [];
        public IReadOnlyList<PlaceRow> PlaceFixes { get; internal set; } = [];
        public ObservableCollection<ObjectiveLine> Objectives { get; } = [];
        public bool HasNoObjectives => Objectives.Count == 0;
        public ObservableCollection<VesselLine> Vessels { get; } = [];
        public ObservableCollection<VesselRow> Unlisted { get; } = [];
        public IReadOnlyList<string> Risks { get; }
        public bool HasRisks => Risks.Count > 0;

        public string RouteNote => HasNoRoute ? "No route in the file: it starts as Kerbin surface › low Kerbin orbit, to plan in Mission Planning." : "";

        public string Name { get => _name; set { if (SetProperty(ref _name, value ?? "")) _changed(); } }
        public MissionType? Type { get => _type; set { if (SetProperty(ref _type, value)) Refresh(); } }
        public string Purpose { get => _purpose; set { if (SetProperty(ref _purpose, value ?? "")) Refresh(); } }
        public string SuccessCriteria { get => _successCriteria; set => SetProperty(ref _successCriteria, value ?? ""); }

        /// <summary>"type, purpose": what's still missing ("" when complete).</summary>
        public string Gaps => string.Join(", ", new[]
        {
            _type is null ? "type" : null, string.IsNullOrWhiteSpace(_purpose) ? "purpose" : null,
            HasNoObjectives ? "objectives" : null, HasNoRoute ? "route" : null,
        }.OfType<string>());

        public IReadOnlyList<NeedChoice> Needs { get; private set; } = [];
        public bool HasNeedsChoices => Needs.Count > 0;
        public IReadOnlyList<long> PickedNeeds => Needs.Where(n => n.IsChecked).Select(n => n.Id).ToList();

        internal void SetNeedsChoices(IReadOnlyList<NeedChoice> needs)
        {
            Needs = needs;
            OnPropertyChanged(nameof(Needs));
            OnPropertyChanged(nameof(HasNeedsChoices));
        }

        private void Refresh()
        {
            OnPropertyChanged(nameof(Gaps));
            _changed();
        }
    }

    /// <summary>A stop on a mission's route: where (or ⚠ the unknown key with its fix), its note, and what happens there.</summary>
    public sealed record StopLine(int Index, string Key, string Place, string? Note, string? FlownBy, IReadOnlyList<string> Events, PlaceRow? Fix)
    {
        public string Number => Index == 0 ? "Start" : Index.ToString();
        public bool IsUnknown => Fix is not null;
        public bool IsKnown => Fix is null;
        public bool HasNote => !string.IsNullOrWhiteSpace(Note);
        public bool HasEvents => Events.Count > 0;
        public string Details => string.Join("  ·  ", new[] { FlownBy, HasNote ? Note : null }.OfType<string>());
    }

    public sealed class PlaceRow(PlaceIssue issue, IReadOnlyList<PlaceOption> options, Action changed) : ChoiceRow<PlaceOption>(changed, options[0])
    {
        public PlaceIssue Issue { get; } = issue;
        public string Key => Issue.Key;
        public IReadOnlyList<PlaceOption> Options { get; } = options;
    }

    /// <summary>An objective: its title (editable) and what it serves in the program picked, ⚠ when as written it serves nothing there.</summary>
    public sealed class ObjectiveLine : ChoiceRow<ServesOption>
    {
        private string _title;
        private IReadOnlyList<ServesOption> _options = [];
        private bool _isIssue;

        public ObjectiveLine(int index, MissionObjective objective, Action changed) : base(changed, null)
        {
            Index = index;
            _title = objective.Title;
            Written = objective.Serves;
        }

        public int Index { get; }
        public string? Written { get; }
        public string Title { get => _title; set => SetProperty(ref _title, value ?? ""); }
        public IReadOnlyList<ServesOption> Options => _options;
        public bool IsIssue => _isIssue;
        public string WrittenText => _isIssue ? $"⚠ written as “{Written}”, which the program doesn't have" : "";

        internal void Relink(IReadOnlyList<ServesOption> options, ServesOption pick, bool isIssue)
        {
            _options = options;
            _isIssue = isIssue;
            OnPropertyChanged(nameof(Options));
            OnPropertyChanged(nameof(IsIssue));
            OnPropertyChanged(nameof(WrittenText));
            Choice = pick;
        }
    }

    /// <summary>A vessel the mission lists: its name (editable) and design, ⚠ when the craft file it names isn't to be found.</summary>
    public sealed class VesselLine : ChoiceRow<CraftChoice>
    {
        private string _name;
        private IReadOnlyList<CraftChoice> _choices = [];
        private bool _isIssue;

        public VesselLine(MissionVessel vessel, Action changed) : base(changed, null)
        {
            Tag = vessel.Tag;
            _name = vessel.Name;
            Written = vessel.DesignPath;
            JoinsAt = vessel.JoinsAtStop is { } at ? $"joins at stop {at}" : null;
        }

        public string Tag { get; }
        public string? Written { get; }
        public string? JoinsAt { get; }
        public string Name { get => _name; set => SetProperty(ref _name, value ?? ""); }
        public IReadOnlyList<CraftChoice> Choices => _choices;

        /// <summary>The design named can't be found and nothing has been picked for it yet.</summary>
        public bool IsIssue => _isIssue && Choice?.Path is null && Choice?.VesselId is null;

        protected override void OnChoice()
        {
            OnPropertyChanged(nameof(DesignText));
            OnPropertyChanged(nameof(IsIssue));
        }

        public string DesignText => Choice?.IsFlying == true ? $"linked to {Choice.VesselName}, already flying: the mission comes in as In flight"
            : Written is null ? "no design named in the file" + (JoinsAt is { } j ? $"  ·  {j}" : "")
            : (IsIssue ? $"⚠ names “{Written}”, which isn't in the save or the file: pick the craft meant" : $"the file names “{Written}”") + (JoinsAt is { } j2 ? $"  ·  {j2}" : "");

        internal void SetChoices(IReadOnlyList<CraftChoice> choices, CraftChoice pick, bool isIssue)
        {
            var keep = Choice?.VesselId is { } id ? choices.FirstOrDefault(c => c.VesselId == id)
                : Choice?.Path is { } path ? choices.FirstOrDefault(c => c.Path == path) : null;
            _choices = choices;
            _isIssue = isIssue;
            OnPropertyChanged(nameof(Choices));
            OnPropertyChanged(nameof(IsIssue));
            OnPropertyChanged(nameof(DesignText));
            Choice = keep ?? pick;
        }
    }

    /// <summary>⚠ A tag steps name that the mission doesn't list: added under a name, or its steps given to another vessel.</summary>
    public sealed class VesselRow : ChoiceRow<VesselOption>
    {
        private string _name;

        public VesselRow(VesselIssue issue, IReadOnlyList<VesselOption> options, Action changed) : base(changed, options[0])
        {
            Issue = issue;
            Options = options;
            _name = "Vessel " + issue.Tag;
        }

        public VesselIssue Issue { get; }
        public string Tag => Issue.Tag;
        public IReadOnlyList<VesselOption> Options { get; }
        public string Name { get => _name; set => SetProperty(ref _name, value ?? ""); }
        public bool IsAdding => Choice?.Tag is null;
        protected override void OnChoice() => OnPropertyChanged(nameof(IsAdding));
    }

    public sealed class NeedChoice(long id, string text, Action changed) : ObservableObject
    {
        private bool _isChecked;
        public long Id { get; } = id;
        public string Text { get; } = text;
        public bool IsChecked { get => _isChecked; set { if (SetProperty(ref _isChecked, value)) changed(); } }
    }
}
