using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private readonly List<JamTimer> _timers = new();
    private readonly List<ChatMessage> _timerLines = new();
    private readonly HashSet<ChatMessage> _timerPlaced = new();
    private DispatcherTimer? _timerTick;

    private const string TimerNoRoom = "PracticeList";
    private const string TimerTwitch = "DuoTwitchList";
    private const string TimerYouTube = "DuoYouTubeList";
    private const string TimerIrc = "TwitchIrcList";
    private const string TimerBoard = "Timers";

    private sealed class JamTimer
    {
        public string Name = "";
        public string Home = "";
        public DateTime Start;
        public TimeSpan Duration;
        public bool Fired;
        public Button? Button;
        public TextBlock? Label;
    }

    private static bool IsTimerCommand(string? line)
    {
        var text = (line ?? "").Trim();
        if (text.Length == 0)
            return false;
        var cut = 0;
        while (cut < text.Length && !char.IsWhiteSpace(text[cut]))
            cut++;
        return text[..cut].Equals("/timer", StringComparison.OrdinalIgnoreCase);
    }

    // True when the line is /timer, including a line that does not start a timer.
    // The caller must not transmit it.
    private bool TryHandleSlashTimer(string? line, string home)
    {
        var text = (line ?? "").Trim();
        if (!IsTimerCommand(text))
            return false;

        if (!TryReadTimer(text, slash: true, out var name, out var duration, out var problem))
        {
            StatusText.Text = problem;
            return true;
        }

        BeginTimer(name, duration, home);
        return true;
    }

    private void TimerBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        SubmitTimerBox();
    }

    private void TimerAdd_Click(object sender, RoutedEventArgs e) => SubmitTimerBox();

    private void TimerBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (TimerHint == null)
            return;
        TimerHint.Visibility = string.IsNullOrEmpty(TimerBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    // The Timers box creates a button. It does not send chat.
    private void SubmitTimerBox()
    {
        var text = (TimerBox.Text ?? "").Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "Type a time, like 30 or Popcorn 2:30.";
            return;
        }

        if (IsTimerCommand(text))
        {
            if (!TryHandleSlashTimer(text, TimerBoard))
                return;
            TimerBox.Clear();
            TimerBox.Focus();
            return;
        }

        if (!TryReadTimer(text, slash: false, out var name, out var duration, out var problem))
        {
            StatusText.Text = problem;
            return;
        }

        BeginTimer(name, duration, TimerBoard);
        TimerBox.Clear();
        TimerBox.Focus();
    }

    private void BeginTimer(string? name, TimeSpan duration, string home)
    {
        var restarted = false;
        JamTimer timer;
        if (name != null && FindTimer(name) is { } existing)
        {
            existing.Name = name;
            existing.Home = home;
            existing.Start = DateTime.Now;
            existing.Duration = duration;
            existing.Fired = false;
            timer = existing;
            restarted = true;
        }
        else
            timer = AddTimer(name ?? NextBareName(), duration, home);

        PaintTimerFace(timer);
        EnsureTimerTick();
        RevealTimerTab();
        var length = RemainText(duration, fired: false);
        StatusText.Text = restarted
            ? $"{timer.Name} restarted. {length} on Highlights."
            : $"{timer.Name} started. {length} on Highlights.";
    }

    private JamTimer AddTimer(string name, TimeSpan duration, string home)
    {
        var timer = new JamTimer
        {
            Name = name,
            Home = home,
            Start = DateTime.Now,
            Duration = duration
        };
        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap
        };
        timer.Label = label;
        var button = new Button
        {
            Content = label,
            Tag = timer,
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 0, 6),
            FontWeight = FontWeights.SemiBold,
            Background = Brushes.Orange,
            Foreground = Brushes.Black,
            BorderThickness = new Thickness(0),
            ToolTip = "Shift+right-click cancels it."
        };
        button.Click += TimerButton_Click;
        button.PreviewMouseRightButtonUp += TimerButton_RightClick;
        timer.Button = button;
        _timers.Add(timer);
        TimerButtons.Children.Add(button);
        return timer;
    }

    private void TimerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: JamTimer timer })
            return;
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
            return;
        CloseTimer(timer);
    }

    private void TimerButton_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { Tag: JamTimer timer })
            return;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
            return;
        e.Handled = true;
        CloseTimer(timer);
    }

    private void CloseTimer(JamTimer timer)
    {
        _timers.Remove(timer);
        if (timer.Button != null)
            TimerButtons.Children.Remove(timer.Button);
        if (_timers.Count == 0)
            _timerTick?.Stop();
        if (_highlightFeed == "timers")
            HighlightFeedStatus.Text = TimerFeedText();
        NoteHighlightArrival();
        StatusText.Text = $"Closed {timer.Name}.";
    }

    private void EnsureTimerTick()
    {
        if (_timerTick == null)
        {
            _timerTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timerTick.Tick += (_, _) => TickTimers();
        }

        if (!_timerTick.IsEnabled)
            _timerTick.Start();
    }

    // One tick walks the list. Elapsed time is now minus the stored start.
    private void TickTimers()
    {
        if (_appClosing || _timers.Count == 0)
        {
            _timerTick?.Stop();
            return;
        }

        var now = DateTime.Now;
        var chime = false;
        foreach (var timer in _timers)
        {
            var elapsed = now - timer.Start;
            if (!timer.Fired && elapsed >= timer.Duration)
            {
                timer.Fired = true;
                chime = true;
                ShowTimerLine(timer);
            }

            PaintTimerFace(timer, now);
        }

        if (chime)
        {
            NoteHighlightArrival();
            if (_timerSounds)
                Highlights.PlayTimerChime();
        }
    }

    private static void PaintTimerFace(JamTimer timer, DateTime? now = null)
    {
        if (timer.Label == null)
            return;
        var at = now ?? DateTime.Now;
        var left = timer.Duration - (at - timer.Start);
        var clock = LogStamp.RowClock(timer.Start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        timer.Label.Text = $"{clock} {timer.Name} {RemainText(left, timer.Fired)}";
    }

    private static string RemainText(TimeSpan left, bool fired)
    {
        if (fired || left <= TimeSpan.Zero)
            return "0:00";
        var secs = (int)Math.Ceiling(left.TotalSeconds);
        if (secs < 1)
            secs = 1;
        return $"{secs / 60}:{secs % 60:00}";
    }

    private void RevealTimerTab()
    {
        if (_currentTab == "highlights" || _floats.ContainsKey("highlights"))
        {
            _highlightFeed = "timers";
            ShowHighlightMode();
        }

        NoteHighlightArrival();
    }

    private JamTimer? FindTimer(string name) =>
        _timers.FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private string NextBareName()
    {
        if (FindTimer("Timer") == null)
            return "Timer";
        for (var n = 2; n < 10000; n++)
        {
            var candidate = "Timer" + n.ToString(CultureInfo.InvariantCulture);
            if (FindTimer(candidate) == null)
                return candidate;
        }

        return "Timer";
    }

    private string TimerFeedText()
    {
        var count = _timers.Count;
        return count == 0
            ? "No timers. Type Popcorn 2:30 here, or /timer 30 in a send box. Shift+right-click a timer to cancel it."
            : count == 1
                ? "1 timer. Shift+right-click it to cancel it."
                : $"{count} timers. Shift+right-click one to cancel it.";
    }

    private void PaintTimerTab()
    {
        if (HighlightModeTimers == null)
            return;
        var count = _timers.Count;
        HighlightModeTimers.Content = count > 1 ? $"Timers {count}" : "Timers";
        if (count > 0)
        {
            HighlightModeTimers.Background = Brushes.Orange;
            HighlightModeTimers.Foreground = Brushes.Black;
            return;
        }

        HighlightTab(HighlightModeTimers, _highlightFeed == "timers");
    }

    private static bool TryReadTimer(string text, bool slash, out string? name, out TimeSpan duration, out string problem)
    {
        name = null;
        duration = default;
        problem = "";
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var start = 0;
        if (slash)
        {
            if (parts.Length == 0 || !IsTimerCommand(parts[0]))
            {
                problem = "/timer needs a time, like 30 or 3:00.";
                return false;
            }

            start = 1;
        }

        var count = parts.Length - start;
        var needTime = slash ? "/timer needs a time, like 30 or 3:00." : "Type a time, like 30 or 2:30.";
        var oneName = slash ? "Use one name and a time, like /timer popcorn 30." : "Use one name and a time, like Popcorn 30.";
        if (count <= 0)
        {
            problem = needTime;
            return false;
        }

        if (count > 2)
        {
            problem = oneName;
            return false;
        }

        string? durationToken = null;
        string? nameToken = null;
        for (var i = start; i < parts.Length; i++)
        {
            if (LooksLikeDuration(parts[i]))
            {
                if (durationToken != null)
                {
                    problem = slash ? "/timer needs one time, like 30 or 3:00." : "Use one time, like 30 or 2:30.";
                    return false;
                }

                durationToken = parts[i];
            }
            else if (nameToken != null)
            {
                problem = oneName;
                return false;
            }
            else
                nameToken = parts[i];
        }

        if (durationToken == null)
        {
            problem = needTime;
            return false;
        }

        if (!TryParseDuration(durationToken, out duration, out var tooLong))
        {
            problem = tooLong ? "That time is too long." : needTime;
            return false;
        }

        name = nameToken;
        return true;
    }

    private static bool LooksLikeDuration(string token)
    {
        if (token.Length == 0)
            return false;
        var colons = 0;
        foreach (var ch in token)
        {
            if (ch == ':')
            {
                colons++;
                if (colons > 2)
                    return false;
                continue;
            }

            if (!char.IsDigit(ch))
                return false;
        }

        return true;
    }

    private static bool TryParseDuration(string token, out TimeSpan duration, out bool tooLong)
    {
        duration = default;
        tooLong = false;
        var pieces = token.Split(':');
        if (pieces.Length is < 1 or > 3)
            return false;

        var numbers = new int[pieces.Length];
        for (var i = 0; i < pieces.Length; i++)
        {
            if (pieces[i].Length == 0 || !int.TryParse(pieces[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]) || numbers[i] < 0)
                return false;
        }

        long seconds;
        if (pieces.Length == 1)
            seconds = numbers[0] * 60L;
        else if (pieces.Length == 2)
        {
            if (numbers[1] > 59)
                return false;
            seconds = numbers[0] * 60L + numbers[1];
        }
        else
        {
            if (numbers[1] > 59 || numbers[2] > 59)
                return false;
            seconds = numbers[0] * 3600L + numbers[1] * 60L + numbers[2];
        }

        if (seconds <= 0)
            return false;
        if (seconds > 7L * 24 * 60 * 60)
        {
            tooLong = true;
            return false;
        }

        duration = TimeSpan.FromSeconds(seconds);
        return true;
    }

    // One local row. It is not logged and it is not sent. A hidden chat keeps the row until that chat is shown.
    private void ShowTimerLine(JamTimer timer)
    {
        var home = timer.Home == TimerBoard ? VisibleTimerHome() ?? "" : timer.Home;
        var name = timer.Name.Length == 0 ? "Timer" : timer.Name;
        var msg = new ChatMessage
        {
            ChannelRole = "system",
            Text = "⏰ " + name + " went off",
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            TimerHome = home
        };
        ApplyLook(msg);
        _timerLines.Add(msg);
        if (home.Length == 0 || !TimerChatOnScreen(home))
            return;
        PlaceTimerLine(msg);
        FollowTimerChat(home);
    }

    // Timers-tab alarms use the chat that is open: BluberryJam Twitch, then No Room, then whichever chat is up.
    private string? VisibleTimerHome()
    {
        if (TimerChatOnScreen(TimerTwitch))
            return TimerTwitch;
        if (TimerChatOnScreen(TimerNoRoom))
            return TimerNoRoom;
        if (_currentTab == "youtube-chat" && TimerChatOnScreen(TimerYouTube))
            return TimerYouTube;
        if (_currentTab == "twitch-irc" && TimerChatOnScreen(TimerIrc))
            return TimerIrc;
        if (TimerChatOnScreen(TimerYouTube))
            return TimerYouTube;
        if (TimerChatOnScreen(TimerIrc))
            return TimerIrc;
        return null;
    }

    private bool TimerChatOnScreen(string home)
    {
        switch (home)
        {
            case TimerTwitch:
                return _duoTwitchChat && ChatPageOnScreen("twitch-chat");
            case TimerYouTube:
                return _duoYouTubeChat && ChatPageOnScreen("youtube-chat");
            case TimerIrc:
                return !_ircMonitor && ChatPageOnScreen("twitch-irc");
            case TimerNoRoom:
                return _currentTab == "scratch"
                    && _scratchView == "room"
                    && PracticeList.Visibility == Visibility.Visible;
            default:
                return false;
        }
    }

    private bool ChatPageOnScreen(string tab)
    {
        if (_floats.TryGetValue(tab, out var window))
            return window.IsVisible && window.WindowState != WindowState.Minimized;
        return _currentTab == tab;
    }

    private void ShowHeldTimerLines()
    {
        var open = VisibleTimerHome();
        foreach (var msg in _timerLines)
        {
            if (msg.TimerHome.Length == 0)
            {
                if (open == null)
                    continue;
                msg.TimerHome = open;
            }

            if (_timerPlaced.Contains(msg) || !TimerChatOnScreen(msg.TimerHome))
                continue;
            PlaceTimerLine(msg);
            FollowTimerChat(msg.TimerHome);
        }
    }

    private void PlaceTimerLine(ChatMessage msg)
    {
        var rows = TimerRows(msg.TimerHome);
        if (rows == null)
            return;
        if (!rows.Contains(msg))
            rows.Insert(PoolIndex(rows, msg), msg);
        _timerPlaced.Add(msg);
    }

    private void FollowTimerChat(string home)
    {
        switch (home)
        {
            case TimerNoRoom:
                if (IsNearBottom(PracticeList))
                    ScrollListToEnd(PracticeList);
                break;
            case TimerYouTube:
                FollowDuoYouTube();
                break;
            case TimerTwitch:
                FollowDuoTwitch(true);
                break;
            case TimerIrc:
                if (IsNearBottom(TwitchIrcList))
                {
                    _ircWaiting = 0;
                    ScrollListToEnd(TwitchIrcList);
                }
                else
                    _ircWaiting++;
                ShowIrcLatest();
                break;
        }
    }

    private ItemsControl? TimerList(string home) => home switch
    {
        TimerNoRoom => PracticeList,
        TimerTwitch => DuoTwitchList,
        TimerYouTube => DuoYouTubeList,
        TimerIrc => TwitchIrcList,
        _ => null
    };

    private ObservableCollection<ChatMessage>? TimerRows(string home) => home switch
    {
        TimerNoRoom => PracticeRows,
        TimerYouTube => _youTubePool,
        TimerTwitch => _showIrc ? _ircRows : _eventTwitchPool,
        TimerIrc => _ircRows,
        _ => null
    };

    // Pool rebuilds copy Messages and drop a local row. Put the timer lines back.
    private void KeepTimerLines()
    {
        foreach (var msg in _timerLines)
        {
            if (!_timerPlaced.Contains(msg))
                continue;
            if (msg.TimerHome == TimerYouTube)
                KeepTimerLine(_youTubePool, msg);
            else if (msg.TimerHome == TimerTwitch && !_showIrc)
                KeepTimerLine(_eventTwitchPool, msg);
        }
    }

    private void ParkTwitchTimerLines()
    {
        var home = _showIrc ? _ircRows : _eventTwitchPool;
        var other = _showIrc ? _eventTwitchPool : _ircRows;
        foreach (var msg in _timerLines)
        {
            if (msg.TimerHome != TimerTwitch || !_timerPlaced.Contains(msg))
                continue;
            other.Remove(msg);
            KeepTimerLine(home, msg);
        }
    }

    private void RestoreIrcTimerLines()
    {
        foreach (var msg in _timerLines)
        {
            if (!_timerPlaced.Contains(msg))
                continue;
            if (msg.TimerHome == TimerIrc || (msg.TimerHome == TimerTwitch && _showIrc))
                KeepTimerLine(_ircRows, msg);
        }
    }

    private static void KeepTimerLine(ObservableCollection<ChatMessage> rows, ChatMessage msg)
    {
        if (!rows.Contains(msg))
            rows.Insert(PoolIndex(rows, msg), msg);
    }

    private void RemoveTimerLine(ChatMessage msg)
    {
        _timerLines.Remove(msg);
        _timerPlaced.Remove(msg);
        PracticeRows.Remove(msg);
        _ircRows.Remove(msg);
        _youTubePool.Remove(msg);
        _eventTwitchPool.Remove(msg);
    }

    private void RemoveTimerLines(Func<ChatMessage, bool> match)
    {
        for (var i = _timerLines.Count - 1; i >= 0; i--)
        {
            if (match(_timerLines[i]))
                RemoveTimerLine(_timerLines[i]);
        }
    }

    private void RestyleTimerLines()
    {
        foreach (var msg in _timerLines)
            ApplyLook(msg);
    }
}
