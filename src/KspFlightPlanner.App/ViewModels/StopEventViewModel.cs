using KspFlightPlanner.Core;

namespace KspFlightPlanner.App.ViewModels;

/// <summary>
/// A release, docking or task at a stop, on the Mission pane: which vessel, with which other, a note, and a done tick.
/// </summary>
public sealed class StopEventViewModel : ObservableObject
{
    private readonly StopViewModel _stop;
    private string _vessel;
    private string? _other;
    private string _note;
    private StepDone? _done;

    public StopEventViewModel(StopEvent e, StopViewModel stop)
    {
        Kind = e.Kind;
        _vessel = e.Vessel;
        _other = e.Other;
        _note = e.Note ?? "";
        _done = e.Done;
        _stop = stop;
    }

    public StopEventKind Kind { get; }

    /// <summary>"Release", "Dock", "Task": what the row is.</summary>
    public string KindText => Kind switch { StopEventKind.Release => "Release", StopEventKind.Dock => "Dock", _ => "Task" };

    /// <summary>"from", "with", "by": the word between the two vessel pickers (a task names one vessel).</summary>
    public string Joiner => Kind switch { StopEventKind.Release => "from", StopEventKind.Dock => "with", _ => "" };

    public bool HasOther => Kind != StopEventKind.Task;
    public bool IsTask => Kind == StopEventKind.Task;

    public IReadOnlyList<string> VesselTags => _stop.VesselTags;

    public string Vessel
    {
        get => _vessel;
        set
        {
            if (value is null || !SetProperty(ref _vessel, value)) return;
            _stop.EventsChanged();
        }
    }

    public string? Other
    {
        get => _other;
        set
        {
            if (!SetProperty(ref _other, value)) return;
            _stop.EventsChanged();
        }
    }

    /// <summary>A task's what ("EVA: fix the antenna"); a release or docking's remark.</summary>
    public string Note
    {
        get => _note;
        set
        {
            if (!SetProperty(ref _note, value ?? "")) return;
            _stop.EventsChanged();
        }
    }

    public StepDone? Done
    {
        get => _done;
        internal set
        {
            if (!SetProperty(ref _done, value)) return;
            OnPropertyChanged(nameof(IsDone));
            OnPropertyChanged(nameof(DoneText));
            _stop.EventsChanged();
        }
    }

    public bool IsDone
    {
        get => _done is not null;
        set { if (value != IsDone) Done = value ? _stop.MarkNow() : null; }
    }

    public string DoneText => _done is not { } done ? ""
        : (done.How == DoneHow.Flown ? "flown" : "marked by you") + (done.Ut is { } ut ? ", " + GameCalendar.Kerbin.FormatDay(ut) : "");

    /// <summary>The tags changed (a vessel added, removed or renamed): the pickers follow.</summary>
    internal void TagsChanged()
    {
        OnPropertyChanged(nameof(VesselTags));
        OnPropertyChanged(nameof(Vessel));
        OnPropertyChanged(nameof(Other));
    }

    public StopEvent ToDefinition() =>
        new(Kind, _vessel, HasOther ? _other : null, string.IsNullOrWhiteSpace(_note) ? null : _note.Trim()) { Done = _done };
}
