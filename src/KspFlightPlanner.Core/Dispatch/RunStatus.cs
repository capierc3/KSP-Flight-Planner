using System.Globalization;

namespace KspFlightPlanner.Core.Dispatch;

/// <summary>What the add-on says a step is doing (its RunLogic.StepState).</summary>
public enum RunStep { Paused, Working, NeedsPlan, NeedsYou, Blocked, Done }

/// <summary>Something in an automation's way: what's wrong, what fixes it, and since when (game time). Level: "Note", "Warning" or "Blocked".</summary>
public sealed record RunAlertInfo(string Key, string Level, double SinceUt, string Text, string Fix);

/// <summary>
/// When a step should begin and be over (game time), and how long it takes from now, or from when it begins (s); null where it
/// can't be said. <paramref name="Note"/>: what that goes by.
/// </summary>
public sealed record RunTime(double? StartUt, double? EndUt, double? TakesS, string Note);

/// <summary>How an automation is going in the game (PlannerDispatcher.Status). <paramref name="Step"/> counts from 0.</summary>
public sealed record RunStatus(long AutomationId, bool Running, bool PausesAfterStep, int Step, double StepUt, int Trips, RunStep State, string Text, IReadOnlyList<RunAlertInfo> Alerts)
{
    /// <summary>Each step's times, by step; empty while it's paused or the add-on can't say.</summary>
    public IReadOnlyDictionary<int, RunTime> Times { get; init; } = new Dictionary<int, RunTime>();

    public static IReadOnlyList<RunStatus> Parse(IEnumerable<string> lines)
    {
        var list = new List<RunStatus>();
        var alerts = new Dictionary<long, List<RunAlertInfo>>();
        var times = new Dictionary<long, Dictionary<int, RunTime>>();
        var c = CultureInfo.InvariantCulture;
        foreach (var f in lines.Select(l => l.Split('\t')))
        {
            if (f.Length < 7 || !long.TryParse(f[1], NumberStyles.Integer, c, out var id)) continue;
            if (f[0] == "RUN" && f.Length >= 9 && int.TryParse(f[4], NumberStyles.Integer, c, out var step) && double.TryParse(f[5], NumberStyles.Float, c, out var began)
                && int.TryParse(f[6], NumberStyles.Integer, c, out var trips))
                list.Add(new RunStatus(id, f[2] == "1", f[3] == "1", step, began, trips, Enum.TryParse<RunStep>(f[7], out var state) ? state : RunStep.Working, f[8], alerts[id] = []) { Times = times[id] = [] });
            else if (f[0] == "TIME" && times.TryGetValue(id, out var at) && int.TryParse(f[2], NumberStyles.Integer, c, out var i))
                at[i] = new RunTime(Known(f[3]), Known(f[4]), Known(f[5]), f[6]);
            else if (f[0] == "ALERT" && alerts.TryGetValue(id, out var of) && double.TryParse(f[4], NumberStyles.Float, c, out var since))
                of.Add(new RunAlertInfo(f[2], f[3], since, f[5], f[6]));
        }
        return list;
        double? Known(string s) => double.TryParse(s, NumberStyles.Float, c, out var x) ? x : null;
    }
}
