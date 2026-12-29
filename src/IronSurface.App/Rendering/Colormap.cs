using System.Windows.Media;
using IronSurface.Core.Models;

namespace IronSurface.App.Rendering;

public static class Colormap
{
    private static readonly (byte R, byte G, byte B)[] ViridisStops =
    [
        (68, 1, 84),
        (59, 82, 139),
        (33, 145, 140),
        (94, 201, 98),
        (253, 231, 37)
    ];

    private static readonly (byte R, byte G, byte B)[] CyanAmberStops =
    [
        (18, 38, 88),
        (14, 116, 178),
        (36, 198, 208),
        (142, 224, 132),
        (252, 184, 52),
        (246, 94, 62)
    ];

    private static readonly (byte R, byte G, byte B)[] PlasmaStops =
    [
        (13, 8, 135),
        (106, 0, 168),
        (177, 42, 144),
        (225, 100, 98),
        (252, 166, 54),
        (240, 249, 33)
    ];

    private static readonly (byte R, byte G, byte B)[] EmeraldGoldStops =
    [
        (16, 46, 58),
        (16, 108, 102),
        (46, 176, 128),
        (158, 214, 92),
        (252, 212, 68)
    ];

    public static Color Sample(ColormapType type, double t, byte alpha = 255)
    {
        var stops = type switch
        {
            ColormapType.Viridis => ViridisStops,
            ColormapType.CyanAmber => CyanAmberStops,
            ColormapType.Plasma => PlasmaStops,
            ColormapType.EmeraldGold => EmeraldGoldStops,
            _ => ViridisStops
        };

        double clamped = Math.Clamp(t, 0.0, 1.0);
        double scaled = clamped * (stops.Length - 1);
        int idx = Math.Min(stops.Length - 2, (int)Math.Floor(scaled));
        double frac = scaled - idx;

        var a = stops[idx];
        var b = stops[idx + 1];

        byte r = (byte)Math.Round(a.R + (b.R - a.R) * frac);
        byte g = (byte)Math.Round(a.G + (b.G - a.G) * frac);
        byte bl = (byte)Math.Round(a.B + (b.B - a.B) * frac);
        return Color.FromArgb(alpha, r, g, bl);
    }

    public static Brush CreateLegendBrush(ColormapType type)
    {
        var stops = new GradientStopCollection();
        const int count = 6;
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / (count - 1);
            stops.Add(new GradientStop(Sample(type, t), t));
        }
        return new LinearGradientBrush(stops, new System.Windows.Point(0, 1), new System.Windows.Point(0, 0));
    }
}
