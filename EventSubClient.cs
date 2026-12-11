using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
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
            if (ct.IsCancellationRequested || RemoteClosed(ex))
                return "";
            Logger.Log(ex);
        }
        return "";
    }

    private static bool RemoteClosed(Exception ex)
    {
        for (Exception? cur = ex; cur != null; cur = cur.InnerException)
        {
            if (cur is WebSocketException)
                return true;
            if (cur is SocketException socket)
            {
                if (socket.ErrorCode == 10054 || socket.SocketErrorCode == SocketError.ConnectionReset)
                    return true;
                continue;
            }
            if (cur is IOException)
                return true;
            var msg = cur.Message ?? "";
            if (msg.Contains("closed the WebSocket connection", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("forcibly closed", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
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
                if (!TryStreamer(subType, ev))
                    Note(subType, ev);
                return "";
            }

            var chatter = ev.TryGetProperty("chatter_user_name", out var name) ? name.GetString() ?? "" : "";
            var chatterLogin = ev.TryGetProperty("chatter_user_login", out var loginName) ? loginName.GetString() ?? "" : "";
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
                Login = chatterLogin,
                UserId = chatterId,
                Text = shown,
                Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ReplyUser = replyUser,
                ReplyText = replyText,
                ReplyParentId = parentId,
                IrcId = messageId,
                NameColor = color,
                Bits = bits,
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
        var notice = type == "channel.chat.notification" ? ReadNotification(ev) : default;
        string text = type switch
        {
            "channel.update" => UpdateText(ev),
            "stream.online" => "Stream is live.",
            "stream.offline" => "Stream is offline.",
            "channel.chat.clear" => "Chat was cleared.",
            "channel.chat_settings.update" => SettingsText(ev),
            "channel.chat.notification" => notice.Text,
            "channel.chat.message_delete" => "A message was removed.",
            "channel.chat.clear_user_messages" => ClearedUserText(ev),
            _ => ""
        };
        if (text.Length == 0)
            return;
        var kind = notice.Kind ?? "";
        var user = "System";
        if (type == "channel.chat.message_delete")
        {
            kind = "message_delete";
            var who = Str(ev, "target_user_name");
            if (who.Length > 0)
                user = who;
        }
        else if (type == "channel.chat.clear_user_messages")
        {
            kind = "clear_user";
            var who = Str(ev, "target_user_name");
            if (who.Length > 0)
                user = who;
        }
        else if (type == "channel.chat.clear")
            kind = "chat_clear";
        else if (NamedNotice(kind) && (notice.Who ?? "").Length > 0)
            user = notice.Who ?? "";
        Message?.Invoke(new ChatMessage
        {
            Platform = "twitch",
            User = user,
            Text = text,
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ChannelRole = "system",
            NoticeType = kind,
            NoticeNick = notice.Who ?? "",
            GiftEventTotal = notice.Total,
            CommunityGiftId = notice.CommunityId ?? "",
            Bits = notice.Bits
        });
        Status?.Invoke(text);
    }


    private static bool NamedNotice(string kind) =>
        kind is "announcement" or "shared_chat_announcement" or "raid" or "shared_chat_raid"
            or "bits_badge_tier" or "shared_chat_bits_badge_tier";

    private readonly record struct NoticeFacts(string Text, string Kind, string Who, int Total, string CommunityId, int Bits);

    private static NoticeFacts ReadNotification(JsonElement ev)
    {
        var kind = ev.TryGetProperty("notice_type", out var k) ? k.GetString() ?? "" : "";
        var who = ev.TryGetProperty("chatter_user_name", out var n) ? n.GetString() ?? "" : "";
        var text = "";
        if (ev.TryGetProperty("message", out var message) && message.TryGetProperty("text", out var textEl))
            text = textEl.GetString() ?? "";
        var total = 0;
        var communityId = "";
        var bits = 0;
        var viewers = 0;
        if (kind is "raid" or "shared_chat_raid")
        {
            var field = kind == "shared_chat_raid" ? "shared_chat_raid" : "raid";
            if (ev.TryGetProperty(field, out var raid) && raid.ValueKind == JsonValueKind.Object)
            {
                viewers = IntOf(raid, "viewer_count");
                var named = Str(raid, "user_name");
                if (named.Length > 0)
                    who = named;
            }
        }
        if (kind is "bits_badge_tier" or "shared_chat_bits_badge_tier")
        {
            var field = kind == "shared_chat_bits_badge_tier" ? "shared_chat_bits_badge_tier" : "bits_badge_tier";
            if (ev.TryGetProperty(field, out var badge) && badge.ValueKind == JsonValueKind.Object)
                bits = IntOf(badge, "tier");
        }
        if (kind is "community_sub_gift" or "shared_chat_community_sub_gift")
        {
            var field = kind == "community_sub_gift" ? "community_sub_gift" : "shared_chat_community_sub_gift";
            if (ev.TryGetProperty(field, out var gift) && gift.ValueKind == JsonValueKind.Object)
            {
                if (gift.TryGetProperty("total", out var totalEl) && totalEl.TryGetInt32(out var nSubs) && nSubs > 0)
                    total = nSubs;
                if (gift.TryGetProperty("id", out var idEl))
                    communityId = idEl.GetString() ?? "";
            }
        }

        var line = kind switch
        {
            "sub" or "shared_chat_sub" => who.Length > 0 ? who + " subscribed." : "A new subscriber.",
            "resub" or "shared_chat_resub" => who.Length > 0 ? who + " resubscribed." : "A resubscriber.",
            "sub_gift" or "shared_chat_sub_gift" => who.Length > 0 ? who + " gifted a sub." : "A gift sub.",
            "community_sub_gift" or "shared_chat_community_sub_gift" => CommunityGiftLine(who, total),
            "gift_paid_upgrade" or "shared_chat_gift_paid_upgrade" => who.Length > 0 ? who + " continued a gifted sub." : "A gifted sub continued.",
            "raid" or "shared_chat_raid" => viewers > 0
                ? viewers.ToString("N0", CultureInfo.InvariantCulture) + " viewers."
                : "Raiding.",
            "announcement" or "shared_chat_announcement" => "",
            "bits_badge_tier" or "shared_chat_bits_badge_tier" => "",
            _ => who.Length > 0 ? who + " — " + (kind.Length > 0 ? kind : "notice") : ""
        };
        if (kind is "announcement" or "shared_chat_announcement")
        {
            if (text.Length == 0)
                text = Str(ev, "system_message").Trim();
            line = text.Length > 0 ? text : "Announcement.";
            text = "";
        }
        else if (kind is "bits_badge_tier" or "shared_chat_bits_badge_tier")
        {
            line = bits > 0
                ? bits.ToString("N0", CultureInfo.InvariantCulture) + " bit badge."
                : "Bits badge.";
            if (text.Length > 0)
                line += " " + text;
            text = "";
        }
        if (text.Length > 0 && line.Length > 0)
            line += " " + text;
        else if (line.Length == 0)
            line = text;
        return new NoticeFacts(line, kind, who, total, communityId, bits);
    }

    private static string CommunityGiftLine(string who, int total)
    {
        var gift = total > 0
            ? "gifted " + total + (total == 1 ? " sub." : " subs.")
            : "gifted subs.";
        if (who.Length > 0)
            return who + " " + gift;
        return total > 0
            ? "A community gift. " + total + (total == 1 ? " sub." : " subs.")
            : "A community gift.";
    }

    private static string ClearedUserText(JsonElement ev)
    {
        return Str(ev, "target_user_name").Length > 0 ? "Messages cleared." : "A user's messages were cleared.";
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

    private bool TryStreamer(string type, JsonElement ev)
    {
        switch (type)
        {
            case "channel.channel_points_custom_reward_redemption.add":
                PostRedeem(ev, automatic: false);
                return true;
            case "channel.channel_points_automatic_reward_redemption.add":
                PostRedeem(ev, automatic: true);
                return true;
            case "channel.cheer":
                PostCheer(ev);
                return true;
            case "channel.follow":
                PostFollow(ev);
                return true;
            case "channel.poll.begin":
                PostPoll(ev, "Started", "poll_begin");
                return true;
            case "channel.poll.progress":
                PostPoll(ev, "Updated", "poll_progress");
                return true;
            case "channel.poll.end":
                PostPoll(ev, "Ended", "poll_end");
                return true;
            case "channel.prediction.begin":
                PostPrediction(ev, "Started", "prediction_begin");
                return true;
            case "channel.prediction.progress":
                PostPrediction(ev, "Updated", "prediction_progress");
                return true;
            case "channel.prediction.lock":
                PostPrediction(ev, "Locked", "prediction_lock");
                return true;
            case "channel.prediction.end":
                PostPrediction(ev, "Ended", "prediction_end");
                return true;
            case "channel.hype_train.begin":
                PostHype(ev, "Started", "hype_begin");
                return true;
            case "channel.hype_train.progress":
                PostHype(ev, "Updated", "hype_progress");
                return true;
            case "channel.hype_train.end":
                PostHype(ev, "Ended", "hype_end");
                return true;
            default:
                return false;
        }
    }

    private void PostRedeem(JsonElement ev, bool automatic)
    {
        var user = Str(ev, "user_name");
        if (user.Length == 0)
            user = Str(ev, "user_login");
        var title = "";
        var cost = 0;
        if (ev.TryGetProperty("reward", out var reward) && reward.ValueKind == JsonValueKind.Object)
        {
            title = Str(reward, "title");
            if (title.Length == 0)
                title = RewardName(Str(reward, "type"));
            cost = IntOf(reward, "cost");
        }

        if (title.Length == 0)
            title = automatic ? "Automatic reward" : "Reward";
        var input = Str(ev, "user_input").Trim();
        if (input.Length == 0 && ev.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
            input = Str(message, "text").Trim();
        var text = title + " · " + cost.ToString("N0", CultureInfo.InvariantCulture) + " points";
        if (input.Length > 0)
            text += " · " + input;
        PostEvent(user, text, "redeem");
    }

    private static string RewardName(string type) => type switch
    {
        "send_highlighted_message" => "Highlighted message",
        "single_message_bypass_sub_mode" => "Sub-only bypass",
        "random_sub_emote_unlock" => "Random sub emote",
        "chosen_sub_emote_unlock" => "Chosen sub emote",
        "chosen_modified_sub_emote_unlock" => "Modified sub emote",
        "message_effect" => "Message effect",
        "gigantify_an_emote" => "Gigantify an emote",
        "celebration" => "Celebration",
        "" => "",
        _ => type.Replace('_', ' ')
    };

    private void PostCheer(JsonElement ev)
    {
        var anon = ev.TryGetProperty("is_anonymous", out var flag) && flag.ValueKind == JsonValueKind.True;
        var user = anon ? "Anonymous" : Str(ev, "user_name");
        if (user.Length == 0)
            user = anon ? "Anonymous" : Str(ev, "user_login");
        if (user.Length == 0)
            user = "Anonymous";
        var bits = IntOf(ev, "bits");
        var message = Str(ev, "message").Trim();
        var text = bits.ToString("N0", CultureInfo.InvariantCulture) + " bits.";
        if (message.Length > 0)
            text += " " + message;
        PostEvent(user, text, "cheer", bits);
    }

    private void PostFollow(JsonElement ev)
    {
        var user = Str(ev, "user_name");
        if (user.Length == 0)
            user = Str(ev, "user_login");
        if (user.Length == 0)
            return;
        PostEvent(user, "Followed.", "follow");
    }

    private void PostPoll(JsonElement ev, string status, string kind)
    {
        var title = Str(ev, "title");
        if (title.Length == 0)
            title = "Poll";
        var text = status + ".";
        var lead = LeadingChoice(ev);
        if (lead.Length > 0)
            text += " " + lead + ".";
        PostEvent(title, text, kind);
    }

    private void PostPrediction(JsonElement ev, string status, string kind)
    {
        var title = Str(ev, "title");
        if (title.Length == 0)
            title = "Prediction";
        var text = status + ".";
        if (status == "Ended")
        {
            var winner = WinningOutcome(ev);
            if (winner.Length > 0)
                text = "Ended. Winner: " + winner + ".";
        }

        PostEvent(title, text, kind);
    }

    private void PostHype(JsonElement ev, string status, string kind)
    {
        var level = IntOf(ev, "level");
        var text = status + ".";
        if (level > 0)
            text += " Level " + level.ToString(CultureInfo.InvariantCulture) + ".";
        var progress = IntOf(ev, "progress");
        var goal = IntOf(ev, "goal");
        if (progress > 0 || goal > 0)
            text += " " + progress.ToString("N0", CultureInfo.InvariantCulture) + " of " + goal.ToString("N0", CultureInfo.InvariantCulture) + ".";
        else if (status == "Ended")
        {
            var total = IntOf(ev, "total");
            if (total > 0)
                text += " " + total.ToString("N0", CultureInfo.InvariantCulture) + ".";
        }

        PostEvent("Hype Train", text, kind);
    }

    private void PostEvent(string user, string text, string kind, int bits = 0)
    {
        if (text.Length == 0)
            return;
        Message?.Invoke(new ChatMessage
        {
            Platform = "twitch",
            User = user.Length > 0 ? user : "System",
            Text = text,
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ChannelRole = "system",
            NoticeType = kind,
            Bits = bits
        });
        if (kind is "poll_progress" or "prediction_progress" or "hype_progress")
            return;
        Status?.Invoke(text);
    }

    private static string LeadingChoice(JsonElement ev)
    {
        if (!ev.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            return "";
        var title = "";
        var best = 0;
        foreach (var choice in choices.EnumerateArray())
        {
            var votes = IntOf(choice, "votes");
            if (votes == 0)
                votes = IntOf(choice, "bits_votes") + IntOf(choice, "channel_points_votes");
            var name = Str(choice, "title");
            if (name.Length == 0 || votes <= best)
                continue;
            best = votes;
            title = name;
        }

        return title.Length == 0 ? "" : title + " " + best.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string WinningOutcome(JsonElement ev)
    {
        var win = Str(ev, "winning_outcome_id");
        if (win.Length == 0 || !ev.TryGetProperty("outcomes", out var outcomes) || outcomes.ValueKind != JsonValueKind.Array)
            return "";
        foreach (var outcome in outcomes.EnumerateArray())
        {
            if (Str(outcome, "id") == win)
                return Str(outcome, "title");
        }

        return "";
    }

    private static string Str(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var value))
            return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            _ => ""
        };
    }

    private static int IntOf(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var value))
            return 0;
        if (value.TryGetInt32(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            return number;
        return 0;
    }

    private async Task SubscribeAsync(IrcCredential cred, string broadcasterId, string userId, string sessionId)
    {
        try
        {
            var chat = new { broadcaster_user_id = broadcasterId, user_id = userId };
            var channel = new { broadcaster_user_id = broadcasterId };
            await LoadBadgesAsync(cred, broadcasterId);
            var ok = true;
            ok &= await Watch("channel.chat.message", "1", chat);
            ok &= await Watch("channel.update", "2", channel);
            ok &= await Watch("stream.online", "1", channel);
            ok &= await Watch("stream.offline", "1", channel);
            ok &= await Watch("channel.chat.clear", "1", chat);
            ok &= await Watch("channel.chat_settings.update", "1", chat);
            ok &= await Watch("channel.chat.notification", "1", chat);
            ok &= await Watch("channel.chat.message_delete", "1", chat);
            ok &= await Watch("channel.chat.clear_user_messages", "1", chat);
            Status?.Invoke(ok ? "EventSub listening. Title, live, chat notices, and removals too." : "EventSub listening. Some extras failed.");
            await EmoteCache.LoadAsync(cred, broadcasterId);
            await SubscribeStreamer(cred, sessionId, broadcasterId, userId);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            Status?.Invoke("EventSub subscribe failed.");
        }

        async Task<bool> Watch(string type, string version, object condition)
        {
            var reply = await SubscribeOne(cred, sessionId, type, version, condition);
            if (reply.Ok)
                return true;
            Logger.Log("EventSub " + type + " failed: " + reply.Body);
            return false;
        }
    }


    private readonly record struct SubReply(bool Ok, int Status, string Body);

    private async Task SubscribeStreamer(IrcCredential cred, string sessionId, string broadcasterId, string userId)
    {
        try
        {
            var channel = new { broadcaster_user_id = broadcasterId };
            var follow = new { broadcaster_user_id = broadcasterId, moderator_user_id = userId };
            var denied = false;
            var declined = false;
            var owner = broadcasterId.Length > 0 && broadcasterId == userId;
            async Task Take(string type, string version, object condition)
            {
                SubReply reply;
                try
                {
                    reply = await SubscribeOne(cred, sessionId, type, version, condition);
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                    declined = true;
                    return;
                }

                if (reply.Ok)
                    return;
                if (UnknownType(reply))
                {
                    Logger.Log("EventSub " + type + " is not offered. Skipped.");
                    return;
                }

                if (MissingAuthorization(reply))
                {
                    denied = true;
                    // The channel owner who already granted these scopes should still see a real failure.
                    if (owner && !EventSubAuth.NeedsGrant(cred))
                        Logger.Log("EventSub " + type + " failed: " + reply.Body);
                    return;
                }

                Logger.Log("EventSub " + type + " failed: " + reply.Body);
                declined = true;
            }

            await Take("channel.channel_points_custom_reward_redemption.add", "1", channel);
            await Take("channel.channel_points_automatic_reward_redemption.add", "1", channel);
            await Take("channel.cheer", "1", channel);
            await Take("channel.follow", "2", follow);
            await Take("channel.poll.begin", "1", channel);
            await Take("channel.poll.progress", "1", channel);
            await Take("channel.poll.end", "1", channel);
            await Take("channel.prediction.begin", "1", channel);
            await Take("channel.prediction.progress", "1", channel);
            await Take("channel.prediction.lock", "1", channel);
            await Take("channel.prediction.end", "1", channel);
            // Twitch documents hype trains as version 2.
            await Take("channel.hype_train.begin", "2", channel);
            await Take("channel.hype_train.progress", "2", channel);
            await Take("channel.hype_train.end", "2", channel);

            if (denied && owner && EventSubAuth.NeedsGrant(cred))
            {
                const string again = "Click EventSub again so Twitch can grant the new permissions.";
                Logger.Log(again);
                Status?.Invoke(again);
            }
            else if (denied && !owner)
            {
                const string limited = "These feeds need the channel owner or a moderator. Chat and gifts keep running.";
                Logger.Log(limited);
                Status?.Invoke(limited);
            }
            else if (denied || declined)
                Status?.Invoke("EventSub listening. Some streamer events were declined.");
            else
                Status?.Invoke("EventSub listening. Redeems, raids, bits, and the other streamer events are on.");
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            Status?.Invoke("EventSub listening. Some streamer events were declined.");
        }
    }

    private static bool MissingAuthorization(SubReply reply)
    {
        if (reply.Status != 403)
            return false;
        var body = reply.Body ?? "";
        return body.Contains("authorization", StringComparison.OrdinalIgnoreCase);
    }

    private static bool UnknownType(SubReply reply)
    {
        if (reply.Ok)
            return false;
        var body = reply.Body ?? "";
        return body.Contains("unknown", StringComparison.OrdinalIgnoreCase)
            || body.Contains("not supported", StringComparison.OrdinalIgnoreCase)
            || body.Contains("unrecognized", StringComparison.OrdinalIgnoreCase)
            || body.Contains("invalid version", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<SubReply> SubscribeOne(IrcCredential cred, string sessionId, string type, string version, object condition)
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
            return new SubReply(true, (int)resp.StatusCode, "");
        var raw = await resp.Content.ReadAsStringAsync();
        return new SubReply(false, (int)resp.StatusCode, raw);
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
