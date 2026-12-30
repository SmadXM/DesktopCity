using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopCity;

/// <summary>Versioned, local-only preferences and an optional row-major town snapshot.</summary>
public sealed class CitySettings
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public int Seed { get; set; } = 42;
    public double Hour { get; set; } = 18.5;
    public bool RealTime { get; set; }
    public bool Paused { get; set; }
    public double Speed { get; set; } = 1;
    public double Zoom { get; set; } = 1;
    public Tile[]? Tiles { get; set; }
}

/// <summary>Stores only this app's preferences in LocalApplicationData/DesktopCity.</summary>
public static class SettingsStore
{
    private const int TileCount = 18 * 18;
    private const long MaxFileBytes = 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static CitySettings Load()
    {
        lock (Gate)
        {
            try
            {
                var directory = GetStoreDirectory();
                if (directory is null) return new CitySettings();
                // Reading never creates, repairs or overwrites a file.
                return ReadValidFile(Path.Combine(directory, "city.json")) ?? new CitySettings();
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                return new CitySettings();
            }
        }
    }

    /// <summary>
    /// Writes and flushes a unique temporary file in the same directory, then atomically
    /// installs it. Keeps the immediately previous valid document as .bak; if an older
    /// document is corrupt or uses a different version, keeps it as a unique recovery file.
    /// On failure, returns false without deleting or overwriting the original by fallback.
    /// </summary>
    public static bool Save(CitySettings settings)
    {
        if (settings is null) return false;
        lock (Gate)
        {
            string? ownedTemp = null;
            try
            {
                // Capture mutable caller data before validation or disk access.
                var snapshot = new CitySettings
                {
                    Version = settings.Version,
                    Seed = settings.Seed,
                    Hour = settings.Hour,
                    RealTime = settings.RealTime,
                    Paused = settings.Paused,
                    Speed = settings.Speed,
                    Zoom = settings.Zoom,
                    Tiles = settings.Tiles is { Length: TileCount } cells
                        ? (Tile[])cells.Clone()
                        : settings.Tiles
                };
                if (!IsValid(snapshot)) return false;

                var directory = GetStoreDirectory();
                if (directory is null) return false;
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "city.json");
                var temp = Path.Combine(directory, $".city-{Guid.NewGuid():N}.tmp");

                // CreateNew avoids overwriting any pre-existing file, even on a name collision.
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                           FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    ownedTemp = temp;
                    JsonSerializer.Serialize(stream, snapshot, JsonOptions);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(path))
                {
                    // Unknown old content is never discarded during a successful save.
                    var backup = ReadValidFile(path) is not null
                        ? Path.Combine(directory, "city.json.bak")
                        : Path.Combine(directory, $"city.recovery-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
                    File.Replace(temp, path, backup);
                }
                else
                {
                    File.Move(temp, path); // No overwrite if another process created it.
                }

                ownedTemp = null; // Move/Replace consumed our temporary file.
                return true;
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                return false;
            }
            finally
            {
                if (ownedTemp is not null)
                {
                    try { File.Delete(ownedTemp); }
                    catch (Exception ex) when (IsRecoverable(ex)) { /* Owned temp only. */ }
                }
            }
        }
    }

    private static string? GetStoreDirectory()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "DesktopCity");
    }

    private static CitySettings? ReadValidFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxFileBytes) return null;
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            // Require exactly one explicit version. A missing version must not be interpreted
            // as v1 merely because CitySettings.Version has an initializer.
            var seenVersion = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.Name.Equals("version", StringComparison.OrdinalIgnoreCase)) continue;
                if (seenVersion || property.Value.ValueKind != JsonValueKind.Number
                    || !property.Value.TryGetInt32(out var version)
                    || version != CitySettings.CurrentVersion)
                    return null;
                seenVersion = true;
            }
            if (!seenVersion) return null;

            var settings = document.RootElement.Deserialize<CitySettings>(JsonOptions);
            return settings is not null && IsValid(settings) ? settings : null;
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return null;
        }
    }

    private static bool IsValid(CitySettings settings)
    {
        if (settings.Version != CitySettings.CurrentVersion
            || !double.IsFinite(settings.Hour) || settings.Hour < 0 || settings.Hour >= 24
            || !double.IsFinite(settings.Speed) || settings.Speed < 0.25 || settings.Speed > 5
            || !double.IsFinite(settings.Zoom) || settings.Zoom < 0.6 || settings.Zoom > 2)
            return false;

        if (settings.Tiles is null) return true;
        if (settings.Tiles.Length != TileCount) return false;
        foreach (var tile in settings.Tiles)
            if (!IsValidTile(tile)) return false;
        // Exact road/river topology depends on the seed and is verified transactionally
        // by CityWorld.TryRestoreTiles when the saved snapshot is applied.
        return true;
    }

    private static bool IsValidTile(Tile tile)
    {
        if (!Enum.IsDefined(tile.Kind) || tile.Variant is < 0 or > 7) return false;
        return tile.Kind is TileKind.Home or TileKind.Shop or TileKind.Office
            ? tile.Level is >= 1 and <= 4
            : tile.Level == 1;
    }

    private static bool IsRecoverable(Exception ex)
        => ex is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or ArgumentException or System.Security.SecurityException;

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            MaxDepth = 16
        };
        options.Converters.Add(new TileJsonConverter());
        return options;
    }

    // The tiny explicit format requires all three fields even for value-type defaults.
    // It does not depend on implicit readonly-record-struct constructor selection.
    private sealed class TileJsonConverter : JsonConverter<Tile>
    {
        public override Tile Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("Expected a tile object.");

            int kind = -1, level = -1, variant = -1;
            var seen = 0;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var bit = property.Name.ToLowerInvariant() switch
                {
                    "kind" => 1,
                    "level" => 2,
                    "variant" => 4,
                    _ => 0
                };
                if (bit == 0) continue;
                if ((seen & bit) != 0 || property.Value.ValueKind != JsonValueKind.Number
                    || !property.Value.TryGetInt32(out var value))
                    throw new JsonException("Invalid tile field.");
                seen |= bit;
                if (bit == 1) kind = value;
                else if (bit == 2) level = value;
                else variant = value;
            }
            var tile = new Tile((TileKind)kind, level, variant);
            if (seen != 7 || !IsValidTile(tile))
                throw new JsonException("Invalid tile data.");
            return tile;
        }

        public override void Write(Utf8JsonWriter writer, Tile value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("kind", (int)value.Kind);
            writer.WriteNumber("level", value.Level);
            writer.WriteNumber("variant", value.Variant);
            writer.WriteEndObject();
        }
    }
}

