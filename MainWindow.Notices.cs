using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private readonly List<NoticeChoice> _notices = new();
    private readonly List<GiftPing> _gifts = new();
    private readonly HashSet<string> _giftKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GiftPing> _giftFolds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _giftChimed = new(StringComparer.OrdinalIgnoreCase);
    private bool _giftSingle;
    private bool _noticeFilling;
    private string _replyHome = "";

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
        AddReplyButton(nick, FillNoticeReply(reply, nick));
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
        if (_giftSingle && multi)
        {
            FoldGift(line, nick, gifts);
            return;
        }

        AddReplyButton(nick, FillNoticeReply(choice.Reply, nick), gifts);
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

    private void FoldGift(IrcChatLine line, string nick, int giftCount)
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
            AddReplyButton(nick, reply, giftCount, wrap: true);
            ping = _gifts[^1];
            ping.Mass = line.MassGiftCount > 1 ? line.MassGiftCount : ping.Mass;
            ping.Opened = DateTime.UtcNow;
            RememberRecipient(ping, line.Recipient);
            ShowFold(ping);
            IndexFold(ping, line);
            return;
        }

        if (line.MassGiftCount > ping.Mass)
            ping.Mass = line.MassGiftCount;
        RememberRecipient(ping, line.Recipient);
        EnsureGiftBadge(ping, giftCount);
        ShowFold(ping);
        IndexFold(ping, line);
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
            ping.Button.ToolTip = line;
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

    private void AddReplyButton(string nick, string reply, int giftCount = 0, bool wrap = false)
    {
        var ping = new GiftPing
        {
            Nick = nick,
            Reply = reply,
            Opened = DateTime.UtcNow
        };
        _gifts.Add(ping);
        _lastHighlightMode = "gifts";
        NoteHighlightArrival();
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
        if (ping.Replied)
            return;
        ping.Replied = true;
        if (ping.Label != null)
            ping.Label.Text = ping.Nick + "  Replied";
        else if (ping.Button != null)
            ping.Button.Content = ping.Nick + "  Replied";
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
            ping.Button.ToolTip = "Replied. This one stays here so it is not sent again.";
            return;
        }

        ping.Button.Background = Brushes.Orange;
        ping.Button.Foreground = Brushes.Black;
        ping.Button.ToolTip = ping.Reply;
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
            ? "Every gift, sub, and tip is marked Replied."
            : $"{waiting} replies left. They stay until you click each one.";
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

    private sealed class GiftPing
    {
        public string Nick { get; init; } = "";
        public string Reply { get; set; } = "";
        public int Mass { get; set; }
        public DateTime Opened { get; set; }
        public List<string> Recipients { get; } = new();
        public bool Replied { get; set; }
        public Button? Button { get; set; }
        public TextBlock? Label { get; set; }
    }
}
