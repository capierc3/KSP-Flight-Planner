using System.Collections.Generic;
using System.Linq;

namespace KspFlightPlanner.Traffic
{
    /// <summary>
    /// Which route craft may dock at this port: a right-click setting on every docking port (added by the add-on's
    /// ModuleManager patch, TrafficPorts.cfg), saved with the part. Route craft pick only ports open to their role
    /// (docs/TRAFFIC-CONTROLLER.md, "Which route craft may use a port"). The player can always dock by hand.
    /// </summary>
    public sealed class ModuleTrafficPort : PartModule
    {
        internal const string Any = "Any", CrewSupplies = "CrewSupplies", Tankers = "Tankers", Closed = "Closed";

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Traffic")]
        [UI_ChooseOption(options = new[] { Any, CrewSupplies, Tankers, Closed },
            display = new[] { "Any craft", "Crew & supplies only", "Tankers only", "No route craft" }, scene = UI_Scene.All)]
        public string access = Any;

        /// <summary>
        /// The port's name on its station ("09L", "TOP"), set by the planner (docs/VESSELS.md "Station ports"); shown on
        /// the right-click menu, also from another ship close by, once it has one.
        /// </summary>
        [KSPField(isPersistant = true, guiActive = true, guiActiveUnfocused = true, unfocusedRange = 500f, guiName = "Port")]
        public string portName = "";

        public override void OnStart(StartState state) => ShowName();

        internal void SetName(string name)
        {
            portName = name ?? "";
            ShowName();
        }

        private void ShowName()
        {
            var field = Fields[nameof(portName)];
            if (field == null) return;
            field.guiActive = portName.Length > 0;
            field.guiActiveUnfocused = portName.Length > 0;
        }
    }

    /// <summary>
    /// What a route craft carries, which decides the ports it may use: a right-click setting on every command pod and probe
    /// core (added by the same patch). A ship is a tanker if any of its command parts says so.
    /// </summary>
    public sealed class ModuleTrafficRole : PartModule
    {
        internal const string CrewSupplies = "CrewSupplies", Tanker = "Tanker";

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "Traffic role")]
        [UI_ChooseOption(options = new[] { CrewSupplies, Tanker }, display = new[] { "Crew & supplies", "Tanker" }, scene = UI_Scene.All)]
        public string role = CrewSupplies;
    }

    /// <summary>Reading the port and role settings, from loaded parts or saved ones (docs/TRAFFIC-CONTROLLER.md, "Which route craft may use a port").</summary>
    internal static class PortAccess
    {
        /// <summary>A port with this setting is open to a route craft with this role.</summary>
        internal static bool Allows(string access, string role)
        {
            switch (access)
            {
                case ModuleTrafficPort.Closed: return false;
                case ModuleTrafficPort.Tankers: return role == ModuleTrafficRole.Tanker;
                case ModuleTrafficPort.CrewSupplies: return role != ModuleTrafficRole.Tanker;
                default: return true;
            }
        }

        /// <summary>How the role reads in messages: "tankers", "crew & supplies craft".</summary>
        internal static string RolePlural(string role) => role == ModuleTrafficRole.Tanker ? "tankers" : "crew & supplies craft";

        /// <summary>
        /// The station's docking ports a route craft with this role may not use (part persistent ids), loaded or not. Added to
        /// the ports other route craft have claimed wherever a port is picked.
        /// </summary>
        internal static HashSet<uint> NotOpenTo(Vessel station, string role)
        {
            return new HashSet<uint>(Settings(station).Where(p => !Allows(p.Value, role)).Select(p => p.Key));
        }

        /// <summary>
        /// The station's docking ports kept for this role ("Tankers only" for a tanker): a route craft's first choice. Ports
        /// open to any craft come second.
        /// </summary>
        internal static HashSet<uint> KeptFor(Vessel station, string role)
        {
            var own = role == ModuleTrafficRole.Tanker ? ModuleTrafficPort.Tankers : ModuleTrafficPort.CrewSupplies;
            return new HashSet<uint>(Settings(station).Where(p => p.Value == own).Select(p => p.Key));
        }

        /// <summary>Each docking port's setting on a vessel, loaded or not, by part persistent id.</summary>
        internal static Dictionary<uint, string> Settings(Vessel station)
        {
            var ports = new Dictionary<uint, string>();
            if (station == null) return ports;
            if (station.loaded)
            {
                foreach (var m in station.FindPartModulesImplementing<ModuleTrafficPort>()) ports[m.part.persistentId] = m.access;
            }
            else if (station.protoVessel != null)
            {
                foreach (var pp in station.protoVessel.protoPartSnapshots)
                foreach (var m in pp.modules)
                    if (m.moduleName == nameof(ModuleTrafficPort) && m.moduleValues != null)
                        ports[pp.persistentId] = m.moduleValues.GetValue("access") ?? ModuleTrafficPort.Any;
            }
            return ports;
        }

        /// <summary>A ship's role, from its command parts, loaded or not: a tanker if any says so.</summary>
        internal static string RoleOf(Vessel ship)
        {
            if (ship == null) return ModuleTrafficRole.CrewSupplies;
            if (ship.loaded) return RoleOf(ship.FindPartModulesImplementing<ModuleTrafficRole>().Select(m => m.role));
            return ship.protoVessel == null ? ModuleTrafficRole.CrewSupplies : RoleOf(Snapshots(ship.protoVessel.protoPartSnapshots));
        }

        /// <summary>The role of these parts (a docked craft's own, say): a tanker if any of their command parts says so.</summary>
        internal static string RoleOf(IEnumerable<Part> parts) =>
            RoleOf(parts.Select(p => p.FindModuleImplementing<ModuleTrafficRole>()).Where(m => m != null).Select(m => m.role));

        /// <summary>The role of these saved parts.</summary>
        internal static IEnumerable<string> Snapshots(IEnumerable<ProtoPartSnapshot> parts) =>
            parts.SelectMany(pp => pp.modules).Where(m => m.moduleName == nameof(ModuleTrafficRole) && m.moduleValues != null)
                .Select(m => m.moduleValues.GetValue("role"));

        private static string RoleOf(IEnumerable<string> roles) =>
            roles.Any(r => r == ModuleTrafficRole.Tanker) ? ModuleTrafficRole.Tanker : ModuleTrafficRole.CrewSupplies;
    }
}
