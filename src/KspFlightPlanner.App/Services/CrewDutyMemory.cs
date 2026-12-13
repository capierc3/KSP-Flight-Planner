using System.Text.Json;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// Each kerbal's job on duty as last read from the game (Kerbin Resources), kept per KSP save so reports can say it while
/// not connected, marked as last known. A kerbal's entry is replaced whenever a read sees them again.
/// </summary>
public sealed class CrewDutyMemory(SettingsRepository settings)
{
    private const string SnapshotName = "crew-duty";

    /// <summary>A kerbal's job ("" off duty) and the game time it was read (null when the game time wasn't known).</summary>
    public sealed record Known(string Job, double? Ut);

    private Dictionary<string, Known>? _known;
    private string? _forSave;

    /// <summary>What was last read for a kerbal, or null if they've never been seen live.</summary>
    public Known? Of(string kerbal) => Load().GetValueOrDefault(kerbal);

    /// <summary>Stores what a live read saw for these kerbals.</summary>
    public void Remember(IEnumerable<AboardKerbal> seen, double? ut)
    {
        var known = Load();
        var changed = false;
        foreach (var k in seen)
        {
            var now = new Known(k.Job, ut);
            if (known.GetValueOrDefault(k.Name) == now) continue;
            known[k.Name] = now;
            changed = true;
        }
        if (!changed) return;
        try { settings.SaveSnapshot(SnapshotName, JsonSerializer.Serialize(known)); }
        catch (Exception) { /* not kept: the next read tries again */ }
    }

    private Dictionary<string, Known> Load()
    {
        // Snapshots are per KSP save: read again when the save changes.
        var save = settings.ActiveSaveKey;
        if (_known is not null && _forSave == save) return _known;
        _forSave = save;
        try
        {
            _known = settings.LoadSnapshot(SnapshotName) is { } json ? JsonSerializer.Deserialize<Dictionary<string, Known>>(json) ?? [] : [];
        }
        catch (Exception)
        {
            _known = [];
        }
        return _known;
    }
}
