using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace BluberryJam;

public enum IrcLink
{
    Off,
    Login,
    Connecting,
    On
}

public sealed class IrcMonitor
{
    private readonly IrcLog _log = new();
    private readonly IrcRoom _room = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _task;
    private TcpClient? _tcp;
    private string _login = "";
    private int _namesSettled;
    private int _nicksQueued;
    private int _rosterDirty;
    private HashSet<string>? _listed;
    private volatile HashSet<string>? _namesNow;
    private SslStream? _ssl;
    private SemaphoreSlim? _sendGate;
    private volatile bool _ready;
    private volatile bool _canSend = true;
    private volatile IReadOnlyList<string> _myBadges = Array.Empty<string>();
    private string _myShown = "";
    private string _myColor = "";
    private string _myBadgeTag = "";
    private string _roomId = "";
    private readonly Queue<DateTime> _sent = new();
    private volatile bool _inSession;
    private long _sessionTicks;

    public event Action<IrcChatLine>? Chat;
    public event Action<IrcChatLine>? ChatRetract;
    public event Action<string>? Line;
    public event Action? Nicks;
    public event Action? NamesList;
    public event Action<IrcLink, string>? Status;
    public event Action<string>? Notice;
    public event Action<string>? RoomState;

    public const int MessageLimit = 500;

    public string Channel { get; private set; } = "";

    public bool InSession => _inSession;

    public DateTime SessionStart => new(Interlocked.Read(ref _sessionTicks), DateTimeKind.Local);

    public string Account => _login;

    public IrcMonitor()
    {
        _log.Line += text => Line?.Invoke(text);
    }

    public void Start(string channel, string clientId)
    {
        Stop();
        Channel = channel;
        var cts = new CancellationTokenSource();
        lock (_gate)
            _cts = cts;
        _task = Task.Run(() => RunAsync(channel, clientId, cts.Token));
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        TcpClient? tcp;
        Task? task;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            tcp = _tcp;
            task = _task;
        }

        try { cts?.Cancel(); } catch { /* already cancelled */ }
        try { tcp?.Dispose(); } catch { /* the socket is already closed */ }
        try { task?.Wait(TimeSpan.FromSeconds(2)); } catch { /* the read loop is closing */ }
    }

    public List<IrcNickLine> NickLines(bool pictures) => _room.Lines(Channel, _roomId, pictures);

    public bool TryNickPictures(string name, out List<IrcNickPicture> pictures) =>
        _room.TryNickPictures(name, _roomId, out pictures);

    public IReadOnlyList<string> MentionNames() => _room.MentionNames();

    // True when this connection has finished NAMES. listed is true when that list contains a matching nick.
    public bool TryNames(Func<string, bool> match, out bool listed)
    {
        listed = false;
        var names = _namesNow;
        if (names == null)
            return false;
        foreach (var name in names)
        {
            if (name.Length > 0 && match(name))
            {
                listed = true;
                break;
            }
        }

        return true;
    }

    private async Task RunAsync(string channel, string clientId, CancellationToken ct)
    {
        var wait = TimeSpan.FromSeconds(60);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await ConnectOnceAsync(channel, clientId, ct);
                    wait = TimeSpan.FromSeconds(60);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (IrcNeedLoginException ex)
                {
                    Status?.Invoke(IrcLink.Login, ex.Message);
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Log("IRC " + ex.Message);
                    Status?.Invoke(IrcLink.Connecting, "Reconnecting");
                    try { await Task.Delay(wait, ct); }
                    catch (OperationCanceledException) { break; }

                }
            }
        }
        finally
        {
            _log.CloseSession();
            _inSession = false;
        }
    }

    private async Task ConnectOnceAsync(string channel, string clientId, CancellationToken ct)
    {
        Status?.Invoke(IrcLink.Connecting, "Connecting");
        var cred = IrcAuth.Ready() ?? throw new IrcNeedLoginException("Click Connect to fetch a token.");
        if (cred.RefreshToken.Length > 0 && cred.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(5))
            cred = await IrcAuth.RefreshAsync(cred, ct);
        cred = await IrcAuth.WithScopesAsync(cred, ct);
        _canSend = cred.Scopes.Count == 0 || cred.Scopes.Contains("chat:edit");

        _login = cred.Login;
        _roomId = "";
        IrcBadges.Start("");
        _room.Clear();
        _listed = null;
        _namesNow = null;
        _room.Restore(IrcNickStore.Load(channel).Select(person => (person.Login, person.Name, (IReadOnlyList<string>)person.Badges)));
        TouchNicks();
        Volatile.Write(ref _namesSettled, 0);
        using var tcp = new TcpClient();
        lock (_gate)
            _tcp = tcp;
        try
        {
            await tcp.ConnectAsync("irc.chat.twitch.tv", 6697, ct);
            await using var ssl = new SslStream(tcp.GetStream(), false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "irc.chat.twitch.tv"
            }, ct);

            Interlocked.Exchange(ref _sessionTicks, DateTime.Now.Ticks);
            _log.Open(channel);
            _inSession = true;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                var send = new SemaphoreSlim(1, 1);
                lock (_gate)
                {
                    _ssl = ssl;
                    _sendGate = send;
                }

                await SendAsync(ssl, send, "CAP REQ :twitch.tv/membership twitch.tv/tags twitch.tv/commands", ct);
                await SendAsync(ssl, send, "PASS oauth:" + cred.AccessToken, ct);
                await SendAsync(ssl, send, "NICK " + cred.Login, ct);

                using var reader = new StreamReader(ssl, Encoding.UTF8, false, 1024, leaveOpen: true);
                _ = FlushLoop(linked.Token);
                _ = SettleNames(linked.Token);
                var joined = false;
                while (!ct.IsCancellationRequested)
                {
                    var raw = await reader.ReadLineAsync(ct);
                    if (raw == null)
                        throw new IOException("The IRC connection closed.");
                    if (!IrcParse.TryParse(raw, out var line))
                        continue;
                    if (line.Command.Equals("PING", StringComparison.OrdinalIgnoreCase))
                    {
                        await SendAsync(ssl, send, "PONG :" + line.Trailing, ct);
                        continue;
                    }

                    if (IsAuthFailure(line))
                        throw new IrcNeedLoginException("Twitch refused the token. Click Connect to fetch another.");
                    if (line.Command.Equals("RECONNECT", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Twitch asked for a new connection.");
                    if (line.Command == "001")
                    {
                        Status?.Invoke(IrcLink.On, "Connected");
                        if (!joined)
                        {
                            joined = true;
                            await SendAsync(ssl, send, "JOIN #" + channel, ct);
                        }

                        continue;
                    }

                    Handle(channel, line);
                }
            }
            finally
            {
                _ready = false;
                lock (_gate)
                {
                    _ssl = null;
                    _sendGate = null;
                }

                linked.Cancel();
                _log.CloseSession();
                _inSession = false;
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_tcp, tcp))
                    _tcp = null;
            }
        }
    }

    private void Handle(string channel, IrcLine line)
    {
        if (line.Command.Equals("PRIVMSG", StringComparison.OrdinalIgnoreCase))
        {
            if (!ForRoom(line.Target, channel))
                return;
            var text = line.Trailing.Replace("\r", "").Replace("\n", "");
            if (text.Length == 0)
                return;
            var listChanged = _room.Spoke(line.Nick, line.Display, line.Badges);
            var who = _room.Decorated(line.Nick);
            var isAction = IsAction(text, out var action);
            if (isAction)
                _log.Message("* <" + who + "> " + action);
            else
                _log.Message("<" + who + "> " + text);
            NoteRoom(Tag(line, "room-id"));
            Chat?.Invoke(new IrcChatLine
            {
                Kind = isAction ? IrcChatKind.Action : IrcChatKind.Message,
                Login = line.Nick,
                Display = line.Display.Trim().Length > 0 ? line.Display.Trim() : line.Nick,
                Text = isAction ? action : text,
                Color = Tag(line, "color"),
                Badges = Tag(line, "badges"),
                Emotes = Tag(line, "emotes"),
                Gifs = Tag(line, "gifs"),
                ReplyUser = Tag(line, "reply-parent-display-name"),
                ReplyText = Tag(line, "reply-parent-msg-body"),
                ReplyParentId = Tag(line, "reply-parent-msg-id"),
                Id = Tag(line, "id"),
                RoomId = Tag(line, "room-id"),
                At = Sent(line)
            });
            if (listChanged)
                NoteRoster();
            return;
        }

        if (line.Command.Equals("ROOMSTATE", StringComparison.OrdinalIgnoreCase))
        {
            if (ForRoom(line.Target, channel))
            {
                NoteRoom(Tag(line, "room-id"));
                RoomState?.Invoke(DescribeRoom(line));
            }
            return;
        }

        if (line.Command.Equals("USERNOTICE", StringComparison.OrdinalIgnoreCase))
        {
            if (!ForRoom(line.Target, channel))
                return;
            if (line.Tags.TryGetValue("system-msg", out var notice) && notice.Trim().Length > 0)
            {
                var noticeId = Tag(line, "msg-id");
                _log.Message(notice.Trim());
                Chat?.Invoke(new IrcChatLine
                {
                    Kind = IrcChatKind.Notice,
                    Login = Tag(line, "login"),
                    Display = Tag(line, "display-name"),
                    Text = notice.Trim(),
                    Extra = line.Trailing.Trim(),
                    Emotes = Tag(line, "emotes"),
                    RoomId = Tag(line, "room-id"),
                    NoticeId = noticeId,
                    NoticeNick = NoticeNick(line, noticeId),
                    GiftCount = GiftCount(line),
                    CommunityGiftId = CommunityId(line),
                    MassGiftCount = MassGiftCount(line),
                    Recipient = RecipientName(line),
                    At = Sent(line)
                });
            }

            return;
        }

        if (line.Command.Equals("JOIN", StringComparison.OrdinalIgnoreCase))
        {
            if (!ForRoom(line.Channel, channel))
                return;
            var late = Volatile.Read(ref _namesSettled) == 1;
            var listed = line.Display.Trim().Length > 0 ? line.Display.Trim() : line.Nick;
            if (_room.Arrive(line.Nick, listed, line.Badges, late))
            {
                _log.Join(listed);
                Chat?.Invoke(new IrcChatLine { Kind = IrcChatKind.Join, Login = line.Nick, Display = listed });
                NoteRoster();
            }
            else
                TouchNicks();
            return;
        }

        if (line.Command.Equals("PART", StringComparison.OrdinalIgnoreCase))
        {
            if (!ForRoom(line.Channel, channel))
                return;
            var left = _room.Leave(line.Nick, line.Display.Length > 0 ? line.Display : line.Nick);
            _log.Part(left);
            Chat?.Invoke(new IrcChatLine { Kind = IrcChatKind.Part, Login = line.Nick, Display = left });
            NoteRoster();
            return;
        }

        if (line.Command == "353")
        {
            if (!line.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                return;
            _listed ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var token in line.Trailing.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var mods = token.StartsWith('@');
                var name = token.TrimStart('@', '+', '~', '&', '%', '!');
                if (name.Length == 0)
                    continue;
                var badges = mods ? new[] { "moderator" } : Array.Empty<string>();
                _room.Arrive(name, name, badges, late: false, namesList: true);
                _listed.Add(name);
            }

            NoteRoster();
            return;
        }

        if (line.Command == "366")
        {
            Volatile.Write(ref _namesSettled, 1);
            _ready = true;
            var listed = _listed;
            if (listed != null && _room.KeepListed(listed))
                _rosterDirty = 1;
            _namesNow = listed == null
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
            _listed = null;
            NoteRoster();
            NamesList?.Invoke();
            return;
        }

        if (line.Command.Equals("NOTICE", StringComparison.OrdinalIgnoreCase))
        {
            var said = line.Trailing.Trim();
            if (said.Length > 0)
                Notice?.Invoke(said);
            return;
        }

        if (line.Command.Equals("USERSTATE", StringComparison.OrdinalIgnoreCase))
        {
            if (_login.Length == 0)
                return;
            var shown = line.Display.Trim().Length > 0 && !line.Display.Contains('.')
                ? line.Display.Trim()
                : _login;
            _ready = true;
            _myShown = shown;
            if (line.Badges.Count > 0)
                _myBadges = line.Badges.ToList();
            var badgeTag = Tag(line, "badges");
            if (badgeTag.Length > 0)
                _myBadgeTag = badgeTag;
            var colorTag = Tag(line, "color");
            if (colorTag.Length > 0)
                _myColor = colorTag;
            _room.Arrive(_login, shown, line.Badges, late: false);
            _room.Spoke(_login, shown, line.Badges);
            NoteRoster();
        }
    }

    public bool Online => _ready;

    public bool TrySelf(out string login, out string display, out string color, out string badges, out string roomId)
    {
        login = _login;
        display = _myShown.Length > 0 ? _myShown : _login;
        color = _myColor;
        badges = _myBadgeTag;
        roomId = _roomId;
        return _ready && display.Length > 0;
    }

    public (int Left, int Allowed) SendRoom()
    {
        var badges = _myBadges;
        var allowed = IrcRoom.HasBadge(badges, "broadcaster") || IrcRoom.HasBadge(badges, "moderator") ? 100 : 20;
        lock (_sent)
        {
            var now = DateTime.UtcNow;
            while (_sent.Count > 0 && (now - _sent.Peek()).TotalSeconds >= 30)
                _sent.Dequeue();
            return (Math.Max(0, allowed - _sent.Count), allowed);
        }
    }

    public async Task<string?> SayAsync(string raw, string? replyId = null, string? replyName = null)
    {
        var text = (raw ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0)
            return "Type a message first.";
        if (text.Length > MessageLimit)
            return $"Twitch allows {MessageLimit} characters in a message.";
        SslStream? ssl;
        SemaphoreSlim? gate;
        string channel;
        lock (_gate)
        {
            ssl = _ssl;
            gate = _sendGate;
            channel = Channel;
        }

        if (ssl == null || gate == null || channel.Length == 0)
            return "IRC is not connected.";
        if (!_canSend)
            return "Click Connect so Twitch lets BluberryJam send.";
        if (!_ready)
            return "Still joining #" + channel + ". Try again in a moment.";

        var badges = _myBadges;
        var allowed = IrcRoom.HasBadge(badges, "broadcaster") || IrcRoom.HasBadge(badges, "moderator") ? 100 : 20;
        lock (_sent)
        {
            var now = DateTime.UtcNow;
            while (_sent.Count > 0 && (now - _sent.Peek()).TotalSeconds >= 30)
                _sent.Dequeue();
            if (_sent.Count >= allowed)
                return $"Twitch allows {allowed} messages every 30 seconds. Wait a moment.";
            _sent.Enqueue(now);
        }

        var action = text.StartsWith("/me ", StringComparison.OrdinalIgnoreCase);
        var spoken = !text.StartsWith('/') || action;
        IrcChatLine? local = null;
        if (spoken)
        {
            var name = _myShown.Length > 0 ? _myShown : _login;
            // The room echoes this PRIVMSG. That copy is the one that is logged.
            // This line is on screen for the scroll before the write returns.
            local = new IrcChatLine
            {
                Kind = action ? IrcChatKind.Action : IrcChatKind.Message,
                Login = _login,
                Display = name,
                Text = action ? text[4..].Trim() : text,
                Color = _myColor,
                Badges = _myBadgeTag,
                ReplyUser = replyName ?? "",
                RoomId = _roomId,
                At = DateTimeOffset.Now,
                Self = true
            };
            Chat?.Invoke(local);
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var reply = (replyId ?? "").Trim();
            var command = reply.Length == 0
                ? "PRIVMSG #" + channel + " :" + text
                : "@reply-parent-msg-id=" + reply + " PRIVMSG #" + channel + " :" + text;
            await SendAsync(ssl, gate, command, timeout.Token);
        }
        catch (Exception ex)
        {
            Logger.Log("IRC send " + ex.Message);
            if (local != null)
                ChatRetract?.Invoke(local);
            return "The message did not go out. IRC is reconnecting.";
        }

        if (!spoken)
            return null;

        var shown = _myShown.Length > 0 ? _myShown : _login;
        _room.Arrive(_login, shown, badges, late: false);
        _room.Spoke(_login, shown, badges);
        NoteRoster();
        return null;
    }

    private void NoteRoom(string roomId)
    {
        if (roomId.Length == 0)
            return;
        if (!roomId.Equals(_roomId, StringComparison.Ordinal))
            _roomId = roomId;
        IrcBadges.Start(roomId);
    }

    private static string NoticeNick(IrcLine line, string noticeId)
    {
        if (noticeId is "raid" or "unraid")
        {
            var raider = Tag(line, "msg-param-displayName");
            if (raider.Length > 0)
                return raider;
        }

        if (noticeId is "anonsubgift" or "anongiftpaidupgrade")
            return "";
        var shown = Tag(line, "display-name").Trim();
        return shown.Length > 0 ? shown : Tag(line, "login");
    }

    private static string DescribeRoom(IrcLine line)
    {
        var bits = new List<string>();
        if (line.Tags.TryGetValue("slow", out var slow) && slow.Length > 0 && slow != "0")
            bits.Add("Slow " + slow + "s");
        if (line.Tags.TryGetValue("followers-only", out var followers) && followers.Length > 0 && followers != "-1")
            bits.Add(followers == "0" ? "Followers" : "Followers " + followers + "m");
        if (line.Tags.TryGetValue("emote-only", out var emotes) && emotes == "1")
            bits.Add("Emote only");
        if (line.Tags.TryGetValue("subs-only", out var subs) && subs == "1")
            bits.Add("Subs only");
        return string.Join(" · ", bits);
    }

    private static int GiftCount(IrcLine line)
    {
        if (int.TryParse(Tag(line, "msg-param-sender-count"), out var count) && count > 0)
            return count;
        var badges = Tag(line, "badges");
        foreach (var part in badges.Split(','))
        {
            var piece = part.Trim();
            const string mark = "sub-gifter/";
            if (piece.StartsWith(mark, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(piece[mark.Length..], out var tier)
                && tier > 0)
                return tier;
        }

        return 0;
    }

    private static int MassGiftCount(IrcLine line)
    {
        return int.TryParse(Tag(line, "msg-param-mass-gift-count"), out var count) && count > 0 ? count : 0;
    }

    private static string CommunityId(IrcLine line)
    {
        var id = Tag(line, "msg-param-community-gift-id").Trim();
        if (id.Length > 0)
            return id;
        return Tag(line, "msg-param-origin-id").Trim();
    }

    private static string RecipientName(IrcLine line)
    {
        var shown = Tag(line, "msg-param-recipient-display-name").Trim().TrimStart('@');
        if (shown.Length > 0)
            return shown;
        return Tag(line, "msg-param-recipient-user-name").Trim().TrimStart('@');
    }

    private static string Tag(IrcLine line, string name) =>
        line.Tags.TryGetValue(name, out var value) ? value : "";

    private static DateTimeOffset Sent(IrcLine line)
    {
        if (long.TryParse(Tag(line, "tmi-sent-ts"), out var ms))
        {
            try { return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime(); }
            catch { /* the stamp is out of range */ }
        }

        return DateTimeOffset.Now;
    }

    private async Task FlushLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(1000, ct); }
            catch (OperationCanceledException) { break; }
            _log.FlushIdle();
        }
    }

    private async Task SettleNames(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(20), ct); }
        catch (OperationCanceledException) { return; }
        Volatile.Write(ref _namesSettled, 1);
    }

    private void NoteRoster()
    {
        Interlocked.Exchange(ref _rosterDirty, 1);
        TouchNicks();
    }

    private void TouchNicks()
    {
        if (Interlocked.Exchange(ref _nicksQueued, 1) == 1)
            return;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(400); }
            catch { /* the delay cannot be cancelled here */ }
            Interlocked.Exchange(ref _nicksQueued, 0);
            if (Interlocked.Exchange(ref _rosterDirty, 0) == 1)
                IrcNickStore.Save(Channel, _room.Snapshot());
            Nicks?.Invoke();
        });
    }

    private static async Task SendAsync(SslStream ssl, SemaphoreSlim gate, string text, CancellationToken ct)
    {
        var data = Encoding.UTF8.GetBytes(text + "\r\n");
        await gate.WaitAsync(ct);
        try
        {
            await ssl.WriteAsync(data, ct);
            await ssl.FlushAsync(ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private static bool ForRoom(string target, string channel) =>
        target.Trim().TrimStart('#').Equals(channel, StringComparison.OrdinalIgnoreCase);

    private static bool IsAuthFailure(IrcLine line)
    {
        if (line.Command is "464")
            return true;
        if (!line.Command.Equals("NOTICE", StringComparison.OrdinalIgnoreCase))
            return false;
        if (line.Tags.TryGetValue("msg-id", out var id) && id.Contains("auth", StringComparison.OrdinalIgnoreCase))
            return true;
        return line.Trailing.Contains("Login authentication failed", StringComparison.OrdinalIgnoreCase)
               || line.Trailing.Contains("Improperly formatted auth", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAction(string text, out string body)
    {
        body = text;
        const string marker = "\u0001ACTION";
        if (!text.StartsWith(marker, StringComparison.Ordinal))
            return false;
        body = text[marker.Length..].Trim();
        if (body.EndsWith('\u0001'))
            body = body[..^1].Trim();
        return true;
    }
}

public readonly struct IrcLine
{
    public IrcLine(string command, string nick, string trailing, string target, string channel, IReadOnlyDictionary<string, string> tags, IReadOnlyList<string> badges, string display)
    {
        Command = command;
        Nick = nick;
        Trailing = trailing;
        Target = target;
        Channel = channel;
        Tags = tags;
        Badges = badges;
        Display = display;
    }

    public string Command { get; }
    public string Nick { get; }
    public string Trailing { get; }
    public string Target { get; }
    public string Channel { get; }
    public IReadOnlyDictionary<string, string> Tags { get; }
    public IReadOnlyList<string> Badges { get; }
    public string Display { get; }
}

public static class IrcParse
{
    private static readonly IReadOnlyDictionary<string, string> NoTags = new Dictionary<string, string>();

    public static bool TryParse(string raw, out IrcLine line)
    {
        line = default;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        try
        {
            var i = 0;
            var tags = NoTags;
            if (raw[0] == '@')
            {
                var end = raw.IndexOf(' ');
                if (end < 0)
                    return false;
                tags = ParseTags(raw[1..end]);
                i = end + 1;
            }

            var prefix = "";
            if (i < raw.Length && raw[i] == ':')
            {
                var end = raw.IndexOf(' ', i);
                if (end < 0)
                    return false;
                prefix = raw[(i + 1)..end];
                i = end + 1;
            }

            while (i < raw.Length && raw[i] == ' ')
                i++;
            var cmdEnd = raw.IndexOf(' ', i);
            string command;
            string rest;
            if (cmdEnd < 0)
            {
                command = raw[i..];
                rest = "";
            }
            else
            {
                command = raw[i..cmdEnd];
                rest = raw[(cmdEnd + 1)..];
            }

            if (command.Length == 0)
                return false;
            var parms = new List<string>();
            var trailing = "";
            if (rest.Length > 0)
            {
                if (rest[0] == ':')
                    trailing = rest[1..];
                else
                {
                    var colon = rest.IndexOf(" :", StringComparison.Ordinal);
                    var middle = colon < 0 ? rest : rest[..colon];
                    if (colon >= 0)
                        trailing = rest[(colon + 2)..];
                    foreach (var part in middle.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        parms.Add(part);
                }
            }

            var nick = prefix;
            var bang = nick.IndexOf('!');
            if (bang >= 0)
                nick = nick[..bang];
            var target = parms.Count > 0 ? parms[0] : "";
            var channel = "";
            foreach (var part in parms)
            {
                if (part.StartsWith('#'))
                {
                    channel = part.TrimStart('#');
                    break;
                }
            }

            if (channel.Length == 0 && trailing.StartsWith('#'))
                channel = trailing.TrimStart('#');
            var badges = BadgeList(tags);
            var display = tags.TryGetValue("display-name", out var shown) ? Unescape(shown) : nick;
            line = new IrcLine(command, nick, trailing, target, channel, tags, badges, display);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Dictionary<string, string> ParseTags(string raw)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var piece in raw.Split(';'))
        {
            if (piece.Length == 0)
                continue;
            var eq = piece.IndexOf('=');
            if (eq < 0)
                tags[piece] = "";
            else
                tags[piece[..eq]] = Unescape(piece[(eq + 1)..]);
        }

        return tags;
    }

    private static List<string> BadgeList(IReadOnlyDictionary<string, string> tags)
    {
        var list = new List<string>();
        if (!tags.TryGetValue("badges", out var raw) || raw.Length == 0)
            return list;
        foreach (var piece in raw.Split(','))
        {
            var token = piece.Trim();
            if (token.Length > 0)
                list.Add(token);
        }

        return list;
    }

    private static string Unescape(string value)
    {
        if (!value.Contains('\\'))
            return value;
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length)
            {
                var next = value[++i];
                sb.Append(next switch
                {
                    ':' => ';',
                    's' => ' ',
                    'r' => '\r',
                    'n' => '\n',
                    _ => next
                });
            }
            else
                sb.Append(value[i]);
        }

        return sb.ToString();
    }
}
