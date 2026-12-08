using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BluberryJam;

public sealed class SavedLink
{
    public DateTime At { get; set; }
    public string Nick { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Url { get; set; } = "";

    [JsonIgnore]
    public string When => At.ToString("yyyy-MM-dd HH:mm:ss");

    [JsonIgnore]
    public string Who
    {
        get
        {
            var name = Nick.Length == 0 ? "Someone" : Nick;
            if (Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
                return name + "  ·  YouTube";
            if (Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
                return name + "  ·  Twitch";
            return name;
        }
    }
}

public static class LinkBook
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "links.json");

    private static readonly Regex Urls = new(@"https?://[^\s<>""]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly List<SavedLink> All = new();
    private static readonly QuietWrite Store = new(FilePath);
    private static bool _dirty;

    public static int Count => All.Count;

    public static IReadOnlyList<SavedLink> Rows => All;

    public static string Kind(SavedLink link)
    {
        if (link.Nick.Equals("StreamElements", StringComparison.OrdinalIgnoreCase))
            return "streamelements";
        var path = Uri.TryCreate(link.Url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : link.Url;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".gif" => "gif",
            ".jpg" or ".jpeg" => "jpg",
            ".png" => "png",
            _ => "other"
        };
    }

    public static string Caption()
    {
        return All.Count == 0
            ? "Links posted in chat. Click one to open it here. Hold Shift and right-click to remove it."
            : All.Count == 1
                ? "1 link. Click it to open it here. Hold Shift and right-click to remove it."
                : $"{All.Count} links, oldest first. Click one to open it here. Hold Shift and right-click to remove it.";
    }

    public static void Load()
    {
        All.Clear();
        try
        {
            if (!System.IO.File.Exists(FilePath))
                return;
            var list = JsonSerializer.Deserialize<List<SavedLink>>(System.IO.File.ReadAllText(FilePath), Json);
            foreach (var link in list ?? new List<SavedLink>())
            {
                link.Url = (link.Url ?? "").Trim();
                link.Nick = (link.Nick ?? "").Trim().TrimStart('@');
                link.Platform = (link.Platform ?? "").Trim().ToLowerInvariant();
                if (link.Url.Length == 0)
                    continue;
                All.Add(link);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    public static IReadOnlyList<SavedLink> Note(ChatMessage msg)
    {
        var text = msg.Text ?? "";
        var nick = (msg.User ?? "").Trim().TrimStart('@');
        if (nick.Length == 0 || text.Length == 0 || text.IndexOf("http", StringComparison.OrdinalIgnoreCase) < 0)
            return Array.Empty<SavedLink>();
        List<SavedLink>? added = null;
        foreach (Match match in Urls.Matches(text))
        {
            var url = Clean(match.Value);
            if (url.Length == 0 || url.Length > 2000 || Skip(url))
                continue;
            if (Recent(nick, msg.Platform, url))
                continue;
            added ??= new List<SavedLink>();
            var link = new SavedLink
            {
                At = DateTime.Now,
                Nick = nick,
                Platform = (msg.Platform ?? "").Trim().ToLowerInvariant(),
                Url = url
            };
            All.Add(link);
            added.Add(link);
        }

        if (added == null)
            return Array.Empty<SavedLink>();
        _dirty = true;
        return added;
    }

    public static void Remove(SavedLink link)
    {
        if (!All.Remove(link))
            return;
        _dirty = true;
        Snapshot(false);
    }

    public static void Flush(bool wait)
    {
        if (!_dirty)
            return;
        Snapshot(wait);
    }

    private static void Snapshot(bool wait)
    {
        string json;
        try
        {
            json = JsonSerializer.Serialize(All, Json);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return;
        }

        _dirty = false;
        Store.Save(json, wait);
    }

    private static bool Recent(string nick, string? platform, string url)
    {
        var room = (platform ?? "").Trim();
        for (var i = All.Count - 1; i >= 0 && i >= All.Count - 40; i--)
        {
            var row = All[i];
            if ((DateTime.Now - row.At).TotalMinutes > 5)
                break;
            if (!row.Nick.Equals(nick, StringComparison.OrdinalIgnoreCase))
                continue;
            if (room.Length > 0 && row.Platform.Length > 0 && !row.Platform.Equals(room, StringComparison.OrdinalIgnoreCase))
                continue;
            if (row.Url.Equals(url, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool Skip(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return true;
        var host = uri.IdnHost;
        return host.Equals("giphy.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".giphy.com", StringComparison.OrdinalIgnoreCase)
            || host.Equals("jtvnw.net", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".jtvnw.net", StringComparison.OrdinalIgnoreCase);
    }

    private static string Clean(string url)
    {
        return url.Trim().TrimEnd('.', ',', ';', ':', ')', ']', '>', '"', '\'');
    }
}
