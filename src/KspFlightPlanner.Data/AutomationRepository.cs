using System.Text.Json;
using KspFlightPlanner.Core.Dispatch;

namespace KspFlightPlanner.Data;

/// <summary>The active KSP save's automations and their steps (docs/DISPATCHER.md). Where each has got to is kept in the KSP save, not here.</summary>
public sealed class AutomationRepository(PlannerDatabase database)
{
    public IReadOnlyList<Automation> GetAll()
    {
        if (database.ActiveSave is not { } save) return [];
        using var connection = database.Open();
        var steps = new Dictionary<long, List<AutomationStep>>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.automation_id, s.job_id, s.craft_id, s.craft_name, s.place_id, s.place_name, s.settings, s.conditions
                FROM automation_steps s JOIN automations a ON a.id = s.automation_id WHERE a.ksp_save = $save ORDER BY s.automation_id, s.position;
                """;
            cmd.Parameters.AddWithValue("$save", save);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!steps.TryGetValue(r.GetInt64(0), out var list)) steps[r.GetInt64(0)] = list = [];
                list.Add(new AutomationStep(r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
                    JobRepository.Values(r.GetString(6)), JsonSerializer.Deserialize<List<StepCondition>>(r.GetString(7)) ?? []));
            }
        }
        using var all = connection.CreateCommand();
        all.CommandText = "SELECT id, name, repeats, ask_before_trips FROM automations WHERE ksp_save = $save ORDER BY id;";
        all.Parameters.AddWithValue("$save", save);
        using var reader = all.ExecuteReader();
        var automations = new List<Automation>();
        while (reader.Read())
            automations.Add(new Automation(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2) == 1, reader.GetInt64(3) == 1,
                steps.GetValueOrDefault(reader.GetInt64(0)) ?? []));
        return automations;
    }

    /// <summary>Adds an automation (id 0) or replaces one with its steps. Returns its id.</summary>
    public long Save(Automation automation)
    {
        var save = database.ActiveSave ?? throw new InvalidOperationException("Link a KSP save first: an automation belongs to one.");
        using var connection = database.Open();
        using var tx = connection.BeginTransaction();
        var id = automation.Id;
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = id == 0
                ? "INSERT INTO automations (ksp_save, name, repeats, ask_before_trips) VALUES ($save, $name, $repeats, $ask) RETURNING id;"
                : "UPDATE automations SET name = $name, repeats = $repeats, ask_before_trips = $ask WHERE id = $id AND ksp_save = $save RETURNING id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$save", save);
            cmd.Parameters.AddWithValue("$name", automation.Name);
            cmd.Parameters.AddWithValue("$repeats", automation.Repeats ? 1 : 0);
            cmd.Parameters.AddWithValue("$ask", automation.AskBeforeTrips ? 1 : 0);
            id = cmd.ExecuteScalar() is long saved ? saved : throw new InvalidOperationException("That automation isn't in this save any more.");
        }
        using (var clear = connection.CreateCommand())
        {
            clear.Transaction = tx;
            clear.CommandText = "DELETE FROM automation_steps WHERE automation_id = $id;";
            clear.Parameters.AddWithValue("$id", id);
            clear.ExecuteNonQuery();
        }
        for (var i = 0; i < automation.Steps.Count; i++)
        {
            var s = automation.Steps[i];
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO automation_steps (automation_id, position, job_id, craft_id, craft_name, place_id, place_name, settings, conditions)
                VALUES ($id, $position, $job, $craft, $craftName, $place, $placeName, $settings, $conditions);
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$position", i);
            cmd.Parameters.AddWithValue("$job", s.JobId);
            cmd.Parameters.AddWithValue("$craft", s.CraftId);
            cmd.Parameters.AddWithValue("$craftName", s.CraftName);
            cmd.Parameters.AddWithValue("$place", s.PlaceId);
            cmd.Parameters.AddWithValue("$placeName", s.PlaceName);
            cmd.Parameters.AddWithValue("$settings", JsonSerializer.Serialize(s.Settings));
            cmd.Parameters.AddWithValue("$conditions", JsonSerializer.Serialize(s.Conditions));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return id;
    }

    public void Delete(long id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM automations WHERE id = $id AND ksp_save = $save;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$save", (object?)database.ActiveSave ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
