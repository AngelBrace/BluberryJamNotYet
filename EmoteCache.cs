using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace BluberryJam;

public static class EmoteCache
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static bool IsKnown(string name)
    {
        var key = (name ?? "").Trim();
        if (key.Length == 0)
            return false;
        lock (Gate)
            return Names.ContainsKey(key);
    }

    public static string Id(string name)
    {
        var key = (name ?? "").Trim();
        lock (Gate)
            return Names.TryGetValue(key, out var id) ? id : "";
    }

    public static async Task LoadAsync(IrcCredential cred, string broadcasterId)
    {
        try
        {
            LoadDisk();
            await Fetch(cred, "https://api.twitch.tv/helix/chat/emotes/global");
            if (broadcasterId.Length > 0)
                await Fetch(cred, "https://api.twitch.tv/helix/chat/emotes?broadcaster_id=" + Uri.EscapeDataString(broadcasterId));
            await FetchBttv("https://api.betterttv.net/3/cached/emotes/global", array: true);
            if (broadcasterId.Length > 0)
                await FetchBttv("https://api.betterttv.net/3/cached/users/twitch/" + Uri.EscapeDataString(broadcasterId), array: false);
            SaveDisk();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }


    private static async Task FetchBttv(string url, bool array)
    {
        try
        {
            using var resp = await Http.GetAsync(url);
            if (!resp.IsSuccessStatusCode)
                return;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            lock (Gate)
            {
                if (array && doc.RootElement.ValueKind == JsonValueKind.Array)
                    TakeBttv(doc.RootElement);
                else
                {
                    if (doc.RootElement.TryGetProperty("channelEmotes", out var channel))
                        TakeBttv(channel);
                    if (doc.RootElement.TryGetProperty("sharedEmotes", out var shared))
                        TakeBttv(shared);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static void TakeBttv(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array)
            return;
        foreach (var item in list.EnumerateArray())
        {
            var name = item.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "";
            var id = item.TryGetProperty("id", out var found) ? found.GetString() ?? "" : "";
            if (name.Length > 0 && id.Length > 0)
                Names[name] = "bttv-" + id;
        }
    }

    private static async Task Fetch(IrcCredential cred, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
        req.Headers.Add("Client-Id", cred.ClientId);
        using var resp = await Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
        {
            Logger.Log("Emote cache " + url + " failed: " + resp.StatusCode);
            return;
        }
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return;
        lock (Gate)
        {
            foreach (var item in data.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var id = item.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                if (name.Length > 0 && id.Length > 0)
                    Names[name] = id;
            }
        }
    }

    private static string FilePath => Path.Combine(AppPaths.Root, "emote-cache.json");

    private static void LoadDisk()
    {
        try
        {
            if (!File.Exists(FilePath))
                return;
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
            if (map == null)
                return;
            lock (Gate)
            {
                foreach (var pair in map)
                    if (pair.Key.Length > 0 && pair.Value.Length > 0)
                        Names[pair.Key] = pair.Value;
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static void SaveDisk()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            Dictionary<string, string> copy;
            lock (Gate)
                copy = new Dictionary<string, string>(Names, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(copy));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }
}
