using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace KspFlightPlanner.Core.Dispatch;

/// <summary>
/// The automations as the add-on takes them (kRPC "PlannerDispatcher".SetAutomations): tab-separated lines, read there by
/// <c>AutoBook</c>, and a stamp telling whether the game's copy is this one. docs/DISPATCHER.md "The game gets a copy".
/// </summary>
public sealed record AutomationSheet(string Stamp, IReadOnlyList<string> Lines)
{
    /// <summary>Lines: AUTO, id, name, repeats (1/0), asks before trips (1/0), then its steps: STEP, job, craft id, craft name, place id, place name, settings ("key=value;key=value").</summary>
    public static AutomationSheet Of(IEnumerable<Automation> automations)
    {
        var lines = new List<string>();
        foreach (var a in automations.OrderBy(a => a.Id))
        {
            lines.Add(string.Join('\t', "AUTO", a.Id.ToString(CultureInfo.InvariantCulture), JobSheet.Clean(a.Name), a.Repeats ? "1" : "0", a.AskBeforeTrips ? "1" : "0"));
            lines.AddRange(a.Steps.Select(s => string.Join('\t', "STEP", JobSheet.Clean(s.JobId), JobSheet.Clean(s.CraftId), JobSheet.Clean(s.CraftName),
                JobSheet.Clean(s.PlaceId), JobSheet.Clean(s.PlaceName),
                string.Join(';', s.Settings.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => JobSheet.Setting(x.Key) + "=" + JobSheet.Setting(x.Value))))));
        }
        return new AutomationSheet(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))))[..16], lines);
    }
}

/// <summary>The settings a step can have, by key: the add-on's <c>StepKeys</c> are the same.</summary>
public static class StepSettings
{
    /// <summary>Unload: the Δv (m/s) and monopropellant (units) the craft keeps.</summary>
    public const string KeepDv = "keepDv", KeepMono = "keepMono";

    /// <summary>Fill: the monopropellant (units) it must have before it's done.</summary>
    public const string NeedMono = "needMono";
}

/// <summary>Ready-made automations.</summary>
public static class AutomationTemplates
{
    /// <summary>
    /// A tanker hauling a base's fuel to a station and back, over and over: fill on the base's pad, fly up and dock, unload
    /// down to what it keeps, fly back and land on a free pad. Ids are KSP persistent ids: the craft's is one of its own
    /// parts, which stays the same through docking.
    /// </summary>
    public static Automation FuelRun(string name, string craftPartId, string craftName, string baseId, string baseName, string stationId, string stationName,
        double keepDv, double keepMono, bool askBeforeTrips)
    {
        string N(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
        AutomationStep Step(string job, bool atBase, params (string Key, string Value)[] settings) =>
            new(job, craftPartId, craftName, atBase ? baseId : stationId, atBase ? baseName : stationName, settings.ToDictionary(s => s.Key, s => s.Value), []);
        return new Automation(0, name, true, askBeforeTrips,
        [
            Step(BuiltInJobs.Fill, true, (StepSettings.NeedMono, N(keepMono))),
            Step(BuiltInJobs.Dock, false),
            Step(BuiltInJobs.Unload, false, (StepSettings.KeepDv, N(keepDv)), (StepSettings.KeepMono, N(keepMono))),
            Step(BuiltInJobs.Land, true),
        ]);
    }
}
