using KspFlightPlanner.Core.Dispatch;
using Microsoft.Data.Sqlite;

namespace KspFlightPlanner.Data;

/// <summary>Adds the built-in Jobs and their needs (docs/DISPATCHER.md) to a new database.</summary>
internal static class JobSeeder
{
    /// <summary>Changes with the built-in Jobs, so a database made with other ones is rebuilt.</summary>
    public static string Fingerprint { get; } = JobSheet.Of(BuiltInJobs.All, BuiltInJobs.Needs).Stamp;

    public static void SeedIfEmpty(SqliteConnection connection)
    {
        using (var any = connection.CreateCommand())
        {
            any.CommandText = "SELECT EXISTS (SELECT 1 FROM jobs WHERE built_in = 1);";
            if (Convert.ToInt32(any.ExecuteScalar()) == 1) return;
        }
        using var tx = connection.BeginTransaction();
        foreach (var job in BuiltInJobs.All) JobRepository.Write(connection, tx, job, null);
        foreach (var need in BuiltInJobs.Needs) JobRepository.Write(connection, tx, need, null);
        tx.Commit();
    }
}
