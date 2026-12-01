using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace BluberryJam;

public sealed class VodChatException : Exception
{
    public VodChatException(string message) : base(message)
    {
    }
}

public sealed class VodChatResult
{
    public string Id { get; init; } = "";
    public string Stem { get; init; } = "";
    public List<ChatMessage> Messages { get; init; } = new();
}

public static class VodChat
{
    private const string CommentHash = "b70a3591ff0f4e0313d126c6a1502d79a1c02baebb288227c582044aa76adf6a";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BluberryJam/1.0");
        return client;
    }

    public static bool TryParseTime(string text, out double seconds)
    {
        seconds = 0;
        var value = (text ?? "").Trim().ToLowerInvariant();
        if (value.Length == 0)
            return false;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain) && plain >= 0)
        {
            seconds = plain;
            return true;
        }

        var clock = value.Split(':');
        if (clock.Length is 2 or 3 && clock.All(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            var parts = clock.Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray();
            if (parts.Any(part => part < 0))
                return false;
            seconds = clock.Length == 2
                ? parts[0] * 60 + parts[1]
                : parts[0] * 3600 + parts[1] * 60 + parts[2];
            return true;
        }

        return TryParseTwitchStamp(value, out seconds);
    }

    public static VodChatResult Fetch(string link, double? start, double? end, IProgress<string>? progress, CancellationToken cancel)
    {
        if (!TryTarget(link, out var videoId, out var clipSlug, out var linkStart))
            throw new VodChatException("Paste a Twitch VOD, highlight, or clip link.");

        progress?.Report("Fetching past Twitch chat…");
        double windowStart = start ?? linkStart ?? 0;
        double? windowEnd = end;
        string id;
        string ownerId = "";
        DateTimeOffset createdAt = DateTimeOffset.UnixEpoch;

        if (clipSlug.Length > 0)
        {
            using var clip = Post(ClipQuery(clipSlug), cancel);
            var clipNode = RequireData(clip).GetProperty("clip");
            if (clipNode.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                throw new VodChatException("That clip was not found.");
            if (!clipNode.TryGetProperty("video", out var videoNode) || videoNode.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || !videoNode.TryGetProperty("id", out var clipVideo) || string.IsNullOrWhiteSpace(clipVideo.GetString()))
                throw new VodChatException("That clip's VOD is gone.");

            videoId = clipVideo.GetString() ?? "";
            id = SafeId(clipSlug);
            var offset = Number(clipNode, "videoOffsetSeconds");
            var duration = Number(clipNode, "durationSeconds");
            if (duration <= 0)
                duration = 60;
            windowStart = offset + (start ?? linkStart ?? 0);
            windowEnd = offset + (end ?? duration);
            if (clipNode.TryGetProperty("broadcaster", out var broadcaster) && broadcaster.ValueKind == JsonValueKind.Object)
                ownerId = Text(broadcaster, "id");
            if (clipNode.TryGetProperty("createdAt", out var clipCreated) && DateTimeOffset.TryParse(clipCreated.GetString(), out var parsedClip))
                createdAt = parsedClip;
        }
        else
        {
            id = videoId;
        }

        using (var info = Post(VideoQuery(videoId), cancel))
        {
            var video = RequireData(info).GetProperty("video");
            if (video.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                throw new VodChatException("That VOD was not found.");
            if (video.TryGetProperty("owner", out var owner) && owner.ValueKind == JsonValueKind.Object)
            {
                if (ownerId.Length == 0)
                    ownerId = Text(owner, "id");
            }

            if (video.TryGetProperty("createdAt", out var created) && DateTimeOffset.TryParse(created.GetString(), out var parsed))
                createdAt = parsed;
            var length = Number(video, "lengthSeconds");
            if (clipSlug.Length == 0)
            {
                if (!windowEnd.HasValue || windowEnd.Value <= 0 || (length > 0 && windowEnd.Value > length))
                    windowEnd = length > 0 ? length : null;
            }
        }

        if (windowEnd.HasValue && windowEnd.Value <= windowStart)
            throw new VodChatException("The end time is before the start.");

        var badges = LoadBadges(ownerId, cancel);
        var messages = new List<ChatMessage>();
        var cursor = "";
        var first = true;
        var misses = 0;
        double latest = windowStart - 1;

        while (!windowEnd.HasValue || latest < windowEnd.Value)
        {
            cancel.ThrowIfCancellationRequested();
            JsonDocument page;
            try
            {
                page = Post(first
                    ? CommentQuery(videoId, (int)Math.Floor(windowStart), "")
                    : CommentQuery(videoId, null, cursor), cancel);
            }
            catch (HttpRequestException) when (misses < 4)
            {
                misses++;
                Thread.Sleep(TimeSpan.FromMilliseconds(250 * misses));
                continue;
            }

            using (page)
            {
                if (!TryComments(page, out var edges, out var more))
                {
                    if (++misses > 4)
                        throw new VodChatException("Twitch did not return that chat.");
                    Thread.Sleep(TimeSpan.FromMilliseconds(250 * misses));
                    continue;
                }

                misses = 0;
                first = false;
                string nextCursor = "";
                foreach (var edge in edges.EnumerateArray())
                {
                    if (edge.TryGetProperty("cursor", out var cursorNode))
                        nextCursor = cursorNode.GetString() ?? nextCursor;
                    if (!edge.TryGetProperty("node", out var node) || node.ValueKind != JsonValueKind.Object)
                        continue;
                    if (!node.TryGetProperty("commenter", out var commenter) || commenter.ValueKind != JsonValueKind.Object)
                        continue;
                    var offset = Number(node, "contentOffsetSeconds");
                    latest = Math.Max(latest, offset);
                    if (offset < windowStart || (windowEnd.HasValue && offset >= windowEnd.Value))
                        continue;
                    var message = ToMessage(node, commenter, createdAt, offset, badges);
                    if (message != null)
                        messages.Add(message);
                }

                progress?.Report($"Past Twitch chat, {messages.Count} lines…");
                if (!more || nextCursor.Length == 0 || nextCursor == cursor)
                    break;
                cursor = nextCursor;
            }
        }

        return new VodChatResult
        {
            Id = id,
            Stem = "vod-" + id,
            Messages = messages
        };
    }

    private static ChatMessage? ToMessage(JsonElement node, JsonElement commenter, DateTimeOffset createdAt, double offset, Dictionary<string, BadgePicture> badges)
    {
        var user = Text(commenter, "displayName");
        if (user.Length == 0)
            user = Text(commenter, "login");
        if (user.Length == 0)
            return null;

        var parts = new List<ChatPart>();
        var body = new StringBuilder();
        var hasMessage = node.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object;
        if (hasMessage && message.TryGetProperty("fragments", out var fragments) && fragments.ValueKind == JsonValueKind.Array)
        {
            foreach (var fragment in fragments.EnumerateArray())
            {
                var text = Text(fragment, "text");
                if (text.Length == 0)
                    continue;
                body.Append(text);
                if (fragment.TryGetProperty("emote", out var emote) && emote.ValueKind == JsonValueKind.Object)
                {
                    var emoteId = Text(emote, "emoteID");
                    if (emoteId.Length == 0)
                        emoteId = Text(emote, "emoteId");
                    if (emoteId.Length > 0)
                    {
                        parts.Add(new ChatPart
                        {
                            Type = "emote",
                            Alt = text,
                            Src = "https://static-cdn.jtvnw.net/emoticons/v2/" + emoteId + "/default/dark/2.0"
                        });
                        continue;
                    }
                }

                parts.Add(new ChatPart { Type = "text", Content = text });
            }
        }

        var pictures = new List<ChatBadge>();
        if (hasMessage && message.TryGetProperty("userBadges", out var userBadges) && userBadges.ValueKind == JsonValueKind.Array)
        {
            foreach (var badge in userBadges.EnumerateArray())
            {
                var setId = Text(badge, "setID");
                if (setId.Length == 0)
                    setId = Text(badge, "setId");
                var version = Text(badge, "version");
                if (setId.Length == 0 || !badges.TryGetValue(setId + "\n" + version, out var picture))
                    continue;
                pictures.Add(new ChatBadge { Src = picture.Url, Alt = picture.Title });
            }
        }

        var when = createdAt == DateTimeOffset.UnixEpoch
            ? TimeSpan.FromSeconds(Math.Max(0, offset)).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
            : createdAt.AddSeconds(offset).ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        return new ChatMessage
        {
            Platform = "twitch",
            User = user,
            Text = body.ToString(),
            Time = when,
            Parts = parts,
            Badges = pictures
        };
    }

    private static Dictionary<string, BadgePicture> LoadBadges(string ownerId, CancellationToken cancel)
    {
        var map = new Dictionary<string, BadgePicture>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var global = Post("{\"query\":\"query{badges{imageURL(size:DOUBLE),title,setID,version}}\",\"variables\":{}}", cancel);
            ReadBadges(RequireData(global), "badges", map);
            if (ownerId.Length > 0 && ownerId.All(char.IsDigit))
            {
                using var channel = Post("{\"query\":\"query{user(id:" + ownerId + "){broadcastBadges{imageURL(size:DOUBLE),title,setID,version}}}\",\"variables\":{}}", cancel);
                if (RequireData(channel).TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object)
                    ReadBadges(user, "broadcastBadges", map);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Log(ex);
        }

        return map;
    }

    private static void ReadBadges(JsonElement parent, string property, Dictionary<string, BadgePicture> map)
    {
        if (!parent.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array)
            return;
        foreach (var badge in list.EnumerateArray())
        {
            var setId = Text(badge, "setID");
            var version = Text(badge, "version");
            var url = Text(badge, "imageURL");
            if (setId.Length == 0 || url.Length == 0)
                continue;
            var title = Text(badge, "title");
            if (title.Length == 0)
                title = setId;
            map[setId + "\n" + version] = new BadgePicture(url, title);
        }
    }

    private static bool TryComments(JsonDocument page, out JsonElement edges, out bool more)
    {
        edges = default;
        more = false;
        if (!page.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            return false;
        if (!data.TryGetProperty("video", out var video) || video.ValueKind != JsonValueKind.Object)
            return false;
        if (!video.TryGetProperty("comments", out var comments) || comments.ValueKind != JsonValueKind.Object)
            return false;
        if (!comments.TryGetProperty("edges", out edges) || edges.ValueKind != JsonValueKind.Array)
            return false;
        more = comments.TryGetProperty("pageInfo", out var pageInfo)
            && pageInfo.ValueKind == JsonValueKind.Object
            && pageInfo.TryGetProperty("hasNextPage", out var hasNext)
            && hasNext.ValueKind == JsonValueKind.True;
        return true;
    }

    private static JsonElement RequireData(JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            throw new VodChatException("Twitch did not return that chat.");
        return data;
    }

    private static JsonDocument Post(string json, CancellationToken cancel)
    {
        using var body = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = Http.PostAsync("https://gql.twitch.tv/gql", body, cancel).GetAwaiter().GetResult();
        var text = response.Content.ReadAsStringAsync(cancel).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode || string.IsNullOrWhiteSpace(text))
            throw new VodChatException("Twitch did not return that chat.");
        return JsonDocument.Parse(text);
    }

    private static string CommentQuery(string videoId, int? offset, string cursor)
    {
        var variables = offset.HasValue
            ? "{\"videoID\":" + JsonSerializer.Serialize(videoId) + ",\"contentOffsetSeconds\":" + offset.Value.ToString(CultureInfo.InvariantCulture) + "}"
            : "{\"videoID\":" + JsonSerializer.Serialize(videoId) + ",\"cursor\":" + JsonSerializer.Serialize(cursor) + "}";
        return "{\"operationName\":\"VideoCommentsByOffsetOrCursor\",\"variables\":" + variables
            + ",\"extensions\":{\"persistedQuery\":{\"version\":1,\"sha256Hash\":\"" + CommentHash + "\"}}}";
    }

    private static string VideoQuery(string videoId)
    {
        return "{\"query\":\"query{video(id:\\\"" + videoId + "\\\"){createdAt,lengthSeconds,owner{id,displayName,login}}}\",\"variables\":{}}";
    }

    private static string ClipQuery(string slug)
    {
        return "{\"query\":\"query{clip(slug:\\\"" + slug + "\\\"){createdAt,durationSeconds,videoOffsetSeconds,broadcaster{id},video{id}}}\",\"variables\":{}}";
    }

    private static bool TryTarget(string link, out string videoId, out string clipSlug, out double? linkStart)
    {
        videoId = "";
        clipSlug = "";
        linkStart = null;
        var text = (link ?? "").Trim();
        if (text.Length == 0)
            return false;
        if (text.All(char.IsDigit) && text.Length >= 6)
        {
            videoId = text;
            return true;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            if (IsSlug(text))
            {
                clipSlug = text;
                return true;
            }

            return false;
        }

        if (TryQueryTime(uri.Query, out var stamp))
            linkStart = stamp;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Equals("videos", StringComparison.OrdinalIgnoreCase) && i + 1 < parts.Length)
            {
                var id = Digits(parts[i + 1]);
                if (id.Length >= 6)
                {
                    videoId = id;
                    return true;
                }
            }

            if (parts[i].Equals("clip", StringComparison.OrdinalIgnoreCase) && i + 1 < parts.Length && IsSlug(parts[i + 1]))
            {
                clipSlug = parts[i + 1];
                return true;
            }
        }

        if (uri.Host.Contains("clips.twitch.tv", StringComparison.OrdinalIgnoreCase) && parts.Length > 0 && IsSlug(parts[0]))
        {
            clipSlug = parts[0];
            return true;
        }

        return false;
    }

    private static bool TryQueryTime(string query, out double seconds)
    {
        seconds = 0;
        var text = query.TrimStart('?');
        foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = pair.Split('=', 2);
            if (split.Length == 2 && split[0].Equals("t", StringComparison.OrdinalIgnoreCase)
                && TryParseTime(Uri.UnescapeDataString(split[1]), out seconds))
                return true;
        }

        return false;
    }

    private static bool TryParseTwitchStamp(string value, out double seconds)
    {
        seconds = 0;
        var total = 0d;
        var number = new StringBuilder();
        var saw = false;
        foreach (var ch in value)
        {
            if (char.IsDigit(ch))
            {
                number.Append(ch);
                continue;
            }

            if (number.Length == 0 || !int.TryParse(number.ToString(), out var count))
                return false;
            var scale = ch switch
            {
                'h' => 3600,
                'm' => 60,
                's' => 1,
                _ => 0
            };
            if (scale == 0)
                return false;
            total += count * scale;
            number.Clear();
            saw = true;
        }

        if (!saw || number.Length > 0)
            return false;
        seconds = total;
        return true;
    }

    private static string Digits(string text)
    {
        var end = 0;
        while (end < text.Length && char.IsDigit(text[end]))
            end++;
        return end == 0 ? "" : text[..end];
    }

    private static bool IsSlug(string text)
    {
        if (text.Length < 3 || text.Any(char.IsWhiteSpace))
            return false;
        return text.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_');
    }

    private static string SafeId(string text)
    {
        var cleaned = new string(text.Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        if (cleaned.Length == 0)
            cleaned = "clip";
        return cleaned.Length > 80 ? cleaned[..80] : cleaned;
    }

    private static string Text(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
            return "";
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    }

    private static double Number(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
            return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return number;
        return 0;
    }

    private readonly record struct BadgePicture(string Url, string Title);
}
