using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using KspFlightPlanner.Core;

namespace KspFlightPlanner.Data;

/// <summary>
/// Flights handed to the Flight pane, kept until the player deletes them (a mission can span many sessions).
/// Only the active save's flights (<see cref="PlannerDatabase.ActiveSave"/>) and shared ones are read.
/// </summary>
public sealed class FlightRepository(PlannerDatabase database)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Every flight, newest first. Rows that can't be read (an older format) are skipped.</summary>
    public IReadOnlyList<Flight> GetAll() => Read(null);

    /// <summary>The flights that are vessels' parts of a mission (quick flights have none), newest first.</summary>
    public IReadOnlyList<Flight> ForMission(long missionId) => Read(missionId);

    private List<Flight> Read(long? missionId)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT id, name, flight_json FROM flights WHERE {PlannerDatabase.InActiveSave()}" +
                          (missionId is null ? "" : " AND mission_id = $mission") + " ORDER BY created_utc DESC, id DESC;";
        database.AddSave(cmd);
        if (missionId is { } id) cmd.Parameters.AddWithValue("$mission", id);
        using var reader = cmd.ExecuteReader();
        var list = new List<Flight>();
        while (reader.Read())
        {
            Flight? flight;
            try { flight = JsonSerializer.Deserialize<Flight>(reader.GetString(2), Json); }
            catch (JsonException) { continue; }
            if (flight is not null) list.Add(flight with { Id = reader.GetInt64(0), Name = reader.GetString(1) });
        }
        return list;
    }

    public long Add(Flight flight)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO flights (name, flight_json, ksp_save, mission_id, vessel_tag, created_utc)
            VALUES ($name, $json, $active_save, $mission, $vessel, $created) RETURNING id;
            """;
        database.AddSave(cmd);
        cmd.Parameters.AddWithValue("$name", flight.Name);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(flight with { Id = 0 }, Json));
        AddMissionLink(cmd, flight);
        cmd.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>Stores a re-planned or renamed flight.</summary>
    public void Update(Flight flight)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE flights SET name = $name, flight_json = $json, mission_id = $mission, vessel_tag = $vessel WHERE id = $id;";
        AddMissionLink(cmd, flight);
        cmd.Parameters.AddWithValue("$id", flight.Id);
        cmd.Parameters.AddWithValue("$name", flight.Name);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(flight with { Id = 0 }, Json));
        cmd.ExecuteNonQuery();
    }

    // The mission link is also kept in columns, so a mission's flights can be found without reading every flight.
    private static void AddMissionLink(Microsoft.Data.Sqlite.SqliteCommand cmd, Flight flight)
    {
        cmd.Parameters.AddWithValue("$mission", (object?)flight.MissionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$vessel", (object?)(flight.MissionId is null ? null : flight.VesselTag ?? MissionDefinition.FirstTag) ?? DBNull.Value);
    }

    public void Delete(long id)
    {
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM flights WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }
}
