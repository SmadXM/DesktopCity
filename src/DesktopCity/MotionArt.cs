using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;

namespace DesktopCity;

/// <summary>Small, entirely vector-drawn actors and atmosphere. World coordinates
/// are tile coordinates; elevation is in unscaled artwork pixels.</summary>
public static class MotionArt
{
    private static readonly Color Ink = C(0x263344);
    private static readonly Color Glass = C(0x708c9a);
    private static readonly Color[] CarPaint =
    {
        C(0xb95245), C(0x527b99), C(0xddb869), C(0x809375),
        C(0xddd4c3), C(0x744c76), C(0x3e5b61), C(0x7e8188)
    };
    private static readonly Color[] Clothing =
    {
        C(0xd08b62), C(0x5d829e), C(0xe4c38c), C(0x7a9879),
        C(0xa36770), C(0xaaa1c2), C(0x587571), C(0xb57b52)
    };
    private static readonly Color[] Skin =
    {
        C(0xe8c29a), C(0xb98562), C(0xd4a17a), C(0x9d694d)
    };
    private static readonly ConcurrentDictionary<uint, SolidColorBrush> Brushes = new();
    private static readonly ConcurrentDictionary<(uint Color, int Width), Pen> Pens = new();
    private static readonly ConcurrentDictionary<int, Brush> Backdrops = new();
    private static readonly ConcurrentDictionary<int, Brush> Vignettes = new();

    public static void DrawBackdrop(DrawingContext dc, Rect viewport, double hour, string weather = "clear")
    {
        if (viewport.IsEmpty || viewport.Width <= 0 || viewport.Height <= 0) return;
        var bucket = HourBucket(hour) + 96 * WeatherKind(weather);
        dc.DrawRectangle(Backdrops.GetOrAdd(bucket, BuildBackdrop), null, viewport);
    }

    /// <summary>A very restrained screen-edge vignette, not a blanket city tint.
    /// It leaves the entire central viewing area transparent.</summary>
    public static void DrawAtmosphere(DrawingContext dc, Rect viewport, double hour)
    {
        if (viewport.IsEmpty || viewport.Width <= 0 || viewport.Height <= 0) return;
        dc.DrawRectangle(Vignettes.GetOrAdd(HourBucket(hour), BuildVignette), null, viewport);
    }

    public static void DrawAgent(DrawingContext dc, IsoCamera camera, CityAgent agent, double hour)
    {
        if (!double.IsFinite(agent.X) || !double.IsFinite(agent.Y) ||
            !double.IsFinite(agent.Heading) || !double.IsFinite(camera.Zoom) ||
            camera.Zoom <= 0 || !double.IsFinite(camera.OriginX) || !double.IsFinite(camera.OriginY))
            return;

        if (agent.Kind == AgentKind.Car) DrawCar(dc, camera, agent, hour);
        else DrawPedestrian(dc, camera, agent, hour);
    }

    private static void DrawCar(DrawingContext dc, IsoCamera cam, CityAgent car, double hour)
    {
        var z = cam.Zoom;
        var daylight = Daylight(hour);
        var night = 1 - daylight;
        var paint = Lit(CarPaint[Index(car.ColorIndex, CarPaint.Length)], daylight);
        var heading = Math.IEEERemainder(car.Heading, 2 * Math.PI);
        var co = Math.Cos(heading);
        var si = Math.Sin(heading);
        Point P(double f, double s, double h = 0)
            => cam.Project(car.X + co * f - si * s, car.Y + si * f + co * s, h);

        // A short, translucent pair of headlight pools lives on the pavement,
        // under the body. No opaque giant cone or full-scene particle effect.
        if (night > .16)
        {
            var alpha = (byte)Math.Round(31 * night);
            if (alpha > 0)
            {
                var beam = Color.FromArgb(alpha, 250, 222, 169);
                Poly(dc, beam, null, P(.19, -.075), P(.54, -.125), P(.54, -.02), P(.19, -.026));
                Poly(dc, beam, null, P(.19, .026), P(.54, .02), P(.54, .125), P(.19, .075));
            }
        }

        // Chamfered footprint: small real proportions, not a rectangular tile.
        (double F, double S)[] outline =
        {
            (-.208, -.074), (-.174, -.108), (.173, -.108), (.218, -.073),
            (.218, .073), (.173, .108), (-.174, .108), (-.208, .074)
        };
        var shadow = new Point(outline.Length, 0); // overwritten below; no world-state dependency
        shadow = P(0, 0);
        dc.DrawEllipse(B(Color.FromArgb((byte)(45 + 24 * night), 19, 28, 37)),
            null, new Point(shadow.X + .8 * z, shadow.Y + 1.5 * z), 8.6 * z, 3.2 * z);
        var tire = Lit(C(0x202c33), daylight);
        var hub = Lit(C(0x9aa3a0), daylight);

        // Tires precede the body; at the visible sides the lower half remains
        // visible, with a tiny wheel hub at useful desktop zoom.
        foreach (var f in new[] { -.139, .144 })
        foreach (var s in new[] { -.104, .104 })
        {
            var c = P(f, s, 1.05);
            dc.DrawEllipse(B(tire), null, c, 1.32 * z, 1.60 * z);
            if (z >= .75)
                dc.DrawEllipse(B(hub), null, new Point(c.X, c.Y + .10 * z), .54 * z, .70 * z);
        }

        // The near visible side is determined in world space so turning cars
        // shade correctly. Each side is drawn before its top deck.
        const double lower = .8, deck = 3.25;
        for (var i = 0; i < outline.Length; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Length];
            // Counter-clockwise outline: outward normal (dy,-dx).
            var nx = co * (b.S - a.S) + si * (b.F - a.F);
            var ny = si * (b.S - a.S) - co * (b.F - a.F);
            if (nx + ny <= 0) continue;
            var shade = nx > ny ? .76 : .61;
            Poly(dc, Scale(paint, shade), null, P(a.F, a.S, lower), P(b.F, b.S, lower),
                P(b.F, b.S, deck), P(a.F, a.S, deck));
        }
        var top = new Point[outline.Length];
        for (var i = 0; i < top.Length; i++) top[i] = P(outline[i].F, outline[i].S, deck);
        Poly(dc, Mix(paint, Colors.White, .12), Pn(Scale(paint, .60), .42 * z), top);

        // Hood, cabin and a narrow rear deck stay visibly separate even when
        // the car is less than twenty pixels wide.
        const double roof = 5.95;
        Point[] cabinBottom =
        {
            P(-.124, -.083, deck), P(.116, -.083, deck),
            P(.116, .083, deck), P(-.124, .083, deck)
        };
        Point[] cabinTop =
        {
            P(-.072, -.061, roof), P(.048, -.061, roof),
            P(.048, .061, roof), P(-.072, .061, roof)
        };
        var window = Lit(Mix(Glass, C(0x35526a), night * .55), .67 + daylight * .33);
        var windowDark = Scale(window, .76);
        (double F, double S)[] cabinNormals = { (0,-1), (1,0), (0,1), (-1,0) };
        for (var i = 0; i < 4; i++)
        {
            var n = cabinNormals[i];
            var nx = co * n.F - si * n.S;
            var ny = si * n.F + co * n.S;
            if (nx + ny <= 0) continue;
            var j = (i + 1) % 4;
            Poly(dc, i == 1 ? window : windowDark, Pn(Scale(paint, .69), .52 * z),
                cabinBottom[i], cabinBottom[j], cabinTop[j], cabinTop[i]);
            // Narrow pillar in the side glass. Avoid excess noise at tiny zoom.
            if (z >= .65 && (i == 0 || i == 2))
            {
                var m1 = Mid(cabinBottom[i], cabinBottom[j]);
                var m2 = Mid(cabinTop[i], cabinTop[j]);
                dc.DrawLine(Pn(Scale(paint, .76), .55 * z), m1, m2);
            }
        }
        Poly(dc, Mix(paint, Colors.White, .22), Pn(Scale(paint, .76), .46 * z), cabinTop);
        dc.DrawLine(Pn(Mix(paint, Colors.White, .52), .56 * z),
            P(-.065, -.045, roof + .05), P(.041, -.045, roof + .05));

        var headLamp = night > .20 ? C(0xffe6b7) : Lit(C(0xe1e0cf), daylight);
        var rearLamp = night > .20 ? C(0xf8725c) : Lit(C(0xb74744), daylight);
        foreach (var s in new[] { -.068, .068 })
        {
            var head = P(.207, s, deck + .05);
            var tail = P(-.199, s, deck + .02);
            dc.DrawEllipse(B(headLamp), null, head, .95 * z, .66 * z);
            dc.DrawEllipse(B(rearLamp), null, tail, .82 * z, .57 * z);
            if (night > .5)
            {
                dc.DrawEllipse(B(Color.FromArgb((byte)(34 * night), 255, 215, 144)),
                    null, head, 1.85 * z, 1.35 * z);
            }
        }
    }

    private static void DrawPedestrian(DrawingContext dc, IsoCamera cam, CityAgent a, double hour)
    {
        var z = cam.Zoom;
        var day = Daylight(hour);
        var p = cam.Project(a.X, a.Y);
        var c = Lit(Clothing[Index(a.ColorIndex, Clothing.Length)], day);
        var skin = Lit(Skin[Index(a.ColorIndex, Skin.Length)], day);
        var dark = Lit(C(0x293848), day);
        // Phase varies with continuous route distance, so feet animate from
        // world displacement without requiring a second animation clock.
        var forward = cam.Project(a.X + Math.Cos(a.Heading) * .06,
            a.Y + Math.Sin(a.Heading) * .06);
        var v = forward - p;
        if (v.LengthSquared < .000001) v = new Vector(1, 0);
        v.Normalize();
        var side = new Vector(-v.Y, v.X);
        var phase = Math.Sin((a.X * Math.Cos(a.Heading) + a.Y * Math.Sin(a.Heading)) * 36 + a.ColorIndex);
        var stride = v * (phase * .81 * z);
        var shoulder = new Point(p.X + v.X * .25 * z, p.Y - 4.5 * z);
        var hip = new Point(p.X, p.Y - 2.35 * z);
        var head = new Point(shoulder.X + v.X * .17 * z, shoulder.Y - 1.85 * z);
        dc.DrawEllipse(B(Color.FromArgb((byte)(45 + 24 * (1 - day)), 20, 27, 38)),
            null, new Point(p.X + .55 * z, p.Y + .35 * z), 2.15 * z, 1.05 * z);
        // Legs and shoes read before the coat. Opposed stride avoids sliding
        // marker dots and gives a tiny but discernible human gait.
        var foot1 = p + side * (.55 * z) + stride;
        var foot2 = p - side * (.55 * z) - stride;
        dc.DrawLine(Pn(dark, 1.02 * z), hip + side * (.35 * z), foot1);
        dc.DrawLine(Pn(dark, 1.02 * z), hip - side * (.35 * z), foot2);
        // Arms remain narrower than the shoulder silhouette.
        dc.DrawLine(Pn(Scale(c, .83), .78 * z), shoulder + side * (1.12 * z),
            hip + side * (1.27 * z) - stride * .53);
        dc.DrawLine(Pn(Scale(c, .83), .78 * z), shoulder - side * (1.12 * z),
            hip - side * (1.27 * z) + stride * .53);
        dc.DrawLine(Pn(c, 2.48 * z), shoulder, hip);
        dc.DrawLine(Pn(Mix(c, Colors.White, .18), .65 * z),
            shoulder + new Vector(-.50 * z, -.30 * z), shoulder + new Vector(-.22 * z, .63 * z));
        dc.DrawEllipse(B(skin), null, head, 1.16 * z, 1.30 * z);
        dc.DrawEllipse(B(Lit(C(0x503b38), day)), null,
            new Point(head.X - .16 * z, head.Y - .59 * z), 1.15 * z, .62 * z);
    }

    /// <summary>Light precipitation in screen space; the city geometry and
    /// palette remain visible. Seeded particles are continuous in elapsed time,
    /// with a bounded count and small frozen pen/brush palette.</summary>
    public static void DrawWeather(DrawingContext dc, Rect viewport, double hour, string weather, double seconds)
    {
        var kind = WeatherKind(weather);
        if (kind == 0 || viewport.IsEmpty || !double.IsFinite(viewport.Width) ||
            !double.IsFinite(viewport.Height) || viewport.Width <= 0 || viewport.Height <= 0) return;
        if (!double.IsFinite(seconds)) seconds = 0;
        seconds = Math.Clamp(seconds, 0, 10000000);
        var width = viewport.Width;
        var height = viewport.Height;
        var day = Daylight(hour);
        var scale = Math.Clamp(height / 900, .65, 1.45);
        var area = width * height;
        var count = kind == 1 ? (int)Math.Clamp(area / 12500, 25, 180)
                              : (int)Math.Clamp(area / 18000, 18, 140);
        for (var i = 0; i < count; i++)
        {
            var depth = i % 3;
            var u = Unit(i, 1);
            var v = Unit(i, 2);
            var speed = Unit(i, 3);
            var phase = Unit(i, 4) * Math.PI * 2;
            if (kind == 1)
            {
                var fall = (105 + 59 * depth + 62 * speed) * scale;
                var drift = (-.19 * fall);
                var length = (5 + 2.8 * depth + 3.2 * Unit(i, 5)) * scale;
                var x = viewport.X + Wrap(u * width + drift * seconds, width + 24) - 12;
                var y = viewport.Y + Wrap(v * height + fall * seconds, height + 32) - 16;
                var alpha = (byte)Math.Round((24 + 14 * depth) * (.85 + .15 * (1 - day)));
                var pen = Pn(Color.FromArgb(alpha, 196, 224, 239), (.42 + .17 * depth) * scale);
                dc.DrawLine(pen, new Point(x, y), new Point(x - length * .19, y + length));
            }
            else
            {
                var fall = (13 + depth * 10 + 11 * speed) * scale;
                var drift = (5 + depth * 3) * scale;
                var wobble = Math.Sin(seconds * (.7 + speed * .7) + phase) * (4 + 3 * depth) * scale;
                var x = viewport.X + Wrap(u * width + drift * seconds + wobble, width + 20) - 10;
                var y = viewport.Y + Wrap(v * height + fall * seconds, height + 20) - 10;
                var radius = (.55 + .36 * depth + Unit(i, 5) * .5) * scale;
                var alpha = (byte)Math.Round((44 + 21 * depth) * (1 - .25 * day));
                dc.DrawEllipse(B(Color.FromArgb(alpha, 239, 247, 252)), null, new Point(x, y), radius, radius);
            }
        }
    }

    private static int WeatherKind(string? weather) =>
        string.Equals(weather, "rain", StringComparison.OrdinalIgnoreCase) ? 1 :
        string.Equals(weather, "snow", StringComparison.OrdinalIgnoreCase) ? 2 : 0;

    private static double Wrap(double value, double period)
        => value - Math.Floor(value / period) * period;

    // Arithmetic hash instead of mutable RNG; resizing or skipped frames do
    // not reseed the field or accumulate unbounded particle state.
    private static double Unit(int index, int salt)
    {
        unchecked
        {
            uint n = (uint)(index + 1) * 0x9E3779B9u + (uint)salt * 0x85EBCA6Bu;
            n ^= n >> 16; n *= 0x7FEB352Du;
            n ^= n >> 15; n *= 0x846CA68Bu;
            n ^= n >> 16;
            return (n & 0x00FFFFFFu) / 16777216.0;
        }
    }
    private static Brush BuildBackdrop(int bucket)
    {
        var weather = bucket / 96;
        var h = (bucket % 96) / 4.0;
        var d = Daylight(h);
        var t = Twilight(h);
        // Ink blue at night, misty desaturated teal at midday, with a warm
        // horizon separating the miniature silhouettes from the backdrop.
        var top = Mix(C(0x101c32), C(0x92acb2), d);
        var middle = Mix(C(0x25354b), C(0xb8c9bc), d);
        var bottom = Mix(C(0x354151), C(0xdacdb2), d);
        top = Mix(top, C(0x566785), t * .30);
        middle = Mix(middle, C(0xa48083), t * .37);
        bottom = Mix(bottom, C(0xc7a480), t * .43);
        // The weather changes the backdrop only, preserving the city palette.
        if (weather == 1)
        {
            top = Mix(top, Mix(C(0x18263a), C(0x6d8591), d), .68);
            middle = Mix(middle, Mix(C(0x304350), C(0x95acb2), d), .68);
            bottom = Mix(bottom, Mix(C(0x53646d), C(0xb9c6c6), d), .60);
        }
        else if (weather == 2)
        {
            top = Mix(top, Mix(C(0x28364c), C(0xa2b4c3), d), .72);
            middle = Mix(middle, Mix(C(0x47586d), C(0xc5d0d5), d), .70);
            bottom = Mix(bottom, Mix(C(0x697d90), C(0xe4e5e0), d), .67);
        }
        var brush = new LinearGradientBrush(new GradientStopCollection
        {
            new(top, 0), new(middle, .54), new(bottom, 1)
        }, new Point(.28, 0), new Point(.68, 1));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildVignette(int bucket)
    {
        var d = Daylight(bucket / 4.0);
        var tint = Color.FromArgb((byte)Math.Round(21 + 19 * (1 - d)), 13, 21, 39);
        var zero = Color.FromArgb(0, 13, 21, 39);
        var brush = new RadialGradientBrush(new GradientStopCollection
        {
            new(zero, 0), new(zero, .68), new(tint, 1)
        })
        {
            Center = new Point(.5, .47), GradientOrigin = new Point(.5, .47),
            RadiusX = .76, RadiusY = .85
        };
        brush.Freeze();
        return brush;
    }

    private static int HourBucket(double h) => ((int)Math.Round(NormalHour(h) * 4)) % 96;
    private static double NormalHour(double h)
    {
        if (!double.IsFinite(h)) return 18;
        return ((h % 24) + 24) % 24;
    }

    private static double Daylight(double hour)
    {
        var h = NormalHour(hour);
        // Dawn and dusk are continuous; no switching palette at one instant.
        return Smooth((h - 5.4) / 3.2) * (1 - Smooth((h - 16.8) / 3.6));
    }

    private static double Twilight(double hour)
    {
        var h = NormalHour(hour);
        var distance = Math.Min(Math.Abs(h - 6.7), Math.Abs(h - 18.5));
        return 1 - Smooth(distance / 2.5);
    }

    private static double Smooth(double a)
    {
        a = Math.Clamp(a, 0, 1);
        return a * a * (3 - 2 * a);
    }

    private static Color Lit(Color c, double day)
    {
        // Keep night actors legible without glowing opaque bodies. Quantize
        // time into 24 brightness levels to keep the frozen brush cache small.
        var f = Math.Round(Math.Clamp(day, 0, 1) * 24) / 24;
        var night = Color.FromRgb((byte)(c.R * .57), (byte)(c.G * .68), (byte)(c.B * .79));
        return Mix(night, c, f);
    }

    private static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static Color Scale(Color c, double f)
        => Color.FromArgb(c.A, (byte)Math.Clamp(Math.Round(c.R * f), 0, 255),
            (byte)Math.Clamp(Math.Round(c.G * f), 0, 255), (byte)Math.Clamp(Math.Round(c.B * f), 0, 255));
    private static Color Mix(Color a, Color b, double f)
    {
        f = Math.Clamp(f, 0, 1);
        byte L(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + (y - x) * f), 0, 255);
        return Color.FromArgb(L(a.A, b.A), L(a.R, b.R), L(a.G, b.G), L(a.B, b.B));
    }
    private static Point Mid(Point a, Point b) => new((a.X + b.X) * .5, (a.Y + b.Y) * .5);
    private static int Index(int i, int length) => (int)((uint)i % (uint)length);
    private static uint Key(Color c) => (uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | c.B;
    private static SolidColorBrush B(Color c) => Brushes.GetOrAdd(Key(c), _ =>
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    });
    private static Pen Pn(Color c, double width)
    {
        var bucket = Math.Max(1, (int)Math.Round(Math.Min(96, width) * 16));
        return Pens.GetOrAdd((Key(c), bucket), _ =>
        {
            var pen = new Pen(B(c), bucket / 16.0)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            return pen;
        });
    }
    private static void Poly(DrawingContext dc, Color fill, Pen? stroke, params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            for (var i = 1; i < points.Length; i++) ctx.LineTo(points[i], true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(B(fill), stroke, geometry);
    }
}

