using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace BluberryJam;

public sealed class EventSubClient : IAsyncDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly object _gate = new();
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _run;
    private string _sessionId = "";
    private readonly ConcurrentDictionary<string, (string Url, string Title)> _badges = new(StringComparer.OrdinalIgnoreCase);

    public event Action<ChatMessage>? Message;
    public event Action<string>? Status;

    public async Task StartAsync(IrcCredential cred, string channelLogin, CancellationToken ct)
    {
        await StopAsync();
        _run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _run.Token;

        var me = cred.UserId;
        if (me.Length == 0)
            me = await ValidateUserId(cred, token);
        var broadcaster = await UserIdFor(cred, channelLogin, token);
        if (me.Length == 0 || broadcaster.Length == 0)
            throw new InvalidOperationException("Could not resolve Twitch user ids for EventSub.");

        _ = Task.Run(() => RunLoop(cred, broadcaster, me, token), token);
    }

    private async Task RunLoop(IrcCredential cred, string broadcasterId, string userId, CancellationToken ct)
    {
        var url = "wss://eventsub.wss.twitch.tv/ws";
        var carry = false;
        while (!ct.IsCancellationRequested)
        {
            ClientWebSocket? socket = null;
            var moved = false;
            try
            {
                socket = new ClientWebSocket();
                await socket.ConnectAsync(new Uri(url), ct);
                lock (_gate)
                    _socket = socket;
                Status?.Invoke(carry ? "EventSub reconnected." : "EventSub socket open.");
                var next = await ReadLoop(cred, broadcasterId, userId, carry, ct);

                if (next.Length > 0)
                {
                    url = next;
                    carry = true;
                    moved = true;
                }
                else
                {
                    url = "wss://eventsub.wss.twitch.tv/ws";
                    carry = false;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Log(ex);
                url = "wss://eventsub.wss.twitch.tv/ws";
                carry = false;
            }
            finally
            {
                ReleaseSocket(socket);
            }

            if (ct.IsCancellationRequested)
                break;
            if (moved)
                continue;
            Status?.Invoke("EventSub dropped. Retrying in 60s.");
            try { await Task.Delay(TimeSpan.FromSeconds(60), ct); }
            catch (OperationCanceledException) { break; }

            url = "wss://eventsub.wss.twitch.tv/ws";
            carry = false;
        }
    }

    public void Stop()
    {
        try { _run?.Cancel(); } catch { /* already cancelled */ }
        ClientWebSocket? socket;
        lock (_gate)
        {
            socket = _socket;
            _socket = null;
        }
        ReleaseSocket(socket);
    }

    public Task StopAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    private void ReleaseSocket(ClientWebSocket? socket)
    {
        if (socket == null)
            return;
        lock (_gate)
        {
            if (ReferenceEquals(_socket, socket))
                _socket = null;
        }
        lock (socket)
        {
            try { socket.Dispose(); } catch { /* already closed */ }
        }
    }

    private async Task<string> ReadLoop(IrcCredential cred, string broadcasterId, string userId, bool carry, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var sb = new StringBuilder();
        var heard = DateTime.UtcNow;
        var window = TimeSpan.FromSeconds(30);
        try
        {
            while (!ct.IsCancellationRequested && _socket != null && _socket.State == WebSocketState.Open)
            {
                if (DateTime.UtcNow - heard > window + TimeSpan.FromSeconds(5))
                {
                    Status?.Invoke("EventSub keepalive missed.");
                    return "";
                }
                sb.Clear();
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
                wait.CancelAfter(window + TimeSpan.FromSeconds(5));
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer, wait.Token);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return "";
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                }
                while (!result.EndOfMessage);

                heard = DateTime.UtcNow;
                var next = Handle(sb.ToString(), cred, broadcasterId, userId, carry, ref window);
                if (next.Length > 0)
                    return next;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Log(ex);
        }
        return "";
    }

    private string Handle(string json, IrcCredential cred, string broadcasterId, string userId, bool carry, ref TimeSpan window)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("metadata", out var meta))
                return "";
            var type = meta.TryGetProperty("message_type", out var mt) ? mt.GetString() ?? "" : "";
            if (type == "session_welcome")
            {
                var session = root.GetProperty("payload").GetProperty("session");
                _sessionId = session.GetProperty("id").GetString() ?? "";
                if (session.TryGetProperty("keepalive_timeout_seconds", out var keep) && keep.TryGetInt32(out var seconds) && seconds > 0)
                    window = TimeSpan.FromSeconds(seconds);
                Status?.Invoke("EventSub session ready.");
                if (!carry)
                    _ = SubscribeAsync(cred, broadcasterId, userId, _sessionId);
                return "";
            }
            if (type == "session_reconnect")
            {
                var url = root.GetProperty("payload").GetProperty("session").GetProperty("reconnect_url").GetString() ?? "";
                Status?.Invoke("EventSub moving servers.");
                return url;
            }
            if (type == "session_keepalive")
                return "";
            if (type != "notification")
                return "";
            if (!root.TryGetProperty("payload", out var payload) || !payload.TryGetProperty("event", out var ev))
                return "";
            var subType = meta.TryGetProperty("subscription_type", out var st) ? st.GetString() ?? "" : "";
            if (subType != "channel.chat.message")
            {
                Note(subType, ev);
                return "";
            }

            var chatter = ev.TryGetProperty("chatter_user_name", out var name) ? name.GetString() ?? "" : "";
            var chatterId = ev.TryGetProperty("chatter_user_id", out var cid) ? cid.GetString() ?? "" : "";
            var text = "";
            if (ev.TryGetProperty("message", out var message) && message.TryGetProperty("text", out var textEl))
                text = textEl.GetString() ?? "";
            if (chatter.Length == 0 || text.Length == 0)
                return "";

            var messageId = ev.TryGetProperty("message_id", out var mid) ? mid.GetString() ?? "" : "";
            var replyUser = "";
            var replyText = "";
            var parentId = "";
            if (ev.TryGetProperty("reply", out var reply) && reply.ValueKind == JsonValueKind.Object)
            {
                if (reply.TryGetProperty("parent_user_name", out var parent))
                    replyUser = parent.GetString() ?? "";
                if (reply.TryGetProperty("parent_message_body", out var body))
                    replyText = body.GetString() ?? "";
                if (reply.TryGetProperty("parent_message_id", out var parentEl))
                    parentId = parentEl.GetString() ?? "";
            }

            var color = ev.TryGetProperty("color", out var colorEl) ? colorEl.GetString() ?? "" : "";
            var bits = 0;
            if (ev.TryGetProperty("cheer", out var cheer) && cheer.ValueKind == JsonValueKind.Object
                && cheer.TryGetProperty("bits", out var bitsEl) && bitsEl.TryGetInt32(out var n))
                bits = n;
            var shared = ev.TryGetProperty("source_broadcaster_user_id", out var src)
                && src.ValueKind == JsonValueKind.String
                && (src.GetString() ?? "").Length > 0;

            var shown = bits > 0 ? text + " (" + bits + " bits)" : text;
            var msg = new ChatMessage
            {
                Platform = "twitch",
                User = chatter,
                UserId = chatterId,
                Text = shown,
                Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ReplyUser = replyUser,
                ReplyText = replyText,
                ReplyParentId = parentId,
                IrcId = messageId,
                NameColor = color,
            };
            if (shared)
            {
                var from = ev.TryGetProperty("source_broadcaster_user_name", out var sn) ? sn.GetString() ?? "" : "";
                if (from.Length > 0)
                    msg.Text = msg.Text + " · from " + from;
            }
            if (ev.TryGetProperty("message", out var messageObj)
                && messageObj.TryGetProperty("fragments", out var fragments)
                && fragments.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in fragments.EnumerateArray())
                {
                    var kind = part.TryGetProperty("type", out var k) ? k.GetString() ?? "text" : "text";
                    var partText = part.TryGetProperty("text", out var pt) ? pt.GetString() ?? "" : "";
                    if (kind == "emote" && part.TryGetProperty("emote", out var emote)
                        && emote.TryGetProperty("id", out var eid))
                    {
                        var id = eid.GetString() ?? "";
                        if (id.Length == 0)
                            continue;
                        msg.Parts.Add(new ChatPart
                        {
                            Type = "emote",
                            Content = partText,
                            Alt = partText,
                            Src = "https://static-cdn.jtvnw.net/emoticons/v2/" + id + "/default/dark/2.0"
                        });
                    }
                    else if (kind == "gif" && part.TryGetProperty("gif", out var gif)
                        && gif.ValueKind == JsonValueKind.Object)
                    {
                        var url = gif.TryGetProperty("url", out var link) ? link.GetString() ?? "" : "";
                        var title = partText.Length > 0 ? partText : "GIF";
                        if (ChatGifs.Allowed(url))
                        {
                            msg.Parts.Add(new ChatPart
                            {
                                Type = "gif",
                                Content = title,
                                Alt = title,
                                Src = url
                            });
                        }
                        else
                            msg.Parts.Add(new ChatPart { Type = "text", Content = title });
                    }
                    else if (partText.Length > 0)
                    {
                        msg.Parts.Add(new ChatPart { Type = "text", Content = partText });
                    }
                }
            }
            if (ev.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
            {
                foreach (var badge in badges.EnumerateArray())
                {
                    var set = badge.TryGetProperty("set_id", out var s) ? s.GetString() ?? "" : "";
                    var id = badge.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                    if (set.Length == 0 || id.Length == 0)
                        continue;
                    if (_badges.TryGetValue(set + "/" + id, out var pic) && pic.Url.Length > 0)
                        msg.Badges.Add(new ChatBadge { Src = pic.Url, Alt = pic.Title.Length > 0 ? pic.Title : set });
                }
            }
            Message?.Invoke(msg);
            return "";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return "";
        }
    }


    private void Note(string type, JsonElement ev)
    {
        string text = type switch
        {
            "channel.update" => UpdateText(ev),
            "stream.online" => "Stream is live.",
            "stream.offline" => "Stream is offline.",
            "channel.chat.clear" => "Chat was cleared.",
            "channel.chat_settings.update" => SettingsText(ev),
            "channel.chat.notification" => NotificationText(ev),
            "channel.chat.message_delete" => "A message was removed.",
            "channel.chat.clear_user_messages" => ClearedUserText(ev),
            _ => ""
        };
        if (text.Length == 0)
            return;
        Message?.Invoke(new ChatMessage
        {
            Platform = "twitch",
            User = "System",
            Text = text,
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ChannelRole = "system"
        });
        Status?.Invoke(text);
    }


    private static string NotificationText(JsonElement ev)
    {
        var kind = ev.TryGetProperty("notice_type", out var k) ? k.GetString() ?? "" : "";
        var who = ev.TryGetProperty("chatter_user_name", out var n) ? n.GetString() ?? "" : "";
        var text = "";
        if (ev.TryGetProperty("message", out var message) && message.TryGetProperty("text", out var textEl))
            text = textEl.GetString() ?? "";
        var line = kind switch
        {
            "sub" or "resub" => who.Length > 0 ? who + " subscribed." : "A new subscriber.",
            "sub_gift" or "community_sub_gift" or "gift_paid_upgrade" => who.Length > 0 ? who + " gifted a sub." : "A gift sub.",
            "raid" => who.Length > 0 ? who + " is raiding." : "A raid.",
            "announcement" => "Announcement.",
            _ => who.Length > 0 ? who + " — " + (kind.Length > 0 ? kind : "notice") : ""
        };
        if (text.Length > 0 && line.Length > 0)
            return line + " " + text;
        return line.Length > 0 ? line : text;
    }

    private static string ClearedUserText(JsonElement ev)
    {
        var who = ev.TryGetProperty("target_user_name", out var n) ? n.GetString() ?? "" : "";
        return who.Length > 0 ? who + "'s messages were cleared." : "A user's messages were cleared.";
    }

    private static string UpdateText(JsonElement ev)
    {
        var title = ev.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        var category = ev.TryGetProperty("category_name", out var c) ? c.GetString() ?? "" : "";
        if (title.Length == 0 && category.Length == 0)
            return "";
        if (category.Length == 0)
            return "Title is now: " + title;
        if (title.Length == 0)
            return "Category is now: " + category;
        return "Title is now: " + title + " · " + category;
    }

    private static string SettingsText(JsonElement ev)
    {
        var bits = new List<string>();
        if (ev.TryGetProperty("slow_mode", out var slow) && slow.ValueKind == JsonValueKind.True)
            bits.Add("slow mode");
        if (ev.TryGetProperty("follower_mode", out var follow) && follow.ValueKind == JsonValueKind.True)
            bits.Add("followers only");
        if (ev.TryGetProperty("subscriber_mode", out var sub) && sub.ValueKind == JsonValueKind.True)
            bits.Add("subscribers only");
        if (ev.TryGetProperty("emote_mode", out var emote) && emote.ValueKind == JsonValueKind.True)
            bits.Add("emote only");
        return bits.Count == 0 ? "Chat settings changed." : "Chat settings: " + string.Join(", ", bits) + ".";
    }

    private async Task SubscribeAsync(IrcCredential cred, string broadcasterId, string userId, string sessionId)
    {
        try
        {
            var chat = new { broadcaster_user_id = broadcasterId, user_id = userId };
            var channel = new { broadcaster_user_id = broadcasterId };
            await LoadBadgesAsync(cred, broadcasterId);
            var ok = true;
            ok &= await SubscribeOne(cred, sessionId, "channel.chat.message", "1", chat);
            ok &= await SubscribeOne(cred, sessionId, "channel.update", "2", channel);
            ok &= await SubscribeOne(cred, sessionId, "stream.online", "1", channel);
            ok &= await SubscribeOne(cred, sessionId, "stream.offline", "1", channel);
            ok &= await SubscribeOne(cred, sessionId, "channel.chat.clear", "1", chat);
            ok &= await SubscribeOne(cred, sessionId, "channel.chat_settings.update", "1", chat);
            ok &= await SubscribeOne(cred, sessionId, "channel.chat.notification", "1", chat);
            ok &= await SubscribeOne(cred, sessionId, "channel.chat.message_delete", "1", chat);
            ok &= await SubscribeOne(cred, sessionId, "channel.chat.clear_user_messages", "1", chat);
            Status?.Invoke(ok ? "EventSub listening. Title, live, chat notices, and removals too." : "EventSub listening. Some extras failed.");
            await EmoteCache.LoadAsync(cred, broadcasterId);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            Status?.Invoke("EventSub subscribe failed.");
        }
    }


    private static async Task<bool> SubscribeOne(IrcCredential cred, string sessionId, string type, string version, object condition)
    {
        var body = JsonSerializer.Serialize(new
        {
            type,
            version,
            condition,
            transport = new { method = "websocket", session_id = sessionId }
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.twitch.tv/helix/eventsub/subscriptions");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
        req.Headers.Add("Client-Id", cred.ClientId);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await Http.SendAsync(req);
        if (resp.IsSuccessStatusCode)
            return true;
        Logger.Log("EventSub " + type + " failed: " + await resp.Content.ReadAsStringAsync());
        return false;
    }

    public static async Task<string?> SendChatAsync(IrcCredential? cred, string channelLogin, string message, string? replyId)
    {
        if (cred == null || cred.AccessToken.Length == 0 || cred.ClientId.Length == 0)
            return "EventSub is not connected. Open Setup and click Connect.";
        if (cred.Scopes.Count == 0 || !cred.Scopes.Contains("user:write:chat"))
            return "Click Connect in Setup so BluberryJam can send. Twitch needs permission to write chat.";
        var text = (message ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0)
            return "Type a message first.";
        if (text.Length > 500)
            text = text[..500];
        var channel = (channelLogin ?? "").Trim().TrimStart('#');
        if (channel.Length == 0)
            return "Check a Twitch channel in Setup.";

        var me = cred.UserId;
        if (me.Length == 0)
            me = await ValidateUserId(cred, CancellationToken.None);
        var broadcaster = await UserIdFor(cred, channel, CancellationToken.None);
        if (me.Length == 0 || broadcaster.Length == 0)
            return "BluberryJam could not find that Twitch channel.";

        var body = new Dictionary<string, string>
        {
            ["broadcaster_id"] = broadcaster,
            ["sender_id"] = me,
            ["message"] = text
        };
        var parent = (replyId ?? "").Trim();
        if (parent.Length > 0)
            body["reply_parent_message_id"] = parent;

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.twitch.tv/helix/chat/messages");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
        req.Headers.Add("Client-Id", cred.ClientId);
        req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var resp = await Http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();
        if ((int)resp.StatusCode == 401)
            return "Click Connect in Setup so BluberryJam can send. Twitch needs permission to write chat.";
        if (!resp.IsSuccessStatusCode)
        {
            Logger.Log("Helix chat " + (int)resp.StatusCode + " " + raw);
            return "Twitch did not send that line.";
        }

        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.GetArrayLength() == 0)
                return "Twitch did not send that line.";
            var row = data[0];
            if (row.TryGetProperty("is_sent", out var sent) && sent.ValueKind == JsonValueKind.True)
                return null;
            if (row.TryGetProperty("drop_reason", out var drop) && drop.ValueKind == JsonValueKind.Object
                && drop.TryGetProperty("message", out var why))
            {
                var reason = why.GetString() ?? "";
                if (reason.Length > 0)
                    return reason;
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        return "Twitch did not send that line.";
    }

    private static async Task<string> ValidateUserId(IrcCredential cred, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
        req.Headers.Authorization = new AuthenticationHeaderValue("OAuth", cred.AccessToken);
        using var resp = await Http.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
        return doc.RootElement.TryGetProperty("user_id", out var id) ? id.GetString() ?? "" : "";
    }

    private static async Task<string> UserIdFor(IrcCredential cred, string login, CancellationToken ct)
    {
        var name = login.Trim().TrimStart('#').ToLowerInvariant();
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.twitch.tv/helix/users?login=" + Uri.EscapeDataString(name));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
        req.Headers.Add("Client-Id", cred.ClientId);
        using var resp = await Http.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.GetArrayLength() == 0)
            return "";
        return data[0].TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
    }


    private async Task LoadBadgesAsync(IrcCredential cred, string broadcasterId)
    {
        await ReadBadgeList(cred, "https://api.twitch.tv/helix/chat/badges/global");
        if (broadcasterId.Length > 0)
            await ReadBadgeList(cred, "https://api.twitch.tv/helix/chat/badges?broadcaster_id=" + Uri.EscapeDataString(broadcasterId));
        Status?.Invoke("EventSub listening. Badges loaded.");
    }

    private async Task ReadBadgeList(IrcCredential cred, string url)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cred.AccessToken);
            req.Headers.Add("Client-Id", cred.ClientId);
            using var resp = await Http.SendAsync(req);
            var raw = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                return;
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                return;
            foreach (var set in data.EnumerateArray())
            {
                var setId = set.TryGetProperty("set_id", out var s) ? s.GetString() ?? "" : "";
                if (setId.Length == 0 || !set.TryGetProperty("versions", out var versions))
                    continue;
                foreach (var version in versions.EnumerateArray())
                {
                    var id = version.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                    var image = version.TryGetProperty("image_url_2x", out var img) ? img.GetString() ?? "" : "";
                    if (image.Length == 0 && version.TryGetProperty("image_url_1x", out var img1))
                        image = img1.GetString() ?? "";
                    var title = version.TryGetProperty("title", out var t) ? t.GetString() ?? "" : setId;
                    if (id.Length == 0 || image.Length == 0)
                        continue;
                    _badges[setId + "/" + id] = (image, title);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
