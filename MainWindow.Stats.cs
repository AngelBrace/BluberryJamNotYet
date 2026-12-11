using Microsoft.Web.WebView2.Wpf;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BluberryJam;

public partial class MainWindow
{
    private static readonly Color[] StatColors =
    {
        Color.FromRgb(0x91, 0x46, 0xFF),
        Color.FromRgb(0x4C, 0x8D, 0xFF),
        Color.FromRgb(0xE2, 0x6D, 0xB5),
        Color.FromRgb(0xF0, 0xA2, 0x02),
        Color.FromRgb(0x3D, 0xDC, 0x97),
        Color.FromRgb(0xFF, 0x6B, 0x4A),
        Color.FromRgb(0x4D, 0xD0, 0xE1),
        Color.FromRgb(0xC4, 0xB5, 0xFD),
        Color.FromRgb(0xF4, 0x72, 0xB6),
        Color.FromRgb(0x9A, 0x9A, 0xA8)
    };

    // Named is false for the Other bucket, which has no copy button.
    private readonly record struct StatSlice(string Nick, int Words, Color Color, bool Named = true);

    private sealed class ChatterStat
    {
        public string Nick = "";
        public int Words;
        public bool Hello;
        public bool Goodbye;
    }

    // "day" is the ForgetMeNot window. "log" is the log loaded in LogViewer. The open log is counted when the source changes or Statistics is opened again, not on the live chat path.
    private string _statsSource = "day";
    // Spoken words drops emote tokens from the pie, the You line, and both copy lines. Hello, goodbye, and chatter counts stay.
    private bool _statsSpokenWords;
    private bool _statCopyReady;
    private int _statChatters;
    private int _statHellos;
    private int _statGoodbyes;
    private int _statOwnWords;
    private List<StatSlice> _statSlices = new();

    private void NoteScratchStats()
    {
        if (_scratchView != "stats" || _statsSource == "log")
            return;
        RefreshScratchStats();
    }

    private void StatsSource_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string source } || source is not ("day" or "log"))
            return;
        if (source == "log" && string.IsNullOrEmpty(_savedLogDay))
            return;
        _statsSource = source;
        RefreshScratchStats();
    }

    // A log opened or closed while Statistics is on screen. Returning to Statistics recounts through ShowScratchView.
    private void NoteLogViewerStats()
    {
        if (_scratchView != "stats")
            return;
        if (_currentTab != "scratch" && !_floats.ContainsKey("scratch"))
            return;
        if (_statsSource == "log")
            RefreshScratchStats();
        else
            PaintStatsSource();
    }

    // Counts the ForgetMeNot day from messages already in memory. ChatterNotes totals are lifetime, so words come from this window.
    private void RefreshScratchStats()
    {
        PaintStatsSource();
        if (_statsSource == "log")
        {
            if (string.IsNullOrEmpty(_savedLogDay))
            {
                PaintScratchStats(EmptyStats(), "Open a log in LogViewer.", ownWords: null);
                return;
            }

            var logged = EmptyStats();
            var loggedSeen = new HashSet<string>(StringComparer.Ordinal);
            var loggedWords = 0;
            CountStatRows(SavedLog, default, default, OwnStatNicks(), loggedSeen, logged, ref loggedWords, wholeLog: true);
            PaintScratchStats(logged, "Nobody spoke in this log.", loggedWords);
            return;
        }

        var start = _windowStart == default ? DateTime.Today : _windowStart;
        var until = DateTime.Now.AddMinutes(2);
        var own = OwnStatNicks();
        var people = EmptyStats();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ownWords = 0;
        CountStatRows(_todayLog, start, until, own, seen, people, ref ownWords);
        CountStatRows(_forgetHistory, start, until, own, seen, people, ref ownWords);
        CountStatRows(Messages, start, until, own, seen, people, ref ownWords);
        CountStatRows(_held, start, until, own, seen, people, ref ownWords);
        PaintScratchStats(people, "Nobody has spoken in this window yet.", ownWords);
    }

    private static Dictionary<string, ChatterStat> EmptyStats() =>
        new(StringComparer.OrdinalIgnoreCase);

    private void PaintStatsSource()
    {
        var open = !string.IsNullOrEmpty(_savedLogDay);
        StatsSourceLog.IsEnabled = open;
        HighlightTab(StatsSourceDay, _statsSource != "log");
        HighlightTab(StatsSourceLog, _statsSource == "log");
        if (_statsSource == "log" && open)
        {
            StatsSourceLine.Text = OpenLogStatsName();
            StatsSourceLine.Visibility = Visibility.Visible;
        }
        else
            StatsSourceLine.Visibility = Visibility.Collapsed;

        StatsLogHint.Visibility = open || _statsSource == "log" ? Visibility.Collapsed : Visibility.Visible;
    }

    private string OpenLogStatsName()
    {
        var label = _savedLogDay;
        if (DateTime.TryParseExact(label, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return day.ToString("yyyy MMMM d", CultureInfo.CurrentCulture) + " · " + System.IO.Path.GetFileName(ChatLog.PathFor(label));

        var vod = ChatLog.PathFor("vod-" + label);
        if (System.IO.File.Exists(vod))
            return System.IO.Path.GetFileName(vod);
        return label;
    }

    private void CountStatRows(
        IEnumerable<ChatMessage> rows,
        DateTime start,
        DateTime until,
        HashSet<string> own,
        HashSet<string> seen,
        Dictionary<string, ChatterStat> people,
        ref int ownWords,
        bool wholeLog = false)
    {
        foreach (var msg in rows)
        {
            if (!seen.Add(MessageKey(msg)))
                continue;
            if ((!wholeLog && !InStatsWindow(msg, start, until)) || SkipStatsSpeaker(msg))
                continue;
            if (IsOwnStatLine(msg, own))
            {
                ownWords += SpokenWords(msg);
                continue;
            }

            var nick = (msg.User ?? "").Trim();
            if (nick.Length == 0)
                continue;
            if (!people.TryGetValue(nick, out var stat))
            {
                stat = new ChatterStat { Nick = nick };
                people[nick] = stat;
            }

            stat.Words += SpokenWords(msg);
            if (!stat.Hello && SaidGreeting(msg, hello: true))
                stat.Hello = true;
            if (!stat.Goodbye && SaidGreeting(msg, hello: false))
                stat.Goodbye = true;
        }
    }

    private static bool InStatsWindow(ChatMessage msg, DateTime start, DateTime until)
    {
        if (!LogStamp.TryRead(msg.Time, out var at))
            return false;
        return at >= start && at <= until;
    }

    private static bool SkipStatsSpeaker(ChatMessage msg)
    {
        if (msg.IsChannelButton || msg.IsSystemNotice || msg.IsStreamElements || msg.TimerHome.Length > 0)
            return true;
        if (msg.ChannelRole is "irc-join" or "irc-part" or "plain")
            return true;
        var user = (msg.User ?? "").Trim();
        if (user.Length == 0 || user.Equals("System", StringComparison.OrdinalIgnoreCase))
            return true;
        if (ForgetMeNotBoard.IsBot(user))
            return true;
        var login = (msg.Login ?? "").Trim();
        return login.Length > 0 && ForgetMeNotBoard.IsBot(login);
    }

    private static bool IsOwnStatLine(ChatMessage msg, HashSet<string> own)
    {
        if (msg.IrcMine)
            return true;
        var user = (msg.User ?? "").Trim();
        var login = (msg.Login ?? "").Trim();
        return (user.Length > 0 && own.Contains(user)) || (login.Length > 0 && own.Contains(login));
    }

    private HashSet<string> OwnStatNicks()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Add(MeName());
        foreach (var known in AlsoKnown())
            Add(known);
        Add(EventSubAuth.Ready()?.Login);
        Add(IrcAuth.Ready()?.Login);
        return names;

        void Add(string? raw)
        {
            var name = (raw ?? "").Trim().TrimStart('@');
            if (name.Length > 0)
                names.Add(name);
        }
    }

    private int SpokenWords(ChatMessage msg)
    {
        var spoken = _statsSpokenWords ? SpokenOnly(msg) : ChatMessage.ReadWords(msg);
        if (spoken.Length == 0)
            return 0;
        var count = 0;
        foreach (var _ in spoken.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            count++;
        return count;
    }

    // A part is an emote when this message says so: Twitch emote tags, EventSub and VOD fragments, YouTube emoji and stickers, and a local name EmoteStore already split out. Those become ChatPiece images. The name stays in the text, and it is not a word. A text token stays, even when the letters match an emote somewhere else. A message that is only emotes contributes 0.
    private static string SpokenOnly(ChatMessage msg)
    {
        if (msg.Parts is { Count: > 0 })
        {
            return ChatMessage.OneSpace(msg.Parts
                .Where(part => !string.Equals(part.Type, "emote", StringComparison.OrdinalIgnoreCase))
                .Select(part => part.Content));
        }

        return ChatMessage.OneSpace(new[] { msg.Text });
    }

    private void StatsSpokenWords_Changed(object sender, RoutedEventArgs e)
    {
        var spoken = StatsSpokenToggle.IsChecked == true;
        if (spoken == _statsSpokenWords)
            return;
        _statsSpokenWords = spoken;
        SaveFavoriteLists();
        if (_scratchView == "stats")
            RefreshScratchStats();
    }

    private bool SaidGreeting(ChatMessage msg, bool hello)
    {
        if (Hit(msg.Text))
            return true;
        if (msg.Parts == null)
            return false;
        foreach (var part in msg.Parts)
        {
            var name = part.Type.Equals("emote", StringComparison.OrdinalIgnoreCase)
                ? (part.Alt.Length > 0 ? part.Alt : part.Content)
                : part.Content;
            if (Hit(name))
                return true;
        }

        return false;

        bool Hit(string? text) => hello ? _forgetTwitch.SaysHello(text) : _forgetTwitch.SaysGoodbye(text);
    }

    private void PaintScratchStats(Dictionary<string, ChatterStat> people, string emptyText, int? ownWords)
    {
        PaintOwnWords(ownWords);
        var ownNick = OwnSliceNick();
        var ownCount = ownWords ?? 0;
        var userSlice = ownCount > 0 && ownNick.Length > 0;
        if (people.Count == 0 && !userSlice)
        {
            StatsEmpty.Text = emptyText;
            StatsEmpty.Visibility = Visibility.Visible;
            StatsChatters.Visibility = Visibility.Collapsed;
            StatsHellos.Visibility = Visibility.Collapsed;
            StatsGoodbyes.Visibility = Visibility.Collapsed;
            HideStatChart();
            RememberStatCopy(0, 0, 0, ownWords, new List<StatSlice>());
            return;
        }

        var hellos = 0;
        var goodbyes = 0;
        foreach (var person in people.Values)
        {
            if (person.Hello)
                hellos++;
            if (person.Goodbye)
                goodbyes++;
        }

        StatsEmpty.Visibility = Visibility.Collapsed;
        StatsChatters.Visibility = Visibility.Visible;
        StatsHellos.Visibility = Visibility.Visible;
        StatsGoodbyes.Visibility = Visibility.Visible;
        StatsChatters.Text = people.Count == 1
            ? "1 chatter spoke"
            : people.Count.ToString("N0", CultureInfo.CurrentCulture) + " chatters spoke";
        StatsHellos.Text = hellos.ToString("N0", CultureInfo.CurrentCulture) + " said hello";
        StatsGoodbyes.Text = goodbyes.ToString("N0", CultureInfo.CurrentCulture) + " said goodbye";

        var voiced = new List<ChatterStat>();
        foreach (var person in people.Values)
        {
            if (person.Words > 0)
                voiced.Add(person);
        }

        voiced.Sort(static (a, b) =>
        {
            var byWords = b.Words.CompareTo(a.Words);
            return byWords != 0 ? byWords : StringComparer.OrdinalIgnoreCase.Compare(a.Nick, b.Nick);
        });

        if (voiced.Count == 0 && !userSlice)
        {
            HideStatChart();
            RememberStatCopy(people.Count, hellos, goodbyes, ownWords, new List<StatSlice>());
            return;
        }

        var slices = BuildStatSlices(voiced, userSlice ? ownNick : "", userSlice ? ownCount : 0);
        if (slices.Count == 0)
        {
            HideStatChart();
            RememberStatCopy(people.Count, hellos, goodbyes, ownWords, slices);
            return;
        }

        StatsChart.Visibility = Visibility.Visible;
        DrawStatPie(slices);
        DrawStatLegend(slices);
        RememberStatCopy(people.Count, hellos, goodbyes, ownWords, slices);
    }

    // Chatter, hello, and goodbye stay other people. The user's SpokenWords still take a slice under the Me name, or the signed-in login when Me is empty. They compete for the top 8. Outside that, they keep a labeled slice and Other is everyone else.
    private List<StatSlice> BuildStatSlices(List<ChatterStat> voiced, string ownNick, int ownWords)
    {
        var ranked = new List<(string Nick, int Words)>(voiced.Count + 1);
        foreach (var person in voiced)
            ranked.Add((person.Nick, person.Words));

        var self = -1;
        if (ownWords > 0 && ownNick.Length > 0)
        {
            ranked.Add((ownNick, ownWords));
            self = ranked.Count - 1;
        }

        var order = new List<int>(ranked.Count);
        for (var i = 0; i < ranked.Count; i++)
            order.Add(i);
        order.Sort((a, b) =>
        {
            var byWords = ranked[b].Words.CompareTo(ranked[a].Words);
            if (byWords != 0)
                return byWords;
            var byNick = StringComparer.OrdinalIgnoreCase.Compare(ranked[a].Nick, ranked[b].Nick);
            return byNick != 0 ? byNick : a.CompareTo(b);
        });

        const int top = 8;
        var labeled = new List<int>(top + 1);
        var take = Math.Min(top, order.Count);
        for (var i = 0; i < take; i++)
            labeled.Add(order[i]);
        if (self >= 0 && !labeled.Contains(self))
            labeled.Add(self);

        var slices = new List<StatSlice>(labeled.Count + 1);
        var labeledSet = new HashSet<int>();
        for (var i = 0; i < labeled.Count; i++)
        {
            labeledSet.Add(labeled[i]);
            var speaker = ranked[labeled[i]];
            var color = StatColors[Math.Min(i, StatColors.Length - 2)];
            slices.Add(new StatSlice(speaker.Nick, speaker.Words, color));
        }

        var rest = 0;
        for (var i = 0; i < ranked.Count; i++)
        {
            if (!labeledSet.Contains(i))
                rest += ranked[i].Words;
        }

        if (rest > 0)
            slices.Add(new StatSlice("Other", rest, StatColors[^1], false));
        return slices;
    }

    private string OwnSliceNick()
    {
        var me = MeName();
        if (me.Length > 0)
            return me;
        var login = (EventSubAuth.Ready()?.Login ?? "").Trim().TrimStart('@');
        if (login.Length > 0)
            return login;
        return (IrcAuth.Ready()?.Login ?? "").Trim().TrimStart('@');
    }

    private void HideStatChart()
    {
        StatsChart.Visibility = Visibility.Collapsed;
        StatsPie.Children.Clear();
        StatsLegend.Children.Clear();
    }

    private void DrawStatPie(List<StatSlice> slices)
    {
        StatsPie.Children.Clear();
        var total = 0;
        foreach (var slice in slices)
            total += slice.Words;
        if (total <= 0)
            return;

        const double size = 240;
        const double radius = 108;
        var center = size / 2;
        if (slices.Count == 1)
        {
            StatsPie.Children.Add(StatDisc(center, radius, SliceBrush(slices[0].Color)));
            return;
        }

        var angle = -90.0;
        foreach (var slice in slices)
        {
            var sweep = slice.Words * 360.0 / total;
            if (sweep <= 0)
                continue;
            if (sweep >= 359.9)
            {
                StatsPie.Children.Add(StatDisc(center, radius, SliceBrush(slice.Color)));
                break;
            }

            StatsPie.Children.Add(StatWedge(center, radius, angle, sweep, SliceBrush(slice.Color)));
            angle += sweep;
        }
    }

    private void DrawStatLegend(List<StatSlice> slices)
    {
        StatsLegend.Children.Clear();
        var heading = new TextBlock
        {
            Text = "Words spoken",
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 8)
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        StatsLegend.Children.Add(heading);
        foreach (var slice in slices)
        {
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 8) };
            var swatch = new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(3),
                Background = SliceBrush(slice.Color),
                Margin = new Thickness(0, 1, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = new TextBlock
            {
                Text = slice.Nick + "  " + WordsLabel(slice.Words),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeInk");
            DockPanel.SetDock(swatch, Dock.Left);
            row.Children.Add(swatch);
            if (slice.Named)
            {
                var nick = slice.Nick;
                var words = slice.Words;
                var copy = new Button
                {
                    Content = "Copy",
                    FontSize = 11,
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "Copy " + nick + " and the word count, with the date and time."
                };
                System.Windows.Automation.AutomationProperties.SetName(copy, "Copy " + nick);
                copy.Click += (_, _) => CopyStatNick(nick, words);
                DockPanel.SetDock(copy, Dock.Right);
                row.Children.Add(copy);
            }

            row.Children.Add(label);
            StatsLegend.Children.Add(row);
        }
    }

    private void PaintOwnWords(int? ownWords)
    {
        if (ownWords is not int words)
        {
            StatsYou.Visibility = Visibility.Collapsed;
            return;
        }

        StatsYou.Text = "You · " + WordsLabel(words);
        StatsYou.Visibility = Visibility.Visible;
    }

    private static string WordsLabel(int words)
    {
        var count = words.ToString("N0", CultureInfo.CurrentCulture);
        return words == 1 ? count + " word" : count + " words";
    }

    private void RememberStatCopy(int chatters, int hellos, int goodbyes, int? ownWords, List<StatSlice> slices)
    {
        _statCopyReady = ownWords is int;
        _statChatters = chatters;
        _statHellos = hellos;
        _statGoodbyes = goodbyes;
        _statOwnWords = ownWords ?? 0;
        _statSlices = slices;
        StatsCopy.Visibility = _statCopyReady ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StatsCopy_Click(object sender, RoutedEventArgs e)
    {
        if (!_statCopyReady)
            return;
        CopyStatLine(StatsSummaryLine());
    }

    private void CopyStatNick(string nick, int words)
    {
        CopyStatLine(StatsStamp() + " · " + nick + " · " + WordsLabel(words));
    }

    private void CopyStatLine(string line)
    {
        if (!CopyToClipboard(line))
        {
            StatusText.Text = "The clipboard was busy. Try Copy again.";
            return;
        }

        StatusText.Text = "The line was copied.";
    }

    private string StatsSummaryLine()
    {
        var parts = new List<string>
        {
            StatsStamp(),
            ChatterCopyCount(_statChatters),
            CountText(_statHellos) + " hello",
            CountText(_statGoodbyes) + " goodbye",
            "You " + WordsLabel(_statOwnWords)
        };
        foreach (var slice in _statSlices)
            parts.Add(slice.Nick + " " + CountText(slice.Words));
        return string.Join(" · ", parts);
    }

    private static string ChatterCopyCount(int count)
    {
        var text = CountText(count);
        return count == 1 ? text + " chatter" : text + " chatters";
    }

    private static string CountText(int count) =>
        count.ToString("N0", CultureInfo.CurrentCulture);

    private string StatsStamp()
    {
        var clock = DateTime.Now.ToString(
            LogStamp.TwelveHour ? "h:mm:ss tt" : "HH:mm:ss",
            CultureInfo.InvariantCulture);
        return StatsCountedDate() + " " + clock;
    }

    private string StatsCountedDate()
    {
        if (_statsSource == "log")
            return OpenLogCountedDate();
        var start = _windowStart == default ? DateTime.Today : _windowStart;
        return start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private string OpenLogCountedDate()
    {
        if (DateTime.TryParseExact(_savedLogDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var msg in SavedLog)
        {
            if (LogStamp.TryRead(msg.Time, out var at))
                return at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static SolidColorBrush SliceBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Ellipse StatDisc(double center, double radius, Brush fill)
    {
        var disc = new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Fill = fill,
            StrokeThickness = 1.5
        };
        disc.SetResourceReference(Shape.StrokeProperty, "ThemeWindow");
        Canvas.SetLeft(disc, center - radius);
        Canvas.SetTop(disc, center - radius);
        return disc;
    }

    private static System.Windows.Shapes.Path StatWedge(double center, double radius, double startDeg, double sweepDeg, Brush fill)
    {
        var start = startDeg * Math.PI / 180.0;
        var end = (startDeg + sweepDeg) * Math.PI / 180.0;
        var figure = new PathFigure
        {
            StartPoint = new Point(center, center),
            IsClosed = true
        };
        figure.Segments.Add(new LineSegment(
            new Point(center + radius * Math.Cos(start), center + radius * Math.Sin(start)),
            true));
        figure.Segments.Add(new ArcSegment
        {
            Point = new Point(center + radius * Math.Cos(end), center + radius * Math.Sin(end)),
            Size = new Size(radius, radius),
            IsLargeArc = sweepDeg > 180.0,
            SweepDirection = SweepDirection.Clockwise
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        var path = new System.Windows.Shapes.Path
        {
            Data = geometry,
            Fill = fill,
            StrokeThickness = 1.5
        };
        path.SetResourceReference(Shape.StrokeProperty, "ThemeWindow");
        return path;
    }

    private const string TwitchAnnualRecap = "https://www.twitch.tv/annual-recap";
    private Window? _annualRecap;

    // The recap is Twitch's logged-in page. The same WebView2 profile as Twitch chat and the browser already holds that login.
    private async void AnnualRecap_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not DependencyObject source)
            return;
        var owner = WindowOf(source);
        try
        {
            if ((ReferenceEquals(owner, this) || _floats.ContainsKey("web")) && await ShowAnnualRecapInWebAsync())
            {
                StatusText.Text = "Annual recap is open in the browser.";
                return;
            }

            if (!ReferenceEquals(owner, this) && await ShowAnnualRecapWindowAsync(owner))
            {
                StatusText.Text = "Annual recap is open.";
                return;
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        OpenAnnualRecapOutside();
    }

    private async Task<bool> ShowAnnualRecapInWebAsync()
    {
        foreach (var tab in _webTabs)
        {
            var source = tab.View.CoreWebView2?.Source ?? "";
            if (source.Contains("twitch.tv/annual-recap", StringComparison.OrdinalIgnoreCase))
            {
                SelectWebTab(tab);
                ShowWeb();
                return true;
            }
        }

        var opened = await OpenWebTabAsync(TwitchAnnualRecap, show: true);
        return opened?.View.CoreWebView2 != null;
    }

    private async Task<bool> ShowAnnualRecapWindowAsync(Window owner)
    {
        if (_annualRecap is { IsLoaded: true } open && ReferenceEquals(open.Owner, owner))
        {
            open.Activate();
            return true;
        }

        if (_annualRecap != null)
        {
            _annualRecap.Close();
            _annualRecap = null;
        }

        var environment = await GetWebViewEnvironmentAsync();
        var window = new Window
        {
            Title = "Annual recap",
            Width = 1100,
            Height = 760,
            MinWidth = 480,
            MinHeight = 360,
            Owner = owner,
            Icon = Icon,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Window.BackgroundProperty, "ThemeWindow");
        window.Resources = FloatTheme();
        window.SourceInitialized += (_, _) => PaintTitleBar(window);
        var view = new WebView2();
        window.Content = view;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_annualRecap, window))
                _annualRecap = null;
            view.Dispose();
        };
        _annualRecap = window;
        window.Show();
        try
        {
            await view.EnsureCoreWebView2Async(environment);
            if (!window.IsLoaded || view.CoreWebView2 == null)
            {
                if (window.IsLoaded)
                    window.Close();
                return false;
            }

            view.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (!string.IsNullOrEmpty(args.Uri))
                    view.CoreWebView2.Navigate(args.Uri);
            };
            view.CoreWebView2.Navigate(TwitchAnnualRecap);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            if (window.IsLoaded)
                window.Close();
            return false;
        }
    }

    private void OpenAnnualRecapOutside()
    {
        try
        {
            Process.Start(new ProcessStartInfo(TwitchAnnualRecap) { UseShellExecute = true });
            StatusText.Text = "Annual recap is open in your browser.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "The annual recap did not open.";
        }
    }
}
