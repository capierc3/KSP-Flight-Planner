using System.Globalization;
using Microsoft.Data.Sqlite;

namespace KspFlightPlanner.Data;

/// <summary>
/// The player's pictures of kerbals in the active KSP save (docs/KERBIN-RESOURCES.md "In the planner"), by name: Kerbin
/// Resources never renames a kerbal once named. Nothing is stored without an active save.
/// </summary>
public sealed class KerbalProfileRepository(PlannerDatabase database)
{
    private string? ActiveSave => database.ActiveSave;

    /// <summary>A kerbal's picture and its file name, or null if they have none.</summary>
    public (byte[] Image, string? Name)? GetImage(string kerbal)
    {
        if (ActiveSave is not { } save) return null;
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT image, image_name FROM kerbal_profiles WHERE ksp_save = $save AND kerbal = $kerbal AND image IS NOT NULL;";
        cmd.Parameters.AddWithValue("$save", save);
        cmd.Parameters.AddWithValue("$kerbal", kerbal);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ((byte[])r[0], r.IsDBNull(1) ? null : r.GetString(1)) : null;
    }

    /// <summary>Stores a kerbal's picture; null removes it.</summary>
    public void SaveImage(string kerbal, byte[]? image, string? imageName)
    {
        if (ActiveSave is not { } save) return;
        using var connection = database.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = image is null
            ? "DELETE FROM kerbal_profiles WHERE ksp_save = $save AND kerbal = $kerbal;"
            : """
              INSERT INTO kerbal_profiles (ksp_save, kerbal, image, image_name, updated_utc) VALUES ($save, $kerbal, $image, $name, $utc)
              ON CONFLICT (ksp_save, kerbal) DO UPDATE SET image = excluded.image, image_name = excluded.image_name, updated_utc = excluded.updated_utc;
              """;
        cmd.Parameters.AddWithValue("$save", save);
        cmd.Parameters.AddWithValue("$kerbal", kerbal);
        cmd.Parameters.Add("$image", SqliteType.Blob).Value = (object?)image ?? DBNull.Value;
        cmd.Parameters.AddWithValue("$name", string.IsNullOrWhiteSpace(imageName) ? DBNull.Value : imageName.Trim());
        cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
