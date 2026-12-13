using System.Globalization;
using KspFlightPlanner.Core.Models;
using Microsoft.Data.Sqlite;

namespace KspFlightPlanner.Data;

/// <summary>Relay groups (docs/RELAY-KEEPING.md) of the active save (<see cref="PlannerDatabase.ActiveSave"/>) and shared ones.</summary>
public sealed class RelayGroupRepository(PlannerDatabase database)
{
    /// <summary>A group was added, changed or deleted (the fleet list and the Relay groups pane both follow).</summary>
    public event Action? Changed;

    public IReadOnlyList<RelayGroup> GetAll()
    {
        using var connection = database.Open();
        var members = new Dictionary<long, List<string>>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT m.group_id, m.craft_id FROM relay_group_members m
                JOIN relay_groups g ON g.id = m.group_id
                WHERE {PlannerDatabase.InActiveSave("g.")}
                ORDER BY m.group_id, m.position;
                """;
            database.AddSave(cmd);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                if (!members.TryGetValue(id, out var list)) members[id] = list = [];
                list.Add(reader.GetString(1));
            }
        }
        using var groups = connection.CreateCommand();
        groups.CommandText = $"""
            SELECT id, name, body_name, orbit_choice, altitude_m, constellation_id, time_limit_days, ring_turn_deg, decisions
            FROM relay_groups WHERE {PlannerDatabase.InActiveSave()} ORDER BY body_name, name;
            """;
        database.AddSave(groups);
        using var rows = groups.ExecuteReader();
        var result = new List<RelayGroup>();
        while (rows.Read())
        {
            var id = rows.GetInt64(0);
            result.Add(new RelayGroup
            {
                Id = id,
                Name = rows.GetString(1),
                BodyName = rows.GetString(2),
                MemberIds = members.GetValueOrDefault(id) ?? [],
                Formation = new RelayFormation
                {
                    OrbitChoice = rows.GetString(3),
                    AltitudeM = rows.IsDBNull(4) ? null : rows.GetDouble(4),
                    ConstellationId = rows.IsDBNull(5) ? null : rows.GetInt64(5),
                    TimeLimitDays = rows.GetDouble(6),
                    RingTurnDeg = rows.IsDBNull(7) ? null : rows.GetDouble(7),
                    Decisions = RelayFormation.ParseDecisions(rows.GetString(8)),
                },
            });
        }
        return result;
    }

    /// <summary>Inserts the group with its members (in the active save) and returns its new id.</summary>
    public long Add(RelayGroup group)
    {
        using var connection = database.Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO relay_groups (name, body_name, orbit_choice, altitude_m, constellation_id, time_limit_days, ring_turn_deg, decisions, ksp_save, created_utc)
            VALUES ($name, $body, $choice, $alt, $constellation, $limit, $turn, $decisions, $active_save, $created)
            RETURNING id;
            """;
        database.AddSave(cmd);
        cmd.Parameters.AddWithValue("$name", group.Name);
        cmd.Parameters.AddWithValue("$body", group.BodyName);
        AddFormation(cmd, group.Formation);
        cmd.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        var id = Convert.ToInt64(cmd.ExecuteScalar());
        WriteMembers(connection, tx, id, group.MemberIds);
        tx.Commit();
        Changed?.Invoke();
        return id;
    }

    /// <summary>Saves the group's name and members.</summary>
    public void Update(RelayGroup group)
    {
        using var connection = database.Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE relay_groups SET name = $name, orbit_choice = $choice, altitude_m = $alt, constellation_id = $constellation,
                time_limit_days = $limit, ring_turn_deg = $turn, decisions = $decisions
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$name", group.Name);
        AddFormation(cmd, group.Formation);
        cmd.Parameters.AddWithValue("$id", group.Id);
        cmd.ExecuteNonQuery();
        WriteMembers(connection, tx, group.Id, group.MemberIds);
        tx.Commit();
        Changed?.Invoke();
    }

    public void Delete(long id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM relay_group_members WHERE group_id = $id; DELETE FROM relay_groups WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
        Changed?.Invoke();
    }

    private static void AddFormation(SqliteCommand cmd, RelayFormation f)
    {
        cmd.Parameters.AddWithValue("$choice", f.OrbitChoice);
        cmd.Parameters.AddWithValue("$alt", (object?)f.AltitudeM ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$constellation", (object?)f.ConstellationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", f.TimeLimitDays);
        cmd.Parameters.AddWithValue("$turn", (object?)f.RingTurnDeg ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$decisions", f.DecisionsText);
    }

    private static void WriteMembers(SqliteConnection connection, SqliteTransaction tx, long groupId, IReadOnlyList<string> members)
    {
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM relay_group_members WHERE group_id = $id;";
            clear.Parameters.AddWithValue("$id", groupId);
            clear.ExecuteNonQuery();
        }
        var position = 0;
        foreach (var craft in members.Distinct())
        {
            using var add = connection.CreateCommand();
            add.Transaction = tx;
            add.CommandText = "INSERT INTO relay_group_members (group_id, craft_id, position) VALUES ($id, $craft, $pos);";
            add.Parameters.AddWithValue("$id", groupId);
            add.Parameters.AddWithValue("$craft", craft);
            add.Parameters.AddWithValue("$pos", position++);
            add.ExecuteNonQuery();
        }
    }
}
