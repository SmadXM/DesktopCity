using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopCity;

/// <summary>Actual native map previews, independent of user saves or editor state.</summary>
public static class DistrictThumbnail
{


    private static readonly Dictionary<(string Layout, int Seed, int Step, int W, int H), ImageSource> Cache = new();

    public static ImageSource Render(string layout, int seed = 42, double hour = 14, int width=360, int height=215)
    {
        int Width=Math.Clamp(width,180,960),Height=Math.Clamp(height,120,600);
        hour = double.IsFinite(hour) ? (hour % 24 + 24) % 24 : 14;
        int step = (int)Math.Round(hour * 8) % 192;
        var world = new CityWorld(seed, layout);
        var key = (world.Layout, seed, step, Width, Height);
        if (Cache.TryGetValue(key, out var cached)) return cached;

        double z = Math.Min((Width - 22d) / ((world.Width + world.Height) * 32),
            (Height - 18d) / ((world.Width + world.Height) * 16 + 128));
        var camera = new IsoCamera(Width / 2d,
            Height / 2d - ((world.Width + world.Height) * 16 - 128) * z / 2, z);
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        double time = step / 8d;
        using (var dc = visual.RenderOpen())
        {
            var viewport = new Rect(0, 0, Width, Height);
            dc.PushClip(new RectangleGeometry(viewport));
            MotionArt.DrawBackdrop(dc, viewport, time);
            for (int y = 0; y < world.Height; y++)
            for (int x = 0; x < world.Width; x++)
                CityArt.DrawGround(dc, world, camera, x, y, time);

            // Match City's normal back-to-front isometric drawing order.
            for (int d = 0; d < world.Width + world.Height - 1; d++)
            for (int x = 0; x < world.Width; x++)
            {
                int y = d - x;
                if (y >= 0 && y < world.Height)
                    CityArt.DrawObjects(dc, world, camera, x, y, time, false);
            }
            MotionArt.DrawAtmosphere(dc, viewport, time);
            dc.Pop();
        }

        bitmap.Render(visual);
        bitmap.Freeze();

        // Three default layout previews remain cached; arbitrary calls cannot grow indefinitely.
        if (Cache.Count >= 12) Cache.Clear();
        Cache[key] = bitmap;
        return bitmap;
    }
}
