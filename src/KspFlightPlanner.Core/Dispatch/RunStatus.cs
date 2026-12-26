using System.Globalization;

namespace KspFlightPlanner.Core.Dispatch;

/// <summary>What the add-on says a step is doing (its RunLogic.StepState).</summary>
public enum RunStep { Paused, Working, NeedsPlan, NeedsYou, Blocked, Done }

/// <summary>Something in an automation's way: what's wrong, what fixes it, and since when (game time). Level: "Note", "Warning" or "Blocked".</summary>
public sealed record RunAlertInfo(string Key, string Level, double SinceUt, string Text, string Fix);

/// <summary>How an automation is going in the game (PlannerDispatcher.Status). <paramref name="Step"/> counts from 0.</summary>
public sealed record RunStatus(long AutomationId, bool Running, bool PausesAfterStep, int Step, double StepUt, int Trips, RunStep State, string Text, IReadOnlyList<RunAlertInfo> Alerts)
{
    public static IReadOnlyList<RunStatus> Parse(IEnumerable<string> lines)
    {
        var list = new List<RunStatus>();
        var alerts = new Dictionary<long, List<RunAlertInfo>>();
        var c = CultureInfo.InvariantCulture;
        foreach (var f in lines.Select(l => l.Split('\t')))
        {
            if (f.Length < 7 || !long.TryParse(f[1], NumberStyles.Integer, c, out var id)) continue;
            if (f[0] == "RUN" && f.Length >= 9 && int.TryParse(f[4], NumberStyles.Integer, c, out var step) && double.TryParse(f[5], NumberStyles.Float, c, out var began)
                && int.TryParse(f[6], NumberStyles.Integer, c, out var trips))
                list.Add(new RunStatus(id, f[2] == "1", f[3] == "1", step, began, trips, Enum.TryParse<RunStep>(f[7], out var state) ? state : RunStep.Working, f[8], alerts[id] = []));
            else if (f[0] == "ALERT" && alerts.TryGetValue(id, out var of) && double.TryParse(f[4], NumberStyles.Float, c, out var since))
                of.Add(new RunAlertInfo(f[2], f[3], since, f[5], f[6]));
        }
        return list;
    }
}
