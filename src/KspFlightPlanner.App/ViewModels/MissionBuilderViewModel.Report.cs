using System.Windows.Media;
using System.Collections.ObjectModel;
using KspFlightPlanner.Core;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>An objective on the Mission report: what it is, what it serves in the program, and whether it's done.</summary>
public sealed class ReportObjectiveRow(Action changed, IReadOnlyList<string> serves) : ObservableObject
{
    private string _title = "";
    private string _serves = MissionWizardViewModel.NoServes;
    private bool _done;

    public string Title { get => _title; set { if (SetProperty(ref _title, value ?? "")) changed(); } }
    public string Serves { get => _serves; set { if (SetProperty(ref _serves, value ?? MissionWizardViewModel.NoServes)) changed(); } }
    public bool Done { get => _done; set { if (SetProperty(ref _done, value)) changed(); } }
    public IReadOnlyList<string> ServesChoices { get; } = serves;

    internal void Load(MissionObjective o)
    {
        _title = o.Title;
        _serves = o.Serves ?? MissionWizardViewModel.NoServes;
        _done = o.Done;
    }

    internal MissionObjective? ToObjective() =>
        _title.Trim().Length == 0 ? null : new(_title.Trim(), _serves == MissionWizardViewModel.NoServes ? null : _serves, _done);
}

/// <summary>A risk on the Mission report and what it depends on.</summary>
public sealed class ReportRiskRow(Action changed) : ObservableObject
{
    private string _risk = "";
    private string _dependency = "";

    public string Risk { get => _risk; set { if (SetProperty(ref _risk, value ?? "")) changed(); } }
    public string Dependency { get => _dependency; set { if (SetProperty(ref _dependency, value ?? "")) changed(); } }

    internal void Load(ProgramRisk r)
    {
        _risk = r.Risk;
        _dependency = r.Dependency ?? "";
    }

    internal ProgramRisk? ToRisk() =>
        _risk.Trim().Length == 0 ? null : new(_risk.Trim(), string.IsNullOrWhiteSpace(_dependency) ? null : _dependency.Trim());
}

/// <summary>A stop on the Mission report's route: its place and whether it's been flown.</summary>
public sealed record ReportStopRow(int Number, string Place, bool Done, string DoneText);

/// <summary>
/// The open mission as a report (docs/PROGRAMS-AND-MISSIONS.md, "Report pages"): its header, the written sections
/// (purpose, objectives, success criteria, risks, outcome) edited in place, and where it stands now. Edits are part of
/// the open mission: saved with it (on their own once the mission has been saved), like a route change.
/// </summary>
public sealed partial class MissionBuilderViewModel
{
    private bool _loadingReport;

    public ObservableCollection<ReportObjectiveRow> ReportObjectives { get; } = [];
    public ObservableCollection<ReportRiskRow> ReportRisks { get; } = [];

    public RelayCommand AddReportObjectiveCommand => new(() => ReportObjectives.Add(NewObjectiveRow()));
    public RelayCommand<ReportObjectiveRow> RemoveReportObjectiveCommand => new(r => { if (r is not null && ReportObjectives.Remove(r)) ReportEdited(); });
    public RelayCommand AddReportRiskCommand => new(() => ReportRisks.Add(new ReportRiskRow(ReportEdited)));
    public RelayCommand<ReportRiskRow> RemoveReportRiskCommand => new(r => { if (r is not null && ReportRisks.Remove(r)) ReportEdited(); });

    public IReadOnlyList<MissionType> ReportTypes { get; } = Enum.GetValues<MissionType>();

    /// <summary>Pick or type: how it went.</summary>
    public IReadOnlyList<string> OutcomeChoices { get; } = ["Success", "Partial success", "Failure", "Lost"];

    public MissionType ReportType
    {
        get => _info.Report.Type ?? MissionType.Other;
        set
        {
            if (_info.Report.Type == value) return;
            _info = _info with { Report = _info.Report with { Type = value } };
            ReportChanged();
        }
    }

    public string ReportPurpose
    {
        get => _info.Report.Purpose ?? "";
        set => SetReport(r => r with { Purpose = Text(value) }, r => r.Purpose, value);
    }

    public string ReportSuccessCriteria
    {
        get => _info.Report.SuccessCriteria ?? "";
        set => SetReport(r => r with { SuccessCriteria = Text(value) }, r => r.SuccessCriteria, value);
    }

    public string ReportOutcomeSummary
    {
        get => _info.Report.OutcomeSummary ?? "";
        set => SetReport(r => r with { OutcomeSummary = Text(value) }, r => r.OutcomeSummary, value);
    }

    private void SetReport(Func<MissionReport, MissionReport> with, Func<MissionReport, string?> get, string? value)
    {
        if (get(_info.Report) == Text(value)) return;
        _info = _info with { Report = with(_info.Report) };
        ReportChanged();
    }

    private static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------------- Header ----------------

    /// <summary>"FROST-01  Eeloo Pathfinder"</summary>
    public string ReportTitle => (_info.Number is { } n ? n + "  " : "") + MissionName;

    /// <summary>"Duna Advancement and Worlds Network · Orbiter · In flight"</summary>
    public string ReportSubtitle
    {
        get
        {
            var parts = new List<string>();
            if (SelectedProgram?.Program is { } p) parts.Add(p.Name);
            parts.Add(ProgramWizardViewModel.Words((_info.Report.Type ?? MissionType.Other).ToString()));
            parts.Add(MissionStateChoice.TextOf(_info.State));
            if (_info.IsRecord) parts.Add("record");
            return string.Join("  ·  ", parts);
        }
    }

    /// <summary>"Launched Year 1, Day 223 · T+22d 3h" / "Year 1, Day 223 – Year 2, Day 5"; empty before it starts.</summary>
    public string ReportDates
    {
        get
        {
            if (_info.StartedUt is not { } start) return "Not launched yet";
            if (_info.FinishedUt is { } end) return $"{Calendar.FormatDate(start)} – {Calendar.FormatDate(end)} ({Calendar.FormatDuration(Math.Max(0, end - start))})";
            var met = _sync?.Now is { } now && now > start ? $"  ·  T+{Calendar.FormatDuration(now - start)}" : "";
            return $"Launched {Calendar.FormatDate(start)}{met}";
        }
    }

    /// <summary>"2 of 4 stops flown"</summary>
    public string ReportProgress
    {
        get
        {
            var stops = Math.Max(0, Stops.Count - 1);
            var done = Stops.Skip(1).Count(s => s.IsDone);
            return stops == 0 ? "No route yet" : $"{done} of {stops} stop{(stops == 1 ? "" : "s")} flown";
        }
    }

    /// <summary>The route as the report shows it: each stop and whether it's flown.</summary>
    public IReadOnlyList<ReportStopRow> ReportStops =>
        Stops.Select((s, i) => new ReportStopRow(i + 1, _map is not null && _map.TryGet(s.NodeKey, out var node) ? node.DisplayName : s.NodeKey,
            i > 0 && s.IsDone, i == 0 ? "start" : s.IsDone ? s.DoneText : "")).ToList();

    public bool HasObjectives => ReportObjectives.Count > 0;
    public bool HasRisks => ReportRisks.Count > 0;

    /// <summary>"3 of 5 done"</summary>
    public string ObjectivesText
    {
        get
        {
            var all = ReportObjectives.Count(o => o.Title.Trim().Length > 0);
            return all == 0 ? "None yet" : $"{ReportObjectives.Count(o => o.Done && o.Title.Trim().Length > 0)} of {all} done";
        }
    }

    // ---------------- Loading and editing ----------------

    /// <summary>What an objective can serve: "—", the program's objectives (OBJ-01 …) and milestones.</summary>
    private IReadOnlyList<string> ServesChoices()
    {
        var list = new List<string> { MissionWizardViewModel.NoServes };
        if (SelectedProgram?.Program?.Report is { } report)
        {
            list.AddRange(report.Objectives.Select((o, i) => $"OBJ-{i + 1:00} {o.Title}"));
            list.AddRange(report.Milestones.Select(m => m.Title));
        }
        return list;
    }

    private ReportObjectiveRow NewObjectiveRow() => new(ReportEdited, ServesChoices());

    /// <summary>Called on loading a mission (and when its program changes): the report's rows from the mission.</summary>
    private void LoadReport()
    {
        _loadingReport = true;
        ReportObjectives.Clear();
        foreach (var o in _info.Report.Objectives)
        {
            var row = NewObjectiveRow();
            row.Load(o);
            // A milestone or objective the program no longer has still shows as what it serves.
            if (!row.ServesChoices.Contains(row.Serves)) row = Reload(row, o);
            ReportObjectives.Add(row);
        }
        ReportRisks.Clear();
        foreach (var r in _info.Report.Risks)
        {
            var row = new ReportRiskRow(ReportEdited);
            row.Load(r);
            ReportRisks.Add(row);
        }
        _loadingReport = false;
        ReportChanged(dirty: false);
    }

    private ReportObjectiveRow Reload(ReportObjectiveRow row, MissionObjective o)
    {
        var fixedRow = new ReportObjectiveRow(ReportEdited, [.. ServesChoices(), o.Serves!]);
        fixedRow.Load(o);
        return fixedRow;
    }

    /// <summary>A row was edited, added or removed: the report follows.</summary>
    private void ReportEdited()
    {
        if (_loadingReport) return;
        _info = _info with
        {
            Report = _info.Report with
            {
                Objectives = ReportObjectives.Select(o => o.ToObjective()).OfType<MissionObjective>().ToList(),
                Risks = ReportRisks.Select(r => r.ToRisk()).OfType<ProgramRisk>().ToList(),
            },
        };
        ReportChanged();
    }

    private void ReportChanged(bool dirty = true)
    {
        foreach (var name in new[] { nameof(ReportType), nameof(ReportPurpose), nameof(ReportSuccessCriteria), nameof(ReportOutcomeSummary),
                     nameof(ReportTitle), nameof(ReportSubtitle), nameof(HasObjectives), nameof(HasRisks), nameof(ObjectivesText) })
            OnPropertyChanged(name);
        if (dirty) UpdateDirty();
    }

    /// <summary>The header and route lines follow the mission (stops ticked, renamed, state changed, game time moved on).</summary>
    private void RefreshReportHeader()
    {
        foreach (var name in new[] { nameof(ReportTitle), nameof(ReportSubtitle), nameof(ReportDates), nameof(ReportProgress), nameof(ReportStops) })
            OnPropertyChanged(name);
    }

    // ---------------- The mission's patch ----------------

    private byte[]? _flagPng;
    private ImageSource? _flagImage;
    private bool _flagWaiting; // picked on a mission not saved yet: stored with its first save

    public ImageSource? FlagImage => _flagImage;
    public bool HasFlag => _flagPng is not null;
    public byte[]? FlagPng => _flagPng;
    public string? KspInstallPath => _sync?.InstallPath;

    /// <summary>The mission's number (JE III), else its name.</summary>
    public string FlagFileName => _info.Number is { Length: > 0 } number ? number : DisplayName;

    /// <summary>A saved mission's patch is stored at once; an unsaved one's with its first save.</summary>
    public void SetFlag(byte[]? png)
    {
        _flagPng = png;
        _flagImage = Services.FlagImage.ToImage(png);
        if (_missionId is { } id && _missions is not null) _missions.SetMissionFlag(id, png);
        else _flagWaiting = true;
        OnPropertyChanged(nameof(FlagImage));
        OnPropertyChanged(nameof(HasFlag));
    }

    private void LoadFlag()
    {
        _flagWaiting = false;
        _flagPng = _missionId is { } id ? _missions?.GetMissionFlag(id) : null;
        _flagImage = Services.FlagImage.ToImage(_flagPng);
        OnPropertyChanged(nameof(FlagImage));
        OnPropertyChanged(nameof(HasFlag));
    }
}
