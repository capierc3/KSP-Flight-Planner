using System.Text.Json;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// The last roster, kerbal files and week read from the game (Kerbin Resources), kept per KSP save, so the Crew and
/// Astronaut panes can show them while not connected, as a snapshot from when they were read.
/// </summary>
public sealed class CrewRosterMemory(SettingsRepository settings)
{
    private const string SnapshotName = "crew-roster";

    /// <summary>What was read: the roster and the game time then, each kerbal's file as last opened, the week.</summary>
    public sealed class Snapshot
    {
        public List<RosterKerbal> Roster { get; set; } = [];
        public double? RosterUt { get; set; }
        public Dictionary<string, KerbalFile> Files { get; set; } = [];
        public Dictionary<string, double?> FileUts { get; set; } = [];
        public CalendarWeek? Week { get; set; }
        public ShiftRotas? Schedule { get; set; }
        public KerbinCalendar? Calendar { get; set; }

        /// <summary>How each post wants each job staffed, by "post id|post name|job" (planned here, not in the game).</summary>
        public Dictionary<string, Staffing> Staffing { get; set; } = [];
    }

    private Snapshot? _snapshot;
    private string? _forSave;

    public IReadOnlyList<RosterKerbal> Roster => Load().Roster;
    public double? RosterUt => Load().RosterUt;
    public CalendarWeek? Week => Load().Week;
    public ShiftRotas Rotas => Load().Schedule ?? ShiftRotas.Empty;
    public KerbinCalendar Calendar => Load().Calendar ?? KerbinCalendar.Default;

    public void RememberRotas(ShiftRotas rotas)
    {
        var s = Load();
        s.Schedule = rotas;
        Store(s);
    }

    public Staffing StaffingOf(CrewPost post, PostJob job) =>
        Load().Staffing.GetValueOrDefault(StaffingKey(post, job)) ?? Core.Ksp.Staffing.Default;

    public void RememberStaffing(CrewPost post, PostJob job, Staffing staffing)
    {
        var s = Load();
        s.Staffing[StaffingKey(post, job)] = staffing;
        Store(s);
    }

    private static string StaffingKey(CrewPost post, PostJob job) => $"{post.PostId}|{post.Name}|{job.Title}";

    public void RememberCalendar(KerbinCalendar calendar)
    {
        var s = Load();
        s.Calendar = calendar;
        Store(s);
    }

    /// <summary>A kerbal's file as last read, and the game time it was read; null if never.</summary>
    public (KerbalFile File, double? Ut)? FileOf(string kerbal) =>
        Load().Files.TryGetValue(kerbal, out var f) ? (f, Load().FileUts.GetValueOrDefault(kerbal)) : null;

    public void RememberRoster(IReadOnlyList<RosterKerbal> roster, CalendarWeek? week, double? ut)
    {
        var s = Load();
        s.Roster = roster.ToList();
        s.RosterUt = ut;
        if (week is not null) s.Week = week;
        Store(s);
    }

    public void RememberFile(KerbalFile file, double? ut)
    {
        var s = Load();
        s.Files[file.Name] = file;
        s.FileUts[file.Name] = ut;
        Store(s);
    }

    private void Store(Snapshot s)
    {
        try { settings.SaveSnapshot(SnapshotName, JsonSerializer.Serialize(s)); }
        catch (Exception) { /* not kept: the next read tries again */ }
    }

    private Snapshot Load()
    {
        // Snapshots are per KSP save: read again when the save changes.
        var save = settings.ActiveSaveKey;
        if (_snapshot is not null && _forSave == save) return _snapshot;
        _forSave = save;
        try
        {
            _snapshot = settings.LoadSnapshot(SnapshotName) is { } json ? JsonSerializer.Deserialize<Snapshot>(json) ?? new() : new();
        }
        catch (Exception)
        {
            _snapshot = new();
        }
        return _snapshot;
    }
}
