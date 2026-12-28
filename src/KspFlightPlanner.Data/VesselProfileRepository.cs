using System.Globalization;
using Microsoft.Data.Sqlite;

namespace KspFlightPlanner.Data;

/// <summary>
/// What the player says about one vessel in a save: its role (null = KSP's own type), notes, and whether it has a picture
/// (<see cref="VesselProfileRepository.GetImage"/>). <paramref name="VesselId"/> is the vessel's save id (pid);
/// <paramref name="VesselName"/> its name when last stored. <paramref name="DesignPath"/>: the saved design (craft file) it
/// was built from, linked by hand. <paramref name="LandingSpots"/>: a base's landing pads, where craft landing at it set
/// down (docs/SURFACE-TRAFFIC.md "Landing spots"). <paramref name="CargoTanks"/>: the parts (persistent ids) whose fuel is cargo
/// (docs/VESSELS.md "Cargo tanks").
/// </summary>
public sealed record VesselProfile(string VesselId, string VesselName, string? Role, string? Notes, string? ImageName, bool HasImage, string? DesignPath = null,
    IReadOnlyList<LandingSpot>? LandingSpots = null, IReadOnlyList<string>? CargoTanks = null);

/// <summary>One of a base's landing pads: its name ("Pad A") and where it is, degrees (north +, east +).</summary>
public sealed record LandingSpot(string Name, double LatitudeDeg, double LongitudeDeg)
{
    /// <summary>Stored one per line: name, latitude, longitude, tab-separated.</summary>
    public static string Write(IEnumerable<LandingSpot> spots) =>
        string.Join("\n", spots.Select(s => $"{s.Name.Replace('\t', ' ').Replace('\n', ' ')}\t{s.LatitudeDeg.ToString("R", CultureInfo.InvariantCulture)}\t{s.LongitudeDeg.ToString("R", CultureInfo.InvariantCulture)}"));

    public static IReadOnlyList<LandingSpot> Read(string? text)
    {
        var list = new List<LandingSpot>();
        foreach (var line in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split('\t');
            if (f.Length == 3 && double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
                list.Add(new LandingSpot(f[0], lat, lon));
        }
        return list;
    }
}

/// <summary>The player's vessel profiles for the active KSP save (docs/VESSELS.md). Nothing is stored without an active save.</summary>
public sealed class VesselProfileRepository(PlannerDatabase database)
{
    private string? ActiveSave => database.ActiveSave;

    /// <summary>Every profile in the active save (pictures are read one at a time with <see cref="GetImage"/>).</summary>
    public IReadOnlyList<VesselProfile> GetAll()
    {
        if (ActiveSave is not { } save) return [];
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT vessel_id, vessel_name, role, notes, image_name, image IS NOT NULL, design_path, landing_spots, cargo_tanks
            FROM vessel_profiles WHERE ksp_save = $save ORDER BY vessel_name;
            """;
        cmd.Parameters.AddWithValue("$save", save);
        using var r = cmd.ExecuteReader();
        var list = new List<VesselProfile>();
        while (r.Read()) list.Add(new VesselProfile(r.GetString(0), r.GetString(1), Text(r, 2), Text(r, 3), Text(r, 4), r.GetBoolean(5), Text(r, 6), LandingSpot.Read(Text(r, 7)),
            Text(r, 8)?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? []));
        return list;
    }

    /// <summary>A vessel's picture, or null if it has none.</summary>
    public byte[]? GetImage(string vesselId)
    {
        if (ActiveSave is not { } save) return null;
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT image FROM vessel_profiles WHERE ksp_save = $save AND vessel_id = $id;";
        cmd.Parameters.AddWithValue("$save", save);
        cmd.Parameters.AddWithValue("$id", vesselId);
        return cmd.ExecuteScalar() as byte[];
    }

    /// <summary>Stores a vessel's role and notes (blank = none), keeping its picture.</summary>
    public void SaveText(string vesselId, string vesselName, string? role, string? notes) =>
        Upsert(vesselId, vesselName, "role = excluded.role, notes = excluded.notes", cmd =>
        {
            cmd.Parameters.AddWithValue("$role", Db(role));
            cmd.Parameters.AddWithValue("$notes", Db(notes));
            cmd.Parameters.Add("$image", SqliteType.Blob).Value = DBNull.Value;
            cmd.Parameters.AddWithValue("$image_name", DBNull.Value);
        });

    /// <summary>Stores a vessel's picture (null removes it), keeping its role and notes.</summary>
    public void SaveImage(string vesselId, string vesselName, byte[]? image, string? imageName) =>
        Upsert(vesselId, vesselName, "image = excluded.image, image_name = excluded.image_name", cmd =>
        {
            cmd.Parameters.AddWithValue("$role", DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", DBNull.Value);
            cmd.Parameters.Add("$image", SqliteType.Blob).Value = (object?)image ?? DBNull.Value;
            cmd.Parameters.AddWithValue("$image_name", image is null ? DBNull.Value : Db(imageName));
        });

    /// <summary>Stores the saved design a vessel was built from (null unlinks it), keeping the rest.</summary>
    public void SaveDesign(string vesselId, string vesselName, string? designPath) =>
        Upsert(vesselId, vesselName, "design_path = excluded.design_path", cmd =>
        {
            cmd.Parameters.AddWithValue("$role", DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", DBNull.Value);
            cmd.Parameters.Add("$image", SqliteType.Blob).Value = DBNull.Value;
            cmd.Parameters.AddWithValue("$image_name", DBNull.Value);
            cmd.Parameters.AddWithValue("$design", Db(designPath));
        });

    /// <summary>Stores a base's landing pads (empty removes them), keeping the rest.</summary>
    public void SaveLandingSpots(string vesselId, string vesselName, IReadOnlyList<LandingSpot> spots) =>
        Upsert(vesselId, vesselName, "landing_spots = excluded.landing_spots", cmd =>
        {
            cmd.Parameters.AddWithValue("$role", DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", DBNull.Value);
            cmd.Parameters.Add("$image", SqliteType.Blob).Value = DBNull.Value;
            cmd.Parameters.AddWithValue("$image_name", DBNull.Value);
            cmd.Parameters.AddWithValue("$spots", spots.Count == 0 ? DBNull.Value : LandingSpot.Write(spots));
        });

    /// <summary>Stores which of a ship's parts are cargo tanks (empty for none), keeping the rest.</summary>
    public void SaveCargoTanks(string vesselId, string vesselName, IReadOnlyList<string> partIds) =>
        Upsert(vesselId, vesselName, "cargo_tanks = excluded.cargo_tanks", cmd =>
        {
            cmd.Parameters.AddWithValue("$role", DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", DBNull.Value);
            cmd.Parameters.Add("$image", SqliteType.Blob).Value = DBNull.Value;
            cmd.Parameters.AddWithValue("$image_name", DBNull.Value);
            cmd.Parameters.AddWithValue("$cargo", partIds.Count == 0 ? DBNull.Value : string.Join(',', partIds));
        });

    /// <summary>Gives a profile to another vessel id (its vessel came back under a new one). False if nothing moved.</summary>
    public bool MoveTo(string fromId, string toId)
    {
        if (ActiveSave is not { } save) return false;
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE OR IGNORE vessel_profiles SET vessel_id = $to WHERE ksp_save = $save AND vessel_id = $from;
            """;
        cmd.Parameters.AddWithValue("$save", save);
        cmd.Parameters.AddWithValue("$from", fromId);
        cmd.Parameters.AddWithValue("$to", toId);
        return cmd.ExecuteNonQuery() > 0;
    }

    private void Upsert(string vesselId, string vesselName, string update, Action<SqliteCommand> bind)
    {
        if (ActiveSave is not { } save) return;
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        // A profile with nothing left in it goes.
        cmd.CommandText = $"""
            INSERT INTO vessel_profiles (ksp_save, vessel_id, vessel_name, role, notes, image, image_name, design_path, landing_spots, cargo_tanks, updated_utc)
            VALUES ($save, $id, $name, $role, $notes, $image, $image_name, $design, $spots, $cargo, $utc)
            ON CONFLICT (ksp_save, vessel_id) DO UPDATE SET vessel_name = excluded.vessel_name, updated_utc = excluded.updated_utc, {update};
            DELETE FROM vessel_profiles
            WHERE ksp_save = $save AND vessel_id = $id AND role IS NULL AND notes IS NULL AND image IS NULL AND design_path IS NULL AND landing_spots IS NULL AND cargo_tanks IS NULL;
            """;
        cmd.Parameters.AddWithValue("$save", save);
        cmd.Parameters.AddWithValue("$id", vesselId);
        cmd.Parameters.AddWithValue("$name", vesselName);
        cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        bind(cmd);
        if (!cmd.Parameters.Contains("$design")) cmd.Parameters.AddWithValue("$design", DBNull.Value);
        if (!cmd.Parameters.Contains("$spots")) cmd.Parameters.AddWithValue("$spots", DBNull.Value);
        if (!cmd.Parameters.Contains("$cargo")) cmd.Parameters.AddWithValue("$cargo", DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static object Db(string? text) => string.IsNullOrWhiteSpace(text) ? DBNull.Value : text.Trim();

    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
