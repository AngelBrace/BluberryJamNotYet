using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BluberryJam;

// Asks YouTube for live chat the same way the popout does: one continuation,
// then the next, waiting the timeout YouTube sends. No video player.
public sealed class YouTubeLive : IDisposable
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Regex ApiKeyPattern = new("\"INNERTUBE_API_KEY\":\"([A-Za-z0-9_-]+)\"", RegexOptions.Compiled);
    private static readonly Regex WatchIdPattern = new(@"[?&]v=([A-Za-z0-9_-]{11})", RegexOptions.Compiled);

    private readonly object _gate = new();
    private CancellationTokenSource? _cancel;
    private string _target = "";
    private string _reported = "";

    public void Start(
        string target,
        Func<CancellationToken, Task<string>> cookies,
        Action<ChatMessage> line,
        Action<string> status,
        Action<string> video)
    {
        CancellationTokenSource cancel;
        lock (_gate)
        {
            _cancel?.Cancel();
            _cancel?.Dispose();
            cancel = new CancellationTokenSource();
            _cancel = cancel;
            _target = target ?? "";
            _reported = "";
        }

        _ = Task.Run(() => RunAsync(cancel.Token, cookies, line, status, video));
    }

    public void Stop()
    {
        lock (_gate)
        {
            _cancel?.Cancel();
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? cancel;
        lock (_gate)
        {
            cancel = _cancel;
            _cancel = null;
        }

        cancel?.Cancel();
        cancel?.Dispose();
    }

    private async Task RunAsync(
        CancellationToken cancel,
        Func<CancellationToken, Task<string>> cookies,
        Action<ChatMessage> line,
        Action<string> status,
        Action<string> video)
    {
        while (!cancel.IsCancellationRequested)
        {
            var restart = false;
            try
            {
                var header = await cookies(cancel);
                var id = await ResolveVideoAsync(Target(), header, cancel);
                if (id == null)
                {
                    Say(status, "YouTube chat is offline.");
                    await Task.Delay(TimeSpan.FromMinutes(3), cancel);
                    continue;
                }

                video(id);
                var page = await FetchPopoutAsync(id, header, cancel);
                if (page.Unavailable != null)
                {
                    Say(status, page.Unavailable);
                    await Task.Delay(TimeSpan.FromMinutes(3), cancel);
                    continue;
                }

                if (page.Key == null || page.Context == null || page.Continuation == null)
                {
                    Say(status, "YouTube chat is offline.");
                    await Task.Delay(TimeSpan.FromMinutes(3), cancel);
                    continue;
                }

                Say(status, "YouTube chat is listening.");
                var token = page.Continuation;
                var since = DateTime.UtcNow;
                while (!cancel.IsCancellationRequested)
                {
                    var batch = await PollAsync(id, page.Key, page.Context, token, header, cancel);
                    if (batch.Unavailable != null)
                    {
                        Say(status, batch.Unavailable);
                        break;
                    }

                    if (batch.Continuation == null)
                    {
                        Say(status, "YouTube chat is offline.");
                        break;
                    }

                    foreach (var msg in batch.Lines)
                        line(msg);
                    token = batch.Continuation;
                    var wait = Math.Clamp(batch.TimeoutMs, 1000, 30000);
                    await Task.Delay(wait, cancel);
                    if (DateTime.UtcNow - since < TimeSpan.FromMinutes(3))
                        continue;
                    since = DateTime.UtcNow;
                    header = await cookies(cancel);
                    var again = await ResolveVideoAsync(Target(), header, cancel);
                    if (again != null && !again.Equals(id, StringComparison.Ordinal))
                    {
                        restart = true;
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Logger.Log("YouTube chat " + ex.Message);
                Say(status, "YouTube chat is offline.");
            }

            if (cancel.IsCancellationRequested)
                return;
            if (restart)
                continue;
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(3), cancel);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private string Target()
    {
        lock (_gate)
            return _target;
    }

    private void Say(Action<string> status, string text)
    {
        lock (_gate)
        {
            if (_reported == text)
                return;
            _reported = text;
        }

        status(text);
    }

    private static async Task<string?> ResolveVideoAsync(string target, string cookies, CancellationToken cancel)
    {
        if (TryVideoId(target, out var ready))
            return ready;
        var live = ChannelLiveUrl(target);
        if (live == null)
            return null;
        using var response = await SendAsync(HttpMethod.Get, live, cookies, null, cancel);
        var final = response.RequestMessage?.RequestUri?.AbsoluteUri ?? "";
        if (TryVideoId(final, out ready))
            return ready;
        var html = await response.Content.ReadAsStringAsync(cancel);
        var found = WatchIdPattern.Match(html);
        return found.Success ? found.Groups[1].Value : null;
    }

    private static async Task<Popout> FetchPopoutAsync(string videoId, string cookies, CancellationToken cancel)
    {
        var url = "https://www.youtube.com/live_chat?is_popout=1&v=" + Uri.EscapeDataString(videoId);
        using var response = await SendAsync(HttpMethod.Get, url, cookies, null, cancel);
        var html = await response.Content.ReadAsStringAsync(cancel);
        var key = ApiKeyPattern.Match(html);
        var context = JsonAfter(html, "\"INNERTUBE_CONTEXT\":");
        var initial = JsonAfterAny(html, "ytInitialData = ", "ytInitialData=", "ytInitialData\"] = ", "ytInitialData\"]=", "ytInitialData'] = ");
        string? continuation = null;
        string? unavailable = null;
        if (initial != null)
        {
            try
            {
                using var doc = JsonDocument.Parse(initial);
                continuation = FindLiveContinuation(doc.RootElement);
                if (continuation == null)
                    unavailable = FindUnavailable(doc.RootElement);
            }
            catch (Exception ex)
            {
                Logger.Log("YouTube chat page " + ex.Message);
            }
        }

        return new Popout(
            key.Success ? key.Groups[1].Value : null,
            context,
            continuation,
            unavailable);
    }

    private static async Task<Batch> PollAsync(string videoId, string key, string context, string continuation, string cookies, CancellationToken cancel)
    {
        var url = "https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?key=" + Uri.EscapeDataString(key);
        var body = new JsonObject
        {
            ["context"] = JsonNode.Parse(context),
            ["continuation"] = continuation
        };
        using var response = await SendAsync(HttpMethod.Post, url, cookies, body.ToJsonString(), cancel, videoId);
        var json = await response.Content.ReadAsStringAsync(cancel);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var unavailable = FindUnavailable(root);
        var live = FindObject(root, "liveChatContinuation");
        if (live == null)
            return new Batch(Array.Empty<ChatMessage>(), null, 5000, unavailable);

        var lines = new List<ChatMessage>();
        if (live.Value.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
            {
                if (action.TryGetProperty("addChatItemAction", out var add)
                    && add.TryGetProperty("item", out var item))
                    AddItem(lines, item);
                else if (action.TryGetProperty("replaceChatItemAction", out var replace)
                    && replace.TryGetProperty("item", out var replaced))
                    AddItem(lines, replaced);
            }
        }

        string? next = null;
        var timeout = 5000;
        if (live.Value.TryGetProperty("continuations", out var continuations) && continuations.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in continuations.EnumerateArray())
            {
                if (!ReadContinuation(entry, out var token, out var wait))
                    continue;
                next = token;
                timeout = wait;
                break;
            }
        }

        return new Batch(lines, next, timeout, next == null ? unavailable : null);
    }

    private static void AddItem(List<ChatMessage> lines, JsonElement item)
    {
        foreach (var prop in item.EnumerateObject())
        {
            var msg = ReadRenderer(prop.Name, prop.Value);
            if (msg != null)
                lines.Add(msg);
        }
    }

    private static ChatMessage? ReadRenderer(string name, JsonElement node)
    {
        if (name == "liveChatBannerRenderer")
        {
            if (node.TryGetProperty("contents", out var contents))
            {
                foreach (var prop in contents.EnumerateObject())
                {
                    var inner = ReadRenderer(prop.Name, prop.Value);
                    if (inner != null)
                        return inner;
                }
            }

            return null;
        }

        if (name is not ("liveChatTextMessageRenderer"
            or "liveChatPaidMessageRenderer"
            or "liveChatPaidStickerRenderer"
            or "liveChatMembershipItemRenderer"
            or "liveChatViewerEngagementMessageRenderer"))
            return null;

        var user = ReadText(node, "authorName");
        if (user.Length == 0)
            return null;

        var parts = new List<ChatPart>();
        var amount = ReadText(node, "purchaseAmountText");
        if (amount.Length > 0)
            parts.Add(new ChatPart { Type = "text", Content = amount });
        if (name == "liveChatMembershipItemRenderer")
        {
            var header = ReadText(node, "headerPrimaryText");
            var sub = ReadText(node, "headerSubtext");
            var joined = ChatMessage.OneSpace(new[] { header, sub });
            if (joined.Length > 0)
                parts.Add(new ChatPart { Type = "text", Content = joined });
        }

        if (node.TryGetProperty("message", out var message))
            ReadRuns(message, parts);
        if (name == "liveChatPaidStickerRenderer" && node.TryGetProperty("sticker", out var sticker))
            AddSticker(sticker, parts);
        if (parts.Count == 0)
            return null;

        var text = ChatMessage.OneSpace(parts.Select(part =>
            string.Equals(part.Type, "emote", StringComparison.OrdinalIgnoreCase)
                ? (part.Alt.Length > 0 ? part.Alt : part.Content)
                : part.Content));
        if (text.Length == 0)
            return null;

        return new ChatMessage
        {
            Platform = "youtube",
            User = user,
            Text = text,
            Time = ReadTime(node),
            Badges = ReadBadges(node),
            Parts = parts
        };
    }

    private static void ReadRuns(JsonElement message, List<ChatPart> parts)
    {
        var simple = ReadText(message);
        if (simple.Length > 0 && !message.TryGetProperty("runs", out _))
        {
            parts.Add(new ChatPart { Type = "text", Content = simple });
            return;
        }

        if (!message.TryGetProperty("runs", out var runs) || runs.ValueKind != JsonValueKind.Array)
        {
            if (simple.Length > 0)
                parts.Add(new ChatPart { Type = "text", Content = simple });
            return;
        }

        foreach (var run in runs.EnumerateArray())
        {
            if (run.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                var value = text.GetString() ?? "";
                if (value.Length > 0)
                    parts.Add(new ChatPart { Type = "text", Content = value });
                continue;
            }

            if (!run.TryGetProperty("emoji", out var emoji))
                continue;
            var alt = "";
            if (emoji.TryGetProperty("shortcuts", out var shortcuts) && shortcuts.ValueKind == JsonValueKind.Array)
            {
                foreach (var shortcut in shortcuts.EnumerateArray())
                {
                    alt = shortcut.GetString() ?? "";
                    if (alt.Length > 0)
                        break;
                }
            }

            if (alt.Length == 0 && emoji.TryGetProperty("emojiId", out var emojiId))
                alt = emojiId.GetString() ?? "";
            var src = LargestThumb(emoji, "image");
            if (src.Length == 0 && alt.Length == 0)
                continue;
            parts.Add(new ChatPart { Type = "emote", Src = src, Alt = alt.Length == 0 ? "emote" : alt });
        }
    }

    private static void AddSticker(JsonElement sticker, List<ChatPart> parts)
    {
        var src = LargestThumb(sticker, "thumbnails");
        if (src.Length == 0 && sticker.TryGetProperty("thumbnails", out _))
            src = LargestUrl(sticker.GetProperty("thumbnails"));
        var alt = "sticker";
        if (sticker.TryGetProperty("accessibility", out var access)
            && access.TryGetProperty("accessibilityData", out var data)
            && data.TryGetProperty("label", out var label))
            alt = label.GetString() ?? alt;
        if (src.Length == 0)
            return;
        parts.Add(new ChatPart { Type = "emote", Src = src, Alt = alt });
    }

    private static List<ChatBadge> ReadBadges(JsonElement node)
    {
        var badges = new List<ChatBadge>();
        if (!node.TryGetProperty("authorBadges", out var list) || list.ValueKind != JsonValueKind.Array)
            return badges;
        foreach (var entry in list.EnumerateArray())
        {
            if (!entry.TryGetProperty("liveChatAuthorBadgeRenderer", out var badge))
                continue;
            var alt = badge.TryGetProperty("tooltip", out var tip) ? tip.GetString() ?? "badge" : "badge";
            var src = LargestThumb(badge, "customThumbnail");
            if (src.Length == 0)
                continue;
            badges.Add(new ChatBadge { Src = src, Alt = alt });
        }

        return badges;
    }

    private static string ReadTime(JsonElement node)
    {
        if (!node.TryGetProperty("timestampUsec", out var stamp))
            return "";
        var raw = stamp.ValueKind == JsonValueKind.String ? stamp.GetString() : stamp.ToString();
        if (!long.TryParse(raw, out var usec))
            return "";
        try
        {
            var at = DateTimeOffset.FromUnixTimeMilliseconds(usec / 1000).ToLocalTime();
            return at.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return "";
        }
    }

    private static string ReadText(JsonElement node, string property)
    {
        return node.TryGetProperty(property, out var child) ? ReadText(child) : "";
    }

    private static string ReadText(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.String)
            return node.GetString() ?? "";
        if (node.TryGetProperty("simpleText", out var simple) && simple.ValueKind == JsonValueKind.String)
            return simple.GetString() ?? "";
        if (!node.TryGetProperty("runs", out var runs) || runs.ValueKind != JsonValueKind.Array)
            return "";
        var text = new StringBuilder();
        foreach (var run in runs.EnumerateArray())
        {
            if (run.TryGetProperty("text", out var piece) && piece.ValueKind == JsonValueKind.String)
                text.Append(piece.GetString());
        }

        return text.ToString();
    }

    private static string LargestThumb(JsonElement node, string property)
    {
        if (!node.TryGetProperty(property, out var image))
            return "";
        if (image.TryGetProperty("thumbnails", out var thumbs))
            return LargestUrl(thumbs);
        return LargestUrl(image);
    }

    private static string LargestUrl(JsonElement thumbs)
    {
        if (thumbs.ValueKind != JsonValueKind.Array)
            return "";
        var best = "";
        var width = -1;
        foreach (var thumb in thumbs.EnumerateArray())
        {
            if (!thumb.TryGetProperty("url", out var urlNode))
                continue;
            var url = urlNode.GetString() ?? "";
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                continue;
            var size = thumb.TryGetProperty("width", out var wide) && wide.TryGetInt32(out var pixels) ? pixels : 0;
            if (size >= width)
            {
                width = size;
                best = url;
            }
        }

        return best;
    }

    private static bool ReadContinuation(JsonElement entry, out string token, out int timeout)
    {
        token = "";
        timeout = 5000;
        foreach (var name in new[] { "timedContinuationData", "invalidationContinuationData", "reloadContinuationData" })
        {
            if (!entry.TryGetProperty(name, out var data))
                continue;
            if (!data.TryGetProperty("continuation", out var value))
                continue;
            var text = value.GetString();
            if (string.IsNullOrEmpty(text))
                continue;
            token = text;
            if (data.TryGetProperty("timeoutMs", out var wait) && wait.TryGetInt32(out var ms) && ms > 0)
                timeout = ms;
            return true;
        }

        return false;
    }

    private static string? FindLiveContinuation(JsonElement root)
    {
        var live = FindObject(root, "liveChatRenderer");
        if (live == null)
            return null;
        if (live.Value.TryGetProperty("continuations", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in list.EnumerateArray())
            {
                if (ReadContinuation(entry, out var token, out _))
                    return token;
            }
        }

        return FindContinuationToken(live.Value);
    }

    private static string? FindContinuationToken(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (ReadContinuation(node, out var token, out _))
                return token;
            foreach (var prop in node.EnumerateObject())
            {
                var found = FindContinuationToken(prop.Value);
                if (found != null)
                    return found;
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                var found = FindContinuationToken(item);
                if (found != null)
                    return found;
            }
        }

        return null;
    }

    private static string? FindUnavailable(JsonElement root)
    {
        if (root.TryGetProperty("contents", out var contents)
            && contents.ValueKind == JsonValueKind.Object
            && contents.TryGetProperty("messageRenderer", out var message))
        {
            var text = ReadText(message, "text");
            if (text.Length > 0)
                return text;
        }

        return null;
    }

    private static JsonElement? FindObject(JsonElement node, string name)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty(name, out var direct))
                return direct;
            foreach (var prop in node.EnumerateObject())
            {
                var found = FindObject(prop.Value, name);
                if (found != null)
                    return found;
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                var found = FindObject(item, name);
                if (found != null)
                    return found;
            }
        }

        return null;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string cookies, string? json, CancellationToken cancel, string? videoId = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (!string.IsNullOrEmpty(cookies))
            request.Headers.TryAddWithoutValidation("Cookie", cookies);
        if (videoId != null)
            request.Headers.Referrer = new Uri("https://www.youtube.com/live_chat?is_popout=1&v=" + Uri.EscapeDataString(videoId));
        if (json != null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await Http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        return response;
    }

    private static string? JsonAfterAny(string html, params string[] markers)
    {
        foreach (var marker in markers)
        {
            var json = JsonAfter(html, marker);
            if (json != null)
                return json;
        }

        return null;
    }

    private static string? JsonAfter(string html, string marker)
    {
        var at = 0;
        while (at < html.Length)
        {
            var found = html.IndexOf(marker, at, StringComparison.Ordinal);
            if (found < 0)
                return null;
            var start = found + marker.Length;
            while (start < html.Length && char.IsWhiteSpace(html[start]))
                start++;
            if (start < html.Length && html[start] is '{' or '[')
            {
                var slice = SliceJson(html, start);
                if (slice != null)
                    return slice;
            }

            at = found + marker.Length;
        }

        return null;
    }

    private static string? SliceJson(string text, int start)
    {
        var open = text[start];
        var close = open == '{' ? '}' : ']';
        var depth = 0;
        var inString = false;
        var escape = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (escape)
                {
                    escape = false;
                    continue;
                }

                if (ch == '\\')
                {
                    escape = true;
                    continue;
                }

                if (ch == '"')
                    inString = false;
                continue;
            }

            if (ch == '"')
            {
                inString = true;
                continue;
            }

            if (ch == open)
                depth++;
            else if (ch == close)
            {
                depth--;
                if (depth == 0)
                    return text.Substring(start, i - start + 1);
            }
        }

        return null;
    }

    private static string? ChannelLiveUrl(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0 || TryVideoId(value, out _))
            return null;
        if (!value.Contains("://", StringComparison.Ordinal) && !value.Contains('.', StringComparison.Ordinal))
        {
            var handle = value.TrimStart('@');
            if (handle.Length == 0 || handle.Any(ch => char.IsWhiteSpace(ch) || ch == '/'))
                return null;
            return "https://www.youtube.com/@" + handle + "/live";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return null;
        if (!uri.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase)
            && !uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
            return null;
        if (TryVideoId(uri.AbsoluteUri, out _))
            return null;
        var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (seg.Length == 0)
            return null;
        string root;
        if (seg[0].StartsWith('@'))
            root = seg[0];
        else if (seg.Length >= 2 && seg[0] is "channel" or "c" or "user")
            root = seg[0] + "/" + seg[1];
        else
            return null;
        return "https://www.youtube.com/" + root + "/live";
    }

    private static bool TryVideoId(string raw, out string videoId)
    {
        videoId = "";
        var value = (raw ?? "").Trim();
        if (value.Length == 0)
            return false;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            if (value.Length == 11 && value.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'))
            {
                videoId = value;
                return true;
            }

            return false;
        }

        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in query)
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0].Equals("v", StringComparison.OrdinalIgnoreCase))
            {
                videoId = Uri.UnescapeDataString(pair[1]);
                return videoId.Length == 11;
            }
        }

        var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase) && seg.Length >= 1 && seg[0].Length == 11)
        {
            videoId = seg[0];
            return true;
        }

        if (seg.Length >= 2 && seg[1].Length == 11
            && (seg[0].Equals("live", StringComparison.OrdinalIgnoreCase) || seg[0] is "shorts" or "embed"))
        {
            videoId = seg[1];
            return true;
        }

        if (seg.Length >= 2 && seg[0].Equals("live_chat", StringComparison.OrdinalIgnoreCase))
            return false;
        return false;
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
        return client;
    }

    private readonly record struct Popout(string? Key, string? Context, string? Continuation, string? Unavailable);

    private readonly record struct Batch(IReadOnlyList<ChatMessage> Lines, string? Continuation, int TimeoutMs, string? Unavailable);
}
