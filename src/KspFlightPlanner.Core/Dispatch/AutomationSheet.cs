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
    /// <summary>Lines: CARGO, the cargo tanks' part ids (persistent, comma-separated), when there are any; then for each automation AUTO, id, name, repeats (1/0), asks before trips (1/0), then its steps: STEP, job, craft id, craft name, place id, place name, settings ("key=value;key=value"), and when it's done ("", "if=kind:value", "same" or "else"); after a step, OR, kind:value for each more its If holds by (a line of its own, so an add-on that doesn't know it says so).</summary>
    public static AutomationSheet Of(IEnumerable<Automation> automations, IEnumerable<string>? cargoTanks = null)
    {
        var lines = new List<string>();
        if (cargoTanks?.Distinct().Order(StringComparer.Ordinal).ToList() is { Count: > 0 } cargo) lines.Add("CARGO\t" + string.Join(',', cargo));
        foreach (var a in automations.OrderBy(a => a.Id))
        {
            lines.Add(string.Join('\t', "AUTO", a.Id.ToString(CultureInfo.InvariantCulture), JobSheet.Clean(a.Name), a.Repeats ? "1" : "0", a.AskBeforeTrips ? "1" : "0"));
            lines.AddRange(a.Steps.SelectMany(s => (string[])[string.Join('\t', "STEP", JobSheet.Clean(s.JobId), JobSheet.Clean(s.CraftId), JobSheet.Clean(s.CraftName),
                JobSheet.Clean(s.PlaceId), JobSheet.Clean(s.PlaceName),
                string.Join(';', s.Settings.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => JobSheet.Setting(x.Key) + "=" + JobSheet.Setting(x.Value))),
                When(StepIf.Of(s))), .. StepIf.Of(s).Any.Skip(1).Select(o => "OR\t" + Test(o))]));
        }
        return new AutomationSheet(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))))[..16], lines);
    }

    private static string When(StepIf s) => s.When == StepIf.If ? "if=" + Test(s) : s.When;

    private static string Test(StepIf s) => $"{JobSheet.Setting(s.Kind)}:{s.Value.ToString("0.###", CultureInfo.InvariantCulture)}";
}

/// <summary>The settings a step can have, by key; the add-on reads them as they are.</summary>
public static class StepSettings
{
    /// <summary>Refuel: which way the fuel goes, to the ship (<see cref="ToShip"/>) or to the station or base (<see cref="ToPlace"/>).</summary>
    public const string To = "to", ToShip = "ship", ToPlace = "place";

    /// <summary>Land at: the number of the pad; left out for any free one.</summary>
    public const string Pad = "pad";

    /// <summary>Any step: what the player wants to be told when it stops, in place of the Job's own alert.</summary>
    public const string Alert = "alert";

    /// <summary>Refuel to the station: the Δv (m/s) and monopropellant (units) the craft keeps.</summary>
    public const string KeepDv = "keepDv", KeepMono = "keepMono";

    /// <summary>Refuel to the ship: the monopropellant (units) it must have before it's done.</summary>
    public const string NeedMono = "needMono";

    /// <summary>Refuel: which fuels ("lf,ox,mono") and which of the ship's tanks (<see cref="FuelPick"/>); left out for all of them.</summary>
    public const string Fuels = "fuels", Tanks = "tanks";

    /// <summary>Refuel to the station: <see cref="GoOn"/> when a full station ends the step; left out, it waits for room.</summary>
    public const string IfFull = "ifFull", GoOn = "go-on";
}
