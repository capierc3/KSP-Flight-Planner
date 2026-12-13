using System.Globalization;

namespace KspFlightPlanner.Core.Ksp;

/// <summary>One port's facing right now against its station's orbit: along prograde, normal and radial out (−1 to 1).</summary>
public sealed record PortFacing(string PartPersistentId, double Prograde, double Normal, double Radial)
{
    /// <summary>The port's route-craft setting as the game has it now (Any, CrewSupplies, Tankers, Closed); null when the add-on doesn't say.</summary>
    public string? Access { get; init; }

    private static readonly (string Name, string Opposite, Func<PortFacing, double> Along)[] Ways =
    [
        ("prograde", "retrograde", f => f.Prograde), ("retrograde", "prograde", f => -f.Prograde),
        ("normal", "anti-normal", f => f.Normal), ("anti-normal", "normal", f => -f.Normal),
        ("radial out", "radial in", f => f.Radial), ("radial in", "radial out", f => -f.Radial),
    ];

    /// <summary>The navball direction the port faces most nearly, and how far off it is (degrees).</summary>
    public (string Way, string Opposite, double DegreesOff) Nearest
    {
        get
        {
            var best = Ways.MaxBy(w => w.Along(this));
            var length = Math.Sqrt(Prograde * Prograde + Normal * Normal + Radial * Radial);
            var cos = length < 1e-9 ? 1 : Math.Clamp(best.Along(this) / length, -1, 1);
            return (best.Name, best.Opposite, Math.Acos(cos) * 180 / Math.PI);
        }
    }
}

/// <summary>
/// The answer to the add-on's PlannerTraffic.PortDirections: whether the station is loaded, its SAS hold, and each
/// port's facing against the orbit (docs/VESSELS.md "Live approach direction").
/// </summary>
public sealed record PortDirections(bool Loaded, string Sas, IReadOnlyDictionary<string, PortFacing> Ports)
{
    /// <summary>True when the facing will stay put: loaded with SAS holding an orbit direction (not just stability).</summary>
    public bool Held => Loaded && Sas is "Prograde" or "Retrograde" or "Normal" or "Antinormal" or "RadialIn" or "RadialOut";

    /// <summary>Reads the add-on's lines; null when there's no ORBIT line (the vessel isn't in the game).</summary>
    public static PortDirections? Parse(IEnumerable<string>? lines)
    {
        if (lines is null) return null;
        bool? loaded = null;
        var sas = "";
        var ports = new Dictionary<string, PortFacing>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f[0] == "ORBIT" && f.Length >= 3)
            {
                loaded = f[1] == "loaded";
                sas = f[2];
            }
            else if (f[0] == "PORT" && f.Length >= 5 && Num(f[2]) is { } p && Num(f[3]) is { } n && Num(f[4]) is { } r)
                ports[f[1]] = new PortFacing(f[1], p, n, r) { Access = f.Length >= 6 && f[5].Length > 0 ? f[5] : null };
        }
        return loaded is null ? null : new PortDirections(loaded.Value, sas, ports);
    }

    private static double? Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
