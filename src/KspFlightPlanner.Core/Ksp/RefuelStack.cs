using System.Globalization;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>Held and room (units) for the three fuels the Refueler moves.</summary>
public sealed record FuelLevels(double LiquidFuel, double LiquidFuelMax, double Oxidizer, double OxidizerMax, double Mono, double MonoMax)
{
    public static readonly FuelLevels None = new(0, 0, 0, 0, 0, 0);
}

/// <summary>One vessel of a docked stack as the Refueler sees it.</summary>
/// <param name="IsStation">One of the station's tanks (fuel moves to and from these), else a craft of its own.</param>
/// <param name="Mark">The player's say in the game: true station, false craft, null the rule.</param>
/// <param name="PumpKgS">The pump's flow through the port it docked by (kg/s).</param>
public sealed record RefuelPiece(string Name, string Type, bool IsStation, bool? Mark, double DeltaV, double PumpKgS, string Through, FuelLevels Fuel)
{
    /// <summary>The landing pad it's standing on (docs/LANDING-PAD.md "The fuel line"); null when it's docked or part of the stack.</summary>
    public int? PadNumber { get; init; }
}

/// <summary>A fill or unload under way.</summary>
public sealed record RefuelJob(string Craft, bool Unload, double KeepDv, double KgLeft, double PumpKgS)
{
    /// <summary>Unloading: monopropellant left in the craft for its RCS (units).</summary>
    public double KeepMono { get; init; }

    /// <summary>What a landing pad's fuel line is doing ("taking what the base makes"); "" for a plain pump.</summary>
    public string Doing { get; init; } = "";

    /// <summary>Game seconds left at the pump's rate; null if it isn't pumping.</summary>
    public double? SecondsLeft => PumpKgS > 0 ? KgLeft / PumpKgS : null;
}

/// <summary>
/// A docked stack's fuel as the planner's add-on reports it (kRPC "PlannerRefueler".Stack): every piece, the station's
/// tanks together, and the job running, or how the last one ended. docs/VESSELS.md "Refuelling from the app".
/// </summary>
public sealed record RefuelStack(string Name, IReadOnlyList<RefuelPiece> Pieces, FuelLevels Station, RefuelJob? Job, string? Note)
{
    /// <summary>Reads the add-on's lines; null when the stack isn't in the game.</summary>
    public static RefuelStack? Parse(IEnumerable<string> lines)
    {
        string? name = null, note = null;
        RefuelJob? job = null;
        var station = FuelLevels.None;
        var pieces = new List<RefuelPiece>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            switch (f[0])
            {
                case "STACK" when f.Length >= 2:
                    name = f[1];
                    break;
                case "JOB" when f.Length >= 6:
                    job = new RefuelJob(f[1], f[2] == "1", N(f[3]), N(f[4]), N(f[5])) { KeepMono = f.Length >= 7 ? N(f[6]) : 0, Doing = f.Length >= 8 ? f[7] : "" };
                    break;
                case "NOTE" when f.Length >= 2:
                    note = f[1];
                    break;
                case "PIECE" when f.Length >= 14:
                    pieces.Add(new RefuelPiece(f[1], f[2], f[3] == "1", f[4] switch { "1" => true, "0" => false, _ => null },
                        N(f[5]), N(f[6]), f[7], Fuel(f, 8))
                    {
                        PadNumber = f.Length >= 15 && int.TryParse(f[14], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pad) ? pad : null,
                    });
                    break;
                case "STATION" when f.Length >= 7:
                    station = Fuel(f, 1);
                    break;
            }
        }
        return name is null ? null : new RefuelStack(name, pieces, station, job, note);
    }

    private static FuelLevels Fuel(string[] f, int at) => new(N(f[at]), N(f[at + 1]), N(f[at + 2]), N(f[at + 3]), N(f[at + 4]), N(f[at + 5]));

    private static double N(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;
}
