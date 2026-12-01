using System.Windows.Media;

namespace BluberryJam;

public readonly record struct ThemePalette(string Name, Color Window, Color Bar, Color Text, Color Muted, Color Border);

public static class Themes
{
    public static bool LightChrome(string? name)
    {
        var key = (name ?? "").Trim();
        return key is "White" or "Pink" or "BluSky";
    }

    public static ThemePalette Palette(string name)
    {
        return (name ?? "").Trim().ToLowerInvariant() switch
        {
            "monochrome" => new ThemePalette("Monochrome",
                Color.FromRgb(0x1C, 0x1C, 0x1C),
                Color.FromRgb(0x2A, 0x2A, 0x2A),
                Color.FromRgb(0xE6, 0xE6, 0xE6),
                Color.FromRgb(0xA0, 0xA0, 0xA0),
                Color.FromRgb(0x4A, 0x4A, 0x4A)),
            "white" => new ThemePalette("White",
                Color.FromRgb(0xF7, 0xF7, 0xF8),
                Color.FromRgb(0xFF, 0xFF, 0xFF),
                Color.FromRgb(0x1A, 0x1A, 0x1A),
                Color.FromRgb(0x5C, 0x5C, 0x5C),
                Color.FromRgb(0xD0, 0xD0, 0xD4)),
            "pink" => new ThemePalette("Pink",
                Color.FromRgb(0xF8, 0xE8, 0xEF),
                Color.FromRgb(0xF3, 0xD0, 0xE0),
                Color.FromRgb(0x3A, 0x20, 0x30),
                Color.FromRgb(0x4E, 0x2E, 0x3C),
                Color.FromRgb(0xE2, 0xB0, 0xC4)),
            "twitch" => new ThemePalette("Twitch",
                Color.FromRgb(0x1A, 0x10, 0x28),
                Color.FromRgb(0x2D, 0x1B, 0x4E),
                Color.FromRgb(0xEF, 0xEF, 0xF1),
                Color.FromRgb(0xC4, 0xB6, 0xDC),
                Color.FromRgb(0x5A, 0x3E, 0x8A)),
            "youtube" => new ThemePalette("YouTube",
                Color.FromRgb(0x14, 0x0A, 0x0A),
                Color.FromRgb(0x3D, 0x10, 0x10),
                Color.FromRgb(0xF4, 0xF4, 0xF4),
                Color.FromRgb(0xD0, 0xA0, 0xA0),
                Color.FromRgb(0x8A, 0x30, 0x30)),
            "aurora" => new ThemePalette("Aurora",
                Color.FromRgb(0x0B, 0x10, 0x20),
                Color.FromRgb(0x15, 0x1B, 0x2E),
                Color.FromRgb(0xE8, 0xEE, 0xFC),
                Color.FromRgb(0x9A, 0xA6, 0xC2),
                Color.FromRgb(0x2A, 0x35, 0x54)),
            "heat" => new ThemePalette("Heat",
                Color.FromRgb(0x14, 0x0C, 0x08),
                Color.FromRgb(0x2A, 0x18, 0x10),
                Color.FromRgb(0xF4, 0xF0, 0xEC),
                Color.FromRgb(0xC4, 0xA8, 0x98),
                Color.FromRgb(0x5C, 0x38, 0x28)),
            "ink" => new ThemePalette("Ink",
                Color.FromRgb(0x12, 0x16, 0x1C),
                Color.FromRgb(0x1E, 0x24, 0x2E),
                Color.FromRgb(0xE6, 0xEA, 0xF0),
                Color.FromRgb(0x9A, 0xA6, 0xB4),
                Color.FromRgb(0x3A, 0x44, 0x54)),
            "blusky" or "blu sky" => new ThemePalette("BluSky",
                Color.FromRgb(0xE3, 0xF2, 0xFD),
                Color.FromRgb(0xBB, 0xDE, 0xFB),
                Color.FromRgb(0x0D, 0x2B, 0x45),
                Color.FromRgb(0x3D, 0x6B, 0x8C),
                Color.FromRgb(0x64, 0xB5, 0xF6)),
            _ => new ThemePalette("Dark",
                Color.FromRgb(0x0E, 0x0E, 0x10),
                Color.FromRgb(0x18, 0x18, 0x1B),
                Color.FromRgb(0xEF, 0xEF, 0xF1),
                Color.FromRgb(0xAA, 0xAA, 0xAA),
                Color.FromRgb(0x2F, 0x2F, 0x35))
        };
    }

    public static Color BubbleFill(string theme, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return (theme ?? "").Trim().ToLowerInvariant() switch
        {
            "aurora" => FromHsl(195 + t * 150, 0.75, (58 - t * 12) / 100),
            "heat" => Heat(t),
            "ink" or "monochrome" => Ink(t),
            "white" => Lerp(Color.FromRgb(0xD4, 0xD2, 0xF6), Color.FromRgb(0x3F, 0x3A, 0xB8), t),
            "pink" => Lerp(Color.FromRgb(0xF6, 0xC9, 0xD8), Color.FromRgb(0xA1, 0x2D, 0x62), t),
            "blusky" => Lerp(Color.FromRgb(0xB3, 0xE5, 0xFC), Color.FromRgb(0x1E, 0x88, 0xE5), t),
            "youtube" => Lerp(Color.FromRgb(0x5C, 0x22, 0x22), Color.FromRgb(0xFF, 0x8A, 0x80), t),
            "twitch" => Lerp(Color.FromRgb(0x3A, 0x24, 0x62), Color.FromRgb(0xC4, 0xB5, 0xFD), t),
            _ => Lerp(Color.FromRgb(0x32, 0x32, 0x3C), Color.FromRgb(0xC4, 0xB5, 0xFD), t)
        };
    }

    private static Color Lerp(Color from, Color to, double t)
    {
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }

    public static Color BubbleLabel(Color fill)
    {
        var brightness = 0.299 * fill.R + 0.587 * fill.G + 0.114 * fill.B;
        return brightness >= 150
            ? Color.FromRgb(0x0B, 0x10, 0x20)
            : Color.FromRgb(0xF7, 0xF8, 0xFC);
    }

    private static Color Heat(double t)
    {
        var red = (byte)Math.Round(255 * Math.Min(1, t * 1.4));
        var green = (byte)Math.Round(255 * Math.Max(0, 1 - Math.Abs(t - 0.45) * 2));
        var blue = (byte)Math.Round(255 * Math.Max(0, 1 - t * 1.3));
        return Color.FromRgb(red, green, blue);
    }

    private static Color Ink(double t)
    {
        var v = (int)Math.Round(70 + t * 160);
        return Color.FromRgb((byte)v, (byte)Math.Min(255, v + 8), (byte)Math.Min(255, v + 18));
    }

    private static Color FromHsl(double hue, double saturation, double lightness)
    {
        hue = ((hue % 360) + 360) % 360;
        var chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var section = hue / 60;
        var x = chroma * (1 - Math.Abs(section % 2 - 1));
        var (r, g, b) = section switch
        {
            < 1 => (chroma, x, 0d),
            < 2 => (x, chroma, 0d),
            < 3 => (0d, chroma, x),
            < 4 => (0d, x, chroma),
            < 5 => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };
        var match = lightness - chroma / 2;
        return Color.FromRgb(Byte(r + match), Byte(g + match), Byte(b + match));
    }

    private static byte Byte(double value)
    {
        return (byte)Math.Clamp((int)Math.Round(value * 255), 0, 255);
    }
}
