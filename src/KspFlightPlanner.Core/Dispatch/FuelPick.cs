namespace KspFlightPlanner.Core.Dispatch;

/// <summary>
/// What a Refuel moves: which fuels, and which of the ship's tanks they come out of or go into. The station's side is always
/// its own tanks. The add-on's <c>FuelPick</c> reads the same settings. docs/DISPATCHER.md "What a Refuel moves".
/// </summary>
/// <param name="Tanks"><see cref="AnyTank"/>, <see cref="Engine"/> (all but the cargo tanks) or <see cref="Cargo"/>.</param>
public sealed record FuelPick(bool Liquid = true, bool Oxidizer = true, bool Mono = true, string Tanks = FuelPick.AnyTank)
{
    public const string AnyTank = "", Engine = "engine", Cargo = "cargo";

    /// <summary>The step's settings: fuels ("lf,ox,mono", left out for all) and tanks (left out for any).</summary>
    public static FuelPick Of(AutomationStep step)
    {
        var tanks = step.Settings.GetValueOrDefault(StepSettings.Tanks) ?? "";
        if (step.Settings.GetValueOrDefault(StepSettings.Fuels) is not { } text) return new FuelPick(Tanks: tanks);
        var fuels = text.Split(',');
        return new FuelPick(fuels.Contains("lf"), fuels.Contains("ox"), fuels.Contains("mono"), tanks);
    }

    /// <summary>Puts it in a step's settings; what's the same as before there were any is left out.</summary>
    public void Put(IDictionary<string, string> settings)
    {
        if (!(Liquid && Oxidizer && Mono))
            settings[StepSettings.Fuels] = string.Join(',', new[] { Liquid ? "lf" : "", Oxidizer ? "ox" : "", Mono ? "mono" : "" }.Where(f => f.Length > 0));
        if (Tanks.Length > 0) settings[StepSettings.Tanks] = Tanks;
    }

    public bool IsAll => Liquid && Oxidizer && Mono && Tanks.Length == 0;
    public bool IsNone => !Liquid && !Oxidizer && !Mono;

    public bool Takes(string resource, bool isCargo) =>
        resource switch { "LiquidFuel" => Liquid, "Oxidizer" => Oxidizer, "MonoPropellant" => Mono, _ => false }
        && (Tanks.Length == 0 || Tanks == Cargo == isCargo);

    /// <summary>"liquid fuel and monopropellant".</summary>
    public string FuelsText
    {
        get
        {
            var names = new[] { Liquid ? "liquid fuel" : "", Oxidizer ? "oxidizer" : "", Mono ? "monopropellant" : "" }.Where(f => f.Length > 0).ToList();
            return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.SkipLast(1)) + " and " + names[^1];
        }
    }
}
