using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private const int IrcRowLimit = 1000; // same data window as MaxLiveMessages
    private readonly ObservableCollection<ChatMessage> _ircRows = new();
    private int _ircNumber;
    private int _ircWaiting;
    private readonly List<IrcChatLine> _ircLiveBatch = new();
    private readonly HashSet<string> _ircSeen = new();
    private bool _ircLiveQueued;
    private bool _ircFlushing;
    private bool _ircLiveFollow = true;
    private DispatcherTimer? _ircFillTimer;
    private DispatcherTimer? _ircFreshTimer;
    private DateTime _ircFillFloor;
    private bool _ircFreshPending;

    private static readonly string[] IrcDefaultNames =
    {
        "#FF0000", "#0000FF", "#00FF00", "#B22222", "#FF7F50", "#9ACD32", "#FF4500", "#2E8B57",
        "#DAA520", "#D2691E", "#5F9EA0", "#1E90FF", "#FF69B4", "#8A2BE2", "#00FF7F"
    };

    private void AddIrcChat(IrcChatLine line, bool live)
    {
        if (live && line.Kind is IrcChatKind.Join or IrcChatKind.Part)
            NoteOwnerIrcRoom(line);
        if (line.Kind == IrcChatKind.Join && !IrcComposer.ShowJoins)
            return;
        if (line.Kind == IrcChatKind.Part && !IrcComposer.ShowParts)
            return;
        if (IsIrcIgnored(line.Login, line.Display))
            return;

        if (live)
        {
            // Own lines show at once. Everyone else waits for the batch.
            if (line.Self || IsIrcMine(line))
            {
                PresentIrcLive(line);
                if (IsNearBottom(TwitchIrcList))
                {
                    ScrollListToEnd(TwitchIrcList);
                }
                return;
            }
            QueueIrcLive(line);
            return;
        }

        var msg = BuildIrcMessage(line);
        AppendIrcRow(msg, scroll: false);
    }

    private void QueueIrcLive(IrcChatLine line)
    {
        if (_appClosing)
        {
            PresentIrcLive(line);
            return;
        }

        if (_ircLiveBatch.Count == 0 && !_ircFlushing)
            _ircLiveFollow = IsNearBottom(TwitchIrcList);
        _ircLiveBatch.Add(line);
        if (_ircLiveQueued)
            return;
        _ircLiveQueued = true;
        Dispatcher.BeginInvoke(FlushIrcLive, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void FlushIrcLive()
    {
        _ircLiveQueued = false;
        if (_ircLiveBatch.Count == 0)
            return;

        var lines = _ircLiveBatch.ToArray();
        _ircLiveBatch.Clear();
        var follow = _ircLiveFollow;
        _ircFlushing = true;
        _liveBatch = true;
        _batchFollowLog = IsNearBottom(ChatList);
        _batchFollowUser = UserPanel.Visibility == Visibility.Visible && IsNearBottom(UserList);
        _batchFollowHighlights = IsNearBottom(HighlightFeedList);
        _batchShowLatest = false;
        try
        {
            foreach (var line in lines)
                PresentIrcLive(line);
        }
        finally
        {
            _ircFlushing = false;
            _liveBatch = false;
        }

        ShowIrcLatest();
        if (follow && _ircRows.Count > 0)
        {
            Dispatcher.BeginInvoke(() => ScrollListToEnd(TwitchIrcList), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        if (_batchFollowUser)
            ScrollListToEnd(UserList);
        if (_currentTab == "all")
        {
            if (_batchFollowLog)
                ScrollListToEnd(ChatList);
            else if (_batchShowLatest)
                LatestButton.Visibility = Visibility.Visible;
        }

        if (_batchFollowHighlights && _currentTab == "highlights" && _highlightFeed != "gifts")
            ScrollListToEnd(HighlightFeedList);
        UpdateResetButton();
        StatusText.Text = _picked != null
            ? $"{Messages.Count} messages, {_held.Count} waiting"
            : $"{Messages.Count} messages";
    }

    private void NoteOwnerIrcRoom(IrcChatLine line)
    {
        if (!_forgetMeNot || !_historyReady || _buttonsWaiting)
            return;
        if (line.Kind is not (IrcChatKind.Join or IrcChatKind.Part))
            return;
        PinForgetOwners();
        var display = (line.Display ?? "").Trim();
        var login = (line.Login ?? "").Trim();
        if (!_forgetTwitch.IsOwnerName(display) && !_forgetTwitch.IsOwnerName(login))
            return;
        var msg = BuildIrcMessage(line);
        if (string.IsNullOrWhiteSpace(msg.User))
            msg.User = display.Length > 0 ? display : login;
        if (string.IsNullOrWhiteSpace(msg.Login))
            msg.Login = login.Length > 0 ? login : display;
        NoteForgetLive(msg);
    }

    private void PresentIrcLive(IrcChatLine line)
    {
        var msg = BuildIrcMessage(line);
        if (line.Kind == IrcChatKind.Notice)
            NoteIrcNotice(msg);
        AppendIrcRow(msg, scroll: false, countAway: !_ircLiveFollow);
        if (msg.IrcMention && !msg.IrcMine && _highlightSounds)
            Highlights.PlayNotes(new[] { Highlights.NoteForColor("Green") });
    }

    private void LoadIrcChatHistory(string channel, bool reset)
    {
        if (channel.Length == 0 || !IrcExtension.Installed)
            return;
        _ircRows.Clear();
        _ircSeen.Clear();
        _ircNumber = 0;
        if (reset)
        {
            _ircWaiting = 0;
            ShowIrcLatest();
        }

        var history = IrcLog.ReadChatHistory(channel, DateTime.Now);
        if (history.Count > IrcRowLimit)
            history = history.GetRange(history.Count - IrcRowLimit, IrcRowLimit);
        foreach (var line in history)
            AddIrcChat(line, live: false);
        MergeSplashHarvest();
        FillIrcFromMessages(quiet: true);
        RenumberIrcRows();
        RestoreIrcTimerLines();
        ShowHeldTimerLines();
        _ircFreshPending = true;
        if (IsNearBottom(TwitchIrcList))
            ScrollListToEnd(TwitchIrcList);
    }

    private void MergeSplashHarvest()
    {
        if (!_harvestIrcPending)
            return;
        _harvestIrcPending = false;
        AddIrcTwins(_splashHarvest, DateTime.MinValue, DateTime.MaxValue);
        _splashHarvest.Clear();
    }

    private void StartIrcFill()
    {
        if (_ircFillTimer != null)
            return;
        _ircFillTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _ircFillTimer.Tick += (_, _) =>
        {
            _ircFillTimer.Interval = TimeSpan.FromSeconds(60);
            if (!_appClosing)
                FillIrcFromMessages(quiet: true);
        };
        _ircFillTimer.Start();
    }

    private void FillIrcSoon(int delayMs)
    {
        if (_ircFillTimer == null)
            return;
        _ircFillTimer.Stop();
        _ircFillTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _ircFillTimer.Start();
    }

    private int FillIrcFromMessages(bool quiet = false)
    {
        if (!_showIrc || !IrcExtension.Installed || _irc == null || TwitchIrcList.ItemsSource != _ircRows)
            return 0;
        if (_ircRows.Count == 0 || !LogStamp.TryRead(_ircRows[0].Time ?? "", out var oldest))
            return 0;
        var floor = oldest > _ircFillFloor ? oldest : _ircFillFloor;
        var ceiling = DateTime.Now.AddSeconds(-30);
        var followIrc = IsNearBottom(TwitchIrcList);
        var followDuo = _duoTwitchChat && IsNearBottom(DuoTwitchList);
        var added = AddIrcTwins(Messages.Where(msg => !msg.FromIrc), floor, ceiling);
        if (added == 0)
            return 0;
        RenumberIrcRows();
        if (followIrc)
            ScrollListToEnd(TwitchIrcList);
        if (followDuo)
            ScrollListToEnd(DuoTwitchList);
        RefreshIrcRowsSoon(300);
        var tell = !quiet || _currentTab is "twitch-irc" or "twitch-chat";
        if (tell)
            StatusText.Text = added == 1 ? "IRC chat filled 1 line from Messages." : $"IRC chat filled {added} lines from Messages.";
        return added;
    }

    private int AddIrcTwins(IEnumerable<ChatMessage> source, DateTime floor, DateTime ceiling)
    {
        var index = IrcTwinIndex();
        var added = 0;
        foreach (var msg in source.ToList())
        {
            if (!msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase)
                || msg.IsSystemNotice
                || string.IsNullOrWhiteSpace(msg.User)
                || !LogStamp.TryRead(msg.Time ?? "", out var at)
                || at < floor
                || at > ceiling
                || HasIrcTwin(index, msg, at))
                continue;
            var row = IrcRowFromChat(msg);
            AppendIrcRow(row, scroll: false);
            foreach (var key in IrcTwinKeys(row))
                AddTwinTime(index, key, at);
            added++;
        }

        return added;
    }

    private ChatMessage IrcRowFromChat(ChatMessage msg)
    {
        var known = KnownIrcColor(msg.User);
        var row = new ChatMessage
        {
            Platform = "twitch",
            FromIrc = true,
            Login = string.IsNullOrEmpty(msg.Login) ? (msg.User ?? "").ToLowerInvariant() : msg.Login,
            IrcMine = IsIrcMineName(msg.User ?? ""),
            User = msg.User ?? "",
            Text = msg.Text,
            Time = msg.Time,
            NameColor = known.Length > 0 ? known : msg.NameColor,
            SubYears = msg.SubYears,
            ReplyUser = msg.ReplyUser,
            ReplyText = msg.ReplyText,
            Badges = msg.Badges,
            Parts = msg.Parts,
            ChannelRole = msg.ChannelRole
        };
        ApplyLook(row);
        return row;
    }

    private Dictionary<string, List<DateTime>> IrcTwinIndex()
    {
        var index = new Dictionary<string, List<DateTime>>(StringComparer.Ordinal);
        foreach (var row in _ircRows)
        {
            if (row.ChannelRole is "irc-join" or "irc-part" || !LogStamp.TryRead(row.Time ?? "", out var at))
                continue;
            foreach (var key in IrcTwinKeys(row))
                AddTwinTime(index, key, at);
        }

        return index;
    }

    private static void AddTwinTime(Dictionary<string, List<DateTime>> index, string key, DateTime at)
    {
        if (!index.TryGetValue(key, out var times))
        {
            times = new List<DateTime>();
            index[key] = times;
        }

        times.Add(at);
    }

    private static bool HasIrcTwin(Dictionary<string, List<DateTime>> index, ChatMessage msg, DateTime at)
    {
        foreach (var key in IrcTwinKeys(msg))
        {
            if (index.TryGetValue(key, out var times) && times.Any(time => Math.Abs((time - at).TotalSeconds) <= 120))
                return true;
        }

        return false;
    }

    private static IEnumerable<string> IrcTwinKeys(ChatMessage msg)
    {
        var text = string.Concat((msg.Text ?? "").Where(c => !char.IsWhiteSpace(c)));
        var user = (msg.User ?? "").Trim().TrimStart('@').ToLowerInvariant();
        if (user.Length > 0)
            yield return user + "\u001f" + text;
        var login = (msg.Login ?? "").Trim().ToLowerInvariant();
        if (login.Length > 0 && login != user)
            yield return login + "\u001f" + text;
    }

    private void RefreshIrcRowsSoon(int delayMs = 1500)
    {
        if (_ircFreshTimer == null)
        {
            _ircFreshTimer = new DispatcherTimer();
            _ircFreshTimer.Tick += (_, _) =>
            {
                _ircFreshTimer.Stop();
                if (!_appClosing)
                    RestyleIrcNow();
            };
        }

        _ircFreshTimer.Stop();
        _ircFreshTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _ircFreshTimer.Start();
    }

    private string KnownIrcColor(string? user)
    {
        for (var i = _ircRows.Count - 1; i >= 0; i--)
        {
            var row = _ircRows[i];
            if (row.FromIrc && !string.IsNullOrEmpty(row.NameColor)
                && string.Equals(row.User, user, StringComparison.OrdinalIgnoreCase))
                return row.NameColor;
        }

        return "";
    }

    private bool IrcHasLine(ChatMessage msg)
    {
        var key = MessageKey(msg);
        foreach (var row in _ircRows)
        {
            if (MessageKey(row) == key)
                return true;
        }

        return false;
    }

    private void FollowDuoTwitch(bool scroll)
    {
        if (!_duoTwitchChat || !scroll)
            return;
        if (IsNearBottom(DuoTwitchList))
        {
            _duoWaiting = 0;
            ScrollListToEnd(DuoTwitchList);
        }
        else
            _duoWaiting++;
        DuoTwitchLatest.Content = _duoWaiting > 0 ? $"Latest ({_duoWaiting})" : "Latest";
        DuoTwitchLatest.Visibility = _duoWaiting > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NoteIrcNotice(ChatMessage msg)
    {
        if (!_forgetMeNot || !_historyReady || string.IsNullOrWhiteSpace(msg.Text))
            return;
        NoteForgetLive(new ChatMessage
        {
            Platform = "twitch",
            User = "System",
            Text = msg.Text,
            Time = msg.Time,
            ChannelRole = "system"
        });
    }

    private void AppendIrcRow(ChatMessage msg, bool scroll, bool countAway = false)
    {
        var key = !string.IsNullOrEmpty(msg.IrcId)
            ? msg.IrcId
            : (msg.Login ?? msg.User) + "\u001f" + msg.Time + "\u001f" + msg.Text;
        if (!_ircSeen.Add(key))
            return;
        if (msg.ChannelRole is not ("irc-join" or "irc-part") && InSetTime(msg))
            msg.SetListNumber(++_ircNumber);
        else
            msg.SetListNumber(0);
        _ircRows.Insert(IrcRowIndex(msg), msg);
        while (_ircRows.Count > IrcRowLimit)
        {
            var gone = _ircRows[0];
            _ircRows.RemoveAt(0);
            if (gone.TimerHome.Length > 0)
            {
                _timerLines.Remove(gone);
                _timerPlaced.Remove(gone);
            }
        }

        if (scroll && IsNearBottom(TwitchIrcList))
        {
            _ircWaiting = 0;
            ScrollListToEnd(TwitchIrcList);
        }
        else if (scroll || countAway)
            _ircWaiting++;
        if (!_liveBatch)
            ShowIrcLatest();
        FollowDuoTwitch(scroll);
    }

    private int IrcRowIndex(ChatMessage msg)
    {
        if (!LogStamp.TryRead(msg.Time ?? "", out var at))
            return _ircRows.Count;
        for (var i = _ircRows.Count - 1; i >= 0; i--)
        {
            if (!LogStamp.TryRead(_ircRows[i].Time ?? "", out var other) || other <= at)
                return i + 1;
        }

        return 0;
    }

    private void PinList(ItemsControl list)
    {
        if (!IsNearBottom(list))
            return;
        Dispatcher.BeginInvoke(() => ScrollListToEnd(list), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ShowIrcLatest()
    {
        TwitchIrcLatest.Content = _ircWaiting > 0 ? $"Latest ({_ircWaiting})" : "Latest";
        TwitchIrcLatest.Visibility = !_ircMonitor && _ircWaiting > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TwitchIrcLatest_Click(object sender, RoutedEventArgs e)
    {
        _ircWaiting = 0;
        ShowIrcLatest();
        ScrollListToEnd(TwitchIrcList);
    }

    private void TwitchIrcFind_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        CommitSearch(0);
    }

    private void RestyleIrcRows()
    {
        foreach (var msg in _ircRows)
            ApplyLook(msg);
    }

    // The IRC gear only changes rows that came from IRC.
    private void RestyleIrcEverywhere()
    {
        foreach (var msg in Messages)
            if (msg.FromIrc)
                ApplyLook(msg);
        foreach (var msg in SavedLog)
            if (msg.FromIrc)
                ApplyLook(msg);
        foreach (var msg in Copied)
            if (msg.FromIrc)
                ApplyLook(msg);
        RestyleIrcRows();
        RestylePractice();
    }

    private void SpaceIrcRows(int space)
    {
        var gap = new Thickness(6, space, 6, space);
        foreach (var msg in _ircRows)
            msg.RowGap = gap;
        foreach (var msg in PracticeRows)
            if (msg.FromIrc)
                msg.RowGap = gap;
    }

    private ChatMessage BuildIrcMessage(IrcChatLine line)
    {
        var msg = new ChatMessage
        {
            Platform = "twitch",
            FromIrc = true,
            Login = line.Login,
            IrcId = line.Id,
            IrcMine = IsIrcMine(line),
            Time = line.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        };

        switch (line.Kind)
        {
            case IrcChatKind.Join:
                msg.ChannelRole = "irc-join";
                msg.Text = line.Display + " joined";
                break;
            case IrcChatKind.Part:
                msg.ChannelRole = "irc-part";
                msg.Text = line.Display + " left";
                break;
            case IrcChatKind.Notice:
                msg.ChannelRole = "irc-notice";
                msg.Text = line.Extra.Length > 0 ? line.Text + " " + line.Extra : line.Text;
                msg.Parts.Add(new ChatPart { Type = "text", Content = line.Text + " " });
                if (line.Extra.Length > 0)
                    msg.Parts.AddRange(IrcParts(line.Extra, line.Emotes, line.Gifs));
                break;
            default:
                msg.User = line.Display.Length > 0 ? line.Display : line.Login;
                msg.NameColor = line.Color.Length > 0
                    ? line.Color
                    : DefaultIrcColor(line.Login.Length > 0 ? line.Login : line.Display);
                msg.IsAction = line.Kind == IrcChatKind.Action;
                msg.Text = line.Text;
                msg.ReplyUser = line.ReplyUser;
                msg.ReplyText = line.ReplyText;
                msg.ReplyParentId = line.ReplyParentId;
                msg.BadgeTag = line.Badges;
                msg.BadgeRoom = line.RoomId;
                msg.IrcMarks = line.Marks.Length > 0 ? line.Marks : IrcRoom.MarksForTag(line.Badges);
                msg.Badges = IrcBadgeList(line.Badges, line.RoomId);
                msg.Parts = IrcParts(line.Text, line.Emotes, line.Gifs);
                if (!msg.IrcMine)
                    msg.IrcMention = IrcMentionsMe(line.Text, line.ReplyUser);
                break;
        }

        ApplyLook(msg);
        return msg;
    }

    private static string DefaultIrcColor(string login)
    {
        var name = login ?? "";
        if (name.Length == 0)
            return IrcDefaultNames[0];
        return IrcDefaultNames[(name[0] + name[^1]) % IrcDefaultNames.Length];
    }

    private static List<ChatBadge> IrcBadgeList(string badges, string roomId)
    {
        var list = new List<ChatBadge>();
        foreach (var entry in badges.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var slash = entry.IndexOf('/');
            if (slash <= 0)
                continue;
            var set = entry[..slash];
            var version = entry[(slash + 1)..];
            if (IrcBadges.TryGet(set, version, roomId, out var url, out var title))
                list.Add(new ChatBadge { Src = url, Alt = title.Length > 0 ? title : set });
        }

        return list;
    }

    private void ApplyIrcBadgeCatalog()
    {
        foreach (var msg in _ircRows.Concat(PracticeRows))
        {
            if (!msg.FromIrc || msg.BadgeTag.Length == 0)
                continue;
            var next = IrcBadgeList(msg.BadgeTag, msg.BadgeRoom);
            if (next.Count == 0 || SameBadges(msg.Badges, next))
                continue;
            msg.Badges = next;
            ApplyLook(msg);
        }

        RefreshIrcNicks();
    }

    private static bool SameBadges(List<ChatBadge> current, List<ChatBadge> next)
    {
        if (current.Count != next.Count)
            return false;
        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(current[i].Src, next[i].Src, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static List<ChatPart> IrcParts(string text, string emoteTag, string gifTag = "")
    {
        var parts = new List<ChatPart>();
        if (text.Length == 0)
            return parts;

        var starts = new List<int>();
        for (var i = 0; i < text.Length; i++)
        {
            starts.Add(i);
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                i++;
        }

        starts.Add(text.Length);
        var points = starts.Count - 1;

        var spans = new List<(int Start, int End, string Id, string Gif)>();
        foreach (var group in emoteTag.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = group.IndexOf(':');
            if (colon <= 0)
                continue;
            var id = group[..colon];
            foreach (var range in group[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var dash = range.IndexOf('-');
                if (dash > 0
                    && int.TryParse(range[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out var first)
                    && int.TryParse(range[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var last)
                    && last >= first
                    && last < points)
                    spans.Add((first, last, id, ""));
            }
        }

        foreach (Match match in Regex.Matches(gifTag, @"(?:^|,)(\d+)-(\d+)\|([^|,]+)\|(https://.+?)(?=,\d+-\d+\||$)", RegexOptions.IgnoreCase))
        {
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var first)
                || !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var last)
                || last < first
                || last >= points)
                continue;
            var url = match.Groups[4].Value;
            if (!ChatGifs.Allowed(url))
                continue;
            spans.Add((first, last, "", url));
        }

        spans.Sort((left, right) =>
        {
            var order = left.Start.CompareTo(right.Start);
            if (order != 0)
                return order;
            return left.Gif.Length > 0 ? -1 : 1;
        });
        var cursor = 0;
        foreach (var span in spans)
        {
            var begin = starts[span.Start];
            var end = starts[span.End + 1];
            if (begin < cursor)
                continue;
            if (begin > cursor)
                AddLocalEmoteParts(parts, text[cursor..begin]);
            var name = text[begin..end];
            if (span.Gif.Length > 0)
            {
                parts.Add(new ChatPart
                {
                    Type = "gif",
                    Content = name,
                    Alt = name,
                    Src = span.Gif
                });
            }
            else
            {
                parts.Add(new ChatPart
                {
                    Type = "emote",
                    Content = name,
                    Alt = name,
                    Src = "https://static-cdn.jtvnw.net/emoticons/v2/" + Uri.EscapeDataString(span.Id) + "/default/dark/2.0"
                });
            }
            cursor = end;
        }

        if (cursor < text.Length)
            AddLocalEmoteParts(parts, text[cursor..]);
        return parts;
    }

    private static void AddLocalEmoteParts(List<ChatPart> parts, string segment)
    {
        var pending = new System.Text.StringBuilder();
        foreach (var token in Regex.Split(segment, @"(\s+)"))
        {
            if (token.Length == 0)
                continue;
            var path = char.IsWhiteSpace(token[0]) ? null : EmoteCatalog.FileFor(token);
            if (path == null)
            {
                pending.Append(token);
                continue;
            }

            if (pending.Length > 0)
            {
                AddTextOrLinks(parts, pending.ToString());
                pending.Clear();
            }

            parts.Add(new ChatPart
            {
                Type = "emote",
                Content = token,
                Alt = token,
                Src = new Uri(path).AbsoluteUri
            });
        }

        if (pending.Length > 0)
            AddTextOrLinks(parts, pending.ToString());
    }

    private static void AddTextOrLinks(List<ChatPart> parts, string text)
    {
        var at = 0;
        foreach (Match match in Regex.Matches(text, @"https?://\S+", RegexOptions.IgnoreCase))
        {
            if (match.Index > at)
                parts.Add(new ChatPart { Type = "text", Content = text[at..match.Index] });
            parts.Add(new ChatPart { Type = "link", Content = match.Value });
            at = match.Index + match.Length;
        }

        if (at < text.Length)
            parts.Add(new ChatPart { Type = "text", Content = text[at..] });
    }

    private bool IsIrcMine(IrcChatLine line)
    {
        if (line.Self)
            return true;
        return IsIrcMineName(line.Login) || IsIrcMineName(line.Display);
    }

    private bool IsIrcMineName(string name)
    {
        var text = (name ?? "").Trim().TrimStart('@');
        if (text.Length == 0)
            return false;
        var account = _irc?.Account ?? "";
        if (account.Length > 0 && text.Equals(account, StringComparison.OrdinalIgnoreCase))
            return true;
        var me = ForgetMeBox == null ? "" : ForgetMeBox.Text.Trim().TrimStart('@');
        return me.Length > 0 && text.Equals(me, StringComparison.OrdinalIgnoreCase);
    }

    private bool IrcMentionsMe(string text, string reply)
    {
        var me = ForgetMeBox == null ? "" : ForgetMeBox.Text.Trim().TrimStart('@');
        return ForgetMeNotBoard.Mentions(me, text ?? "", reply ?? "");
    }

    private bool IsIrcIgnored(string login, string display) =>
        _ircIgnored.Any(name => name.Equals(login, StringComparison.OrdinalIgnoreCase)
            || name.Equals(display, StringComparison.OrdinalIgnoreCase));

    private static Color ReadableName(Color color, bool onLight)
    {
        for (var i = 0; i < 6; i++)
        {
            var luma = (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0;
            if (!onLight && luma < 0.45)
                color = Mix(color, Colors.White, 0.25);
            else if (onLight && luma > 0.6)
                color = Mix(color, Colors.Black, 0.25);
            else
                break;
        }

        return color;
    }

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));
}
