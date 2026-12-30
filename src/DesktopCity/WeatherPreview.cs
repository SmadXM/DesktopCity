using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCity;

/// <summary>
/// A single offline, native-rendered weather witness. Uses synthetic city and
/// profile data only; never opens a window, reads user saves or applies wallpaper.
/// </summary>
public static class WeatherPreview
{
    private const int Seed = 42;
    private const double ComparisonHour = 16.5;
    private const int FrameWidth = 1600;
    private const int FrameHeight = 900;

    public static void Render(string destinationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        string folder = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(folder);

        var world = new CityWorld(Seed, "riverside");
        Tile[] initialTiles = world.SnapshotTiles();
        var sim = new CitySimulation(world)
        {
            Hour = ComparisonHour,
            RealTime = false,
            Paused = false,
            Speed = 1
        };
        // One deterministic scene for all three frames; freeze clock and actor
        // positions afterwards so weather alone changes between native captures.
        for (int i = 0; i < 120; i++)
        {
            sim.Hour = ComparisonHour;
            sim.Step(1.0 / 30.0);
        }
        sim.Hour = ComparisonHour;
        sim.Paused = true;

        string[] weather = ["clear", "rain", "snow"];
        string[] filenames = ["weather-clear.png", "weather-rain.png", "weather-snow.png"];
        var frames = new RenderTargetBitmap[weather.Length];

        for (int i = 0; i < weather.Length; i++)
        {
            var view = new CityView(world, sim) { Weather = weather[i] };
            if (view.Weather != weather[i])
                throw new InvalidOperationException("Native weather selection did not round-trip: " + weather[i]);
            var size = new Size(FrameWidth, FrameHeight);
            view.Measure(size);
            view.Arrange(new Rect(new Point(0, 0), size));
            view.UpdateLayout();

            // Exactly the production CityView, not an illustration of it.
            var bitmap = new RenderTargetBitmap(FrameWidth, FrameHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(view);
            bitmap.Freeze();
            SaveNewPng(bitmap, Path.Combine(folder, filenames[i]));
            frames[i] = bitmap;
        }

        string galleryName = "weather-gallery.png";
        SaveNewPng(Gallery(frames), Path.Combine(folder, galleryName));

        // Named-profile persistence witness, entirely under a unique synthetic
        // store directory. Every SettingsStore call receives an explicit override.
        string sandbox = Path.Combine(folder, "synthetic-store-weather-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sandbox);
        var settings = new CitySettings
        {
            Name = "Synthetic weather witness",
            Layout = world.Layout,
            Seed = world.Seed,
            Hour = ComparisonHour,
            Weather = "rain",
            Tiles = initialTiles
        };
        string? profileId = SettingsStore.CreateProfile(settings, sandbox);
        if (profileId is null || !SettingsStore.TryLoadProfile(profileId, out var rain, sandbox))
            throw new InvalidOperationException("Synthetic rain profile could not be created and loaded.");
        bool rainSaved = rain.Weather == "rain" && SameCity(rain, world, initialTiles);

        rain.Weather = "snow";
        bool snowSaved = SettingsStore.SaveProfile(profileId, rain, sandbox);
        if (!snowSaved || !SettingsStore.TryLoadProfile(profileId, out var snow, sandbox))
            throw new InvalidOperationException("Synthetic snow profile could not be saved and loaded.");
        bool snowReloaded = snow.Weather == "snow" && SameCity(snow, world, initialTiles);

        snow.Weather = "unsupported-weather";
        bool invalidSaved = SettingsStore.SaveProfile(profileId, snow, sandbox);
        if (!invalidSaved || !SettingsStore.TryLoadProfile(profileId, out var fallback, sandbox))
            throw new InvalidOperationException("Synthetic fallback profile could not be saved and loaded.");
        bool invalidToClear = fallback.Weather == "clear" && SameCity(fallback, world, initialTiles)
            && new CitySettings().Weather == "clear";

        // One actual independent pack export, never imported/applied. Read back
        // metadata from that exact own output, including every world tile.
        string packParent = Path.Combine(folder, "weather-wallpaper");
        Directory.CreateDirectory(packParent);
        string pack = WallpaperExporter.ExportPack(world, packParent, "snow");
        using var packMetadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(pack, "world.json")));
        var meta = packMetadata.RootElement;
        string? exportedWeather = meta.GetProperty("weather").GetString();
        bool exportSameCity = meta.GetProperty("layout").GetString() == world.Layout
            && meta.GetProperty("seed").GetInt32() == Seed
            && meta.GetProperty("width").GetInt32() == world.Width
            && meta.GetProperty("height").GetInt32() == world.Height
            && SameExportTiles(meta.GetProperty("tiles"), initialTiles);
        bool originalUnchanged = world.SnapshotTiles().AsSpan().SequenceEqual(initialTiles);

        bool passed = rainSaved && snowReloaded && invalidToClear
            && exportedWeather == "snow" && exportSameCity && originalUnchanged;
        var receipt = new
        {
            passed,
            nativeRenderer = nameof(CityView),
            layout = world.Layout,
            seed = Seed,
            hour = ComparisonHour,
            frameWidth = FrameWidth,
            frameHeight = FrameHeight,
            cars = sim.TrafficCount,
            pedestrians = sim.PedestrianCount,
            renderFiles = weather.Zip(filenames, (mode, file) => new { mode, file }).ToArray(),
            gallery = galleryName,
            syntheticProfile = new
            {
                directory = Path.GetRelativePath(folder, sandbox),
                id = profileId,
                rainSaved,
                snowReloaded,
                invalidToClear,
                unchangedLayoutAndTiles = rainSaved && snowReloaded && invalidToClear
            },
            wallpaper = new
            {
                directory = Path.GetRelativePath(folder, pack),
                weather = exportedWeather,
                unchangedLayoutAndTiles = exportSameCity,
                applied = false
            },
            originalUnchanged,
            userSavesUsed = false
        };
        using (var json = new FileStream(Path.Combine(folder, "weather-probe.json"),
                   FileMode.CreateNew, FileAccess.Write, FileShare.None))
            JsonSerializer.Serialize(json, receipt, new JsonSerializerOptions { WriteIndented = true });

        if (!passed) throw new InvalidOperationException("Weather persistence/export witness failed; see weather-probe.json.");
    }

    private static bool SameCity(CitySettings settings, CityWorld world, Tile[] original)
        => settings.Layout == world.Layout && settings.Seed == world.Seed
           && settings.Tiles is { } tiles && tiles.AsSpan().SequenceEqual(original);

    private static bool SameExportTiles(JsonElement tiles, Tile[] original)
    {
        if (tiles.ValueKind != JsonValueKind.Array || tiles.GetArrayLength() != original.Length)
            return false;
        int n = 0;
        foreach (var t in tiles.EnumerateArray())
        {
            Tile expected = original[n++];
            if (t.GetProperty("kind").GetString() != expected.Kind.ToString()
                || t.GetProperty("level").GetInt32() != expected.Level
                || t.GetProperty("variant").GetInt32() != expected.Variant)
                return false;
        }
        return true;
    }

    private static RenderTargetBitmap Gallery(IReadOnlyList<RenderTargetBitmap> frames)
    {
        const int width = 2400, height = 690;
        const double margin = 40, gap = 20, cardWidth = 760;
        const double imageTop = 168, imageHeight = cardWidth * FrameHeight / FrameWidth;
        string[] labels = ["ЯСНО", "ДОЖДЬ", "СНЕГ"];
        Color[] accents = [Color.FromRgb(234, 187, 111), Color.FromRgb(133, 188, 223),
            Color.FromRgb(218, 237, 248)];
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var backdrop = new SolidColorBrush(Color.FromRgb(19, 30, 43));
            var card = new SolidColorBrush(Color.FromRgb(29, 43, 58));
            var muted = new SolidColorBrush(Color.FromRgb(157, 177, 191));
            var border = new Pen(new SolidColorBrush(Color.FromRgb(53, 74, 91)), 1.5);
            dc.DrawRectangle(backdrop, null, new Rect(0, 0, width, height));

            dc.DrawText(Text("DESKTOP CITY  /  ПОГОДА", 44, Brushes.White, FontWeights.SemiBold),
                new Point(margin, 28));
            dc.DrawText(Text("Набережная  •  один город, один ракурс и 16:30  •  кадры игрового CityView",
                    25, muted, FontWeights.Normal), new Point(margin + 1, 88));

            for (int i = 0; i < frames.Count; i++)
            {
                double x = margin + i * (cardWidth + gap);
                dc.DrawRoundedRectangle(card, border,
                    new Rect(x, 132, cardWidth, 520), 8, 8);
                // Bitmaps remain unchanged; only the comparison sheet scales them.
                dc.DrawImage(frames[i], new Rect(x, imageTop, cardWidth, imageHeight));
                var accent = new SolidColorBrush(accents[i]);
                dc.DrawRectangle(accent, null, new Rect(x + 18, 613, 5, 23));
                dc.DrawText(Text(labels[i], 32, accent, FontWeights.SemiBold),
                    new Point(x + 38, 605));
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static FormattedText Text(string text, double size, Brush brush, FontWeight weight)
        => new(text, CultureInfo.GetCultureInfo("ru-RU"), FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size, brush, 1.0);

    private static void SaveNewPng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }
}
