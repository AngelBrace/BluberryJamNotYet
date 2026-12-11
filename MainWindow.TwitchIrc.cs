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
    private readonly ObservableCollection<ChatMessage> _ircRows = new();
    private int _ircNumber;
    private int _ircNumberHold;
    private bool _ircNumbering;
    private int _ircWaiting;
    private readonly List<IrcChatLine> _ircLiveBatch = new();
    private readonly HashSet<string> _ircSeen = new();
    // Lines shown the moment Enter sends. The room echo replaces each one.
    private readonly List<ChatMessage> _ircLocalEcho = new();
    private ChatMessage? _ownReveal;
    private bool _ownRevealLive;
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
            // A send joins the scroll now. Everyone else waits for the batch.
            if (line.Self)
            {
                ShowOwnSend(line);
                return;
            }
            if (IsIrcMine(line))
            {
                PresentIrcLive(line);
                if (IsNearBottom(TwitchIrcList))
                    ScrollListToEnd(TwitchIrcList);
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
        HoldIrcNumbers();
        try
        {
            foreach (var line in lines)
                PresentIrcLive(line);
        }
        finally
        {
            _ircFlushing = false;
            _liveBatch = false;
            ReleaseIrcNumbers();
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
        if (line.Kind is IrcChatKind.Message or IrcChatKind.Action)
        {
            if (line.Self)
            {
                // The room echo can land first. Do not add a second copy of it.
                if (!OwnSendAlreadyShown(msg))
                {
                    AppendIrcRow(msg, scroll: false, countAway: false);
                    RememberLocalEcho(msg);
                }
            }
            else if (TryTakeLocalEcho(msg, out var local))
                PlaceRealEcho(local, msg);
            else
                AppendIrcRow(msg, scroll: false, countAway: !_ircLiveFollow);
        }
        else
            AppendIrcRow(msg, scroll: false, countAway: !_ircLiveFollow);
        if (msg.IrcMention && !msg.IrcMine && _ircMentionSounds)
            Highlights.PlayNotes(new[] { Highlights.NoteForColor("Green") });
    }

    private void ClearIrcLocalEcho() => _ircLocalEcho.Clear();

    private void RememberLocalEcho(ChatMessage msg)
    {
        PruneLocalEchoes();
        _ircLocalEcho.Add(msg);
    }

    private void PruneLocalEchoes()
    {
        var now = DateTime.Now;
        for (var i = _ircLocalEcho.Count - 1; i >= 0; i--)
        {
            var row = _ircLocalEcho[i];
            if (!_ircRows.Contains(row)
                || (LogStamp.TryRead(row.Time, out var at) && (now - at).TotalMinutes > 2))
                _ircLocalEcho.RemoveAt(i);
        }
    }

    // The optimistic row is already on screen. Drop it and put the room copy
    // at that copy's server time, shifting every later row down. The right-hand
    // number is the list place, so the insert renumbers the rows under it.
    private void PlaceRealEcho(ChatMessage local, ChatMessage real)
    {
        var follow = ReferenceEquals(_ownReveal, local) && StillOnSend(TwitchIrcList, local);
        var index = _ircRows.IndexOf(local);
        if (index < 0)
        {
            _ircSeen.Remove(IrcSeenKey(local));
            AppendIrcRow(real, scroll: false, countAway: false);
            if (_ircRows.Contains(real))
                MoveRowMarks(local, real);
            else
                DropEchoMarks(local);
            FinishOwnReveal(follow, _ircRows.Contains(real) ? real : null);
            return;
        }

        var key = IrcSeenKey(real);
        var localKey = IrcSeenKey(local);
        // The room copy is already on screen. Drop the optimistic row and leave that copy.
        var already = _ircSeen.Contains(key) && !string.Equals(key, localKey, StringComparison.Ordinal);
        _ircSeen.Remove(localKey);
        if (already)
        {
            _ircRows.RemoveAt(index);
            DropEchoMarks(local);
            ChatMessage? kept = null;
            for (var i = 0; i < _ircRows.Count; i++)
            {
                if (!string.Equals(IrcSeenKey(_ircRows[i]), key, StringComparison.Ordinal))
                    continue;
                kept = _ircRows[i];
                break;
            }
            FinishOwnReveal(follow, kept);
            return;
        }

        MoveRowMarks(local, real);
        _ircRows.RemoveAt(index);
        _ircSeen.Add(key);
        _ircRows.Insert(IrcRowIndex(real), real);
        FinishOwnReveal(follow, real);
    }

    // Build fills the line. Enter sends it. The row joins the scroll on that send,
    // in clock order, without waiting for the room echo or the number pass.
    private void ShowOwnSend(IrcChatLine line)
    {
        _ircWaiting = 0;
        if (_picked != null || _held.Count > 0)
            ReleasePick(scroll: false);
        PresentIrcLive(line);
        var row = FindOwnSend(line);
        _ownReveal = row;
        _ownRevealLive = row != null;
        if (row != null && _ircNumberHold > 0)
            RenumberIrcRows();
        if (row != null)
            RevealIrcSend(row);
        _ircLiveFollow = IsNearBottom(TwitchIrcList);
        ClearSendHold();
        ScrollListToEnd(ChatList);
    }

    private void FinishOwnReveal(bool follow, ChatMessage? real)
    {
        if (!follow)
            return;
        _ownReveal = real != null && _ircRows.Contains(real) ? real : null;
        if (_ircNumberHold > 0)
            RenumberIrcRows();
        if (_ownReveal != null)
            RevealIrcSend(_ownReveal);
        ClearSendHold();
    }

    private void ClearSendHold()
    {
        _ircWaiting = 0;
        _duoWaiting = 0;
        ShowIrcLatest();
        DuoTwitchLatest.Content = "Latest";
        DuoTwitchLatest.Visibility = Visibility.Collapsed;
        if (_picked == null && _held.Count == 0)
            LatestButton.Visibility = Visibility.Collapsed;
    }

    private ChatMessage? FindOwnSend(IrcChatLine line)
    {
        var text = ChatLineMatch.Fold(line.Text);
        for (var i = _ircLocalEcho.Count - 1; i >= 0; i--)
        {
            var row = _ircLocalEcho[i];
            if (row.IsAction != (line.Kind == IrcChatKind.Action))
                continue;
            if (string.Equals(ChatLineMatch.Fold(row.Text), text, StringComparison.Ordinal))
                return row;
        }

        var stop = Math.Max(0, _ircRows.Count - 40);
        for (var i = _ircRows.Count - 1; i >= stop; i--)
        {
            var row = _ircRows[i];
            if (!row.IrcMine || row.IsAction != (line.Kind == IrcChatKind.Action))
                continue;
            if (string.Equals(ChatLineMatch.Fold(row.Text), text, StringComparison.Ordinal))
                return row;
        }

        return null;
    }

    private void RevealIrcSend(ChatMessage msg)
    {
        RevealSendList(TwitchIrcList, msg);
        if (ReferenceEquals(DuoTwitchList.ItemsSource, _ircRows))
            RevealSendList(DuoTwitchList, msg);
    }

    private void RevealSendList(ItemsControl list, ChatMessage msg)
    {
        var index = list.Items.IndexOf(msg);
        if (index < 0)
            return;
        var scroll = ListScroll(list);
        var viewport = scroll?.ViewportHeight ?? 0;
        if (viewport < 1 && FindMap(list) is ChatMapPanel map)
            viewport = map.ViewportHeight;
        var tail = Math.Max(1, viewport);
        if (index >= list.Items.Count - tail)
            ScrollListToEnd(list);
        else
            scroll?.ScrollToVerticalOffset(index);
    }

    private bool StillOnSend(ItemsControl list, ChatMessage msg)
    {
        if (FindMap(list) is ChatMapPanel map && map.AtEnd)
            return true;
        var scroll = ListScroll(list);
        var index = list.Items.IndexOf(msg);
        if (scroll == null || index < 0)
            return false;
        var top = scroll.VerticalOffset;
        var view = Math.Max(1, scroll.ViewportHeight);
        return index >= top - 1 && index < top + view + 1;
    }

    private void RetractOwnSend(IrcChatLine line)
    {
        var text = ChatLineMatch.Fold(line.Text);
        ChatMessage? row = null;
        for (var i = _ircLocalEcho.Count - 1; i >= 0; i--)
        {
            var candidate = _ircLocalEcho[i];
            if (candidate.IsAction != (line.Kind == IrcChatKind.Action))
                continue;
            if (!string.Equals(ChatLineMatch.Fold(candidate.Text), text, StringComparison.Ordinal))
                continue;
            row = candidate;
            _ircLocalEcho.RemoveAt(i);
            break;
        }

        if (row == null)
            return;
        if (ReferenceEquals(_ownReveal, row))
        {
            _ownReveal = null;
            _ownRevealLive = false;
        }
        var index = _ircRows.IndexOf(row);
        if (index >= 0)
        {
            _ircSeen.Remove(IrcSeenKey(row));
            _ircRows.RemoveAt(index);
        }

        DropEchoMarks(row);
        ClearSendHold();
    }

    private void MoveRowMarks(ChatMessage local, ChatMessage real)
    {
        if (ReferenceEquals(_picked, local))
        {
            local.Picked = false;
            _picked = real;
            real.Picked = true;
        }

        if (ReferenceEquals(_jumped, local))
        {
            local.Jumped = false;
            _jumped = real;
            real.Jumped = true;
        }
    }

    private void DropEchoMarks(ChatMessage local)
    {
        if (ReferenceEquals(_picked, local))
        {
            local.Picked = false;
            _picked = null;
        }

        if (ReferenceEquals(_jumped, local))
        {
            local.Jumped = false;
            _jumped = null;
        }
    }

    private bool OwnSendAlreadyShown(ChatMessage local)
    {
        if (!LogStamp.TryRead(local.Time ?? "", out var atLocal))
            atLocal = DateTime.Now;
        for (var i = _ircRows.Count - 1; i >= 0; i--)
        {
            var row = _ircRows[i];
            if (_ircLocalEcho.Contains(row))
                continue;
            if (LogStamp.TryRead(row.Time ?? "", out var at))
            {
                var gap = (at - atLocal).TotalSeconds;
                if (gap < -120)
                    break;
                if (gap > 120)
                    continue;
            }

            if (SameOwnSend(local, row))
                return true;
        }

        return false;
    }

    private bool TryTakeLocalEcho(ChatMessage real, out ChatMessage local)
    {
        local = null!;
        PruneLocalEchoes();
        var best = -1;
        var bestGap = double.MaxValue;
        var haveReal = LogStamp.TryRead(real.Time ?? "", out var atReal);
        for (var i = 0; i < _ircLocalEcho.Count; i++)
        {
            var row = _ircLocalEcho[i];
            if (!SameOwnSend(row, real))
                continue;
            var gap = 0.0;
            if (haveReal && LogStamp.TryRead(row.Time ?? "", out var atLocal))
                gap = Math.Abs((atLocal - atReal).TotalSeconds);
            if (gap >= bestGap)
                continue;
            bestGap = gap;
            best = i;
        }

        if (best < 0)
            return false;
        local = _ircLocalEcho[best];
        _ircLocalEcho.RemoveAt(best);
        return true;
    }

    // Only a row this client just showed for its own send. Other people's lines never match.
    private static bool SameOwnSend(ChatMessage local, ChatMessage real)
    {
        if (local.IsAction != real.IsAction)
            return false;
        if (!string.Equals(ChatLineMatch.Fold(local.Text), ChatLineMatch.Fold(real.Text), StringComparison.Ordinal))
            return false;
        if (!SameIrcPerson(local, real))
            return false;
        if (!LogStamp.TryRead(local.Time ?? "", out var atLocal) || !LogStamp.TryRead(real.Time ?? "", out var atReal))
            return true;
        return Math.Abs((atLocal - atReal).TotalSeconds) <= 120;
    }

    private static bool SameIrcPerson(ChatMessage left, ChatMessage right)
    {
        var leftLogin = (left.Login ?? "").Trim();
        var rightLogin = (right.Login ?? "").Trim();
        if (leftLogin.Length > 0 && rightLogin.Length > 0)
            return leftLogin.Equals(rightLogin, StringComparison.OrdinalIgnoreCase);
        return NameHit(left.User, right.User)
            || NameHit(leftLogin, right.User)
            || NameHit(left.User, rightLogin);
    }

    private static bool NameHit(string? left, string? right)
    {
        var a = (left ?? "").Trim().TrimStart('@');
        var b = (right ?? "").Trim().TrimStart('@');
        return a.Length > 0 && a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    private void LoadIrcChatHistory(string channel, bool reset)
    {
        if (channel.Length == 0 || !IrcExtension.Installed)
            return;
        _ircRows.Clear();
        _ircSeen.Clear();
        ClearIrcLocalEcho();
        _ircNumber = 0;
        if (reset)
        {
            _ircWaiting = 0;
            ShowIrcLatest();
        }

        var history = IrcLog.ReadChatHistory(channel, DateTime.Now);
        HoldIrcNumbers();
        try
        {
            _speechHold++;
            try
            {
                foreach (var line in history)
                    AddIrcChat(line, live: false);
            }
            finally
            {
                _speechHold--;
            }
            MergeSplashHarvest();
            SweepReplyStyles();
            FillIrcFromMessages(quiet: true);
        }
        finally
        {
            ReleaseIrcNumbers();
        }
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
        HoldIrcNumbers();
        try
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
        finally
        {
            ReleaseIrcNumbers();
        }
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

    private static string IrcSeenKey(ChatMessage msg)
    {
        if (!string.IsNullOrEmpty(msg.IrcId))
            return msg.IrcId;
        return (msg.Login ?? msg.User) + "\u001f" + msg.Time + "\u001f" + msg.Text;
    }

    private void AppendIrcRow(ChatMessage msg, bool scroll, bool countAway = false)
    {
        if (!_ircSeen.Add(IrcSeenKey(msg)))
            return;
        _ircRows.Insert(IrcRowIndex(msg), msg);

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

    // Slot by server time. A row with no clock, or a later clock, must not pull the
    // line to the end. In-flight own lines sit on their client clock until the echo
    // replaces each one in its own slot.
    private int IrcRowIndex(ChatMessage msg)
    {
        if (!LogStamp.TryRead(msg.Time ?? "", out var at))
            return _ircRows.Count;
        var sawTimed = false;
        for (var i = _ircRows.Count - 1; i >= 0; i--)
        {
            if (!LogStamp.TryRead(_ircRows[i].Time ?? "", out var other))
                continue;
            sawTimed = true;
            if (other <= at)
                return i + 1;
        }

        return sawTimed ? 0 : _ircRows.Count;
    }

    private void WatchIrcRowOrder() =>
        _ircRows.CollectionChanged += (_, _) => NoteIrcRowOrder();

    private void NoteIrcRowOrder()
    {
        if (_ircNumberHold > 0)
            return;
        RenumberIrcRows();
    }

    private void HoldIrcNumbers() => _ircNumberHold++;

    private void ReleaseIrcNumbers()
    {
        if (_ircNumberHold == 0)
            return;
        if (--_ircNumberHold == 0)
            RenumberIrcRows();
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
