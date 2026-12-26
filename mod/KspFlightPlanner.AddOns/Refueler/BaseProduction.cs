using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KspFlightPlanner.PowerHeat;
using UnityEngine;

namespace KspFlightPlanner.Refueler
{
    /// <summary>
    /// How fast a base makes fuel, read from its drills and converters while it's loaded and kept in the save for when it
    /// isn't: KSP runs neither then. The rate is what the drills can keep up, not what stored ore allows for a while.
    /// docs/LANDING-PAD.md "The fuel line".
    /// </summary>
    internal sealed class BaseProduction
    {
        /// <summary>A drill or a converter recipe, by part and place on it.</summary>
        private sealed class Unit
        {
            internal bool Drill, On;

            /// <summary>Ore dug (a drill) or taken (a recipe), and fuel made, units/s with nothing slowing or helping it.</summary>
            internal double Ore;
            internal readonly double[] Makes = new double[3];

            /// <summary>Crew and other bonuses; then what heat leaves of it, and whether that was seen while it worked.</summary>
            internal double Bonus = 1, Heat = 1;
            internal bool Seen;

            internal double Factor => On ? Bonus * Heat : 0;
        }

        private readonly Dictionary<string, Unit> _units = new Dictionary<string, Unit>();

        /// <summary>The share of the time its power can run the drills and converters switched on (1 when there's enough).</summary>
        internal double PowerShare = 1;

        internal double OreS => _units.Values.Where(u => u.Drill).Sum(u => u.Ore * u.Factor) * PowerShare;

        /// <summary>What stops or slows it making fuel, in words (none: it runs flat out).</summary>
        internal List<string> Problems() => BaseHealth.Problems(
            _units.Values.Where(u => u.Drill).Select(u => new KeyValuePair<double, bool>(u.Ore, u.On)).ToList(),
            _units.Values.Count(u => !u.Drill), _units.Values.Count(u => !u.Drill && u.On), PowerShare);

        /// <summary>When it was last read, with the base loaded (game time; 0 in a save from before this was kept).</summary>
        internal double SeenUt;

        /// <param name="part">The share of each converter to count: two craft filling at once have half each.</param>
        internal List<FuelMaker> Makers(double part = 1)
        {
            var list = new List<FuelMaker>();
            foreach (var u in _units.Values)
            {
                if (u.Drill || u.Factor <= 0) continue;
                var by = u.Factor * PowerShare * part;
                list.Add(new FuelMaker { Ore = u.Ore * by, Makes = u.Makes.Select(x => x * by).ToArray() });
            }
            return list;
        }

        /// <summary>It digs ore and turns it into fuel (switched on, whatever the room in the tanks).</summary>
        internal bool Works => OreS > 1e-9 && Makers().Count > 0;

        // ---------------- Reading it from a loaded base ----------------

        internal void Read(Vessel home)
        {
            var seen = new HashSet<string>();
            foreach (var part in home.parts)
            {
                var core = part.FindModuleImplementing<ModuleCoreHeat>();
                for (var i = 0; i < part.Modules.Count; i++)
                {
                    if (!(part.Modules[i] is BaseConverter c)) continue;
                    var drill = c as ModuleResourceHarvester;
                    if (drill == null && !(c is ModuleResourceConverter)) continue;
                    var key = part.persistentId + "/" + i;
                    if (!_units.TryGetValue(key, out var u)) u = new Unit();
                    if (drill != null)
                    {
                        if (drill.ResourceName != "Ore" || ResourceMap.Instance == null) continue;
                        u.Drill = true;
                        u.Ore = drill.Efficiency * ResourceMap.Instance.GetAbundance(new AbundanceRequest
                        {
                            Altitude = home.altitude, BodyId = home.mainBody.flightGlobalsIndex, CheckForLock = false, Latitude = home.latitude, Longitude = home.longitude,
                            ResourceType = (HarvestTypes)drill.HarvesterType, ResourceName = "Ore",
                        });
                    }
                    else
                    {
                        // Ore (and power) in, some of the three fuels out; anything else isn't a recipe we can keep going.
                        if (c.inputList == null || c.outputList == null || c.inputList.Any(r => r.ResourceName != "Ore" && r.ResourceName != "ElectricCharge")) continue;
                        u.Ore = c.inputList.Where(r => r.ResourceName == "Ore").Sum(r => r.Ratio);
                        for (var f = 0; f < 3; f++) u.Makes[f] = c.outputList.Where(r => r.ResourceName == FuelTransfer.Resources[f]).Sum(r => r.Ratio);
                        if (u.Ore <= 0 || u.Makes.All(x => x <= 0)) continue;
                    }
                    var on = c.AlwaysActive || c.IsActivated;
                    if (on != u.On) u.Seen = false; // the heat is another matter with it switched
                    u.On = on;
                    if (on)
                    {
                        var throttle = c.GetHeatThrottle();
                        if (throttle > 1e-4) u.Bonus = c.GetEfficiencyMultiplier() / throttle;
                        // The heat it settles at: what's seen while it works with its core up to temperature; until then, as if the
                        // radiators hold it at its goal. (With the tanks full it isn't working, and its core cools: not the rate it has.)
                        if (core == null || c.ThermalEfficiency == null)
                        {
                            u.Heat = throttle;
                            u.Seen = true;
                        }
                        else if (c.lastTimeFactor > 1e-6 && core.CoreTemperature >= core.CoreTempGoal * 0.98)
                        {
                            u.Heat = throttle;
                            u.Seen = true;
                        }
                        else if (!u.Seen) u.Heat = c.ThermalEfficiency.Evaluate((float)core.CoreTempGoal);
                    }
                    _units[key] = u;
                    seen.Add(key);
                }
            }
            SeenUt = Planetarium.GetUniversalTime();
            foreach (var gone in _units.Keys.Where(k => !seen.Contains(k)).ToList()) _units.Remove(gone);
            try { PowerShare = ShareOfPower(home, seen); }
            catch (Exception e)
            {
                PowerShare = 1;
                Debug.LogWarning("[KspFlightPlanner] Refueler, power at " + home.vesselName + ": " + e.Message);
            }
        }

        /// <summary>
        /// Averaged over a day and night: what's made, less what everything else uses, over what the drills and converters use.
        /// The same figures as the Station window's Power section.
        /// </summary>
        private static double ShareOfPower(Vessel home, HashSet<string> units)
        {
            var parts = PowerReader.Of(home.parts, true);
            var mining = parts.Items.Where(i => i.On && i.Kind == PowerKind.Load && units.Contains(i.Key)).Sum(i => i.Rate);
            if (mining <= 0) return 1;
            var here = Sunlight.Landed(home);
            var night = here != null ? here.NightLength : Sunlight.SurfaceNight(home.mainBody);
            var day = Math.Max(0, home.mainBody.solarDayLength - night);
            var budget = PowerBudget.Of(parts, Sunlight.Sun != null ? (Sunlight.Sun.position - home.GetWorldPos3D()).magnitude : Sunlight.SunDistance(home.mainBody), night, day);
            var lit = day + night > 0 ? day / (day + night) : 1;
            var made = budget.SolarBest * lit + budget.Generators + budget.FuelCells;
            return Math.Max(0, Math.Min(1, (made - (budget.Use - mining)) / mining));
        }

        // ---------------- The save ----------------

        internal void Save(ConfigNode node)
        {
            node.AddValue("power", R(PowerShare));
            node.AddValue("seenUt", R(SeenUt));
            foreach (var u in _units)
            {
                var n = node.AddNode("UNIT");
                n.AddValue("key", u.Key);
                n.AddValue("drill", u.Value.Drill);
                n.AddValue("on", u.Value.On);
                n.AddValue("ore", R(u.Value.Ore));
                n.AddValue("makes", string.Join(" ", u.Value.Makes.Select(R).ToArray()));
                n.AddValue("bonus", R(u.Value.Bonus));
                n.AddValue("heat", R(u.Value.Heat));
                n.AddValue("seen", u.Value.Seen);
            }
        }

        internal static BaseProduction Load(ConfigNode node)
        {
            var p = new BaseProduction { PowerShare = D(node.GetValue("power"), 1), SeenUt = D(node.GetValue("seenUt"), 0) };
            foreach (var n in node.GetNodes("UNIT"))
            {
                if (!(n.GetValue("key") is string key)) continue;
                var u = new Unit { Drill = n.GetValue("drill") == "True", On = n.GetValue("on") == "True", Seen = n.GetValue("seen") == "True", Ore = D(n.GetValue("ore"), 0), Bonus = D(n.GetValue("bonus"), 1), Heat = D(n.GetValue("heat"), 1) };
                var makes = (n.GetValue("makes") ?? "").Split(' ');
                for (var i = 0; i < 3 && i < makes.Length; i++) u.Makes[i] = D(makes[i], 0);
                p._units[key] = u;
            }
            return p;
        }

        private static string R(double x) => x.ToString("R", CultureInfo.InvariantCulture);

        private static double D(string text, double or) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : or;
    }
}
