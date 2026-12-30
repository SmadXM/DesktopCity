using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopCity;

/// <summary>Versioned, local-only preferences and an optional row-major town snapshot.</summary>
public sealed class CitySettings
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public string Layout { get; set; } = "riverside";
    public string Name { get; set; } = "Первый город";
    public int Seed { get; set; } = 42;
    public double Hour { get; set; } = 18.5;
    [JsonConverter(typeof(SettingsStore.WeatherJsonConverter))]
    public string Weather { get; set; } = "clear";
    public bool RealTime { get; set; }
    public bool Paused { get; set; }
    public double Speed { get; set; } = 1;
    public double Zoom { get; set; } = 1;
    public Tile[]? Tiles { get; set; }
}

public sealed record CityProfileInfo(string Id, string Name, string Layout, int Seed);

/// <summary>Stores local-only legacy city and named profiles under DesktopCity.</summary>
public static class SettingsStore
{
    private const int TileCount = 18 * 18;
    private const int MaxNameLength = 80;
    private const int MaxNamedProfiles = 64;
    private const long MaxFileBytes = 1024 * 1024;
    private const string LegacyId = "legacy";
    private const string LegacyLayout = "riverside";
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static CitySettings Load()
        => TryLoadProfile(LegacyId, out var settings) ? settings : new CitySettings();

    /// <summary>
    /// Original v1 legacy path and recovery behavior. Non-riverside cities are never
    /// accepted by this API; use an explicit named profile instead.
    /// </summary>
    public static bool Save(CitySettings settings) => SaveProfile(LegacyId, settings);

    /// <summary>
    /// Lists the legacy city first and up to 64 valid named cities, newest write first.
    /// Reading never creates directories or repairs files. Names are metadata, not paths.
    /// </summary>
    public static IReadOnlyList<CityProfileInfo> ListProfiles(string? rootDirectory = null)
    {
        lock (Gate)
        {
            var result = new List<CityProfileInfo> { AsInfo(LegacyId, new CitySettings()) };
            try
            {
                var root = ResolveStoreDirectory(rootDirectory);
                if (root is null) return result;
                result[0] = AsInfo(LegacyId, ReadLegacy(root));
                var profiles = GetProfilesDirectory(root, create: false);
                if (profiles is not null) result.AddRange(ReadNamedProfiles(profiles));
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                // Inaccessible profile storage must not break the original city.
            }
            return result;
        }
    }

    /// <summary>
    /// Legacy preserves Load() fallback. A missing, invalid or corrupt named ID returns
    /// false and no city; callers must never substitute another city or write a fallback.
    /// </summary>
    public static bool TryLoadProfile(string id, out CitySettings settings, string? rootDirectory = null)
    {
        settings = null!;
        lock (Gate)
        {
            bool legacy = IsLegacy(id);
            if (!legacy && !TryNormalizeId(id, out _)) return false;
            try
            {
                var root = ResolveStoreDirectory(rootDirectory);
                if (root is null)
                {
                    if (legacy && rootDirectory is null)
                    {
                        settings = new CitySettings();
                        return true;
                    }
                    return false; // An invalid explicit override never falls back to user storage.
                }
                if (legacy)
                {
                    settings = ReadLegacy(root);
                    return true;
                }

                TryNormalizeId(id, out var normalizedId);
                var profiles = GetProfilesDirectory(root, create: false);
                if (profiles is null) return false;
                var loaded = ReadNamedFile(Path.Combine(profiles, normalizedId + ".json"));
                if (loaded is null) return false;
                settings = loaded;
                return true;
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                if (legacy && rootDirectory is null)
                {
                    settings = new CitySettings();
                    return true;
                }
                return false;
            }
        }
    }

    /// <summary>
    /// Creates a new profile with an opaque GUID N filename. No existing file is
    /// overwritten; invalid data or the profile cap causes a fail-closed null result.
    /// </summary>
    public static string? CreateProfile(CitySettings settings, string? rootDirectory = null)
    {
        if (settings is null) return null;
        lock (Gate)
        {
            try
            {
                var snapshot = Capture(settings);
                if (!IsValid(snapshot, legacyOnly: false, requireTopology: true)) return null;
                var root = ResolveStoreDirectory(rootDirectory);
                if (root is null) return null;
                var profiles = GetProfilesDirectory(root, create: true);
                if (profiles is null || ReadNamedProfiles(profiles).Count >= MaxNamedProfiles)
                    return null;
                string id = Guid.NewGuid().ToString("N");
                var path = Path.Combine(profiles, id + ".json");
                // File.Move without overwrite is decisive even if a competing process
                // happens to create this GUID between generation and install.
                return WriteAtomic(path, snapshot, WriteMode.NewNamed) ? id : null;
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Updates a valid named profile without changing its layout or seed. Missing,
    /// corrupt, unsafe or incompatible named files are never overwritten.
    /// </summary>
    public static bool SaveProfile(string id, CitySettings settings, string? rootDirectory = null)
    {
        if (settings is null) return false;
        lock (Gate)
        {
            bool legacy = IsLegacy(id);
            if (!legacy && !TryNormalizeId(id, out _)) return false;
            try
            {
                var snapshot = Capture(settings);
                if (!IsValid(snapshot, legacyOnly: legacy, requireTopology: !legacy)) return false;
                var root = ResolveStoreDirectory(rootDirectory);
                if (root is null) return false;
                if (legacy)
                {
                    // Preserve the original city.json behavior and its recovery copies.
                    Directory.CreateDirectory(root);
                    return WriteAtomic(Path.Combine(root, "city.json"), snapshot, WriteMode.Legacy);
                }

                TryNormalizeId(id, out var normalizedId);
                var profiles = GetProfilesDirectory(root, create: false);
                if (profiles is null) return false;
                var path = Path.Combine(profiles, normalizedId + ".json");
                var previous = ReadNamedFile(path);
                if (previous is null || !SameIdentity(previous, snapshot)) return false;
                return WriteAtomic(path, snapshot, WriteMode.ExistingNamed);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                return false;
            }
        }
    }

    private enum WriteMode { Legacy, NewNamed, ExistingNamed }

    private static bool WriteAtomic(string path, CitySettings snapshot, WriteMode mode)
    {
        string? ownedTemp = null;
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory)) return false;
            if (mode != WriteMode.Legacy && !IsSafeDirectory(directory)) return false;
            var temp = Path.Combine(directory, $".city-{Guid.NewGuid():N}.tmp");

            // Same-directory temporary file, exclusive creation, durable flush.
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                       FileShare.None, 4096, FileOptions.WriteThrough))
            {
                ownedTemp = temp;
                JsonSerializer.Serialize(stream, snapshot, JsonOptions);
                if (stream.Length > MaxFileBytes) return false;
                stream.Flush(flushToDisk: true);
            }

            if (mode == WriteMode.NewNamed)
            {
                // Recheck parent ownership constraints and never replace on create.
                if (!IsSafeDirectory(directory)) return false;
                File.Move(temp, path);
            }
            else if (mode == WriteMode.ExistingNamed)
            {
                // Validate again after preparing the temporary file; no recovery/overwrite
                // of a corrupt named target, unlike the explicitly saved legacy city.
                if (!IsSafeDirectory(directory)) return false;
                var prior = ReadNamedFile(path);
                if (prior is null || !SameIdentity(prior, snapshot)) return false;
                var backup = path + ".bak";
                if (!IsSafeOptionalBackup(backup)) return false;
                File.Replace(temp, path, backup);
            }
            else if (File.Exists(path))
            {
                // Original legacy behavior: preserve unknown old data in a recovery file.
                var backup = ReadValidFile(path, legacyOnly: true, requireTopology: false) is not null
                    ? Path.Combine(directory, "city.json.bak")
                    : Path.Combine(directory, $"city.recovery-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
                File.Replace(temp, path, backup);
            }
            else
            {
                File.Move(temp, path);
            }

            ownedTemp = null;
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
                catch (Exception ex) when (IsRecoverable(ex)) { /* Owned temporary file only. */ }
            }
        }
    }

    private static CitySettings Capture(CitySettings settings) => new()
    {
        Version = settings.Version,
        Layout = settings.Layout,
        Name = settings.Name,
        Seed = settings.Seed,
        Hour = settings.Hour,
        Weather = NormalizeWeather(settings.Weather),
        RealTime = settings.RealTime,
        Paused = settings.Paused,
        Speed = settings.Speed,
        Zoom = settings.Zoom,
        Tiles = settings.Tiles is { Length: TileCount } cells ? (Tile[])cells.Clone() : settings.Tiles
    };

    private static bool IsLegacy(string? id)
        => string.IsNullOrEmpty(id) || string.Equals(id, LegacyId, StringComparison.Ordinal);

    private static bool TryNormalizeId(string? id, out string normalized)
    {
        normalized = "";
        if (id is null || id.Length != 32 || !id.All(Uri.IsHexDigit)
            || !Guid.TryParseExact(id, "N", out var guid)) return false;
        normalized = guid.ToString("N");
        return true;
    }

    private static string? ResolveStoreDirectory(string? rootDirectory)
    {
        if (rootDirectory is null)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "DesktopCity");
        }

        // Test/explicit override only. Invalid override paths must not resolve relative
        // to the current directory or fall back to the real user store.
        if (rootDirectory.Length < 3 || !char.IsAsciiLetter(rootDirectory[0])
            || rootDirectory[1] != ':' || rootDirectory[2] is not ('\\' or '/')
            || !Path.IsPathFullyQualified(rootDirectory)) return null;
        var full = Path.GetFullPath(rootDirectory);
        var driveRoot = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(driveRoot)
            || string.Equals(full.TrimEnd('\\', '/'), driveRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return null;
        return full;
    }

    private static string? GetProfilesDirectory(string root, bool create)
    {
        if (Directory.Exists(root) && !IsSafeDirectory(root)) return null;
        var profiles = Path.Combine(root, "profiles");
        if (!Directory.Exists(profiles))
        {
            if (!create) return null;
            Directory.CreateDirectory(profiles);
        }

        // Do not traverse a redirected profiles directory or redirected root.
        return IsSafeDirectory(root) && IsSafeDirectory(profiles) ? profiles : null;
    }

    private static bool IsSafeDirectory(string path)
    {
        var attributes = File.GetAttributes(path);
        return (attributes & FileAttributes.Directory) != 0
            && (attributes & FileAttributes.ReparsePoint) == 0;
    }

    private static bool IsSafeOptionalBackup(string path)
    {
        try { return IsSafeFile(path); }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static bool IsSafeFile(string path)
    {
        var attributes = File.GetAttributes(path);
        return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
    }

    private static CitySettings ReadLegacy(string root)
        => ReadValidFile(Path.Combine(root, "city.json"), legacyOnly: true, requireTopology: false)
           ?? new CitySettings();

    private static CitySettings? ReadNamedFile(string path)
    {
        try
        {
            if (!File.Exists(path) || !IsSafeFile(path)) return null;
            return ReadValidFile(path, legacyOnly: false, requireTopology: true);
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return null;
        }
    }

    private static List<CityProfileInfo> ReadNamedProfiles(string profiles)
    {
        var candidates = new List<(string Id, string Path, DateTime Modified)>();
        foreach (var path in Directory.EnumerateFiles(profiles, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)
                || !TryNormalizeId(Path.GetFileNameWithoutExtension(path), out var id)) continue;
            try
            {
                if (!IsSafeFile(path)) continue;
                candidates.Add((id, path, File.GetLastWriteTimeUtc(path)));
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                // A concurrent deletion or inaccessible individual file is not a profile.
            }
        }

        var result = new List<CityProfileInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in candidates.OrderByDescending(c => c.Modified).ThenBy(c => c.Id, StringComparer.Ordinal))
        {
            if (result.Count == MaxNamedProfiles) break;
            if (seen.Contains(candidate.Id)) continue;
            var settings = ReadNamedFile(candidate.Path);
            if (settings is null) continue;
            seen.Add(candidate.Id);
            result.Add(AsInfo(candidate.Id, settings));
        }
        return result;
    }

    private static CityProfileInfo AsInfo(string id, CitySettings settings)
        => new(id, settings.Name, settings.Layout, settings.Seed);

    private static bool SameIdentity(CitySettings older, CitySettings newer)
        => older.Seed == newer.Seed
           && string.Equals(older.Layout, newer.Layout, StringComparison.Ordinal);

    private static CitySettings? ReadValidFile(string path, bool legacyOnly, bool requireTopology)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxFileBytes) return null;
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            // Preserve explicit v1 requirement. Older v1 JSON omits Layout and Name;
            // their initializers give the exact riverside legacy identity.
            var seenVersion = false;
            var seenLayout = false;
            var seenName = false;
            var seenSeed = false;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!legacyOnly)
                {
                    if (property.Name.Equals("layout", StringComparison.OrdinalIgnoreCase))
                    {
                        if (seenLayout || property.Value.ValueKind != JsonValueKind.String) return null;
                        seenLayout = true;
                    }
                    else if (property.Name.Equals("name", StringComparison.OrdinalIgnoreCase))
                    {
                        if (seenName || property.Value.ValueKind != JsonValueKind.String) return null;
                        seenName = true;
                    }
                    else if (property.Name.Equals("seed", StringComparison.OrdinalIgnoreCase))
                    {
                        if (seenSeed || property.Value.ValueKind != JsonValueKind.Number
                            || !property.Value.TryGetInt32(out _)) return null;
                        seenSeed = true;
                    }
                }
                if (!property.Name.Equals("version", StringComparison.OrdinalIgnoreCase)) continue;
                if (seenVersion || property.Value.ValueKind != JsonValueKind.Number
                    || !property.Value.TryGetInt32(out var version)
                    || version != CitySettings.CurrentVersion)
                    return null;
                seenVersion = true;
            }
            if (!seenVersion || (!legacyOnly && (!seenLayout || !seenName || !seenSeed))) return null;

            var settings = document.RootElement.Deserialize<CitySettings>(JsonOptions);
            return settings is not null && IsValid(settings, legacyOnly, requireTopology) ? settings : null;
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return null;
        }
    }

    private static bool IsValid(CitySettings settings, bool legacyOnly, bool requireTopology)
    {
        if (settings.Version != CitySettings.CurrentVersion
            || settings.Layout is not ("riverside" or "garden" or "harbor")
            || (legacyOnly && settings.Layout != LegacyLayout)
            || !TryNormalizeName(settings.Name, out var name)
            || !double.IsFinite(settings.Hour) || settings.Hour < 0 || settings.Hour >= 24
            || !double.IsFinite(settings.Speed) || settings.Speed < 0.25 || settings.Speed > 5
            || !double.IsFinite(settings.Zoom) || settings.Zoom < 0.6 || settings.Zoom > 2)
            return false;

        settings.Name = name;
        settings.Weather = NormalizeWeather(settings.Weather);
        // A null snapshot is a legitimate freshly generated city; loaded snapshots
        // retain the original value-shape checks, plus exact topology for named cities.
        if (settings.Tiles is null) return true;
        if (settings.Tiles.Length != TileCount) return false;
        foreach (var tile in settings.Tiles)
            if (!IsValidTile(tile)) return false;
        return !requireTopology || new CityWorld(settings.Seed, settings.Layout).TryRestoreTiles(settings.Tiles);
    }

    private static string NormalizeWeather(string? value)
        => value is "clear" or "rain" or "snow" ? value : "clear";

    // Optional presentation preference: malformed weather must not invalidate
    // a city snapshot or alter its immutable layout/seed identity.
    public sealed class WeatherJsonConverter : JsonConverter<string>
    {
        public override bool HandleNull => true;

        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
                return NormalizeWeather(reader.GetString());
            reader.Skip();
            return "clear";
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
            => writer.WriteStringValue(NormalizeWeather(value));
    }

    private static bool TryNormalizeName(string? raw, out string name)
    {
        name = "";
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxNameLength || raw.Any(char.IsControl))
            return false;
        name = raw.Trim();
        return name.Length is > 0 and <= MaxNameLength;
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

