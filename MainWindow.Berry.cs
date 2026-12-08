using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BluberryJam;

public partial class MainWindow
{
    private enum BerryHome
    {
        Twitch,
        YouTube,
        Irc
    }

    private static readonly SolidColorBrush BerryGreen = FreezeBerry(Color.FromRgb(51, 204, 51));
    private static readonly SolidColorBrush BerryBlue = FreezeBerry(Color.FromRgb(51, 102, 255));
    private static readonly SolidColorBrush BerryMagenta = FreezeBerry(Color.FromRgb(255, 32, 255));
    private static readonly SolidColorBrush BerryGrey = FreezeBerry(Color.FromRgb(140, 140, 148));
    private static readonly SolidColorBrush BerryGold = FreezeBerry(Color.FromRgb(0xE6, 0xB8, 0x00));

    private static SolidColorBrush FreezeBerry(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static bool BerryChatter(ChatMessage msg)
    {
        if (msg.ChannelRole == "plain" || msg.IsChannelButton)
            return false;
        var name = (msg.User ?? "").Trim();
        return name.Length > 0 && !ForgetMeNotBoard.IsBot(name);
    }

    private ChatPiece BerryPiece(ChatMessage msg, double height)
    {
        return new ChatPiece
        {
            IsBerry = true,
            User = msg.User,
            Foreground = BerryBrushFor(msg),
            ImageHeight = height,
            ShowText = Visibility.Collapsed,
            ShowImage = Visibility.Collapsed,
            ShowName = Visibility.Collapsed,
            Tip = "Bluberry Messages"
        };
    }

    private Brush BerryBrushFor(ChatMessage msg)
    {
        var board = BoardFor(msg);
        if (board == null)
            return BrushForState("");
        if (board.IsOwnerName(msg.User) || board.IsOwnerName(msg.Login))
            return BrushForState(board.OwnerInRoom ? ForgetPerson.Gold : ForgetPerson.Blue);
        return BrushForState(board.StateOf(msg.User ?? ""));
    }

    private static Brush BrushForState(string state) => state switch
    {
        ForgetPerson.Gold => BerryGold,
        ForgetPerson.Blue => BerryBlue,
        ForgetPerson.Pink => BerryMagenta,
        ForgetPerson.Grey => BerryGrey,
        _ => BerryGreen
    };

    private void RefreshBerryBrushes()
    {
        Touch(Messages);
        Touch(UserLines);
        Touch(_ircRows);
        Touch(Copied);
        PaintNoteBerries();

        void Touch(IEnumerable<ChatMessage> rows)
        {
            foreach (var msg in rows)
            {
                var brush = BerryBrushFor(msg);
                foreach (var piece in msg.Pieces)
                {
                    if (piece.IsBerry && !ReferenceEquals(piece.Foreground, brush))
                        piece.Foreground = brush;
                }
            }
        }
    }

    private void ShowBerryEditors(BluberryMessageLists? lists)
    {
        var saved = lists ?? new BluberryMessageLists();
        BluberryGreenLines.Text = string.Join('\n', BluberryMessages.Kept(saved.Green, BluberryMessages.DefaultGreen));
        BluberryBlueLines.Text = string.Join('\n', BluberryMessages.Kept(saved.Blue, BluberryMessages.DefaultBlue));
        BluberryMagentaLines.Text = string.Join('\n', BluberryMessages.Kept(saved.Magenta, BluberryMessages.DefaultMagenta));
        BluberryGreyLines.Text = string.Join('\n', BluberryMessages.Kept(saved.Grey, BluberryMessages.DefaultGrey));
    }

    private BluberryMessageLists CurrentBerryLists()
    {
        return new BluberryMessageLists
        {
            Green = BluberryMessages.FromText(BluberryGreenLines.Text),
            Blue = BluberryMessages.FromText(BluberryBlueLines.Text),
            Magenta = BluberryMessages.FromText(BluberryMagentaLines.Text),
            Grey = BluberryMessages.FromText(BluberryGreyLines.Text)
        };
    }

    private void PaintBerrySendMode()
    {
        if (BluberryAutoBtn == null)
            return;
        HighlightTab(BluberryAutoBtn, _bluberryAutoSend);
        HighlightTab(BluberryFillBtn, !_bluberryAutoSend);
        HighlightTab(GiftAutoBtn, _giftAutoSend);
        HighlightTab(GiftFillBtn, !_giftAutoSend);
    }

    private void GiftSendMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || sender is not Button { Tag: string mode })
            return;
        _giftAutoSend = mode != "fill";
        PaintBerrySendMode();
        SaveFavoriteLists();
        StatusText.Text = _giftAutoSend
            ? "Gifts/Subs quick replies send when you tap a line."
            : "Gifts/Subs quick replies fill the send box.";
    }

    private void GiftQuick_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_saveReady)
            SaveFavoriteLists();
    }

    private void BluberrySendMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || sender is not Button { Tag: string mode })
            return;
        _bluberryAutoSend = mode != "fill";
        PaintBerrySendMode();
        SaveFavoriteLists();
        StatusText.Text = _bluberryAutoSend
            ? "Bluberry messages send when you tap a line."
            : "Bluberry messages fill the send box.";
    }

    private void BluberryLines_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_saveReady)
            SaveFavoriteLists();
    }

    private void Berry_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement element)
            return;
        var msg = FindMessage(element);
        if (msg == null)
            return;
        var name = (msg.User ?? "").Trim();
        if (name.Length == 0)
            return;
        var home = msg.FromIrc
            ? BerryHome.Irc
            : msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? BerryHome.YouTube : BerryHome.Twitch;
        OpenBerryPopup(name, msg.Platform, home, element);
    }

    private void OpenBerryPopup(string nick, string platform, BerryHome home, DependencyObject source)
    {
        _berryPopup?.Close();
        var state = (platform.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? _forgetYouTube : _forgetTwitch).StateOf(nick);
        if (string.IsNullOrEmpty(state))
            state = ForgetPerson.Green;
        var list = CurrentBerryLists().ForWord(BluberryMessages.WordForState(state));
        var palette = Themes.Palette(_theme);
        var window = new Window
        {
            Title = "Bluberry Messages",
            Owner = WindowOf(source),
            Width = 420,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(palette.Window),
            Foreground = new SolidColorBrush(palette.Text)
        };
        var stack = new StackPanel { Margin = new Thickness(12) };
        stack.Children.Add(new TextBlock
        {
            Text = "@" + nick.Trim().TrimStart('@'),
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = new SolidColorBrush(palette.Muted)
        });
        if (list.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "No lines for this color.",
                Foreground = new SolidColorBrush(palette.Muted),
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        foreach (var row in list)
        {
            var captured = row;
            var button = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Background = new SolidColorBrush(palette.Bar),
                Foreground = new SolidColorBrush(palette.Text),
                Content = new TextBlock
                {
                    Text = captured,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(palette.Text)
                }
            };
            button.Click += (_, _) =>
            {
                window.Close();
                ApplyBerryRow(nick, platform, home, captured);
            };
            stack.Children.Add(button);
        }

        window.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 480,
            Content = stack
        };
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_berryPopup, window))
                _berryPopup = null;
        };
        _berryPopup = window;
        window.Show();
    }

    private void ApplyBerryRow(string nick, string platform, BerryHome home, string row)
    {
        var parsed = BluberryMessages.Parse(row);
        var board = platform.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? _forgetYouTube : _forgetTwitch;
        var current = board.StateOf(nick);
        if (string.IsNullOrEmpty(current))
            current = ForgetPerson.Green;
        var next = parsed.Color == null ? "" : BluberryMessages.BoardState(parsed.Color);
        if (parsed.Message.Length == 0)
        {
            if (next.Length > 0 && !string.Equals(next, current, StringComparison.Ordinal))
                CommitBerryColor(board, nick, next);
            return;
        }

        if (next.Length > 0 && !string.Equals(next, current, StringComparison.Ordinal))
            CommitBerryColor(board, nick, next);
        var text = BluberryMessages.Fill(parsed.Message, nick);
        if (text.Length == 0)
            return;
        if (_bluberryAutoSend)
            _ = SendBerry(text, home);
        else
            FillBerry(text, home);
    }

    private void CommitBerryColor(ForgetMeNotBoard board, string nick, string state)
    {
        if (!board.PaintState(nick, state))
            return;
        RefreshBerryBrushes();
        RefreshForgetSpeech();
        SaveForgetSession();
        StatusText.Text = nick + " is " + BerryLabel(state) + ".";
    }

    private static string BerryLabel(string state) => state switch
    {
        ForgetPerson.Blue => "Blue - greeted",
        ForgetPerson.Pink => "Magenta - parted",
        ForgetPerson.Grey => "Grey - not tracked",
        _ => "Green - here"
    };

    private void FillBerry(string text, BerryHome home)
    {
        switch (home)
        {
            case BerryHome.YouTube:
                var you = text.Length > 200 ? text[..200] : text;
                DuoYouTubeBox.Text = you;
                DuoYouTubeBox.CaretIndex = DuoYouTubeBox.Text.Length;
                DuoYouTubeBox.Focus();
                break;
            case BerryHome.Irc:
                IrcComposer.SetLine(text);
                break;
            default:
                var twitch = text.Length > 500 ? text[..500] : text;
                DuoTwitchBox.Text = twitch;
                DuoTwitchBox.CaretIndex = DuoTwitchBox.Text.Length;
                DuoTwitchBox.Focus();
                break;
        }

        StatusText.Text = "The reply is in the send box.";
    }

    private async Task SendBerry(string text, BerryHome home)
    {
        switch (home)
        {
            case BerryHome.YouTube:
                var you = text.Length > 200 ? text[..200] : text;
                DuoYouTubeBox.Text = you;
                DuoYouTubeBox.CaretIndex = DuoYouTubeBox.Text.Length;
                if (!DuoYouTubeSend.IsEnabled)
                    StatusText.Text = "The YouTube chat line is busy. Try again.";
                else
                    await SendDuoYouTube();
                break;
            case BerryHome.Irc:
                IrcComposer.SetLine(text, focus: false);
                await IrcComposer.SendLine();
                break;
            default:
                var twitch = text.Length > 500 ? text[..500] : text;
                DuoTwitchBox.Text = twitch;
                DuoTwitchBox.CaretIndex = DuoTwitchBox.Text.Length;
                if (!BluberryJamSend.IsEnabled)
                    StatusText.Text = "The Twitch chat line is busy. Try again.";
                else
                    await SendDuoTwitch();
                break;
        }
    }
}
