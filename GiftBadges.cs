using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BluberryJam;

public static class GiftBadges
{
    private static readonly object Gate = new();
    private static List<(int Tier, string Path)>? _tiers;
    private static readonly Dictionary<string, ImageSource> Pictures = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Picture(int count)
    {
        var path = PathFor(count);
        if (path == null)
            return null;
        lock (Gate)
        {
            if (Pictures.TryGetValue(path, out var ready))
                return ready;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            lock (Gate)
                Pictures[path] = image;
            return image;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return null;
        }
    }

    public static string Caption(int count)
    {
        var path = PathFor(count);
        if (path == null)
            return "";
        var tier = ReadTier(Path.GetFileName(path));
        return tier <= 1 ? "Sub Gifter" : tier + " Gift Subs";
    }

    private static string? PathFor(int count)
    {
        if (count <= 0)
            return null;
        string? path = null;
        foreach (var (tier, file) in Tiers())
        {
            if (tier > count)
                break;
            path = file;
        }

        return path;
    }

    private static List<(int Tier, string Path)> Tiers()
    {
        lock (Gate)
        {
            if (_tiers != null)
                return _tiers;
            var found = new List<(int Tier, string Path)>();
            try
            {
                if (Directory.Exists(EmoteStore.Folder))
                {
                    foreach (var file in Directory.EnumerateFiles(EmoteStore.Folder))
                    {
                        var tier = ReadTier(Path.GetFileName(file));
                        if (tier > 0 && found.TrueForAll(item => item.Tier != tier))
                            found.Add((tier, file));
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }

            found.Sort((a, b) => a.Tier.CompareTo(b.Tier));
            _tiers = found;
            return _tiers;
        }
    }

    private static int ReadTier(string fileName)
    {
        var stem = fileName;
        var cut = stem.IndexOf("__", StringComparison.Ordinal);
        if (cut > 0)
            stem = stem[..cut];
        stem = Path.GetFileNameWithoutExtension(stem).Trim();
        if (stem.StartsWith("Gifter Leader", StringComparison.OrdinalIgnoreCase))
            return 0;
        if (stem.StartsWith("Sub Gifter", StringComparison.OrdinalIgnoreCase))
            return 1;
        var space = stem.IndexOf(' ');
        if (space <= 0 || !int.TryParse(stem[..space], out var tier) || tier <= 0)
            return 0;
        return stem.Contains("Gift Sub", StringComparison.OrdinalIgnoreCase) ? tier : 0;
    }
}
