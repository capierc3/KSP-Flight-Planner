using System.IO;
using System.Windows.Threading;
using KspFlightPlanner.App.ViewModels;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;
using KspFlightPlanner.Core.Models;
using KspFlightPlanner.Data;

namespace KspFlightPlanner.App.Services;

/// <summary>
/// Reads the chosen KSP save, keeps custom locations linked to its vessels up to date, and (when enabled) watches
/// persistent.sfs so they follow the game whenever KSP saves — on scene changes, launches and its autosave.
/// While connected to the game (<see cref="KspLink"/>), its live time and orbits are laid over the save, so everything
/// reading <see cref="Save"/> follows the game between saves too.
/// The chosen save also scopes the planner's own data (<see cref="PlannerDatabase.ActiveSave"/>).
/// </summary>
public sealed partial class SaveSync : ObservableObject, IDisposable
{
    private readonly PlannerDatabase _database;
    private readonly SettingsRepository _settingsRepository;
    private readonly BodyRepository _bodies;
    private readonly CustomLocationRepository _locations;
    private readonly PlannerEvents _events;
    private readonly PartData _parts;
    private readonly KspLink _link;
    private readonly DispatcherTimer _debounce;
    private readonly DispatcherTimer _shipsDebounce;
    private FileSystemWatcher? _watcher;
    private FileSystemWatcher? _shipsWatcher;
    private IReadOnlyList<CraftFileInfo> _crafts = [];
    private int _readVersion;

    private AppSettings _settings;
    private KspSave? _save;
    private KspSave? _fileSave;
    private LiveMerge? _live;
    private DateTime _readAt;
    private string _status = "";
    private string? _problem;
    private int _newVessels;
    private IReadOnlyDictionary<string, bool> _dockedChoices = new Dictionary<string, bool>();

    // A plan that starts "now" moves on this much game time before it's worth re-planning (orbit changes re-plan at once).
    private const double LiveTimeStepS = 60;

    public SaveSync(PlannerDatabase database, SettingsRepository settings, BodyRepository bodies, CustomLocationRepository locations,
        PartData parts, PlannerEvents events, KspLink link)
    {
        _database = database;
        _parts = parts;
        _link = link;
        link.GameUpdated += _ => ApplyLive(fileChanged: false);
        _settingsRepository = settings;
        _bodies = bodies;
        _locations = locations;
        _events = events;
        _settings = settings.Load();
        database.ActiveSave = _settings.KspSaveName;
        _dockedChoices = settings.LoadDockedChoices();
        // KSP can write the file in several steps; wait for it to settle before reading.
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = ReloadAsync(); };
        // The editor writes the auto-saved ship as you build; settle before reading.
        _shipsDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _shipsDebounce.Tick += (_, _) => { _shipsDebounce.Stop(); RefreshCrafts(); };
        _savesDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _savesDebounce.Tick += (_, _) => { _savesDebounce.Stop(); _ = CheckWrittenAsync(); };
        link.PropertyChanged += (_, e) => OnLinkChanged(e.PropertyName);
        Restart();
    }

    public AppSettings Settings => _settings;

    /// <summary>Where preferences outside <see cref="Settings"/> are kept (the Flight pane's re-plan limits).</summary>
    public SettingsRepository SettingsRepository => _settingsRepository;

    /// <summary>Part data from the same KSP install; read again when the install or its mods change.</summary>
    public PartData Parts => _parts;

    /// <summary>The live connection to the game.</summary>
    public KspLink Link => _link;

    /// <summary>
    /// The last game state read: the save file, with the game's live time and orbits laid over it while connected.
    /// Null if no save is configured or it couldn't be read.
    /// </summary>
    /// <summary>The save as read from the file, before the live game goes over it: the same object until KSP writes the file again.</summary>
    public KspSave? FromFile => _fileSave;

    public KspSave? Save { get => _save; private set { if (SetProperty(ref _save, value)) OnPropertyChanged(nameof(HasSave)); } }

    public bool HasSave => Save is not null;

    /// <summary>The save file as KSP last wrote it, without the live game over it.</summary>
    public KspSave? FileSave => _fileSave;

    /// <summary>How the live game matched the save: which vessel is being flown and targeted, and vessels not in the save yet.</summary>
    public LiveMerge? Live { get => _live; private set { if (SetProperty(ref _live, value)) OnPropertyChanged(nameof(IsLive)); } }

    /// <summary>The game time and (in flight) orbits come from the running game rather than the save file.</summary>
    public bool IsLive => Live is not null;

    /// <summary>Game time now: the live game's while connected, else when KSP last saved.</summary>
    public double? Now => _link.Game?.Ut ?? Save?.Ut;

    /// <summary>
    /// The player's say on a vessel docked into another, by its name: true for a craft of its own, false for part of the
    /// stack; null for the default rule (<see cref="DockedPiece.IsCraftByDefault"/>).
    /// </summary>
    public bool? DockedChoice(string vesselName) => _dockedChoices.TryGetValue(vesselName, out var isCraft) ? isCraft : null;

    /// <summary>
    /// What a docked vessel's role says it is (by name): false for a Station Module (part of the station), true for any other
    /// role the player gave it (a craft), null when it has none. Set by the app from the vessel profiles.
    /// </summary>
    public Func<string, bool?>? RoleChoice { get; set; }

    /// <summary>
    /// Whether a docked vessel counts as a craft: the player's "Counts as" when set, else <see cref="AutomaticChoice"/>, else
    /// null (the type rule, DockedPiece.IsCraftByDefault). docs/VESSELS.md "Stations".
    /// </summary>
    public bool? EffectiveDockedChoice(string vesselName) => DockedChoice(vesselName) ?? AutomaticChoice(vesselName);

    /// <summary>With no "Counts as" picked: what its role says, else its tick in the game's Refueler as of the last save, else null.</summary>
    public bool? AutomaticChoice(string vesselName) =>
        RoleChoice?.Invoke(vesselName) ?? (Save?.RefuelerCraft.TryGetValue(vesselName, out var isCraft) == true ? isCraft : null);

    /// <summary>A role changed: everything that splits docked stacks reads them again.</summary>
    public void RefreshDockedChoices()
    {
        OnPropertyChanged(nameof(Save));
        if (Save is { } save) UpdateStatus(RefreshLinkedLocations(save, before: null));
    }

    /// <summary>Stores the say on a docked vessel (null: the default rule) and has everything read the save again.</summary>
    public void SetDockedChoice(string vesselName, bool? isCraft)
    {
        if (DockedChoice(vesselName) == isCraft) return;
        _settingsRepository.SaveDockedChoice(vesselName, isCraft);
        _dockedChoices = _settingsRepository.LoadDockedChoices();
        OnPropertyChanged(nameof(Save));
        if (Save is { } save) UpdateStatus(RefreshLinkedLocations(save, before: null));
    }

    /// <summary>
    /// Every vessel in the save and, after each docked stack, the craft docked in it as vessels of their own (a shuttle at
    /// a station: <see cref="DockedCraft"/>). Empty with no save.
    /// </summary>
    public IReadOnlyList<SavedVessel> Craft => Save?.WithDockedCraft(EffectiveDockedChoice).ToList() ?? [];

    /// <summary>A vessel by save id, including a craft docked in a stack (whatever it counts as). Null if it's gone.</summary>
    public SavedVessel? FindVessel(string id) => Save?.FindVessel(id);

    /// <summary>The craft docked in a vessel (whatever each counts as): empty when nothing is.</summary>
    public IReadOnlyList<DockedPiece> DockedIn(SavedVessel stack) => DockedCraft.Pieces(stack);

    /// <summary>
    /// The vessel being flown in KSP (with its save id when it's in the save), or null when not flying one. While it's a
    /// docked stack and <see cref="FlyAsId"/> picks a craft docked in it, that craft: what the planner plans for is then
    /// the shuttle, not the station it's docked at.
    /// </summary>
    public FlightCraft? ActiveCraft
    {
        get
        {
            if (_link.Game?.Active is not { } active) return null;
            var id = SaveIdOf(active);
            if (id is not null && _flyAsId is { } pick && pick.StartsWith(id + "#", StringComparison.Ordinal)
                && FindVessel(pick) is { DockedInId: var dockedIn } piece && dockedIn == id)
                return new FlightCraft(piece.Name, piece.Id);
            return new FlightCraft(active.Name, id);
        }
    }

    /// <summary>The vessel being flown in KSP as the save has it, docked craft and all; null when not flying one in the save.</summary>
    public SavedVessel? ActiveStack => _link.Game?.Active is { } active && SaveIdOf(active) is { } id ? Save?.Vessels.FirstOrDefault(v => v.Id == id) : null;

    /// <summary>
    /// Which craft docked in the flown stack to plan for (its <see cref="DockedCraft.PieceId"/>), or null for the whole
    /// stack. Kept while flying another vessel, so it's still picked on coming back.
    /// </summary>
    public string? FlyAsId
    {
        get => _flyAsId;
        set
        {
            if (!SetProperty(ref _flyAsId, value)) return;
            OnPropertyChanged(nameof(ActiveCraft));
        }
    }

    private string? _flyAsId;

    /// <summary>
    /// The save vessel is still in the game, as far as can be told: false only when the live game (in flight) lists its
    /// vessels and this one isn't among them, as debris that came down or was swept since KSP last wrote the save.
    /// </summary>
    public bool InGame(string saveId) => Live?.InGame(saveId) ?? true;

    /// <summary>
    /// Makes a save vessel KSP's target, found through the live match by save id (not by name, which debris share), so the
    /// craft you're meeting is the one marked in the game. Returns its name when it's KSP's target now, or null when it
    /// couldn't be set: not in the live game, the craft being flown, or the game said no.
    /// </summary>
    public async Task<string?> SetTargetAsync(string saveId)
    {
        if (Live?.SaveIds.FirstOrDefault(p => p.Value == saveId).Key is not { } vessel || vessel.IsActive) return null;
        if (vessel.IsTarget) return vessel.Name;
        try
        {
            await _link.SetTargetVesselAsync(vessel.KrpcId);
            return vessel.Name;
        }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes KSP fly a save vessel, found through the live match by save id. Returns null when done (or it's already the
    /// one flown), else why it couldn't: not in the live game (KSP not in flight, or the craft is gone), or KSP said no.
    /// </summary>
    public async Task<string?> SwitchToAsync(string saveId)
    {
        if (!_link.IsConnected) return "Connect to KSP first (KSP › Connect).";
        if (Live?.SaveIds.FirstOrDefault(p => p.Value == saveId).Key is not { } vessel)
            return _link.InFlight ? "That craft isn't in the game now." : "Go to the flight view in KSP first: craft can only be switched to from there.";
        if (vessel.IsActive) return null;
        try
        {
            await _link.SetActiveVesselAsync(vessel.KrpcId);
            return null;
        }
        catch (Exception ex) when (ex is KRPC.Client.RPCException or ArgumentException or InvalidOperationException)
        {
            return $"KSP didn't switch to {vessel.Name}: {ex.Message}";
        }
    }

    /// <summary>The vessel targeted in KSP, or null.</summary>
    public FlightCraft? TargetCraft =>
        _link.Game?.Target is { } target ? new FlightCraft(target.Name, SaveIdOf(target)) : null;

    /// <summary>
    /// A craft's current orbit: live while connected and flying (from the save otherwise), found by save id, or by name
    /// for a craft not in the save yet. Null if it isn't in orbit or can't be found.
    /// </summary>
    public SavedOrbit? OrbitOf(FlightCraft craft) => PathOf(craft) is { IsClosed: true } orbit ? orbit : null;

    /// <summary>Like <see cref="OrbitOf"/>, but also a path that escapes the body (leaving it, or flying past a moon).</summary>
    public SavedOrbit? PathOf(FlightCraft craft)
    {
        SavedOrbit? orbit = null;
        if (UndockedLive(craft) is { } undocked) orbit = undocked.Orbit;
        else if (craft.SaveVesselId is { } id) orbit = FindVessel(id)?.Orbit;
        else orbit = LiveByName(craft)?.Orbit;
        return orbit is { IsPath: true } ? orbit : null;
    }

    /// <summary>
    /// Where a craft is: the body (null when a landed craft's body isn't known), its path there (null on the ground) and
    /// whether it's on the ground (landed, splashed or on the pad). Null if it can't be found.
    /// </summary>
    public (string? Body, SavedOrbit? Path, bool Landed)? WhereIs(FlightCraft craft)
    {
        (string Situation, SavedOrbit? Orbit)? found = null;
        if (UndockedLive(craft) is { } undocked) found = (undocked.Situation, undocked.Orbit);
        else if (craft.SaveVesselId is { } id && FindVessel(id) is { } saved) found = (saved.Situation, saved.Orbit);
        else if (craft.SaveVesselId is null && LiveByName(craft) is { } live) found = (live.Situation, live.Orbit);
        if (found is not var (situation, orbit)) return null;
        var landed = situation is "LANDED" or "SPLASHED" or "PRELAUNCH";
        return (orbit?.BodyName, landed || orbit is not { IsPath: true } ? null : orbit, landed);
    }

    /// <summary>
    /// A craft planned for before it was in the save (no save id), in the live game: the vessel of its name that isn't in
    /// the save yet or, once KSP has saved it, the one being flown with that name, or the only live vessel with it.
    /// </summary>
    private LiveVessel? LiveByName(FlightCraft craft)
    {
        if (_link.Game?.Vessels is not { } vessels) return null;
        var named = vessels.Where(v => v.Name == craft.Name).Take(3).ToList();
        return named.FirstOrDefault(v => Live?.SaveIds.ContainsKey(v) != true)
               ?? named.FirstOrDefault(v => v.IsActive)
               ?? (named is [var only] ? only : null);
    }

    /// <summary>
    /// A craft planned for while docked (its id is a <see cref="DockedCraft.PieceId"/>) that has undocked since KSP last
    /// saved: the live vessel of that name that isn't in the save yet. Null otherwise.
    /// </summary>
    private LiveVessel? UndockedLive(FlightCraft craft)
    {
        if (craft.SaveVesselId is not { } id || !id.Contains('#') || _link.Game?.Vessels is not { } vessels) return null;
        var matches = vessels.Where(v => v.Name == craft.Name && Live?.SaveIds.ContainsKey(v) != true).Take(2).ToList();
        return matches is [var only] ? only : null;
    }

    /// <summary>
    /// Whether two craft are the same ship: the same save vessel (a docked craft that has undocked since is still itself),
    /// or the same name where one of them isn't in the save yet or can't be found in it.
    /// </summary>
    public bool IsSameCraft(FlightCraft? a, FlightCraft? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a == b) return true;
        var foundA = a.SaveVesselId is { } idA ? FindVessel(idA) : null;
        var foundB = b.SaveVesselId is { } idB ? FindVessel(idB) : null;
        if (foundA is not null && foundB is not null) return foundA.Id == foundB.Id || (a.Name == b.Name && (UndockedLive(a) ?? UndockedLive(b)) is not null);
        return a.Name == b.Name;
    }

    /// <summary>The save vessel a live vessel was matched to, or null when it's not in the save.</summary>
    private string? SaveIdOf(LiveVessel vessel)
    {
        if (Live is not { } live) return null;
        if (live.SaveIds.TryGetValue(vessel, out var id)) return id;
        // Not the merge's own object (from an earlier poll): fall back to a unique name.
        var byName = live.SaveIds.Where(p => p.Key.Name == vessel.Name && p.Key.Type == vessel.Type).Select(p => p.Value).ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>Saved ship designs (.craft) in the save's Ships/VAB and Ships/SPH folders, newest first.</summary>
    public IReadOnlyList<CraftFileInfo> Crafts { get => _crafts; private set => SetProperty(ref _crafts, value); }

    /// <summary>Surface gravity of the home planet (Kerbin), for launch TWR.</summary>
    public double HomeSurfaceGravity =>
        StockBodies().Values.FirstOrDefault(b => b.IsDefault) is { } home ? home.Mu / (home.EquatorialRadiusM * home.EquatorialRadiusM) : 9.81;

    /// <summary>One line for the main window: which save, its game date, when it was read, what changed.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Why the save couldn't be read, or null.</summary>
    public string? Problem { get => _problem; private set { if (SetProperty(ref _problem, value)) OnPropertyChanged(nameof(HasProblem)); } }

    public bool HasProblem => Problem is not null;

    /// <summary>Vessels in orbit that aren't imported yet (ships, stations, probes… not debris or asteroids).</summary>
    public int NewVessels { get => _newVessels; private set { if (SetProperty(ref _newVessels, value)) { OnPropertyChanged(nameof(NewVesselsText)); OnPropertyChanged(nameof(HasNewVessels)); } } }

    public bool HasNewVessels => NewVessels > 0;

    public string NewVesselsText => NewVessels == 1 ? "1 new vessel" : $"{NewVessels} new vessels";

    public string? SaveName => _settings.KspSaveName;

    /// <summary>The KSP folder (holds GameData and saves), when set.</summary>
    public string? InstallPath => _settings.KspInstallPath;

    public string? PersistentPath =>
        _settings.KspInstallPath is { } install && _settings.KspSaveName is { } save ? KspSaveReader.PersistentPath(install, save) : null;

    /// <summary>
    /// Stores new settings and starts over with them. Another save swaps in its locations, missions, flights and
    /// constellations (offer to save the open mission first: it belongs to the old save).
    /// </summary>
    public void Apply(AppSettings settings)
    {
        _settingsRepository.Save(settings);
        _settings = _settingsRepository.Load();
        var saveChanged = _database.ActiveSave != _settings.KspSaveName;
        _database.ActiveSave = _settings.KspSaveName;
        _dockedChoices = _settingsRepository.LoadDockedChoices();
        OnPropertyChanged(nameof(Settings));
        OnPropertyChanged(nameof(SaveName));
        if (saveChanged)
        {
            _events.RaiseLocationsChanged(this);
            _events.RaiseSaveChanged();
        }
        Restart();
    }

    /// <summary>Every vessel in the save with what importing it would create (or why it can't be imported).</summary>
    public IReadOnlyList<VesselImport> Candidates()
    {
        if (Save is null || SaveName is null) return [];
        var bodies = StockBodies();
        return Craft.Select(v => SaveImport.Convert(v, SaveName, bodies)).ToList();
    }

    /// <summary>The custom location already following this vessel, if any.</summary>
    public CustomLocation? LinkedLocation(SavedVessel vessel) =>
        _locations.GetAll().FirstOrDefault(l => l.KspSave == SaveName && l.KspVesselId == vessel.Id);

    /// <summary>Adds the vessels as linked custom locations; returns their ids.</summary>
    public IReadOnlyList<long> Import(IEnumerable<VesselImport> imports)
    {
        var ids = imports.Where(i => i.Location is not null).Select(i => _locations.Add(i.Location!)).ToList();
        if (ids.Count > 0)
        {
            _events.RaiseLocationsChanged(this);
            UpdateStatus(updated: 0);
        }
        return ids;
    }

    /// <summary>Imported locations left over: their ship is gone, or another copy follows it.</summary>
    public IReadOnlyList<OldImport> OldImports(Func<CustomLocation, string?> usedBy) =>
        Save is null ? [] : ImportCleanup.Find(_locations.GetAll().Where(l => l.IsLinked && l.KspSave == SaveName), FindVessel, usedBy, l => _locations.GetImages(l.Id).Count > 0);

    /// <summary>Deletes locations, with their pictures.</summary>
    public void Remove(IEnumerable<long> ids)
    {
        var any = false;
        foreach (var id in ids)
        {
            _locations.Delete(id);
            any = true;
        }
        if (!any) return;
        _events.RaiseLocationsChanged(this);
        UpdateStatus(updated: 0);
    }

    /// <summary>Reads the save now (also called by the watcher).</summary>
    public async Task ReloadAsync()
    {
        var path = PersistentPath;
        if (path is null)
        {
            _fileSave = null;
            Save = null;
            Live = null;
            Problem = null;
            Status = "No KSP save chosen — File › Settings to link one.";
            NewVessels = 0;
            return;
        }

        var version = ++_readVersion;
        try
        {
            var save = await Task.Run(() => KspSaveReader.Read(path));
            if (version != _readVersion) return; // settings changed while reading
            _fileSave = save;
            _readAt = DateTime.Now;
            Problem = null;
            ApplyLive(fileChanged: true);
            OnPropertyChanged(nameof(FileSave));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            if (version != _readVersion) return;
            _fileSave = null;
            Save = null;
            Live = null;
            Problem = ex is FileNotFoundException or DirectoryNotFoundException
                ? $"Can't find {path}. Check the KSP folder and save in Settings."
                : $"Couldn't read the save: {ex.Message}";
            Status = $"{SaveName}: not read";
            NewVessels = 0;
        }
    }

    /// <summary>
    /// Publishes the save file with the live game over it (or the file alone when not connected, or when the file is newer).
    /// A live update only replaces <see cref="Save"/> when an orbit or situation changed or the game time moved on by
    /// <see cref="LiveTimeStepS"/>, so panes that re-plan from it don't churn every poll.
    /// </summary>
    private void ApplyLive(bool fileChanged)
    {
        if (_fileSave is not { } file) return;
        var previous = Save;
        if (_link.Game is not { } game || game.Ut < file.Ut || PlayingOtherSave)
        {
            Live = null;
            if (!fileChanged && ReferenceEquals(previous, file)) return;
            Save = file;
        }
        else
        {
            var bodies = StockBodies();
            double? mu(string body) => bodies.GetValueOrDefault(body)?.Mu;
            var merge = LiveMerge.Apply(file, game, previous, mu);
            // Keep the objects so the list doesn't look changed. (Their IsActive/IsTarget may then be stale: look those up
            // in the link's Game by name.)
            if (Live is { } last && SameVessels(last.Unmatched, merge.Unmatched, game.Ut, mu))
                merge = merge with { Unmatched = last.Unmatched };
            var changed = fileChanged || previous is null || Math.Abs(merge.Save.Ut - previous.Ut) >= LiveTimeStepS
                          || !ReferenceEquals(merge.Unmatched, Live?.Unmatched) || VesselsChanged(previous, merge.Save);
            Live = merge;
            if (!changed) return;
            Save = merge.Save;
        }
        UpdateStatus(RefreshLinkedLocations(Save!, previous));
        var moved = FollowMissionShips(Save!, previous); // not inside the ?.Invoke, which skips it with nobody listening
        ShipsFollowed?.Invoke(moved);
    }

    private static bool VesselsChanged(KspSave before, KspSave after) =>
        before.Vessels.Count != after.Vessels.Count
        || before.Vessels.Zip(after.Vessels).Any(p => p.First.Id != p.Second.Id || p.First.Situation != p.Second.Situation
                                                       || !ReferenceEquals(p.First.Orbit, p.Second.Orbit));

    private static bool SameVessels(IReadOnlyList<LiveVessel> a, IReadOnlyList<LiveVessel> b, double ut, Func<string, double?> mu) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Name == p.Second.Name && p.First.Situation == p.Second.Situation
            && (p.First.Orbit, p.Second.Orbit) switch
            {
                (null, null) => true,
                ({ } x, { } y) => LiveMerge.SamePath(x, y, ut, mu),
                _ => false,
            });

    /// <summary>
    /// Moves every location linked to this save onto its vessel's current orbit, relinking ones whose vessel came back
    /// under a new id after docking or undocking (<see cref="VesselRelink"/>; <paramref name="before"/> is the previous
    /// reading). Returns how many changed.
    /// </summary>
    private int RefreshLinkedLocations(KspSave save, KspSave? before)
    {
        var bodies = StockBodies();
        var craft = save.WithDockedCraft(EffectiveDockedChoice).ToList();
        var linked = _locations.GetAll().Where(l => l.IsLinked && l.KspSave == SaveName).ToList();
        var follows = VesselRelink.Follow(linked, save, craft, ReferenceEquals(before, save) ? null : before);
        var updated = 0;
        foreach (var location in linked)
        {
            if (!follows.TryGetValue(location.Id, out var vessel)) continue;
            var relinked = location with { KspVesselId = vessel.Id, KspRootUid = VesselRelink.RootUid(vessel) ?? location.KspRootUid };
            if (relinked != location) _locations.Relink(location.Id, vessel.Id, relinked.KspRootUid);
            // Landed (say): keep the last orbit, but still follow the new id.
            var refreshed = SaveImport.Convert(vessel, SaveName!, bodies).Location is { } current ? SaveImport.Refresh(relinked, current) : relinked;
            if (refreshed == relinked)
            {
                if (relinked.KspVesselId != location.KspVesselId) updated++;
                continue;
            }
            _locations.Update(refreshed);
            updated++;
        }
        if (updated > 0) _events.RaiseLocationsChanged(this);
        return updated;
    }

    /// <summary>
    /// After each reading, once locations and missions are on their ships' ids of now; true when a mission's vessel moved.
    /// </summary>
    public event Action<bool>? ShipsFollowed;

    /// <summary>Keeps missions' linked vessels on their ships, as <see cref="RefreshLinkedLocations"/> does for locations.</summary>
    private bool FollowMissionShips(KspSave save, KspSave? before)
    {
        if (SaveName is not { } name) return false;
        var missions = new MissionRepository(_database);
        var ships = missions.LinkedShips(name);
        if (ships.Count == 0) return false;
        var follows = VesselRelink.Follow(ships.Select(s => s.Link), save, save.WithDockedCraft(EffectiveDockedChoice).ToList(), ReferenceEquals(before, save) ? null : before);
        var moved = false;
        foreach (var mission in ships.GroupBy(s => s.MissionId))
        {
            var changed = new Dictionary<string, (string, string?)>();
            foreach (var (_, tag, link) in mission)
            {
                if (!follows.TryGetValue(link.Key, out var vessel)) continue;
                var root = VesselRelink.RootUid(vessel) ?? link.RootUid;
                if (vessel.Id == link.VesselId && root == link.RootUid) continue;
                changed[tag] = (vessel.Id, root);
                moved |= vessel.Id != link.VesselId;
            }
            if (changed.Count > 0) missions.Relink(mission.Key, changed);
        }
        return moved;
    }

    private void UpdateStatus(int updated)
    {
        if (Save is null) return;
        var linked = _locations.GetAll().Where(l => l.IsLinked && l.KspSave == SaveName).ToList();
        var missing = linked.Count(l => Save.FindVessel(l.KspVesselId!) is null);
        var linkedIds = linked.Select(l => l.KspVesselId).ToHashSet();
        NewVessels = Candidates().Count(c => c.CanImport && SaveImport.IsUsuallyWanted(c.Vessel) && !linkedIds.Contains(c.Vessel.Id));

        var parts = new List<string>
        {
            $"{SaveName} · {GameCalendar.Kerbin.FormatDay(Save.Ut)}",
            IsLive ? "live from KSP" : $"read {_readAt:t}",
            linked.Count == 1 ? "1 linked location" : $"{linked.Count} linked locations",
        };
        if (updated > 0) parts.Add($"{updated} updated");
        if (missing > 0) parts.Add($"{missing} no longer in the save");
        if (_settings.WatchSave) parts.Add("watching");
        Status = string.Join(" · ", parts);
    }

    public Dictionary<string, CelestialBody> StockBodies()
    {
        var system = _bodies.GetSystems().FirstOrDefault(s => s.Name == BodyRepository.StockSystemName);
        return system is null ? [] : _bodies.GetBodies(system.Id).ToDictionary(b => b.Name);
    }

    private void Restart()
    {
        StopWatching();
        if (_settings.WatchSave && PersistentPath is { } path && Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
        {
            _watcher = new FileSystemWatcher(dir, KspSaveReader.PersistentFileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            FileSystemEventHandler changed = (_, _) => Dispatch();
            _watcher.Changed += changed;
            _watcher.Created += changed;
            _watcher.Renamed += (_, _) => Dispatch();
            _watcher.EnableRaisingEvents = true;
        }
        if (_settings.WatchSave && _settings.KspInstallPath is { } install && _settings.KspSaveName is { } saveName
            && CraftReader.ShipsFolder(install, saveName) is var ships && Directory.Exists(ships))
        {
            _shipsWatcher = new FileSystemWatcher(ships, "*.craft")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            FileSystemEventHandler changed = (_, _) => DispatchShips();
            _shipsWatcher.Changed += changed;
            _shipsWatcher.Created += changed;
            _shipsWatcher.Deleted += changed;
            _shipsWatcher.Renamed += (_, _) => DispatchShips();
            _shipsWatcher.EnableRaisingEvents = true;
        }
        RefreshCrafts();
        _ = _parts.EnsureCurrentAsync(_settings.KspInstallPath);
        _ = ReloadAsync();
        RestartLiveSaveCheck();
    }

    /// <summary>Watcher events arrive on a worker thread; restart the debounce on the UI thread.</summary>
    private void Dispatch() => _debounce.Dispatcher.BeginInvoke(() =>
    {
        _debounce.Stop();
        _debounce.Start();
    });

    private void DispatchShips() => _shipsDebounce.Dispatcher.BeginInvoke(() =>
    {
        _shipsDebounce.Stop();
        _shipsDebounce.Start();
    });

    /// <summary>Lists the design files again; always a new list, so listeners rebuild even when only a file's contents changed.</summary>
    public void RefreshCrafts() =>
        Crafts = _settings.KspInstallPath is { } install && _settings.KspSaveName is { } save ? CraftReader.FindCrafts(install, save) : [];

    private void StopWatching()
    {
        _debounce.Stop();
        _shipsDebounce.Stop();
        _watcher?.Dispose();
        _watcher = null;
        _shipsWatcher?.Dispose();
        _shipsWatcher = null;
    }

    public void Dispose()
    {
        StopWatching();
        StopWatchingSaves();
    }
}
