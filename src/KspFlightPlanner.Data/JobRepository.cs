using System.Text.Json;
using KspFlightPlanner.Core.Dispatch;
using Microsoft.Data.Sqlite;

namespace KspFlightPlanner.Data;

/// <summary>
/// The Jobs and what each needs (docs/DISPATCHER.md), read by the Dispatcher and by Kerbal Resources: the built-in ones,
/// and the active KSP save's own.
/// </summary>
public sealed class JobRepository(PlannerDatabase database)
{
    public IReadOnlyList<DispatchJob> GetJobs()
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT id, name, action, settings, built_in FROM jobs WHERE {PlannerDatabase.InActiveSave()} ORDER BY built_in DESC, rowid;";
        database.AddSave(cmd);
        using var r = cmd.ExecuteReader();
        var list = new List<DispatchJob>();
        while (r.Read()) list.Add(new DispatchJob(r.GetString(0), r.GetString(1), r.GetString(2), Values(r.GetString(3)), r.GetInt64(4) == 1));
        return list;
    }

    public IReadOnlyList<JobNeed> GetNeeds()
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT id, job_id, count, trait, title, place, checked_when, enabled, checked_by FROM job_needs WHERE {PlannerDatabase.InActiveSave()} ORDER BY rowid;";
        database.AddSave(cmd);
        using var r = cmd.ExecuteReader();
        var list = new List<JobNeed>();
        while (r.Read())
            list.Add(new JobNeed(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetString(3), r.GetString(4),
                Enum.Parse<JobPlace>(r.GetString(5)), Enum.Parse<JobWhen>(r.GetString(6)), r.GetInt64(7) == 1, r.GetString(8)));
        return list;
    }

    /// <summary>What the game is sent.</summary>
    public JobSheet GetSheet() => JobSheet.Of(GetJobs(), GetNeeds());

    /// <summary>Adds or changes one of the active save's own Jobs. The built-in ones can't be changed.</summary>
    public void SaveJob(DispatchJob job)
    {
        using var connection = database.Open();
        if (job.IsBuiltIn || IsBuiltIn(connection, job.Id)) throw new ArgumentException($"{job.Name} is a built-in Job.");
        Write(connection, null, job, OwnSave());
    }

    /// <summary>Adds or changes a rule of the active save's, for any Job.</summary>
    public void SaveNeed(JobNeed need)
    {
        using var connection = database.Open();
        if (BuiltInJobs.Needs.Any(n => n.Id == need.Id)) throw new ArgumentException("A built-in rule can't be changed.");
        if (need.Count < 1) throw new ArgumentException("A rule needs at least one kerbal.");
        Write(connection, null, need, OwnSave());
    }

    public void DeleteNeed(string id) => Delete("job_needs", id);

    /// <summary>Deletes one of the save's own Jobs, its rules with it. Throws while an automation uses it.</summary>
    public void DeleteJob(string id)
    {
        try { Delete("jobs", id); }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) { throw new InvalidOperationException("An automation uses this Job: take it out of there first."); }
    }

    private void Delete(string table, string id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"DELETE FROM {table} WHERE id = $id AND ksp_save = $save;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$save", OwnSave());
        cmd.ExecuteNonQuery();
    }

    private string OwnSave() => database.ActiveSave ?? throw new InvalidOperationException("Link a KSP save first: Jobs and rules of your own belong to one.");

    private static bool IsBuiltIn(SqliteConnection connection, string id)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM jobs WHERE id = $id AND built_in = 1);";
        cmd.Parameters.AddWithValue("$id", id);
        return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
    }

    internal static void Write(SqliteConnection connection, SqliteTransaction? tx, DispatchJob job, string? save)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO jobs (id, ksp_save, name, action, settings, built_in) VALUES ($id, $save, $name, $action, $settings, $built)
            ON CONFLICT(id) DO UPDATE SET name = $name, action = $action, settings = $settings;
            """;
        cmd.Parameters.AddWithValue("$id", job.Id);
        cmd.Parameters.AddWithValue("$save", (object?)save ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$name", job.Name);
        cmd.Parameters.AddWithValue("$action", job.Action);
        cmd.Parameters.AddWithValue("$settings", JsonSerializer.Serialize(job.Settings));
        cmd.Parameters.AddWithValue("$built", job.IsBuiltIn ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    internal static void Write(SqliteConnection connection, SqliteTransaction? tx, JobNeed need, string? save)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO job_needs (id, job_id, ksp_save, count, trait, title, place, checked_when, enabled, checked_by)
            VALUES ($id, $job, $save, $count, $trait, $title, $place, $when, $enabled, $by)
            ON CONFLICT(id) DO UPDATE SET job_id = $job, count = $count, trait = $trait, title = $title, place = $place, checked_when = $when, enabled = $enabled, checked_by = $by;
            """;
        cmd.Parameters.AddWithValue("$id", need.Id);
        cmd.Parameters.AddWithValue("$job", need.JobId);
        cmd.Parameters.AddWithValue("$save", (object?)save ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$count", need.Count);
        cmd.Parameters.AddWithValue("$trait", need.Trait);
        cmd.Parameters.AddWithValue("$title", need.Title);
        cmd.Parameters.AddWithValue("$place", need.Place.ToString());
        cmd.Parameters.AddWithValue("$when", need.When.ToString());
        cmd.Parameters.AddWithValue("$enabled", need.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$by", need.CheckedBy);
        cmd.ExecuteNonQuery();
    }

    internal static IReadOnlyDictionary<string, string> Values(string json) => JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
}
