using System.Net.Http;
using System.Text.Json;

namespace BluberryJam;

public enum IrcChatKind
{
    Message,
    Action,
    Join,
    Part,
    Notice
}

public sealed class IrcChatLine
{
    public IrcChatKind Kind { get; init; }
    public string Login { get; init; } = "";
    public string Display { get; init; } = "";
    public string Text { get; init; } = "";
    public string Extra { get; init; } = "";
    public string Color { get; init; } = "";
    public string Badges { get; init; } = "";
    public string Emotes { get; init; } = "";
    public string Gifs { get; init; } = "";
    public string ReplyUser { get; init; } = "";
    public string ReplyText { get; init; } = "";
    public string ReplyParentId { get; init; } = "";
    public string Id { get; init; } = "";
    public string RoomId { get; init; } = "";
    public string Marks { get; init; } = "";
    public string NoticeId { get; init; } = "";
    public string NoticeNick { get; init; } = "";
    public int GiftCount { get; init; }
    public string CommunityGiftId { get; init; } = "";
    public int MassGiftCount { get; init; }
    public string Recipient { get; init; } = "";
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public bool Self { get; init; }
}

public static class IrcBadges
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (string Url, string Title)> Global = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Dictionary<string, (string Url, string Title)>> Rooms = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Started = new(StringComparer.OrdinalIgnoreCase);
    private static DateTimeOffset _nextTry = DateTimeOffset.MinValue;

    public static event Action? Updated;

    public static void Start(string roomId)
    {
        Begin("global", "https://api.twitch.tv/helix/chat/badges/global", null);
        var room = (roomId ?? "").Trim();
        if (room.Length > 0)
            Begin("room-" + room, "https://api.twitch.tv/helix/chat/badges?broadcaster_id=" + Uri.EscapeDataString(room), room);
    }

    public static bool TryGet(string set, string version, string roomId, out string url, out string title)
    {
        var key = set + "/" + version;
        lock (Gate)
        {
            if (roomId.Length > 0
                && Rooms.TryGetValue(roomId, out var room)
                && room.TryGetValue(key, out var own))
            {
                url = own.Url;
                title = own.Title;
                return true;
            }

            if (Global.TryGetValue(key, out var shared))
            {
                url = shared.Url;
                title = shared.Title;
                return true;
            }
        }

        url = "";
        title = "";
        return false;
    }

    private static void Begin(string key, string address, string? room)
    {
        lock (Gate)
        {
            if (!Started.Add(key))
                return;
            if (DateTimeOffset.UtcNow < _nextTry)
            {
                Started.Remove(key);
                return;
            }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var cred = IrcAuth.Ready() ?? throw new IrcNeedLoginException("Click Connect to fetch a token.");
                cred = await IrcAuth.EnsureClientAsync(cred, CancellationToken.None);
                if (cred.ClientId.Length == 0 || cred.AccessToken.Length == 0)
                    throw new IrcNeedLoginException("Click Connect to fetch a token.");
                var found = await Load(address, cred);
                if (found.Count == 0)
                    throw new InvalidOperationException("Twitch returned an empty badge list.");
                lock (Gate)
                {
                    if (room == null)
                    {
                        foreach (var pair in found)
                            Global[pair.Key] = pair.Value;
                    }
                    else
                        Rooms[room] = found;
                    _nextTry = DateTimeOffset.MinValue;
                }

                Updated?.Invoke();
            }
            catch (Exception ex)
            {
                Logger.Log("IRC badges " + ex.Message);
                lock (Gate)
                {
                    Started.Remove(key);
                    _nextTry = DateTimeOffset.UtcNow.AddSeconds(30);
                }
            }
        });
    }

    private static async Task<Dictionary<string, (string Url, string Title)>> Load(string address, IrcCredential cred)
    {
        var found = new Dictionary<string, (string Url, string Title)>(StringComparer.OrdinalIgnoreCase);
        var url = address;
        for (var page = 0; page < 6 && url.Length > 0; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Client-Id", cred.ClientId);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + cred.AccessToken);
            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Twitch badge list returned " + (int)response.StatusCode + ".");
            var cursor = Read(body, found);
            if (cursor.Length == 0)
                break;
            url = address + (address.Contains('?') ? "&" : "?") + "after=" + Uri.EscapeDataString(cursor);
        }

        return found;
    }

    private static string Read(string json, Dictionary<string, (string Url, string Title)> found)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("data", out var sets) && sets.ValueKind == JsonValueKind.Array)
        {
            foreach (var set in sets.EnumerateArray())
            {
                var setId = Text(set, "set_id");
                if (setId.Length == 0 || !set.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var version in versions.EnumerateArray())
                {
                    var id = Text(version, "id");
                    var image = Text(version, "image_url_2x");
                    if (image.Length == 0)
                        image = Text(version, "image_url_1x");
                    if (id.Length == 0 || image.Length == 0)
                        continue;
                    var title = Text(version, "title");
                    if (title.Length == 0)
                        title = Text(version, "description");
                    if (title.Length == 0)
                        title = setId + "/" + id;
                    found[setId + "/" + id] = (image, title);
                }
            }
        }

        if (!doc.RootElement.TryGetProperty("pagination", out var page) || page.ValueKind != JsonValueKind.Object)
            return "";
        return Text(page, "cursor");
    }

    private static string Text(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return "";
        return value.GetString() ?? "";
    }
}
