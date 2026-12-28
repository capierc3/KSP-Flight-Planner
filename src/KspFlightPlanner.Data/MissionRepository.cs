using System.Globalization;
using System.Text.Json;
using KspFlightPlanner.Core;
using KspFlightPlanner.Core.Ksp;

namespace KspFlightPlanner.Data;

public sealed record SavedMission(long Id, string Name, MissionDefinition Definition, DateTime CreatedUtc, DateTime UpdatedUtc)
{
    /// <summary>Its program, number, state and dates.</summary>
    public MissionInfo Info { get; init; } = new();

    public override string ToString() => Name;
}

/// <summary>
/// What a mission is beyond its route: the program it's part of and its number there, where it is in its life, when it
/// started and ended and how. <see cref="IsRecord"/>: a past mission kept as a record, with no steps to plan.
/// </summary>
public sealed record MissionInfo(long? ProgramId = null, string? Number = null, MissionState State = MissionState.Draft,
    double? StartedUt = null, double? FinishedUt = null, string? Outcome = null, bool IsRecord = false)
{
    /// <summary>The missions it needs done (or flying) first, by id ("JE III needs JE I and JE II in orbit").</summary>
    public IReadOnlyList<long> Needs { get; init; } = [];

    /// <summary>Its report: type, purpose, objectives, risks, how it went.</summary>
    public MissionReport Report { get; init; } = new();

    public bool Equals(MissionInfo? other) =>
        other is not null && ProgramId == other.ProgramId && Number == other.Number && State == other.State && StartedUt == other.StartedUt
        && FinishedUt == other.FinishedUt && Outcome == other.Outcome && IsRecord == other.IsRecord && Needs.SequenceEqual(other.Needs)
        && Report.Equals(other.Report);

    public override int GetHashCode() => HashCode.Combine(ProgramId, Number, State, StartedUt, FinishedUt, Outcome, IsRecord, Needs.Count);
}

/// <summary>A run of numbered missions, such as Jool Exploration (JE I, JE II…).</summary>
public sealed record MissionProgram(long Id, string Name, string Code = "", string? Notes = null, int SortOrder = 0)
{
    /// <summary>Its report beyond the name, code and overview (<see cref="Notes"/>).</summary>
    public ProgramReport Report { get; init; } = new();

    public override string ToString() => Name;
}

public sealed class DvMapRepository(PlannerDatabase database)
{
    /// <summary>
    /// The Δv map for a system with the user's custom locations attached and edits applied,
    /// or null if the system has none.
    /// </summary>
    public DeltaVMap? GetMap(string systemName = BodyRepository.StockSystemName)
    {
        var nodes = ReadSeededNodes(systemName);
        if (nodes.Count == 0) return null;

        var overrides = ReadOverrides();
        var bodies = BodiesByName(systemName);
        var seeded = new DeltaVMap(nodes);
        foreach (var location in new CustomLocationRepository(database).GetAll())
        {
            try
            {
                var node = CustomLocations.Place(location, seeded, bodies);
                nodes.Add(overrides.TryGetValue(node.Key, out var dv) ? node with { DvFromParent = dv } : node);
            }
            catch (ArgumentException)
            {
                // Invalid for this body (e.g. inside the atmosphere); left off the map.
            }
        }

        var byId = nodes.ToDictionary(n => n.Id);
        return new DeltaVMap(nodes.Select(n =>
        {
            var edited = !n.IsCustom && overrides.TryGetValue(n.Key, out var dv) ? n with { DvFromParent = dv } : n;
            return edited with
            {
                OrbitRadiusM = OrbitRadius(n, byId, bodies),
                BodyOrbitRadiusM = bodies.TryGetValue(n.BodyName, out var b) ? b.Orbit?.SemiMajorAxisM : null,
            };
        }));
    }

    /// <summary>
    /// How far a stop is from the centre of its parent node's body, so the map can be drawn nearest-first.
    /// Same body as the parent (low orbits, stations, escape node): radius from that body. Another body
    /// (a moon or planet intercept): that body's orbit. The star itself: 0, so it sorts first.
    /// </summary>
    private static double? OrbitRadius(DvMapNode node, Dictionary<long, DvMapNode> byId, Dictionary<string, Core.Models.CelestialBody> bodies)
    {
        if (node.ParentId is not { } pid || !bodies.TryGetValue(node.BodyName, out var body)) return null;
        var parent = byId[pid];
        if (node.BodyName == parent.BodyName)
            return node.Kind == "Elliptical" ? body.SoiRadiusM : body.EquatorialRadiusM + (node.AltitudeM ?? 0);
        if (node.IsCustom) return body.EquatorialRadiusM + (node.AltitudeM ?? 0); // orbit around the star
        return body.Orbit?.SemiMajorAxisM ?? 0;
    }

    /// <summary>Bodies that can host a custom location (have a low orbit on the map), with their physical data.</summary>
    public IReadOnlyList<CelestialBodyOption> GetCustomLocationBodies(string systemName = BodyRepository.StockSystemName)
    {
        var nodes = ReadSeededNodes(systemName);
        var bodies = BodiesByName(systemName);
        return nodes.Where(n => n.Kind == "LowOrbit" && bodies.ContainsKey(n.BodyName))
            .Select(n => new CelestialBodyOption(bodies[n.BodyName], n))
            .ToList();
    }

    private List<DvMapNode> ReadSeededNodes(string systemName)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT n.id, n.key, n.parent_id, n.body_name, n.kind, n.label, n.dv_from_parent, n.plane_change_dv,
                   n.aerobrake_down, n.aerobrake_up, n.jet_possible, n.flight_time, n.altitude_m
            FROM dv_map_nodes n
            JOIN star_systems s ON s.id = n.system_id
            WHERE s.name = $system
            ORDER BY n.sort_order;
            """;
        cmd.Parameters.AddWithValue("$system", systemName);
        using var reader = cmd.ExecuteReader();
        var nodes = new List<DvMapNode>();
        while (reader.Read())
        {
            var mapDv = reader.GetDouble(6);
            nodes.Add(new DvMapNode
            {
                Id = reader.GetInt64(0),
                Key = reader.GetString(1),
                ParentId = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                BodyName = reader.GetString(3),
                Kind = reader.GetString(4),
                Label = reader.GetString(5),
                MapDvFromParent = mapDv,
                DvFromParent = mapDv,
                PlaneChangeDv = reader.GetDouble(7),
                AerobrakeDown = reader.GetInt64(8) != 0,
                AerobrakeUp = reader.GetInt64(9) != 0,
                JetEnginesPossible = reader.GetInt64(10) != 0,
                FlightTime = reader.IsDBNull(11) ? null : reader.GetString(11),
                AltitudeM = reader.IsDBNull(12) ? null : reader.GetDouble(12),
            });
        }
        return nodes;
    }

    private Dictionary<string, double> ReadOverrides()
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT node_key, dv_from_parent FROM dv_map_overrides;";
        using var reader = cmd.ExecuteReader();
        var result = new Dictionary<string, double>();
        while (reader.Read()) result[reader.GetString(0)] = reader.GetDouble(1);
        return result;
    }

    private Dictionary<string, Core.Models.CelestialBody> BodiesByName(string systemName)
    {
        var repo = new BodyRepository(database);
        var system = repo.GetSystems().FirstOrDefault(s => s.Name == systemName);
        return system is null ? [] : repo.GetBodies(system.Id).ToDictionary(b => b.Name);
    }

    /// <summary>Replaces the map value of the edge owned by <paramref name="nodeKey"/>; null restores the map value.</summary>
    public void SetOverride(string nodeKey, double? dv)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        if (dv is { } value)
        {
            cmd.CommandText = """
                INSERT INTO dv_map_overrides (node_key, dv_from_parent, updated_utc) VALUES ($key, $dv, $now)
                ON CONFLICT(node_key) DO UPDATE SET dv_from_parent = $dv, updated_utc = $now;
                """;
            cmd.Parameters.AddWithValue("$dv", value);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }
        else
        {
            cmd.CommandText = "DELETE FROM dv_map_overrides WHERE node_key = $key;";
        }
        cmd.Parameters.AddWithValue("$key", nodeKey);
        cmd.ExecuteNonQuery();
    }

    public void ClearOverrides()
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM dv_map_overrides;";
        cmd.ExecuteNonQuery();
    }
}

/// <summary>Saved missions of the active save (<see cref="PlannerDatabase.ActiveSave"/>) and shared ones.</summary>
public sealed class MissionRepository(PlannerDatabase database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Every readable saved mission, most recently saved first.</summary>
    public IReadOnlyList<SavedMission> GetAll() => Read(null);

    public SavedMission? Get(long id) => Read(id).FirstOrDefault();

    public long Add(string name, MissionDefinition definition, MissionInfo? info = null)
    {
        info ??= new MissionInfo();
        using var connection = database.Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO saved_missions (name, definition_json, ksp_save, program_id, number, state, started_ut, finished_ut, outcome, is_record,
                                        needs, report_json, created_utc, updated_utc)
            VALUES ($name, $json, $active_save, $program, $number, $state, $started, $finished, $outcome, $record, $needs, $report, $now, $now) RETURNING id;
            """;
        database.AddSave(cmd);
        AddMission(cmd, name, definition, info);
        var id = Convert.ToInt64(cmd.ExecuteScalar());
        WriteVessels(connection, tx, id, definition);
        tx.Commit();
        return id;
    }

    /// <summary>Saves over an existing mission. Returns false if it no longer exists (deleted meanwhile).</summary>
    /// <param name="info">Its program, state…; null leaves them as stored.</param>
    public bool Update(long id, string name, MissionDefinition definition, MissionInfo? info = null)
    {
        using var connection = database.Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = info is null
            ? "UPDATE saved_missions SET name = $name, definition_json = $json, updated_utc = $now WHERE id = $id;"
            : """
              UPDATE saved_missions SET name = $name, definition_json = $json, program_id = $program, number = $number, state = $state,
                  started_ut = $started, finished_ut = $finished, outcome = $outcome, is_record = $record, needs = $needs, report_json = $report, updated_utc = $now
              WHERE id = $id;
              """;
        cmd.Parameters.AddWithValue("$id", id);
        AddMission(cmd, name, definition, info ?? new MissionInfo());
        if (cmd.ExecuteNonQuery() != 1) return false;
        WriteVessels(connection, tx, id, definition);
        tx.Commit();
        return true;
    }

    /// <summary>
    /// Marks the stops at <paramref name="stopIndexes"/> (and the stop events at <paramref name="events"/>) flown at
    /// <paramref name="ut"/>, keeping any mark they already have (a step ticked by hand stays "marked by you"). Returns the mission as stored, or null when it's gone.
    /// </summary>
    public SavedMission? MarkFlown(long id, IEnumerable<int> stopIndexes, double? ut, IEnumerable<(int Stop, int Event)>? events = null)
    {
        if (Get(id) is not { } mission) return null;
        var stops = mission.Definition.Stops.ToList();
        var changed = false;
        foreach (var i in stopIndexes.Distinct())
        {
            if (i < 1 || i >= stops.Count || stops[i].Done is not null) continue;
            stops[i] = stops[i] with { Done = new StepDone(DoneHow.Flown, ut) };
            changed = true;
        }
        foreach (var (i, e) in events ?? [])
        {
            if (i < 0 || i >= stops.Count || stops[i].Events is not { } list || e < 0 || e >= list.Count || list[e].Done is not null) continue;
            var marked = list.ToList();
            marked[e] = marked[e] with { Done = new StepDone(DoneHow.Flown, ut) };
            stops[i] = stops[i] with { Events = marked };
            changed = true;
        }
        if (!changed) return mission;
        var definition = mission.Definition with { Stops = stops };
        Update(id, mission.Name, definition);
        return mission with { Definition = definition };
    }

    /// <summary>
    /// A mission starting to be flown: a Draft or Ready one becomes In flight, started at <paramref name="ut"/> unless it
    /// has a start date already. Returns its info as stored now (null when it's gone).
    /// </summary>
    public MissionInfo? StartFlying(long id, double? ut)
    {
        if (Get(id) is not { } mission) return null;
        var info = mission.Info;
        if (info.State is not (MissionState.Draft or MissionState.Ready)) return info;
        info = info with { State = MissionState.InFlight, StartedUt = info.StartedUt ?? ut };
        Update(id, mission.Name, mission.Definition, info);
        return info;
    }

    public void Delete(long id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM mission_vessels WHERE mission_id = $id; DELETE FROM saved_missions WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Save vessels (by id) that missions other than <paramref name="exceptMission"/> already link, with the name of the
    /// mission each is in.
    /// </summary>
    public IReadOnlyDictionary<string, string> LinkedVessels(long? exceptMission = null)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT v.save_vessel_id, m.name FROM mission_vessels v JOIN saved_missions m ON m.id = v.mission_id
            WHERE v.save_vessel_id IS NOT NULL AND {PlannerDatabase.InActiveSave("m.")} AND ($except IS NULL OR m.id <> $except)
            ORDER BY m.updated_utc;
            """;
        database.AddSave(cmd);
        cmd.Parameters.AddWithValue("$except", (object?)exceptMission ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        var result = new Dictionary<string, string>();
        while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);
        return result;
    }

    /// <summary>
    /// The vessels one KSP save's missions link, to keep on their ships. A mission that's over goes by root part only: a new
    /// ship of the same name isn't the one it flew.
    /// </summary>
    public IReadOnlyList<(long MissionId, string Tag, ShipLink Link)> LinkedShips(string kspSave)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT v.mission_id, v.tag, v.name, v.save_vessel_id, v.root_uid, m.state IN ('Done', 'Failed') OR m.is_record
            FROM mission_vessels v JOIN saved_missions m ON m.id = v.mission_id
            WHERE v.save_vessel_id <> '' AND m.ksp_save = $save ORDER BY v.mission_id, v.sort_order;
            """;
        cmd.Parameters.AddWithValue("$save", kspSave);
        using var reader = cmd.ExecuteReader();
        var result = new List<(long, string, ShipLink)>();
        while (reader.Read())
            result.Add((reader.GetInt64(0), reader.GetString(1),
                new ShipLink(result.Count, reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), ByName: reader.GetInt64(5) == 0)));
        return result;
    }

    /// <summary>
    /// Puts a mission's vessels (by tag) on their ships' ids of now. A design that is the linked craft itself moves along.
    /// Not an edit by the player, so the mission's saved date stays.
    /// </summary>
    public void Relink(long id, IReadOnlyDictionary<string, (string VesselId, string? RootUid)> ships)
    {
        if (Get(id) is not { } mission) return;
        var definition = mission.Definition;
        var designPath = definition.DesignPath;
        var vessels = definition.AllVessels.Select(v =>
        {
            if (v.SaveVesselId is null || !ships.TryGetValue(v.Tag, out var ship)) return v;
            var own = "vessel:" + v.SaveVesselId;
            if (designPath == own) designPath = "vessel:" + ship.VesselId;
            return v with { SaveVesselId = ship.VesselId, RootUid = ship.RootUid, DesignPath = v.DesignPath == own ? "vessel:" + ship.VesselId : v.DesignPath };
        }).ToList();
        definition = definition with { Vessels = vessels, DesignPath = designPath };
        using var connection = database.Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE saved_missions SET definition_json = $json WHERE id = $id;";
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(definition, Json));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        WriteVessels(connection, tx, id, definition);
        tx.Commit();
    }

    /// <summary>
    /// Save vessels that missions fly with a saved design (docs/DESIGNS.md): the vessel's save id, the design's craft file
    /// and the mission's name. A mission vessel linked to a save vessel but no design of its own isn't one.
    /// </summary>
    public IReadOnlyList<(string VesselId, string DesignPath, string Mission)> DesignLinks()
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT v.save_vessel_id, v.design_path, m.name FROM mission_vessels v JOIN saved_missions m ON m.id = v.mission_id
            WHERE v.save_vessel_id IS NOT NULL AND v.design_path IS NOT NULL AND v.design_path NOT LIKE 'vessel:%'
              AND {PlannerDatabase.InActiveSave("m.")}
            ORDER BY m.updated_utc;
            """;
        database.AddSave(cmd);
        using var reader = cmd.ExecuteReader();
        var result = new List<(string, string, string)>();
        while (reader.Read()) result.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return result;
    }

    // ---------------- Programs ----------------

    /// <summary>The active save's programs (and shared ones), in their order.</summary>
    public IReadOnlyList<MissionProgram> GetPrograms()
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT id, name, code, notes, sort_order, report_json FROM programs WHERE {PlannerDatabase.InActiveSave()} ORDER BY sort_order, name;";
        database.AddSave(cmd);
        using var reader = cmd.ExecuteReader();
        var list = new List<MissionProgram>();
        while (reader.Read())
            list.Add(new MissionProgram(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt32(4)) { Report = ReadReport(reader.IsDBNull(5) ? null : reader.GetString(5)) });
        return list;
    }

    public long AddProgram(string name, string code = "", string? notes = null, ProgramReport? report = null)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO programs (name, code, notes, report_json, ksp_save, sort_order, created_utc)
            VALUES ($name, $code, $notes, $report, $active_save,
                    (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM programs WHERE {PlannerDatabase.InActiveSave()}), $now)
            RETURNING id;
            """;
        database.AddSave(cmd);
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$notes", (object?)notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$report", JsonSerializer.Serialize(report ?? new ProgramReport(), Json));
        cmd.Parameters.AddWithValue("$now", Now());
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void UpdateProgram(MissionProgram program)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE programs SET name = $name, code = $code, notes = $notes, report_json = $report, sort_order = $order WHERE id = $id;";
        cmd.Parameters.AddWithValue("$report", JsonSerializer.Serialize(program.Report, Json));
        cmd.Parameters.AddWithValue("$id", program.Id);
        cmd.Parameters.AddWithValue("$name", program.Name);
        cmd.Parameters.AddWithValue("$code", program.Code);
        cmd.Parameters.AddWithValue("$notes", (object?)program.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$order", program.SortOrder);
        cmd.ExecuteNonQuery();
    }

    // ---------------- Flags ----------------

    /// <summary>A program's flag (PNG), or null.</summary>
    public byte[]? GetProgramFlag(long id) => GetFlag("programs", id);

    /// <summary>Sets (or with null clears) a program's flag.</summary>
    public void SetProgramFlag(long id, byte[]? png) => SetFlag("programs", id, png);

    /// <summary>A mission's patch (PNG), or null.</summary>
    public byte[]? GetMissionFlag(long id) => GetFlag("saved_missions", id);

    /// <summary>Sets (or with null clears) a mission's patch.</summary>
    public void SetMissionFlag(long id, byte[]? png) => SetFlag("saved_missions", id, png);

    private byte[]? GetFlag(string table, long id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT flag_png FROM {table} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() as byte[];
    }

    private void SetFlag(string table, long id, byte[]? png)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"UPDATE {table} SET flag_png = $png WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$png", (object?)png ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Deletes a program; its missions stay, with no program.</summary>
    public void DeleteProgram(long id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE saved_missions SET program_id = NULL WHERE program_id = $id; DELETE FROM programs WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The number the next mission of a program gets: its code and the next Roman numeral ("JE IV").</summary>
    public string NextNumber(MissionProgram program)
    {
        var count = GetAll().Count(m => m.Info.ProgramId == program.Id);
        var code = string.IsNullOrWhiteSpace(program.Code) ? program.Name : program.Code.Trim();
        return ProgramCodes.Number(code, count + 1, program.Report.Numbering);
    }

    /// <summary>1 → I, 4 → IV, 14 → XIV. Numbers past 3999 are written as digits.</summary>
    public static string Roman(int n) => ProgramCodes.Roman(n);

    /// <summary>A stored report; an unreadable or missing one is a fresh report (pre-release data).</summary>
    private static ProgramReport ReadReport(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ProgramReport();
        try { return JsonSerializer.Deserialize<ProgramReport>(json, Json) ?? new ProgramReport(); }
        catch (JsonException) { return new ProgramReport(); }
    }

    private static MissionReport ReadMissionReport(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new MissionReport();
        try { return JsonSerializer.Deserialize<MissionReport>(json, Json) ?? new MissionReport(); }
        catch (JsonException) { return new MissionReport(); }
    }

    private static void AddMission(Microsoft.Data.Sqlite.SqliteCommand cmd, string name, MissionDefinition definition, MissionInfo info)
    {
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(definition, Json));
        cmd.Parameters.AddWithValue("$now", Now());
        cmd.Parameters.AddWithValue("$program", (object?)info.ProgramId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$number", (object?)info.Number ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$state", info.State.ToString());
        cmd.Parameters.AddWithValue("$started", (object?)info.StartedUt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$finished", (object?)info.FinishedUt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$outcome", (object?)info.Outcome ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$record", info.IsRecord ? 1 : 0);
        cmd.Parameters.AddWithValue("$report", info.Report.IsEmpty ? DBNull.Value : JsonSerializer.Serialize(info.Report, Json));
        cmd.Parameters.AddWithValue("$needs", info.Needs.Count == 0 ? DBNull.Value : string.Join(",", info.Needs.Select(n => n.ToString(CultureInfo.InvariantCulture))));
    }

    private static void WriteVessels(Microsoft.Data.Sqlite.SqliteConnection connection, Microsoft.Data.Sqlite.SqliteTransaction tx, long id,
        MissionDefinition definition)
    {
        using var clear = connection.CreateCommand();
        clear.Transaction = tx;
        clear.CommandText = "DELETE FROM mission_vessels WHERE mission_id = $id;";
        clear.Parameters.AddWithValue("$id", id);
        clear.ExecuteNonQuery();
        var order = 0;
        foreach (var vessel in definition.AllVessels)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR REPLACE INTO mission_vessels (mission_id, tag, name, design_path, save_vessel_id, root_uid, joins_at_stop, sort_order)
                VALUES ($id, $tag, $name, $design, $pid, $root, $joins, $order);
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$tag", vessel.Tag);
            cmd.Parameters.AddWithValue("$name", vessel.Name);
            cmd.Parameters.AddWithValue("$design", (object?)vessel.DesignPath ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pid", (object?)vessel.SaveVesselId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$root", (object?)vessel.RootUid ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$joins", (object?)vessel.JoinsAtStop ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$order", order++);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>The definition as stored, for telling whether a mission has unsaved changes.</summary>
    public static string Serialize(MissionDefinition definition) => JsonSerializer.Serialize(definition, Json);

    private List<SavedMission> Read(long? id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT id, name, definition_json, created_utc, updated_utc, program_id, number, state, started_ut, finished_ut, outcome, is_record, needs, report_json" +
                          " FROM saved_missions" +
                          $" WHERE {PlannerDatabase.InActiveSave()}" + (id is null ? "" : " AND id = $id") + " ORDER BY updated_utc DESC, id DESC;";
        database.AddSave(cmd);
        if (id is { } value) cmd.Parameters.AddWithValue("$id", value);
        using var reader = cmd.ExecuteReader();
        var list = new List<SavedMission>();
        while (reader.Read())
        {
            MissionDefinition? definition;
            try { definition = JsonSerializer.Deserialize<MissionDefinition>(reader.GetString(2), Json); }
            catch (JsonException) { continue; }
            var info = new MissionInfo(
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                Enum.TryParse<MissionState>(reader.GetString(7), out var state) ? state : MissionState.Draft,
                reader.IsDBNull(8) ? null : reader.GetDouble(8),
                reader.IsDBNull(9) ? null : reader.GetDouble(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.GetInt64(11) != 0)
            {
                Needs = reader.IsDBNull(12) ? [] : reader.GetString(12).Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(n => long.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0).Where(v => v > 0).ToList(),
                Report = ReadMissionReport(reader.IsDBNull(13) ? null : reader.GetString(13)),
            };
            // A mission needs somewhere to start and somewhere to go; a record of a past one only a start.
            if (definition?.Stops is not { Count: >= 1 } || definition.Stops.Count < 2 && !info.IsRecord) continue;
            list.Add(new SavedMission(reader.GetInt64(0), reader.GetString(1), definition, Utc(reader.GetString(3)), Utc(reader.GetString(4))) { Info = info });
        }
        return list;
    }

    private static string Now() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static DateTime Utc(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
