using System.ComponentModel;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// The player's profiles of the vessels in the linked save (docs/VESSELS.md): each one's role, notes and picture. A role is
/// only ever set by the player; without one a vessel goes by KSP's own type. Profiles follow a vessel by its save id, and
/// by its name when KSP gives it a new id (undocking makes a new vessel).
/// </summary>
public sealed class VesselProfiles
{
    /// <summary>Roles offered in the dropdown, beside the player's own. KSP's types are in it too.</summary>
    public static readonly IReadOnlyList<string> SuggestedRoles =
    [
        "Base", "Crew transfer", "Hauler", "Lab", "Lander", "Miner", "Plane", "Probe", "Refinery", "Relay", "Rover",
        "Science satellite", "Ship", "Station", StationModule, "Survey satellite", "Sweeper", "Tanker", "Tug",
    ];

    /// <summary>
    /// A small icon for a role, so the fleet list shows at a glance what each craft is (docs/VESSELS.md "Fleet view").
    /// Similar roles share one; a role of the player's own that isn't listed gets the plain diamond.
    /// </summary>
    public static string GlyphFor(string role) => role.Trim().ToLowerInvariant() switch
    {
        "station" => "▣",
        "station module" => "▤",
        "base" => "⌂",
        "relay" => "◉",
        "probe" => "◆",
        "science satellite" or "survey satellite" => "◈",
        "ship" or "crew transfer" => "▲",
        "lander" => "⏏",
        "rover" => "▬",
        "plane" => "✈",
        "tanker" or "hauler" => "⛽",
        "tug" => "➤",
        "miner" => "⛏",
        "refinery" => "⚙",
        "lab" => "⚗",
        "sweeper" => "⊘",
        "debris" => "✕",
        "asteroid / comet" => "☄",
        "flag" => "⚑",
        "kerbal on eva" => "☺",
        "surface experiment" => "⚛",
        _ => "◇",
    };

    /// <summary>The role for a vessel docked into a station as part of it (a hab, a fuel tank, a power truss).</summary>
    public const string StationModule = "Station Module";

    /// <summary>
    /// What a docked vessel's role says it is, by name: false (part of the station) for a Station Module or Station, true (a
    /// craft) for any other role, null without one. docs/VESSELS.md "Stations".
    /// </summary>
    public bool? CraftByRole(string vesselName)
    {
        var role = _byId.Values.Where(p => p.VesselName == vesselName && p.Role is not null)
            .OrderByDescending(p => p.VesselId.Contains('#')).Select(p => p.Role).FirstOrDefault();
        return role is null ? null : !(string.Equals(role, StationModule, StringComparison.OrdinalIgnoreCase) || string.Equals(role, "Station", StringComparison.OrdinalIgnoreCase));
    }

    private readonly VesselProfileRepository _repository;
    private readonly SaveSync _sync;
    private Dictionary<string, VesselProfile> _byId = [];

    public VesselProfiles(VesselProfileRepository repository, SaveSync sync)
    {
        _repository = repository;
        _sync = sync;
        sync.PropertyChanged += OnSyncChanged;
        Reload();
    }

    /// <summary>A role, notes or picture changed (the vessel's save id).</summary>
    public event Action<string>? Changed;

    public VesselProfile? Of(SavedVessel vessel) => _byId.GetValueOrDefault(vessel.Id);

    /// <summary>What the vessel is for: the player's role, or KSP's type ("Probe").</summary>
    public string RoleOf(SavedVessel vessel) => Of(vessel)?.Role ?? KspType(vessel);

    public bool HasRole(SavedVessel vessel) => Of(vessel)?.Role is not null;

    public static string KspType(SavedVessel vessel) => Capitalize(SaveImport.TypeText(vessel.Type));

    /// <summary>Every role in use in the save, the player's and KSP's types, sorted.</summary>
    public IReadOnlyList<string> RolesIn(IEnumerable<SavedVessel> vessels) =>
        vessels.Select(RoleOf).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public void SetText(SavedVessel vessel, string? role, string? notes)
    {
        // A role typed the same as KSP's type is no role of its own.
        if (role is not null && string.Equals(role.Trim(), KspType(vessel), StringComparison.OrdinalIgnoreCase)) role = null;
        _repository.SaveText(vessel.Id, vessel.Name, role, notes);
        Reload();
        Changed?.Invoke(vessel.Id);
    }

    /// <summary>A vessel's name when its profile was last stored (for one that's gone from the save).</summary>
    public string? NameOf(string vesselId) => _byId.GetValueOrDefault(vesselId)?.VesselName;

    /// <summary>Every vessel linked by hand to a saved design: save id → craft file (docs/DESIGNS.md).</summary>
    public IReadOnlyDictionary<string, string> DesignLinks() =>
        _byId.Values.Where(p => p.DesignPath is not null).ToDictionary(p => p.VesselId, p => p.DesignPath!);

    /// <summary>Links a vessel to the saved design it was built from (null unlinks it).</summary>
    public void SetDesign(SavedVessel vessel, string? designPath)
    {
        _repository.SaveDesign(vessel.Id, vessel.Name, designPath);
        Reload();
        Changed?.Invoke(vessel.Id);
    }

    /// <summary>Sets where craft landing at a vessel (a base) set down; null clears it. docs/SURFACE-TRAFFIC.md "Landing spots".</summary>
    public void SetLandingSpot(SavedVessel vessel, double? latitude, double? longitude)
    {
        _repository.SaveLandingSpot(vessel.Id, vessel.Name, latitude, longitude);
        Reload();
        Changed?.Invoke(vessel.Id);
    }

    /// <summary>The landing spots of the craft landed on a body, for Land at a spot: "Min Base landing spot".</summary>
    public IReadOnlyList<LandingTarget> LandingSpots(string bodyName)
    {
        if (_sync.Save is not { } save) return [];
        return save.Vessels
            .Where(v => v.Situation is "LANDED" or "SPLASHED" && v.Orbit?.BodyName == bodyName)
            .Select(v => (v, p: Of(v)))
            .Where(x => x.p is { LandLat: not null, LandLon: not null })
            .Select(x => new LandingTarget(LandingSpotName(x.v.Name), "Landing spot", x.p!.LandLat!.Value, x.p.LandLon!.Value))
            .ToList();
    }

    public static string LandingSpotName(string vesselName) => vesselName + " landing spot";

    public byte[]? ImageOf(SavedVessel vessel) => Of(vessel) is { HasImage: true } ? _repository.GetImage(vessel.Id) : null;

    public void SetImage(SavedVessel vessel, byte[]? image, string? name)
    {
        _repository.SaveImage(vessel.Id, vessel.Name, image, name);
        Reload();
        Changed?.Invoke(vessel.Id);
    }

    private void OnSyncChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SaveSync.Save)) Reload();
    }

    private void Reload()
    {
        var all = _repository.GetAll();
        // A profile whose vessel has gone from the save is given to the one vessel now of that name with no profile of its own.
        if (_sync.Save is { } save)
        {
            // Vessels docked into others count too: they have ids of their own while docked.
            var vessels = save.Vessels.Concat(save.Vessels.SelectMany(v => _sync.DockedIn(v).Select(p => p.Craft))).ToList();
            var ids = vessels.Select(v => v.Id).ToHashSet();
            var moved = false;
            foreach (var lost in all.Where(p => !ids.Contains(p.VesselId)))
            {
                var namesakes = vessels.Where(v => v.Name == lost.VesselName).ToList();
                if (namesakes is [var found] && all.All(p => p.VesselId != found.Id))
                    moved |= _repository.MoveTo(lost.VesselId, found.Id);
            }
            if (moved) all = _repository.GetAll();
        }
        _byId = all.ToDictionary(p => p.VesselId);
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
