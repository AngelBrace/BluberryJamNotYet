using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
                Width = 128,
                Height = 26,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Tag = choice,
                ToolTip = "Two or three bell notes played together."
            };
            foreach (var item in Notices.Chords)
                chord.Items.Add(item.Name);
            chord.SelectedItem = Notices.ChordName(choice.Chord);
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
        var rows = _unseenHighlights.TryGetValue("gifts", out var giftRows) ? giftRows.Count : 0;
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

    private void ShowCurrentMessages(ChatMessage message, FrameworkElement element)
    {
        var name = (message.User ?? "").Trim();
        var lines = RecentMessages(name);
        var words = 0;
        foreach (var msg in Messages)
        {
            if (msg.IsChannelButton || !string.Equals(msg.User, name, StringComparison.OrdinalIgnoreCase))
                continue;
            words += ChatMessage.ReadWords(msg).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }
        var stack = new StackPanel { Width = 500 };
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
        stack.Children.Add(title);
        if (lines.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "No recent messages.",
                Foreground = TryFindResource("ThemeMuted") as Brush ?? Brushes.Gray
            });
        }

        var messages = new StackPanel();
        foreach (var line in lines)
        {
            messages.Children.Add(new TextBlock
            {
                Text = line,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
                Foreground = TryFindResource("ThemeText") as Brush ?? Brushes.White
            });
        }

        var scroll = new ScrollViewer
        {
            MaxHeight = 300,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = messages
        };
        stack.Children.Add(scroll);
        var card = new Border
        {
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = TryFindResource("ThemeWindow") as Brush ?? Brushes.Black,
            BorderBrush = TryFindResource("ThemeBorder") as Brush ?? Brushes.Gray,
            Child = stack
        };
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = element,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse,
            StaysOpen = false,
            AllowsTransparency = true,
            Child = card
        };
        popup.Opened += (_, _) =>
            scroll.Dispatcher.BeginInvoke(() =>
            {
                scroll.UpdateLayout();
                scroll.ScrollToEnd();
            }, DispatcherPriority.ContextIdle);
        popup.IsOpen = true;
    }

    private List<string> RecentMessages(string name)
    {
        var found = new List<(DateTime At, string Time, string Text)>();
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
                found.Add((at, row.Time ?? "", text));
            }
        }

        Take(Messages);
        Take(_ircRows);
        return found
            .OrderBy(item => item.At)
            .ThenBy(item => item.Time, StringComparer.Ordinal)
            .TakeLast(10)
            .Select(item =>
            {
                var clock = LogStamp.RowClock(item.Time);
                return clock.Length == 0 ? item.Text : clock + "  " + item.Text;
            })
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
