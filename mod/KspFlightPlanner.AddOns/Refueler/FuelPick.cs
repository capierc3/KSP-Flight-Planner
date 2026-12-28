#nullable disable // also built into the tests, which have nullable on
using System.Collections.Generic;
using System.Linq;

namespace KspFlightPlanner.Refueler
{
    /// <summary>
    /// What a pump job moves: which fuels, and which of the craft's tanks (all, its engine tanks, or its cargo tanks). Written
    /// by the planner (Core FuelPick) in a step's settings. docs/DISPATCHER.md "What a Refuel moves".
    /// </summary>
    internal sealed class FuelPick
    {
        internal static readonly FuelPick All = new FuelPick("", "");

        /// <summary>"lf,ox,mono", or "" for all three; and "", "engine" or "cargo".</summary>
        internal readonly string Fuels, Tanks;

        internal FuelPick(string fuels, string tanks)
        {
            Fuels = fuels ?? "";
            Tanks = tanks ?? "";
        }

        internal static FuelPick Of(Dispatcher.AutoStep step) => new FuelPick(step.Text("fuels"), step.Text("tanks"));

        internal bool IsAll => Fuels.Length == 0 && Tanks.Length == 0;
        internal bool IsCargo => Tanks == "cargo";

        /// <summary>Two jobs of the same craft, one after the other, are told apart by it.</summary>
        internal string Key => Fuels + "|" + Tanks;

        internal bool Fuel(string resource)
        {
            var name = resource == "LiquidFuel" ? "lf" : resource == "Oxidizer" ? "ox" : resource == "MonoPropellant" ? "mono" : "?";
            return name != "?" && (Fuels.Length == 0 || Fuels.Split(',').Contains(name));
        }

        internal bool Takes(string resource, bool cargoTank) => Fuel(resource) && (Tanks.Length == 0 || IsCargo == cargoTank);

        /// <summary>
        /// Takes <paramref name="units"/> out of what each tank holds, cargo tanks first, so a craft's engine tanks stay full while
        /// it has cargo to burn; within each kind in proportion. Changes <paramref name="amounts"/>.
        /// </summary>
        internal static void DrawCargoFirst(double[] amounts, bool[] cargo, double units)
        {
            foreach (var kind in new[] { true, false })
            {
                var have = amounts.Where((a, i) => cargo[i] == kind).Sum();
                if (have <= 0 || units <= 0) continue;
                var take = System.Math.Min(have, units);
                for (var i = 0; i < amounts.Length; i++)
                    if (cargo[i] == kind) amounts[i] = System.Math.Max(0, amounts[i] - take * amounts[i] / have);
                units -= take;
            }
        }
    }
}
