using System;
using System.IO;
using System.Globalization;
using System.Text;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCity;

/// <summary>
/// Exports the actual WPF art as transparent, deterministic isometric layers.
/// This is an offline asset exporter for the local web wallpaper; it never
/// changes Wallpaper Engine, Explorer, system settings, or the user's save.
/// </summary>
public static class WallpaperExporter
{
    private const int Seed = 42;
    private const int ImageWidth = 1280;
    private const int ImageHeight = 740;
    private const int OriginX = 640;
    private const int OriginY = 90;
    private const int CellWidth = 128;
    private const int CellHeight = 192;
    private const int AnchorX = 64;
    private const int AnchorY = 148;

    // Legacy standalone CLI remains deterministic and may replace its existing exports.
    public static void Export(string destination) => Export(new CityWorld(Seed), destination);

    public static void Export(CityWorld world, string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        var snapshot = SnapshotWorld(world);
        string folder = Path.GetFullPath(destination);
        Directory.CreateDirectory(folder);
        ExportSnapshot(snapshot, folder, overwrite: true, weather: "clear");
    }

    /// <summary>A fresh self-contained HTML wallpaper pack from the live town.
    /// Nothing is installed, selected, or modified in Wallpaper Engine.</summary>
    public static string ExportPack(CityWorld world, string parentDirectory, string weather = "clear",
        string framing = "center", double wallpaperZoom = 1, int density = 100)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDirectory);
        var snapshot = SnapshotWorld(world);
        string parent = Path.GetFullPath(parentDirectory);
        if (!Directory.Exists(parent))
            throw new DirectoryNotFoundException("Выбранная папка экспорта не существует: " + parent);

        string template = Path.Combine(AppContext.BaseDirectory, "WallpaperTemplate");
        string html = Path.Combine(template, "index.html");
        string script = Path.Combine(template, "city.js");
        RequireTemplate(html);
        RequireTemplate(script);

        // A random direct child under the selected folder; every actual write
        // in this pack is create-new or copy-without-overwrite.
        string folder;
        do
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string suffix = Guid.NewGuid().ToString("N")[..12];
            folder = Path.Combine(parent, $"DesktopCity-{stamp}-{suffix}");
        } while (Directory.Exists(folder) || File.Exists(folder));

        Directory.CreateDirectory(folder);
        string incomplete = Path.Combine(folder, "EXPORT_INCOMPLETE.txt");
        try
        {
            WriteText(incomplete, "Экспорт не завершён. Не импортируйте эту папку в Wallpaper Engine, пока этот файл присутствует.\n", overwrite: false);
            File.Copy(html, Path.Combine(folder, "index.html"), overwrite: false);
            File.Copy(script, Path.Combine(folder, "city.js"), overwrite: false);
            ExportSnapshot(snapshot, folder, overwrite: false, weather: weather,
                framing: framing, wallpaperZoom: wallpaperZoom, density: density);
            WriteText(Path.Combine(folder, "README_RU.txt"), PackReadme, overwrite: false);
            File.Delete(incomplete); // Only our exact marker, after every output is saved.
            return folder;
        }
        catch (Exception ex)
        {
            // Deliberately do not recursively remove a selected-path child on error.
            // The marker makes a partially written pack unmistakable and preserves diagnostics.
            throw new IOException("Не удалось полностью экспортировать обои. Неполная папка: " + folder + ". Причина: " + ex.Message, ex);
        }
    }

    private static CityWorld SnapshotWorld(CityWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var snapshot = new CityWorld(world.Seed, world.Layout);
        if (world.Width != snapshot.Width || world.Height != snapshot.Height ||
            !snapshot.TryRestoreTiles(world.SnapshotTiles()))
            throw new InvalidOperationException("Не удалось получить целостный снимок текущего города.");
        return snapshot;
    }

    private static void RequireTemplate(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length == 0)
            throw new FileNotFoundException("В комплекте приложения отсутствует шаблон обоев: " + Path.GetFileName(path), path);
    }

    private const string PackReadme = "Desktop City — локальные веб-обои\n\n" +
        "В этой папке находится снимок вашего города на момент экспорта.\n" +
        "Откройте Wallpaper Engine вручную, создайте или импортируйте локальные веб-обои и выберите index.html из этой папки.\n" +
        "Сохраните все файлы рядом: картинки, city.js, world-data.js и world.json. Для предпросмотра можно открыть index.html в браузере.\n" +
        "Экспорт не применяет обои автоматически, не меняет настройки Windows или Wallpaper Engine и ничего не публикует.\n" +
        "Последующие постройки в настольном приложении не меняют этот снимок: экспортируйте новый пакет при необходимости.\n";

    private static void ExportSnapshot(CityWorld world, string folder, bool overwrite, string weather,
        string framing = "center", double wallpaperZoom = 1, int density = 100)
    {
        // A pack is a coherent snapshot: the same weather must reach all native art and metadata.
        weather = weather is "rain" or "snow" ? weather : "clear";
        framing = framing is "left" or "right" ? framing : "center";
        wallpaperZoom = double.IsFinite(wallpaperZoom) ? Math.Clamp(wallpaperZoom, .75, 1.25) : 1;
        density = Math.Clamp(density, 25, 100);
        ExportGround(world, 12, Path.Combine(folder, "ground-day.png"), overwrite, weather);
        ExportGround(world, 0, Path.Combine(folder, "ground-night.png"), overwrite, weather);
        ExportObjects(world, 12, Path.Combine(folder, "objects-day.png"), overwrite, weather);
        ExportObjects(world, 0, Path.Combine(folder, "objects-night.png"), overwrite, weather);

        var metadata = new
        {
            width = world.Width,
            height = world.Height,
            seed = world.Seed,
            layout = world.Layout,
            weather,
            framing,
            wallpaperZoom,
            density,
            imageWidth = ImageWidth,
            imageHeight = ImageHeight,
            originX = OriginX,
            originY = OriginY,
            cellWidth = CellWidth,
            cellHeight = CellHeight,
            anchorX = AnchorX,
            anchorY = AnchorY,
            tiles = world.SnapshotTiles().Select(tile => new
            {
                kind = tile.Kind.ToString(),
                level = tile.Level,
                variant = tile.Variant
            }).ToArray()
        };

        string json = JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = false });
        WriteText(Path.Combine(folder, "world.json"), json, overwrite);
        WriteText(Path.Combine(folder, "world-data.js"), "window.DESKTOP_CITY_WORLD = " + json + ";\n", overwrite);
    }

    private static void ExportGround(CityWorld world, double hour, string path, bool overwrite, string weather)
    {
        var visual = new DrawingVisual();
        var camera = new IsoCamera(OriginX, OriginY, 1);
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ImageWidth, ImageHeight)));
            for (int y = 0; y < world.Height; y++)
            for (int x = 0; x < world.Width; x++)
                CityArt.DrawGround(dc, world, camera, x, y, hour, weather);
            dc.Pop();
        }

        SavePng(visual, ImageWidth, ImageHeight, path, overwrite);
    }

    private static void ExportObjects(CityWorld world, double hour, string path, bool overwrite, string weather)
    {
        int atlasWidth = checked(world.Width * CellWidth);
        int atlasHeight = checked(world.Height * CellHeight);
        var atlas = new DrawingVisual();

        // Each cell is a transparent sprite, anchored at the projected (x,y)
        // tile corner. Drawing the local clipped visual into the atlas avoids
        // bleed into neighbouring packed sprite cells.
        var cellClip = new RectangleGeometry(new Rect(0, 0, CellWidth, CellHeight));
        cellClip.Freeze();
        using (var dc = atlas.RenderOpen())
        {
            for (int y = 0; y < world.Height; y++)
            for (int x = 0; x < world.Width; x++)
            {
                var cell = new DrawingVisual();
                var camera = new IsoCamera(
                    AnchorX - ((x - y) * 32),
                    AnchorY - ((x + y) * 16),
                    1);
                using (var sprite = cell.RenderOpen())
                {
                    sprite.PushClip(cellClip);
                    CityArt.DrawObjects(sprite, world, camera, x, y, hour, false, weather);
                    sprite.Pop();
                }

                var drawing = cell.Drawing;
                if (drawing is null) continue;
                dc.PushTransform(new TranslateTransform(x * CellWidth, y * CellHeight));
                dc.DrawDrawing(drawing);
                dc.Pop();
            }
        }

        SavePng(atlas, atlasWidth, atlasHeight, path, overwrite);
    }

    private static void WriteText(string path, string value, bool overwrite)
    {
        using var output = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(value);
    }

    private static void SavePng(DrawingVisual visual, int width, int height, string path, bool overwrite)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(output);
    }
}

