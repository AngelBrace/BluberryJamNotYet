using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private readonly List<NoticeChoice> _notices = new();
    private readonly List<GiftPing> _gifts = new();
    private readonly List<GiftPing> _clearedGifts = new();
    private readonly List<(string Key, GiftPing Ping)> _clearedGiftFolds = new();
    private readonly Dictionary<string, int> _communityTotals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _giftKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GiftPing> _giftFolds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _giftChimed = new(StringComparer.OrdinalIgnoreCase);
    private bool _giftSingle;
    private bool _noticeFilling;
    private string _replyHome = "";
    private readonly List<ChatMessage> _noticeLog = new();
    private readonly HashSet<string> _dismissedGiftKeys = new(StringComparer.Ordinal);

    private void LoadNotices(List<NoticeChoice>? saved)
    {
        _notices.Clear();
        foreach (var kind in Notices.Kinds)
        {
            var found = saved?.FirstOrDefault(item => item.Id.Equals(kind.Id, StringComparison.OrdinalIgnoreCase));
            _notices.Add(new NoticeChoice
            {
                Id = kind.Id,
                Reply = found == null ? kind.Reply : (found.Reply ?? ""),
                ReplyOn = found?.ReplyOn ?? true,
                SoundOn = found?.SoundOn ?? true,
                Chord = Notices.ChordName(string.IsNullOrWhiteSpace(found?.Chord) ? kind.Chord : found!.Chord)
            });
        }

        BuildNoticeRows();
    }

    private List<NoticeChoice> NoticeChoices()
    {
        ReadNoticeRows();
        return _notices.Select(item => new NoticeChoice
        {
            Id = item.Id,
            Reply = item.Reply,
            ReplyOn = item.ReplyOn,
            SoundOn = item.SoundOn,
            Chord = item.Chord
        }).ToList();
    }

    private void BuildNoticeRows()
    {
        if (NoticeRows == null)
            return;
        _noticeFilling = true;
        NoticeRows.Children.Clear();
        foreach (var choice in _notices)
        {
            var kind = Notices.Kinds.First(item => item.Id == choice.Id);
            var reply = new TextBox
            {
                Text = choice.Reply,
                MaxLength = 80,
                Height = 26,
                MinWidth = 280,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 6, 0),
                Tag = choice,
                ToolTip = kind.About + ". A short phrase, about 30 characters. @nick is that person. A blank reply is ignored."
            };
            reply.LostFocus += (_, _) => SaveNoticeRows();
            var emoteBar = ReplyEmoteBar(reply);
            foreach (var child in emoteBar.Children.OfType<Button>())
            {
                if (child.Content as string == "✦")
                    child.Click += ReplyDiamond_Click;
                else if (child.Content as string == "★")
                    child.Click += ReplyFave_Click;
                else if (child.Content as string == "⚡")
                    child.Click += ReplyQuick_Click;
                else
                    child.Click += ReplyCatalog_Click;
            }
            var replyOn = new CheckBox
            {
                Content = "Reply",
                IsChecked = choice.ReplyOn,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Tag = choice
            };
            replyOn.SetResourceReference(Control.ForegroundProperty, "ThemeText");
            replyOn.Checked += (_, _) => SaveNoticeRows();
            replyOn.Unchecked += (_, _) => SaveNoticeRows();
            var soundOn = new CheckBox
            {
                Content = "Sound",
                IsChecked = choice.SoundOn,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Tag = choice
            };
            soundOn.SetResourceReference(Control.ForegroundProperty, "ThemeText");
            soundOn.Checked += (_, _) => SaveNoticeRows();
            soundOn.Unchecked += (_, _) => SaveNoticeRows();
            var chord = new ComboBox
            {
                Width = 176,
                Height = 26,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Tag = choice,
                ToolTip = "Two or three bell notes played together."
            };
            foreach (var item in Notices.Chords)
                chord.Items.Add(Notices.ChordCaption(item.Name));
            chord.SelectedItem = Notices.ChordCaption(Notices.ChordName(choice.Chord));
            chord.SelectionChanged += (_, _) => SaveNoticeRows();
            var test = new Button
            {
                Content = "Test",
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(8, 0, 0, 0),
                Tag = chord,
                ToolTip = "Play this chord."
            };
            test.Click += NoticeTest_Click;
            var name = new StackPanel
            {
                Width = 210,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var label = new TextBlock
            {
                Text = kind.Label,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
            var about = new TextBlock
            {
                Text = kind.About,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            about.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            name.Children.Add(label);
            name.Children.Add(about);
            var controls = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(test, Dock.Right);
            DockPanel.SetDock(chord, Dock.Right);
            controls.Children.Add(test);
            controls.Children.Add(chord);
            controls.Children.Add(soundOn);
            controls.Children.Add(replyOn);
            var phrase = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(emoteBar, Dock.Right);
            phrase.Children.Add(emoteBar);
            phrase.Children.Add(reply);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
            DockPanel.SetDock(name, Dock.Top);
            DockPanel.SetDock(controls, Dock.Top);
            row.Children.Add(name);
            row.Children.Add(controls);
            row.Children.Add(phrase);
            NoticeRows.Children.Add(row);
        }

        _noticeFilling = false;
    }

    private void ReadNoticeRows()
    {
        if (NoticeRows == null)
            return;
        foreach (var child in NoticeRows.Children.OfType<DockPanel>())
        {
            var box = child.Children.OfType<DockPanel>()
                .SelectMany(panel => panel.Children.OfType<TextBox>())
                .FirstOrDefault();
            if (box?.Tag is not NoticeChoice choice)
                continue;
            choice.Reply = (box.Text ?? "").Trim();
            foreach (var check in child.Children.OfType<DockPanel>().SelectMany(panel => panel.Children.OfType<CheckBox>()))
            {
                if (check.Content as string == "Reply")
                    choice.ReplyOn = check.IsChecked == true;
                else if (check.Content as string == "Sound")
                    choice.SoundOn = check.IsChecked == true;
            }

            var chord = child.Children.OfType<DockPanel>().SelectMany(panel => panel.Children.OfType<ComboBox>()).FirstOrDefault();
            if (chord?.SelectedItem is string name)
                choice.Chord = Notices.ChordName(name);
        }
    }

    private void NoteTip(ChatMessage msg)
    {
        var nick = TipNick(msg.Text ?? "");
        if (nick == null)
            return;
        var reply = (TipReplyBox.Text ?? "").Trim();
        if (reply.Length == 0)
            return;
        var key = "tip\u001f" + nick + "\u001f" + (msg.Time ?? "") + "\u001f" + (msg.Text ?? "");
        if (!_giftKeys.Add(key))
            return;
        var arrived = DateTimeOffset.Now;
        if (LogStamp.TryRead(msg.Time ?? "", out var stamp))
            arrived = new DateTimeOffset(DateTime.SpecifyKind(stamp, DateTimeKind.Local));
        AddReplyButton(nick, FillNoticeReply(reply, nick), noticeId: "tip", arrived: arrived);
    }

    private static string? TipNick(string text)
    {
        const string marker = " just tipped";
        var at = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at <= 0)
            return null;
        var nick = text[..at].Trim().TrimStart('@');
        if (nick.Length == 0 || nick.Contains(' '))
            return null;
        foreach (var letter in nick)
        {
            if (!char.IsLetterOrDigit(letter) && letter != '_')
                return null;
        }

        return nick;
    }

    private void NoticeTest_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ComboBox chord })
            return;
        Highlights.PlayChord(Notices.ChordNotes(chord.SelectedItem as string));
    }

    private void SaveNoticeRows()
    {
        if (_noticeFilling || !_saveReady)
            return;
        ReadNoticeRows();
        SaveFavoriteLists();
    }

    private void NoteGiftNotice(IrcChatLine line)
    {
        if (line.NoticeId.Length == 0)
            return;
        var loggedNick = line.NoticeNick.Trim().TrimStart('@');
        if (loggedNick.Length == 0)
            loggedNick = "Anonymous";
        if (NoticeWorthLogging(line.NoticeId))
            RememberNoticeForLog(line, loggedNick);
        ReadNoticeRows();
        var choice = _notices.FirstOrDefault(item => item.Id.Equals(line.NoticeId, StringComparison.OrdinalIgnoreCase));
        if (choice == null || choice.Reply.Trim().Length == 0)
            return;
        var key = line.Id.Length > 0
            ? line.Id
            : $"{line.NoticeId}\u001f{line.NoticeNick}\u001f{line.At:yyyyMMddHHmm}";
        if (!_giftKeys.Add(key))
            return;
        var nick = line.NoticeNick.Trim().TrimStart('@');
        if (nick.Length == 0)
            nick = "Anonymous";
        var multi = IsMultiGift(line);
        if (choice.SoundOn && _highlightSounds && GiftChime(line, nick, multi))
            Highlights.PlayChord(Notices.ChordNotes(choice.Chord));
        if (!choice.ReplyOn)
            return;
        var gifts = line.NoticeId is "subgift" or "submysterygift" ? line.GiftCount : 0;
        var total = GiftEventTotal(line);
        if (_giftSingle && multi)
        {
            FoldGift(line, nick, gifts, total);
            return;
        }

        AddReplyButton(
            nick,
            FillNoticeReply(choice.Reply, nick),
            gifts,
            noticeId: line.NoticeId,
            arrived: line.At,
            giftTotal: total,
            communityId: line.NoticeId == "submysterygift" ? line.CommunityGiftId : "");
    }

    private int? GiftEventTotal(IrcChatLine line)
    {
        if (line.NoticeId != "submysterygift")
            return null;
        if (line.MassGiftCount > 0)
            return line.MassGiftCount;
        if (line.CommunityGiftId.Length > 0
            && _communityTotals.TryGetValue(line.CommunityGiftId, out var known)
            && known > 0)
            return known;
        return null;
    }

    private static bool IsMultiGift(IrcChatLine line)
    {
        return line.NoticeId is "subgift" or "submysterygift" or "anonsubgift"
            && (line.MassGiftCount > 1 || line.CommunityGiftId.Length > 0);
    }

    private bool GiftChime(IrcChatLine line, string nick, bool multi)
    {
        if (!multi)
            return true;
        var now = DateTime.UtcNow;
        var group = line.CommunityGiftId.Length > 0 ? "id\u001f" + line.CommunityGiftId : "";
        if (group.Length > 0 && _giftChimed.ContainsKey(group))
            return false;
        if (_giftChimed.TryGetValue("nick\u001f" + nick, out var at) && (now - at).TotalSeconds < 90)
            return false;
        if (group.Length > 0)
            _giftChimed[group] = now;
        _giftChimed["nick\u001f" + nick] = now;
        return true;
    }

    private void FoldGift(IrcChatLine line, string nick, int giftCount, int? giftTotal)
    {
        var ping = FindFold(line, nick);
        if (ping == null)
        {
            ping = new GiftPing
            {
                Nick = nick,
                Opened = DateTime.UtcNow
            };
            if (line.MassGiftCount > 1)
                ping.Mass = line.MassGiftCount;
            RememberRecipient(ping, line.Recipient);
            var reply = FoldLine(ping);
            AddReplyButton(
                nick,
                reply,
                giftCount,
                wrap: true,
                noticeId: line.NoticeId,
                arrived: line.At,
                giftTotal: giftTotal,
                communityId: line.CommunityGiftId);
            ping = _gifts[^1];
            ping.Mass = line.MassGiftCount > 1 ? line.MassGiftCount : ping.Mass;
            ping.Opened = DateTime.UtcNow;
            RememberRecipient(ping, line.Recipient);
            RememberCommunity(ping, line);
            ShowFold(ping);
            IndexFold(ping, line);
            return;
        }

        if (line.MassGiftCount > ping.Mass)
            ping.Mass = line.MassGiftCount;
        RememberRecipient(ping, line.Recipient);
        RememberCommunity(ping, line);
        if (giftTotal is int total)
            SetGiftTotal(ping, total);
        EnsureGiftBadge(ping, giftCount);
        ShowFold(ping);
        IndexFold(ping, line);
    }

    private static void RememberCommunity(GiftPing ping, IrcChatLine line)
    {
        if (line.CommunityGiftId.Length == 0)
            return;
        if (ping.CommunityGiftId.Length == 0)
            ping.CommunityGiftId = line.CommunityGiftId;
        if (line.NoticeId == "submysterygift")
            ping.NoticeId = "submysterygift";
    }

    private GiftPing? FindFold(IrcChatLine line, string nick)
    {
        if (line.CommunityGiftId.Length > 0 && _giftFolds.TryGetValue("id\u001f" + line.CommunityGiftId, out var byId))
            return byId;
        if (_giftFolds.TryGetValue("nick\u001f" + nick, out var byNick)
            && !byNick.Replied
            && (DateTime.UtcNow - byNick.Opened).TotalSeconds < 90)
            return byNick;
        return null;
    }

    private void IndexFold(GiftPing ping, IrcChatLine line)
    {
        _giftFolds["nick\u001f" + ping.Nick] = ping;
        if (line.CommunityGiftId.Length > 0)
            _giftFolds["id\u001f" + line.CommunityGiftId] = ping;
    }

    private static void RememberRecipient(GiftPing ping, string recipient)
    {
        var name = (recipient ?? "").Trim().TrimStart('@');
        if (name.Length == 0 || name.Equals(ping.Nick, StringComparison.OrdinalIgnoreCase))
            return;
        if (ping.Recipients.Exists(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return;
        var next = FoldLine(ping, name);
        if (next.Length > IrcMonitor.MessageLimit)
            return;
        ping.Recipients.Add(name);
    }

    private static string FoldLine(GiftPing ping, string extra = "")
    {
        var count = ping.Mass > 1 ? ping.Mass : Math.Max(1, ping.Recipients.Count + (extra.Length > 0 ? 1 : 0));
        var line = "@" + ping.Nick + " is gifting " + count + (count == 1 ? " sub" : " subs");
        foreach (var name in ping.Recipients)
            line += " @" + name;
        if (extra.Length > 0)
            line += " @" + extra;
        return line;
    }

    private static void ShowFold(GiftPing ping)
    {
        var line = FoldLine(ping);
        ping.Reply = line;
        if (ping.Replied)
            return;
        if (ping.Label != null)
            ping.Label.Text = line;
        if (ping.Button != null)
            ping.Button.ToolTip = GiftTip(ping);
    }

    private static void EnsureGiftBadge(GiftPing ping, int giftCount)
    {
        if (giftCount <= 0 || ping.Button?.Content is not Panel face || face.Children.OfType<Image>().Any())
            return;
        var badge = GiftBadges.Picture(giftCount);
        if (badge == null)
            return;
        var image = GiftBadgeImage(badge, giftCount);
        if (face is DockPanel)
            DockPanel.SetDock(image, Dock.Left);
        face.Children.Insert(0, image);
    }

    private void AddReplyButton(
        string nick,
        string reply,
        int giftCount = 0,
        bool wrap = false,
        string noticeId = "",
        DateTimeOffset? arrived = null,
        int? giftTotal = null,
        string communityId = "",
        bool announce = true)
    {
        var ping = new GiftPing
        {
            Nick = nick,
            Reply = reply,
            Opened = DateTime.UtcNow,
            NoticeId = noticeId ?? "",
            Arrived = arrived ?? DateTimeOffset.Now,
            GiftTotal = giftTotal is > 0 ? giftTotal : null,
            CommunityGiftId = communityId ?? ""
        };
        ping.Key = GiftButtonKey(ping.NoticeId, ping.Nick, ping.Arrived);
        _gifts.Add(ping);
        if (announce)
        {
            _lastHighlightMode = "gifts";
            NoteHighlightArrival();
        }
        var clock = new TextBlock
        {
            Text = GiftClock(ping),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        ping.Clock = clock;
        var label = new TextBlock
        {
            Text = wrap ? reply : ping.Nick,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        ping.Label = label;
        Panel face = wrap
            ? new DockPanel { LastChildFill = true }
            : new StackPanel { Orientation = Orientation.Horizontal };
        var badge = GiftBadges.Picture(giftCount);
        if (badge != null)
        {
            var image = GiftBadgeImage(badge, giftCount);
            if (wrap)
                DockPanel.SetDock(image, Dock.Left);
            face.Children.Add(image);
        }

        if (wrap)
            DockPanel.SetDock(clock, Dock.Left);
        face.Children.Add(clock);
        face.Children.Add(label);
        var button = new Button
        {
            Content = face,
            Tag = ping,
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 0, 6),
            MaxWidth = wrap ? 560 : double.PositiveInfinity,
            FontWeight = FontWeights.SemiBold,
            ToolTip = ping.Reply
        };
        button.Click += GiftButton_Click;
        button.MouseMove += GiftButton_BlankMove;
        button.MouseLeave += ChatRow_BlankLeave;
        ping.Button = button;
        GiftButtons.Children.Add(button);
        PaintGift(ping);
        if (_highlightFeed == "gifts")
            GiftHost.Visibility = Visibility.Visible;
        if (_currentTab == "highlights" && _highlightFeed == "gifts")
            HighlightFeedStatus.Text = HighlightFeedText();
    }

    private void GiftButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GiftPing ping })
            return;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            ClearGiftButton(ping);
            return;
        }

        if (ping.Replied)
            return;
        ping.Replied = true;
        if (ping.Label != null)
            ping.Label.Text = GiftDoneLabel(ping);
        else if (ping.Button != null)
            ping.Button.Content = GiftClock(ping) + "  " + GiftDoneLabel(ping);
        PaintGift(ping);
        CopyToClipboard(ping.Reply);
        PlaceNoticeReply(ping.Reply);
        if (_currentTab == "highlights" && _highlightFeed == "gifts")
            HighlightFeedStatus.Text = HighlightFeedText();
        NoteHighlightArrival();
    }

    private void PlaceNoticeReply(string reply)
    {
        if (_replyHome == "irc")
        {
            IrcComposer.SetLine(reply);
            StatusText.Text = "The reply is in the IRC line.";
            return;
        }

        var line = reply.Length > IrcMonitor.MessageLimit ? reply[..IrcMonitor.MessageLimit] : reply;
        DuoTwitchBox.Text = line;
        DuoTwitchBox.CaretIndex = DuoTwitchBox.Text.Length;
        StatusText.Text = "The reply is in the BluberryJam line.";
    }

    private static Image GiftBadgeImage(ImageSource badge, int giftCount)
    {
        return new Image
        {
            Source = badge,
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = GiftBadges.Caption(giftCount)
        };
    }

    private void GiftFold_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode })
            return;
        _giftSingle = mode == "single";
        PaintGiftFold();
        if (_saveReady)
            SaveFavoriteLists();
    }

    private void PaintGiftFold()
    {
        if (GiftFoldNormal == null || GiftFoldSingle == null)
            return;
        HighlightTab(GiftFoldNormal, !_giftSingle);
        HighlightTab(GiftFoldSingle, _giftSingle);
    }

    private void PaintGift(GiftPing ping)
    {
        if (ping.Button == null)
            return;
        ping.Button.BorderThickness = new Thickness(0);
        if (ping.Replied)
        {
            ping.Button.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
            ping.Button.SetResourceReference(Control.ForegroundProperty, "ThemeMuted");
            ping.Button.ToolTip = GiftTip(ping);
            return;
        }

        ping.Button.Background = Brushes.Orange;
        ping.Button.Foreground = Brushes.Black;
        ping.Button.ToolTip = GiftTip(ping);
    }

    private void PaintGiftTab()
    {
        var rows = UnreadHighlightCount("gifts");
        var waitingCount = _gifts.Count(item => !item.Replied);
        HighlightModeGifts.Content = rows > 1 ? $"Gifts/Subs {rows}" : "Gifts/Subs";
        var selected = _highlightFeed == "gifts";
        if (rows > 0 || waitingCount > 0)
        {
            HighlightModeGifts.Background = Brushes.Orange;
            HighlightModeGifts.Foreground = Brushes.Black;
            return;
        }

        HighlightTab(HighlightModeGifts, selected);
    }

    private string GiftStatusText()
    {
        var waiting = _gifts.Count(item => !item.Replied);
        if (_gifts.Count == 0)
            return "No gifts, subs, or tips yet.";
        return waiting == 0
            ? "Every gift, sub, and tip is marked Replied. Hold Shift and click to clear one."
            : $"{waiting} replies left. Click one to send the reply. Hold Shift and click to clear it.";
    }

    private static string FillNoticeReply(string reply, string nick)
    {
        if (nick.Length == 0)
        {
            var cleared = ReplaceSupportToken(reply, "@nickname", "");
            cleared = ReplaceSupportToken(cleared, "@nick", "");
            return string.Join(' ', cleared.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        return FillSupportNick(reply, nick);
    }

    private Window? _messagePopup;
    private Window? _messagePopupOwner;
    private FrameworkElement? _messagePopupPanel;
    private bool _messagePopupReady;
    private FrameworkElement? _messageAnchor;
    private bool _messagePopupHover;
    private bool _messagePopupInside;
    private DispatcherTimer? _messagePopupHide;
    private FrameworkElement? _messageTipHost;
    private DispatcherTimer? _messageRestTimer;
    private EventHandler? _messageRestTick;
    private FrameworkElement? _messageRestAnchor;
    private string _messageRestName = "";
    private Point _messageRestPoint;
    private int _messageRestToken;
    private FrameworkElement? _messagePopupBody;
    private ScrollViewer? _messagePopupScroll;
    private bool _messagePopupResizing;
    private int _messageResizeEdges;
    private Point _messageResizeMouse;
    private double _messageResizeX;
    private double _messageResizeY;
    private double _messageResizeWidth;
    private double _messageResizeHeight;
    private double _currentMessagesWidth;
    private double _currentMessagesHeight;
    private const double MessageResizeBand = 8;
    private const double MessageSizeMinWidth = 80;
    private const double MessageSizeMinHeight = 48;
    private const int MessageEdgeLeft = 1;
    private const int MessageEdgeRight = 2;
    private const int MessageEdgeTop = 4;
    private const int MessageEdgeBottom = 8;

    private void ShowCurrentMessages(ChatMessage message, FrameworkElement element)
    {
        ShowMessagesPopup(message.User ?? "", element, hover: false);
    }

    private void ChatRow_BlankMove(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement row)
            return;
        NoteBlankMessagesHover(row, e);
    }

    private void GiftButton_BlankMove(object sender, MouseEventArgs e)
    {
        if (sender is not Button { Tag: GiftPing } button)
            return;
        NoteBlankMessagesHover(button, e);
    }

    // Opens only after the pointer has rested on one blank pixel. Each move restarts the two seconds.
    private void NoteBlankMessagesHover(FrameworkElement host, MouseEventArgs e)
    {
        if (!IsBlankMessageHit(e.OriginalSource as DependencyObject, host)
            || !TryMessagesHoverName(host, out var name))
        {
            if (ReferenceEquals(_messageRestAnchor, host))
                CancelMessagesRest();
            if (ReferenceEquals(_messageAnchor, host))
                ScheduleMessagesHide();
            return;
        }

        if (ReferenceEquals(_messageAnchor, host) && _messagePopup?.IsVisible == true)
        {
            CancelMessagesHide();
            CancelMessagesRest();
            return;
        }

        var point = e.GetPosition(host);
        if (_messageRestTimer?.IsEnabled == true
            && ReferenceEquals(_messageRestAnchor, host)
            && _messageRestPoint == point)
            return;

        _messageRestPoint = point;
        _messageRestAnchor = host;
        _messageRestName = name;
        var token = ++_messageRestToken;
        _messageRestTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        if (_messageRestTick != null)
            _messageRestTimer.Tick -= _messageRestTick;
        _messageRestTick = (_, _) => FinishMessagesRest(token);
        _messageRestTimer.Tick += _messageRestTick;
        _messageRestTimer.Stop();
        _messageRestTimer.Start();
    }

    private void ChatRow_BlankLeave(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement row)
            return;
        if (ReferenceEquals(_messageRestAnchor, row))
            CancelMessagesRest();
        if (ReferenceEquals(_messageAnchor, row))
            ScheduleMessagesHide();
    }

    private static bool TryMessagesHoverName(FrameworkElement host, out string name)
    {
        if (host is Button { Tag: GiftPing ping })
        {
            name = (ping.Nick ?? "").Trim();
            return name.Length > 0;
        }

        name = "";
        if (FindMessage(host) is not { } msg)
            return false;
        name = (msg.User ?? "").Trim();
        return name.Length > 0 && !msg.IsChannelButton && msg.TimerHome.Length == 0;
    }

    private void FinishMessagesRest(int token)
    {
        if (token != _messageRestToken)
            return;
        var anchor = _messageRestAnchor;
        var expected = _messageRestName;
        CancelMessagesRest();
        if (anchor == null || expected.Length == 0 || !anchor.IsMouseOver)
            return;
        if (Mouse.DirectlyOver is not DependencyObject over || !IsBlankMessageHit(over, anchor))
            return;
        if (!TryMessagesHoverName(anchor, out var name))
            return;
        if (!name.Equals(expected, StringComparison.OrdinalIgnoreCase))
            return;
        ShowMessagesPopup(name, anchor, hover: true);
    }

    private void CancelMessagesRest()
    {
        _messageRestTimer?.Stop();
        _messageRestAnchor = null;
        _messageRestName = "";
        _messageRestToken++;
    }

    private static bool IsBlankMessageHit(DependencyObject? source, FrameworkElement host)
    {
        if (source == null)
            return false;
        for (var node = source; node != null && !ReferenceEquals(node, host); node = VisualTreeHelper.GetParent(node))
        {
            if (node is Button or Image or TextBlock or PieceText or Shape)
                return false;
            if (node is Border { Child: Image })
                return false;
        }

        return true;
    }

    private void ShowMessagesPopup(string name, FrameworkElement anchor, bool hover)
    {
        name = (name ?? "").Trim().TrimStart('@');
        if (name.Length == 0 || anchor == null)
            return;
        if (!hover)
            CancelMessagesRest();
        if (hover && ReferenceEquals(_messageAnchor, anchor) && _messagePopup?.IsVisible == true)
        {
            CancelMessagesHide();
            return;
        }

        CloseMessagesPopup();
        var lines = RecentMessages(name);
        var words = 0;
        foreach (var msg in Messages)
        {
            if (msg.IsChannelButton || !string.Equals(msg.User, name, StringComparison.OrdinalIgnoreCase))
                continue;
            words += ChatMessage.ReadWords(msg).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }

        var body = new DockPanel { LastChildFill = true };
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
        var spoken = new TextBlock
        {
            Text = "Words spoken " + words.ToString("N0"),
            FontSize = 11,
            Foreground = TryFindResource("ThemeMuted") as Brush ?? Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(spoken, Dock.Right);
        title.Children.Add(spoken);
        title.Children.Add(new TextBlock
        {
            Text = "@" + name + " Current Messages",
            FontWeight = FontWeights.SemiBold,
            Foreground = TryFindResource("ThemeText") as Brush ?? Brushes.White
        });
        DockPanel.SetDock(title, Dock.Top);
        body.Children.Add(title);
        var messages = new StackPanel();
        if (lines.Count == 0)
        {
            messages.Children.Add(new TextBlock
            {
                Text = "No recent messages.",
                Foreground = TryFindResource("ThemeMuted") as Brush ?? Brushes.Gray
            });
        }

        foreach (var line in lines)
        {
            var captured = line;
            var clock = LogStamp.RowClock(captured.Time);
            var text = (captured.Text ?? "").Trim();
            var shown = clock.Length == 0 ? text : clock + "  " + text;
            var block = new TextBlock
            {
                Text = shown,
                TextWrapping = TextWrapping.Wrap,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 6),
                Foreground = TryFindResource("ThemeText") as Brush ?? Brushes.White
            };
            block.PreviewMouseLeftButtonDown += (_, args) =>
            {
                args.Handled = true;
                CloseMessagesPopup();
                MarkJumped(captured);
                ScrollMessageHome(captured);
            };
            messages.Children.Add(block);
        }

        var scroll = new ScrollViewer
        {
            MaxHeight = 300,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = messages
        };
        body.Children.Add(scroll);
        var card = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = TryFindResource("ThemeWindow") as Brush ?? Brushes.Black,
            BorderBrush = TryFindResource("ThemeBorder") as Brush ?? Brushes.Gray,
            Child = body
        };
        if (hover)
        {
            card.MouseEnter += (_, _) =>
            {
                _messagePopupInside = true;
                CancelMessagesHide();
            };
            card.MouseLeave += (_, _) =>
            {
                _messagePopupInside = false;
                ScheduleMessagesHide();
            };
        }

        var home = WindowOf(anchor);
        var panel = MessagesPopupPanel(anchor);
        var center = MessagesPopupCenters(anchor);
        _messagePopupBody = body;
        _messagePopupScroll = scroll;
        var sized = FitMessagesCard(panel, body, title, scroll, card);
        // A floated panel owns this window, the same way Bluberry Messages and
        // Chatter Notes do, so the card stays on that window.
        // AllowsTransparency leaves no system resize border, so the edges are
        // dragged by hand. SizeToContent stays on until a size is saved or a drag starts.
        var window = new Window
        {
            Owner = home,
            Title = "",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = !hover,
            Focusable = !hover,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = sized == null ? SizeToContent.WidthAndHeight : SizeToContent.Manual,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Content = card
        };
        if (sized is Size size)
        {
            window.Width = size.Width;
            window.Height = size.Height;
        }

        window.PreviewMouseMove += MessagesPopup_ResizeMove;
        window.PreviewMouseLeftButtonDown += MessagesPopup_ResizeDown;
        window.PreviewMouseLeftButtonUp += MessagesPopup_ResizeUp;
        window.LostMouseCapture += MessagesPopup_ResizeLost;
        window.MouseLeave += MessagesPopup_ResizeLeave;
        window.Closed += MessagesPopup_Closed;
        if (!hover)
            window.Deactivated += MessagesPopup_Deactivated;
        _messagePopup = window;
        _messageAnchor = anchor;
        _messagePopupHover = hover;
        _messagePopupInside = false;
        _messagePopupReady = false;
        if (hover && anchor is Button tipHost)
        {
            _messageTipHost = tipHost;
            ToolTipService.SetIsEnabled(tipHost, false);
        }

        AttachMessagesPopupFollow(home, panel);
        window.Opacity = 0;
        window.ContentRendered += (_, _) =>
        {
            if (!ReferenceEquals(_messagePopup, window))
                return;
            PlaceMessagesPopup(window, anchor, panel, center);
            if (hover)
                NoteMessagesPopupUnderPointer(window);
            scroll.Dispatcher.BeginInvoke(() =>
            {
                if (!scroll.IsVisible)
                    return;
                scroll.UpdateLayout();
                scroll.ScrollToEnd();
            }, DispatcherPriority.ContextIdle);
        };
        try
        {
            if (PresentationSource.FromVisual(panel) != null)
            {
                var origin = panel.PointToScreen(new Point(0, 0));
                window.Left = origin.X;
                window.Top = origin.Y;
            }

            window.Show();
            window.UpdateLayout();
            PlaceMessagesPopup(window, anchor, panel, center);
            if (hover)
                NoteMessagesPopupUnderPointer(window);
        }
        catch (InvalidOperationException)
        {
            CloseMessagesPopup();
            return;
        }
        finally
        {
            if (ReferenceEquals(_messagePopup, window))
            {
                window.Opacity = 1;
                _messagePopupReady = true;
            }
        }
    }

    // Message buttons and the per-user panel are centered. Chat, highlights,
    // copied, the log, and gift buttons sit beside the row when that fits.
    // A nick-list hover or menu is centered in the IRC chat, not beside the nick.
    private bool MessagesPopupCenters(FrameworkElement anchor)
    {
        return IsInside(anchor, ChatList) || IsInside(anchor, UserList) || IsInside(anchor, UserPanel)
            || IsInside(anchor, IrcNickList) || IsInside(anchor, IrcNickHost);
    }

    private FrameworkElement MessagesPopupPanel(FrameworkElement anchor)
    {
        if (anchor is Button { Tag: GiftPing } || IsInside(anchor, GiftButtons))
            return HighlightsPage;
        if (IsInside(anchor, UserPanel))
            return UserPanel;
        if (IsInside(anchor, ChatList))
            return LogHost;
        if (IsInside(anchor, DuoTwitchList))
            return DuoTwitchList;
        if (IsInside(anchor, DuoYouTubeList))
            return DuoYouTubeList;
        // The nick column is too narrow to keep the saved card width. Use this
        // IRC window's chat list so the open and the resize share those bounds.
        if (IsInside(anchor, IrcNickList) || IsInside(anchor, IrcNickHost))
            return IrcChatMessagesPanel();
        if (IsInside(anchor, TwitchIrcList))
            return TwitchIrcList;
        if (IsInside(anchor, PracticeList))
            return PracticeList;
        if (IsInside(anchor, HighlightFeedList) || IsInside(anchor, LinkList) || IsInside(anchor, GiftHost))
            return HighlightsPage;
        if (IsInside(anchor, CopiedList))
            return CopiedPage;
        if (IsInside(anchor, LogViewerList))
            return LogViewerPage;
        for (DependencyObject node = anchor; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ItemsControl list)
                return list;
        }

        return anchor;
    }

    // Nick-list opens stay on this IRC window. The readable chat list is the
    // bounds when it is on screen. IRCMonitor collapses that list, so the wide
    // chat column beside the nicks is used instead. Never the nick column.
    private FrameworkElement IrcChatMessagesPanel()
    {
        if (TwitchIrcList.IsVisible && TwitchIrcList.ActualWidth >= 40 && TwitchIrcList.ActualHeight >= 40)
            return TwitchIrcList;
        if (VisualTreeHelper.GetParent(TwitchIrcList) is FrameworkElement chat
            && chat.IsVisible
            && chat.ActualWidth >= 40
            && chat.ActualHeight >= 40)
            return chat;
        return TwitchIrcList;
    }

    // Null keeps today's size-to-content card. A saved size is the window's outer
    // width and height, clamped to this panel for this open only.
    private Size? FitMessagesCard(FrameworkElement panel, FrameworkElement body, FrameworkElement title, ScrollViewer scroll, Border card)
    {
        var hostW = panel.ActualWidth;
        var hostH = panel.ActualHeight;
        if (hostW < 40)
            hostW = 320;
        if (hostH < 40)
            hostH = 240;
        const double inset = 8;
        var maxW = Math.Max(80, hostW - inset);
        var maxH = Math.Max(48, hostH - inset);
        card.MaxWidth = hostW;
        card.MaxHeight = hostH;
        card.ClipToBounds = true;
        if (HasCurrentMessagesSize(out var savedW, out var savedH))
        {
            body.ClearValue(FrameworkElement.WidthProperty);
            scroll.MaxHeight = double.PositiveInfinity;
            return new Size(Math.Min(savedW, hostW), Math.Min(savedH, hostH));
        }

        var chromeX = card.Padding.Left + card.Padding.Right + card.BorderThickness.Left + card.BorderThickness.Right;
        var chromeY = card.Padding.Top + card.Padding.Bottom + card.BorderThickness.Top + card.BorderThickness.Bottom;
        body.Width = Math.Max(40, Math.Min(500, maxW - chromeX));
        title.Measure(new Size(body.Width, double.PositiveInfinity));
        var header = title.DesiredSize.Height + title.Margin.Top + title.Margin.Bottom;
        if (header < 1)
            header = 28;
        scroll.MaxHeight = Math.Max(0, Math.Min(300, maxH - chromeY - header));
        return null;
    }

    private bool HasCurrentMessagesSize(out double width, out double height)
    {
        width = _currentMessagesWidth;
        height = _currentMessagesHeight;
        return width >= MessageSizeMinWidth && height >= MessageSizeMinHeight
            && !double.IsNaN(width) && !double.IsInfinity(width)
            && !double.IsNaN(height) && !double.IsInfinity(height);
    }

    private void MessagesPopup_ResizeMove(object sender, MouseEventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(_messagePopup, window))
            return;
        if (_messagePopupResizing)
        {
            var panel = _messagePopupPanel;
            if (panel == null)
                return;
            var mouse = Mouse.GetPosition(panel);
            ApplyMessagesResize(window, mouse.X - _messageResizeMouse.X, mouse.Y - _messageResizeMouse.Y);
            e.Handled = true;
            return;
        }

        var edges = MessageResizeEdges(e.GetPosition(window), window.ActualWidth, window.ActualHeight);
        window.Cursor = edges == 0 ? null : MessageResizeCursor(edges);
    }

    private void MessagesPopup_ResizeDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(_messagePopup, window) || _messagePopupPanel == null)
            return;
        var edges = MessageResizeEdges(e.GetPosition(window), window.ActualWidth, window.ActualHeight);
        if (edges == 0)
            return;
        e.Handled = true;
        BeginMessagesResize(window, edges);
    }

    private void MessagesPopup_ResizeUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Window window || !_messagePopupResizing)
            return;
        e.Handled = true;
        FinishMessagesResize(window);
    }

    private void MessagesPopup_ResizeLost(object sender, MouseEventArgs e)
    {
        if (sender is Window window)
            FinishMessagesResize(window);
    }

    private void MessagesPopup_ResizeLeave(object sender, MouseEventArgs e)
    {
        if (_messagePopupResizing)
            return;
        if (sender is Window window)
            window.Cursor = null;
    }

    private void BeginMessagesResize(Window window, int edges)
    {
        var panel = _messagePopupPanel;
        if (panel == null || edges == 0 || PresentationSource.FromVisual(panel) == null)
            return;
        var width = window.ActualWidth > 1 ? window.ActualWidth : window.Width;
        var height = window.ActualHeight > 1 ? window.ActualHeight : window.Height;
        if (width < 1 || height < 1 || double.IsNaN(width) || double.IsNaN(height))
            return;

        Point origin;
        try
        {
            origin = panel.PointFromScreen(window.PointToScreen(new Point(0, 0)));
        }
        catch (InvalidOperationException)
        {
            return;
        }

        // Lock the current outer size before clearing the content caps, so the
        // card does not jump to the width of an unwrapped line.
        window.SizeToContent = SizeToContent.Manual;
        window.Width = width;
        window.Height = height;
        if (_messagePopupBody != null)
            _messagePopupBody.ClearValue(FrameworkElement.WidthProperty);
        if (_messagePopupScroll != null)
            _messagePopupScroll.MaxHeight = double.PositiveInfinity;
        if (window.Content is FrameworkElement card)
        {
            card.ClearValue(FrameworkElement.MaxWidthProperty);
            card.ClearValue(FrameworkElement.MaxHeightProperty);
        }

        _messagePopupResizing = true;
        _messageResizeEdges = edges;
        _messageResizeMouse = Mouse.GetPosition(panel);
        _messageResizeX = origin.X;
        _messageResizeY = origin.Y;
        _messageResizeWidth = width;
        _messageResizeHeight = height;
        CancelMessagesHide();
        Mouse.OverrideCursor = MessageResizeCursor(edges);
        if (!window.CaptureMouse())
        {
            _messagePopupResizing = false;
            Mouse.OverrideCursor = null;
        }
    }

    private void ApplyMessagesResize(Window window, double dx, double dy)
    {
        var panel = _messagePopupPanel;
        if (panel == null)
            return;
        var hostW = panel.ActualWidth;
        var hostH = panel.ActualHeight;
        if (hostW < 1 || hostH < 1)
            return;

        var edges = _messageResizeEdges;
        var left = _messageResizeX;
        var top = _messageResizeY;
        var right = _messageResizeX + _messageResizeWidth;
        var bottom = _messageResizeY + _messageResizeHeight;
        if ((edges & MessageEdgeLeft) != 0)
            left += dx;
        if ((edges & MessageEdgeRight) != 0)
            right += dx;
        if ((edges & MessageEdgeTop) != 0)
            top += dy;
        if ((edges & MessageEdgeBottom) != 0)
            bottom += dy;

        var minW = Math.Min(MessageSizeMinWidth, hostW);
        var minH = Math.Min(MessageSizeMinHeight, hostH);
        if ((edges & MessageEdgeLeft) != 0)
            left = Math.Max(0, left);
        if ((edges & MessageEdgeTop) != 0)
            top = Math.Max(0, top);
        if ((edges & MessageEdgeRight) != 0)
            right = Math.Min(hostW, right);
        if ((edges & MessageEdgeBottom) != 0)
            bottom = Math.Min(hostH, bottom);

        if (right - left < minW)
        {
            if ((edges & MessageEdgeLeft) != 0 && (edges & MessageEdgeRight) == 0)
                left = right - minW;
            else
                right = left + minW;
        }

        if (bottom - top < minH)
        {
            if ((edges & MessageEdgeTop) != 0 && (edges & MessageEdgeBottom) == 0)
                top = bottom - minH;
            else
                bottom = top + minH;
        }

        left = Math.Max(0, left);
        top = Math.Max(0, top);
        right = Math.Min(hostW, right);
        bottom = Math.Min(hostH, bottom);
        var width = Math.Max(1, right - left);
        var height = Math.Max(1, bottom - top);
        if ((edges & (MessageEdgeLeft | MessageEdgeTop)) != 0)
        {
            try
            {
                var screen = panel.PointToScreen(new Point(left, top));
                if ((edges & MessageEdgeLeft) != 0)
                    window.Left = screen.X;
                if ((edges & MessageEdgeTop) != 0)
                    window.Top = screen.Y;
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }

        window.Width = width;
        window.Height = height;
    }

    private void FinishMessagesResize(Window window)
    {
        if (!_messagePopupResizing)
            return;
        _messagePopupResizing = false;
        _messageResizeEdges = 0;
        Mouse.OverrideCursor = null;
        window.Cursor = null;
        if (Mouse.Captured == window)
            window.ReleaseMouseCapture();
        if (!ReferenceEquals(_messagePopup, window))
            return;

        var width = window.Width;
        var height = window.Height;
        if (double.IsNaN(width) || width < 1)
            width = window.ActualWidth;
        if (double.IsNaN(height) || height < 1)
            height = window.ActualHeight;
        var moved = Math.Abs(width - _messageResizeWidth) >= 0.5 || Math.Abs(height - _messageResizeHeight) >= 0.5;
        if (moved)
            RememberCurrentMessagesSize(width, height);
        if (!_messagePopupHover)
            return;
        if (window.IsMouseOver)
        {
            _messagePopupInside = true;
            CancelMessagesHide();
            return;
        }

        ScheduleMessagesHide();
    }

    // The panel fit must not write these. A finished drag is the only writer.
    private void RememberCurrentMessagesSize(double width, double height)
    {
        width = Math.Round(width);
        height = Math.Round(height);
        if (width < MessageSizeMinWidth || height < MessageSizeMinHeight)
            return;
        var panel = _messagePopupPanel;
        if (panel != null)
        {
            // Flush with this panel means the open was shrunk to fit. Keep a larger saved side.
            if (panel.ActualWidth > 1 && width >= Math.Round(panel.ActualWidth) - 1 && _currentMessagesWidth > width)
                width = _currentMessagesWidth;
            if (panel.ActualHeight > 1 && height >= Math.Round(panel.ActualHeight) - 1 && _currentMessagesHeight > height)
                height = _currentMessagesHeight;
        }

        if (Math.Abs(width - _currentMessagesWidth) < 0.5 && Math.Abs(height - _currentMessagesHeight) < 0.5)
            return;
        _currentMessagesWidth = width;
        _currentMessagesHeight = height;
        if (_saveReady)
            SaveFavoriteLists();
    }

    private static int MessageResizeEdges(Point pos, double width, double height)
    {
        if (width < 1 || height < 1 || pos.X < -MessageResizeBand || pos.Y < -MessageResizeBand)
            return 0;
        if (pos.X > width + MessageResizeBand || pos.Y > height + MessageResizeBand)
            return 0;
        var edges = 0;
        if (pos.X <= MessageResizeBand)
            edges |= MessageEdgeLeft;
        else if (pos.X >= width - MessageResizeBand)
            edges |= MessageEdgeRight;
        if (pos.Y <= MessageResizeBand)
            edges |= MessageEdgeTop;
        else if (pos.Y >= height - MessageResizeBand)
            edges |= MessageEdgeBottom;
        return edges;
    }

    private static Cursor MessageResizeCursor(int edges)
    {
        var horizontal = (edges & (MessageEdgeLeft | MessageEdgeRight)) != 0;
        var vertical = (edges & (MessageEdgeTop | MessageEdgeBottom)) != 0;
        if (horizontal && vertical)
        {
            var northwest = (edges & MessageEdgeLeft) != 0 && (edges & MessageEdgeTop) != 0
                || (edges & MessageEdgeRight) != 0 && (edges & MessageEdgeBottom) != 0;
            return northwest ? Cursors.SizeNWSE : Cursors.SizeNESW;
        }

        if (horizontal)
            return Cursors.SizeWE;
        if (vertical)
            return Cursors.SizeNS;
        return Cursors.Arrow;
    }

    private void PlaceMessagesPopup(Window window, FrameworkElement anchor, FrameworkElement panel, bool alwaysCenter)
    {
        if (_messagePopupResizing || PresentationSource.FromVisual(panel) == null)
            return;
        var hostW = panel.ActualWidth;
        var hostH = panel.ActualHeight;
        if (hostW < 1 || hostH < 1)
            return;
        var popW = window.ActualWidth > 1 ? window.ActualWidth : window.Width;
        var popH = window.ActualHeight > 1 ? window.ActualHeight : window.Height;
        if (popW < 1 || popH < 1 || double.IsNaN(popW) || double.IsNaN(popH))
            return;
        if (popW > hostW || popH > hostH)
        {
            // Fit this open. Leave CurrentMessagesWidth and CurrentMessagesHeight alone.
            window.SizeToContent = SizeToContent.Manual;
            window.Width = Math.Min(popW, hostW);
            window.Height = Math.Min(popH, hostH);
            popW = window.Width;
            popH = window.Height;
            if (_messagePopupBody != null)
                _messagePopupBody.ClearValue(FrameworkElement.WidthProperty);
            if (_messagePopupScroll != null)
                _messagePopupScroll.MaxHeight = double.PositiveInfinity;
        }

        double x = 0;
        double y = 0;
        var beside = false;
        if (!alwaysCenter && PresentationSource.FromVisual(anchor) != null && anchor.ActualWidth > 0)
        {
            try
            {
                var row = anchor.TranslatePoint(new Point(0, 0), panel);
                var tryX = row.X + anchor.ActualWidth + 8;
                var tryY = row.Y;
                if (tryX >= 0 && tryY >= 0 && tryX + popW <= hostW && tryY + popH <= hostH)
                {
                    x = tryX;
                    y = tryY;
                    beside = true;
                }
            }
            catch (InvalidOperationException)
            {
                beside = false;
            }
        }

        if (!beside)
        {
            x = Math.Max(0, (hostW - popW) / 2);
            y = Math.Max(0, (hostH - popH) / 2);
        }

        x = Math.Max(0, Math.Min(x, Math.Max(0, hostW - popW)));
        y = Math.Max(0, Math.Min(y, Math.Max(0, hostH - popH)));
        var screen = panel.PointToScreen(new Point(x, y));
        window.Left = screen.X;
        window.Top = screen.Y;
    }

    private void NoteMessagesPopupUnderPointer(Window window)
    {
        var pos = Mouse.GetPosition(window);
        if (pos.X < 0 || pos.Y < 0 || pos.X > window.ActualWidth || pos.Y > window.ActualHeight)
            return;
        _messagePopupInside = true;
        CancelMessagesHide();
    }

    private void AttachMessagesPopupFollow(Window owner, FrameworkElement panel)
    {
        DetachMessagesPopupFollow();
        _messagePopupOwner = owner;
        _messagePopupPanel = panel;
        owner.LocationChanged += FollowMessagesPopup;
        owner.SizeChanged += FollowMessagesPopupSize;
        panel.SizeChanged += FollowMessagesPopupSize;
    }

    private void DetachMessagesPopupFollow()
    {
        if (_messagePopupOwner != null)
        {
            _messagePopupOwner.LocationChanged -= FollowMessagesPopup;
            _messagePopupOwner.SizeChanged -= FollowMessagesPopupSize;
        }

        if (_messagePopupPanel != null)
            _messagePopupPanel.SizeChanged -= FollowMessagesPopupSize;
        _messagePopupOwner = null;
        _messagePopupPanel = null;
    }

    private void FollowMessagesPopup(object? sender, EventArgs e)
    {
        if (_messagePopup == null || _messageAnchor == null || _messagePopupPanel == null)
            return;
        PlaceMessagesPopup(_messagePopup, _messageAnchor, _messagePopupPanel, MessagesPopupCenters(_messageAnchor));
    }

    private void FollowMessagesPopupSize(object sender, SizeChangedEventArgs e) => FollowMessagesPopup(sender, e);

    private void MessagesPopup_Deactivated(object? sender, EventArgs e)
    {
        if (!_messagePopupReady || _messagePopupHover)
            return;
        CloseMessagesPopup();
    }

    private void MessagesPopup_Closed(object? sender, EventArgs e)
    {
        if (sender is Window window)
            window.Closed -= MessagesPopup_Closed;
        if (_messagePopup == null)
            return;
        CloseMessagesPopup();
    }

    private void ScheduleMessagesHide()
    {
        if (!_messagePopupHover || _messagePopupResizing)
            return;
        _messagePopupHide ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _messagePopupHide.Stop();
        _messagePopupHide.Tick -= HideMessagesPopup;
        _messagePopupHide.Tick += HideMessagesPopup;
        _messagePopupHide.Start();
    }

    private void CancelMessagesHide()
    {
        _messagePopupHide?.Stop();
    }

    private void HideMessagesPopup(object? sender, EventArgs e)
    {
        _messagePopupHide?.Stop();
        if (_messagePopupInside || _messagePopupResizing)
            return;
        CloseMessagesPopup();
    }

    private void CloseMessagesPopup()
    {
        CancelMessagesHide();
        if (_messageRestAnchor != null && ReferenceEquals(_messageRestAnchor, _messageAnchor))
            CancelMessagesRest();
        var resizing = _messagePopupResizing;
        _messagePopupResizing = false;
        _messageResizeEdges = 0;
        if (resizing || Mouse.OverrideCursor != null)
            Mouse.OverrideCursor = null;
        if (Mouse.Captured is Window captured && ReferenceEquals(captured, _messagePopup))
            captured.ReleaseMouseCapture();
        _messagePopupInside = false;
        _messagePopupHover = false;
        _messagePopupReady = false;
        _messagePopupBody = null;
        _messagePopupScroll = null;
        if (_messageTipHost != null)
        {
            ToolTipService.SetIsEnabled(_messageTipHost, true);
            _messageTipHost = null;
        }

        DetachMessagesPopupFollow();
        var window = _messagePopup;
        _messagePopup = null;
        _messageAnchor = null;
        if (window == null)
            return;
        window.Closed -= MessagesPopup_Closed;
        window.Deactivated -= MessagesPopup_Deactivated;
        window.PreviewMouseMove -= MessagesPopup_ResizeMove;
        window.PreviewMouseLeftButtonDown -= MessagesPopup_ResizeDown;
        window.PreviewMouseLeftButtonUp -= MessagesPopup_ResizeUp;
        window.LostMouseCapture -= MessagesPopup_ResizeLost;
        window.MouseLeave -= MessagesPopup_ResizeLeave;
        if (!window.IsVisible)
            return;
        try
        {
            window.Close();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private List<ChatMessage> RecentMessages(string name)
    {
        var found = new List<(DateTime At, string Time, ChatMessage Message)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Take(IEnumerable<ChatMessage> rows)
        {
            foreach (var row in rows)
            {
                if (!(row.User ?? "").Equals(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                var text = (row.Text ?? "").Trim();
                if (text.Length == 0)
                    continue;
                var key = LogStamp.MinuteKey(row.Time ?? "") + "\u001f" + text;
                if (!seen.Add(key))
                    continue;
                var at = LogStamp.TryRead(row.Time ?? "", out var stamp) ? stamp : DateTime.MinValue;
                found.Add((at, row.Time ?? "", row));
            }
        }

        Take(Messages);
        Take(_ircRows);
        Take(SavedLog);
        Take(Copied);
        return found
            .OrderBy(item => item.At)
            .ThenBy(item => item.Time, StringComparer.Ordinal)
            .TakeLast(10)
            .Select(item => item.Message)
            .ToList();
    }

    private void RememberCommunityTotal(string communityId, string who, int total)
    {
        if (total <= 0)
            return;
        if (communityId.Length > 0)
            _communityTotals[communityId] = total;
        foreach (var ping in _gifts)
        {
            if (ping.NoticeId is not ("submysterygift" or "subgift" or "anonsubgift"))
                continue;
            if (ping.GiftTotal is > 0)
                continue;
            var idMatch = communityId.Length > 0
                && ping.CommunityGiftId.Length > 0
                && ping.CommunityGiftId.Equals(communityId, StringComparison.Ordinal);
            if (ping.CommunityGiftId.Length > 0 && communityId.Length > 0 && !idMatch)
                continue;
            var mystery = ping.NoticeId == "submysterygift"
                && who.Length > 0
                && ping.Nick.Equals(who, StringComparison.OrdinalIgnoreCase)
                && (DateTime.UtcNow - ping.Opened).TotalSeconds < 90;
            if (!idMatch && !mystery)
                continue;
            SetGiftTotal(ping, total);
        }
    }

    private void SetGiftTotal(GiftPing ping, int total)
    {
        if (total <= 0)
            return;
        if (ping.GiftTotal is int have && have > 0)
            return;
        ping.GiftTotal = total;
        if (ping.NoticeId is "subgift" or "anonsubgift")
            ping.NoticeId = "submysterygift";
        if (!ping.Replied || ping.Label == null)
            return;
        ping.Label.Text = GiftDoneLabel(ping);
        if (ping.Button != null)
            ping.Button.ToolTip = GiftTip(ping);
    }

    private void RefreshGiftClocks()
    {
        foreach (var ping in _gifts)
        {
            if (ping.Clock != null)
                ping.Clock.Text = GiftClock(ping);
            if (ping.Replied && ping.Label == null && ping.Button != null)
                ping.Button.Content = GiftClock(ping) + "  " + GiftDoneLabel(ping);
            if (ping.Button != null)
                ping.Button.ToolTip = GiftTip(ping);
        }
    }

    private static string GiftDonePhrase(GiftPing ping)
    {
        switch (ping.NoticeId)
        {
            case "sub":
                return "Subscribed";
            case "resub":
                return "Resubbed";
            case "subgift":
            case "anonsubgift":
            case "submysterygift":
            case "standardpayforward":
            case "communitypayforward":
                if (ping.GiftTotal is int count && count > 0)
                    return count == 1 ? "Gifted 1 sub" : "Gifted " + count + " subs";
                return "Gifted";
            case "giftpaidupgrade":
            case "anongiftpaidupgrade":
                return "Continued";
            case "primepaidupgrade":
                return "Upgraded";
            default:
                return "Replied";
        }
    }

    private static string GiftDoneLabel(GiftPing ping)
    {
        var phrase = GiftDonePhrase(ping);
        return ping.Nick.Length == 0 ? phrase : ping.Nick + "  " + phrase;
    }

    private static string GiftClock(GiftPing ping)
    {
        var local = ping.Arrived.ToLocalTime();
        return local.ToString(LogStamp.TwelveHour ? "h:mm:ss tt" : "HH:mm:ss", CultureInfo.InvariantCulture);
    }

    private static string GiftTip(GiftPing ping)
    {
        var when = GiftClock(ping);
        if (!ping.Replied)
            return when + "  " + ping.Reply + "\nHold Shift and click to clear it.";
        return when + "  " + GiftDonePhrase(ping) + ". This one stays here so it is not sent again.\nHold Shift and click to clear it.";
    }

    private void RememberNoticeForLog(IrcChatLine line, string nick)
    {
        if (!_saveDailyLogs)
            return;
        var noticeId = line.NoticeId ?? "";
        if (noticeId.Length == 0)
            return;
        var at = line.At.ToLocalTime().DateTime;
        if (NoticeAlreadyLogged(nick, at, noticeId))
            return;
        var text = (line.Text ?? "").Trim();
        if (text.Length == 0)
            return;
        var msg = new ChatMessage
        {
            Platform = "twitch",
            User = nick.Equals("Anonymous", StringComparison.OrdinalIgnoreCase) ? "Anonymous" : nick,
            Text = text,
            Time = at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ChannelRole = "system",
            NoticeType = CanonicalNoticeType(noticeId),
            NoticeNick = nick
        };
        _noticeLog.Add(msg);
        ChatLog.Enqueue(msg);
        if (!_historyReady)
            return;
        ApplyLook(msg);
        if (QueueUnseenHighlight(msg, remember: true))
            NoteHighlightArrival();
    }

    private bool NoticeAlreadyLogged(string nick, DateTime at, string noticeId)
    {
        var family = NoticeFamily(noticeId);
        bool Same(ChatMessage msg)
        {
            if (!LogStamp.TryRead(msg.Time, out var stamp) || Math.Abs((stamp - at).TotalSeconds) > 90)
                return false;
            var id = NoticeIdFrom(msg);
            if (id.Length == 0 || NoticeFamily(id) != family)
                return false;
            if (string.Equals(msg.User, nick, StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(msg.NoticeNick, nick, StringComparison.OrdinalIgnoreCase))
                return true;
            return TrySubGiftActor(msg.Text ?? "", out var actor) && actor.Equals(nick, StringComparison.OrdinalIgnoreCase);
        }

        var start = Math.Max(0, Messages.Count - 400);
        for (var i = Messages.Count - 1; i >= start; i--)
        {
            if (Same(Messages[i]))
                return true;
        }

        foreach (var msg in _noticeLog)
        {
            if (Same(msg))
                return true;
        }

        return false;
    }

    private static string CanonicalNoticeType(string noticeId) => noticeId.ToLowerInvariant() switch
    {
        "subgift" or "anonsubgift" => "sub_gift",
        "submysterygift" => "community_sub_gift",
        "giftpaidupgrade" or "anongiftpaidupgrade" => "gift_paid_upgrade",
        "bitsbadgetier" => "bits_badge_tier",
        _ => noticeId
    };

    private static bool NoticeWorthLogging(string noticeId) =>
        NoticeFamily(noticeId) is "sub" or "raid" or "announcement" or "bits";

    private static string NoticeFamily(string noticeId) => noticeId.ToLowerInvariant() switch
    {
        "sub" or "resub" or "subgift" or "anonsubgift" or "submysterygift"
            or "giftpaidupgrade" or "anongiftpaidupgrade" or "primepaidupgrade"
            or "standardpayforward" or "communitypayforward"
            or "sub_gift" or "community_sub_gift" or "gift_paid_upgrade"
            or "shared_chat_sub" or "shared_chat_resub" or "shared_chat_sub_gift"
            or "shared_chat_community_sub_gift" or "shared_chat_gift_paid_upgrade" => "sub",
        "raid" or "unraid" or "shared_chat_raid" => "raid",
        "announcement" or "shared_chat_announcement" => "announcement",
        "bitsbadgetier" or "bits_badge_tier" or "shared_chat_bits_badge_tier" => "bits",
        _ => noticeId.ToLowerInvariant()
    };

    private static string NoticeIdFrom(ChatMessage msg)
    {
        var kind = (msg.NoticeType ?? "").Trim();
        if (kind.Length > 0)
        {
            foreach (var item in Notices.Kinds)
            {
                if (item.Id.Equals(kind, StringComparison.OrdinalIgnoreCase))
                    return item.Id;
            }

            var mapped = kind switch
            {
                "sub" or "shared_chat_sub" => "sub",
                "resub" or "shared_chat_resub" => "resub",
                "sub_gift" or "shared_chat_sub_gift" => "subgift",
                "community_sub_gift" or "shared_chat_community_sub_gift" => "submysterygift",
                "gift_paid_upgrade" or "shared_chat_gift_paid_upgrade" => "giftpaidupgrade",
                "raid" or "shared_chat_raid" => "raid",
                "announcement" or "shared_chat_announcement" => "announcement",
                "bits_badge_tier" or "shared_chat_bits_badge_tier" => "bitsbadgetier",
                _ => ""
            };
            if (mapped.Length > 0)
                return mapped;
        }

        if (!msg.IsSystemNotice)
            return "";
        var text = msg.Text ?? "";
        if (text.Contains(" is raiding", StringComparison.OrdinalIgnoreCase) || text.Equals("A raid.", StringComparison.OrdinalIgnoreCase))
            return "raid";
        if (text.StartsWith("Announcement.", StringComparison.OrdinalIgnoreCase))
            return "announcement";
        if (text.Contains("gift", StringComparison.OrdinalIgnoreCase) && text.Contains("sub", StringComparison.OrdinalIgnoreCase))
        {
            if (text.StartsWith("an anonymous", StringComparison.OrdinalIgnoreCase))
                return "anonsubgift";
            if (text.Contains("is gifting", StringComparison.OrdinalIgnoreCase) || text.Contains("community", StringComparison.OrdinalIgnoreCase))
                return "submysterygift";
            return "subgift";
        }

        if (text.Contains("resubscribed", StringComparison.OrdinalIgnoreCase))
            return "resub";
        if (text.Contains("subscribed", StringComparison.OrdinalIgnoreCase))
            return "sub";
        return "";
    }

    private static string GiftButtonKey(string noticeId, string nick, DateTimeOffset arrived)
    {
        var local = arrived.ToLocalTime();
        return NoticeFamily(noticeId)
            + "\u001f"
            + (nick ?? "").Trim().TrimStart('@').ToLowerInvariant()
            + "\u001f"
            + local.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
    }

    private void RestoreGiftButtons(IReadOnlyList<ChatMessage> lines)
    {
        ReadNoticeRows();
        foreach (var msg in lines)
        {
            var noticeId = NoticeIdFrom(msg);
            if (noticeId.Length == 0 || !LogStamp.TryRead(msg.Time, out var at))
                continue;
            var nick = NoticeButtonNick(msg, noticeId);
            if (nick.Length == 0)
                continue;
            var when = new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Local));
            var key = GiftButtonKey(noticeId, nick, when);
            if (_dismissedGiftKeys.Contains(key) || _gifts.Any(ping => ping.Key == key))
                continue;
            var choice = _notices.FirstOrDefault(item => item.Id.Equals(noticeId, StringComparison.OrdinalIgnoreCase));
            if (choice == null || !choice.ReplyOn || choice.Reply.Trim().Length == 0)
                continue;
            AddReplyButton(
                nick,
                FillNoticeReply(choice.Reply, nick),
                GiftCountFrom(msg),
                noticeId: noticeId,
                arrived: when,
                announce: false);
        }
    }

    private static string NoticeButtonNick(ChatMessage msg, string noticeId)
    {
        if (TrySubGiftActor(msg.Text ?? "", out var actor) && actor.Length > 0)
            return actor.Equals("anonymous", StringComparison.OrdinalIgnoreCase) ? "Anonymous" : actor;
        var user = (msg.User ?? "").Trim().TrimStart('@');
        if (user.Length == 0 || user.Equals("System", StringComparison.OrdinalIgnoreCase))
            return noticeId.StartsWith("anon", StringComparison.OrdinalIgnoreCase) ? "Anonymous" : "";
        return user;
    }

    private static int GiftCountFrom(ChatMessage msg)
    {
        var text = msg.Text ?? "";
        var match = System.Text.RegularExpressions.Regex.Match(text, @"\b(\d+)\s+subs?\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0)
            return count;
        return 0;
    }

    private void TrimGiftButtons()
    {
        for (var i = _gifts.Count - 1; i >= 0; i--)
        {
            var ping = _gifts[i];
            var key = ping.Key.Length > 0 ? ping.Key : GiftButtonKey(ping.NoticeId, ping.Nick, ping.Arrived);
            var at = ping.Arrived.ToLocalTime().DateTime;
            if (_dismissedGiftKeys.Contains(key) || (ping.Arrived.Year >= 2000 && at < _windowStart))
                DropGiftButton(ping);
        }

        if (_gifts.Count == 0 && _highlightFeed == "gifts")
            GiftHost.Visibility = Visibility.Collapsed;
    }

    private void ClearGiftButton(GiftPing ping)
    {
        var key = ping.Key.Length > 0 ? ping.Key : GiftButtonKey(ping.NoticeId, ping.Nick, ping.Arrived);
        if (key.Length > 0)
            _dismissedGiftKeys.Add(key);
        DropGiftButton(ping);
        if (_gifts.Count == 0 && _highlightFeed == "gifts")
            GiftHost.Visibility = Visibility.Collapsed;
        if (_currentTab == "highlights" && _highlightFeed == "gifts")
            HighlightFeedStatus.Text = HighlightFeedText();
        NoteHighlightArrival();
        StatusText.Text = "Cleared 1.";
    }

    private void ClearGiftButtons()
    {
        _gifts.Clear();
        _giftFolds.Clear();
        _giftChimed.Clear();
        GiftButtons.Children.Clear();
        if (_highlightFeed == "gifts")
            GiftHost.Visibility = Visibility.Collapsed;
    }

    // Puts reply buttons back after Gifts/Subs Clear. Shift+Reset rebuild drops this undo.
    private int RestoreClearedGifts()
    {
        var back = _clearedGifts.Count;
        foreach (var ping in _clearedGifts)
        {
            var key = ping.Key.Length > 0 ? ping.Key : GiftButtonKey(ping.NoticeId, ping.Nick, ping.Arrived);
            if (key.Length > 0)
                _dismissedGiftKeys.Remove(key);
            if (_gifts.Any(item => ReferenceEquals(item, ping)))
                continue;
            _gifts.Add(ping);
            if (ping.Button != null && ping.Button.Parent == null)
                GiftButtons.Children.Add(ping.Button);
        }

        foreach (var (key, ping) in _clearedGiftFolds)
        {
            if (_gifts.Contains(ping))
                _giftFolds[key] = ping;
        }

        _clearedGifts.Clear();
        _clearedGiftFolds.Clear();
        if (_gifts.Count > 0 && _highlightFeed == "gifts")
            GiftHost.Visibility = Visibility.Visible;
        return back;
    }

    private void ForgetClearedGifts()
    {
        _clearedGifts.Clear();
        _clearedGiftFolds.Clear();
    }

    private void DropGiftButton(GiftPing ping)
    {
        _gifts.Remove(ping);
        if (ping.Button != null)
            GiftButtons.Children.Remove(ping.Button);
        var drop = new List<string>();
        foreach (var pair in _giftFolds)
        {
            if (ReferenceEquals(pair.Value, ping))
                drop.Add(pair.Key);
        }

        foreach (var key in drop)
            _giftFolds.Remove(key);
    }

    private sealed class GiftPing
    {
        public string Key { get; set; } = "";
        public string Nick { get; init; } = "";
        public string Reply { get; set; } = "";
        public string NoticeId { get; set; } = "";
        public string CommunityGiftId { get; set; } = "";
        public int? GiftTotal { get; set; }
        public int Mass { get; set; }
        public DateTime Opened { get; set; }
        public DateTimeOffset Arrived { get; set; }
        public List<string> Recipients { get; } = new();
        public bool Replied { get; set; }
        public Button? Button { get; set; }
        public TextBlock? Label { get; set; }
        public TextBlock? Clock { get; set; }
    }
}
