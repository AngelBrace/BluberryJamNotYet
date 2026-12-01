using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BluberryJam;

public partial class MainWindow
{
    private readonly List<Image> _replyButtonGifs = new();

    internal static StackPanel ReplyEmoteBar(TextBox box)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        bar.Children.Add(ReplyEmoteBtn("✦", box, 16, "Custom buttons. The popup stays open so you can click them as many times as you want."));
        bar.Children.Add(ReplyEmoteBtn("★", box, 12, "Fave emotes."));
        bar.Children.Add(ReplyEmoteBtn("⚡", box, 12, "Quick emotes."));
        bar.Children.Add(ReplyEmoteBtn("☺", box, 16, "Emotes, emoji, and ASCII."));
        return bar;
    }

    private static Button ReplyEmoteBtn(string label, TextBox box, double size, string tip)
    {
        return new Button
        {
            Content = label,
            Tag = box,
            Height = 26,
            MinWidth = 30,
            Padding = new Thickness(6, 0, 6, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = size,
            FontFamily = new FontFamily("Segoe UI Symbol"),
            ToolTip = tip
        };
    }

    private bool TryReplyBox(object sender, out TextBox box)
    {
        box = null!;
        if (sender is FrameworkElement { Tag: TextBox target })
        {
            box = target;
            return true;
        }

        return false;
    }

    private void SetReplyEmoteTarget(TextBox box)
    {
        _replyEmoteBox = box;
        CloseReplyMinorPopups();
    }

    private void ReplyDiamond_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReplyBox(sender, out var box))
            return;
        SetReplyEmoteTarget(box);
        if (sender is not UIElement target)
            return;
        if (ReplyButtonsPopup.IsOpen && ReferenceEquals(ReplyButtonsPopup.PlacementTarget, target))
        {
            ReplyButtonsPopup.IsOpen = false;
            return;
        }

        ReplyButtonsPopup.PlacementTarget = target;
        PaintReplyCustomButtons();
        ReplyButtonsPopup.IsOpen = true;
        StatusText.Text = "Pick a custom button.";
    }

    private void ReplyFave_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReplyBox(sender, out var box))
            return;
        SetReplyEmoteTarget(box);
        if (sender is not UIElement target)
            return;
        ReplyFavePopup.PlacementTarget = target;
        PaintReplyTokenList(ReplyFaveTiles, IrcComposer.Fave);
        ReplyFavePopup.IsOpen = !ReplyFavePopup.IsOpen;
        if (ReplyFavePopup.IsOpen)
            StatusText.Text = "Pick a fave emote.";
    }

    private void ReplyQuick_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReplyBox(sender, out var box))
            return;
        SetReplyEmoteTarget(box);
        if (sender is not UIElement target)
            return;
        ReplyQuickPopup.PlacementTarget = target;
        PaintReplyTokenList(ReplyQuickTiles, IrcComposer.Quick);
        ReplyQuickPopup.IsOpen = !ReplyQuickPopup.IsOpen;
        if (ReplyQuickPopup.IsOpen)
            StatusText.Text = "Pick a quick emote.";
    }

    private void ReplyCatalog_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReplyBox(sender, out var box))
            return;
        _replyEmoteBox = box;
        if (EmotePickerPopup.IsOpen)
        {
            EmotePickerPopup.IsOpen = false;
            return;
        }

        OpenEmoteCatalogCore();
        StatusText.Text = "Pick an emote.";
    }

    private void ReplyFaveClose_Click(object sender, RoutedEventArgs e) => ReplyFavePopup.IsOpen = false;

    private void ReplyQuickClose_Click(object sender, RoutedEventArgs e) => ReplyQuickPopup.IsOpen = false;

    private void ReplyButtonsClose_Click(object sender, RoutedEventArgs e) => ReplyButtonsPopup.IsOpen = false;

    private void CloseReplyMinorPopups()
    {
        ReplyFavePopup.IsOpen = false;
        ReplyQuickPopup.IsOpen = false;
        ReplyButtonsPopup.IsOpen = false;
    }

    private void PaintReplyTokenList(Panel panel, IReadOnlyList<string> tokens)
    {
        panel.Children.Clear();
        EmoteCatalog.Reload();
        foreach (var token in tokens)
        {
            var tile = EmoteCatalog.Describe(token);
            panel.Children.Add(EmoteTileButton(tile, PickReplyEmote, animate: true));
        }
    }

    private void PickReplyEmote(EmoteTile tile)
    {
        if (_replyEmoteBox == null)
            return;
        InsertReplyToken(_replyEmoteBox, tile.Token);
        NoteEmoteRecent(tile.Token);
        SaveReplyEmoteTarget(_replyEmoteBox);
        StatusText.Text = $"Added {tile.Name} to the line.";
    }

    private void NoteEmoteRecent(string token)
    {
        _emoteRecent.RemoveAll(item => item.Equals(token, StringComparison.Ordinal));
        _emoteRecent.Insert(0, token);
        if (_emoteRecent.Count > 30)
            _emoteRecent.RemoveAt(30);
    }

    private void SaveReplyEmoteTarget(TextBox? box)
    {
        if (box == null)
            return;
        if (box == TipReplyBox || box == SupportReplyBox)
            SaveFavoriteLists();
        else if (box == ForgetLine)
            SaveForgetDraft();
        else if (box.Tag is NoticeChoice)
            SaveNoticeRows();
    }

    private void InsertReplyEmoteText(string text)
    {
        if (_replyEmoteBox == null)
            return;
        InsertReplyToken(_replyEmoteBox, text);
        SaveReplyEmoteTarget(_replyEmoteBox);
        StatusText.Text = "Added to the line.";
    }

    private void PaintReplyCustomButtons()
    {
        StopReplyButtonGifs();
        _replyButtonGifs.Clear();
        ReplyButtonWrap.Children.Clear();
        EmoteCatalog.Reload();
        foreach (var tail in ForgetCustomButtons)
        {
            tail.RefreshPicture();
            ReplyButtonWrap.Children.Add(ReplyCustomButton(tail));
        }

        ReplyButtonsEmpty.Visibility = ForgetCustomButtons.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ReplyButtonsPopup.IsOpen)
            PlayReplyButtonGifs();
    }

    private void PlayReplyButtonGifs()
    {
        if (!ReplyButtonsPopup.IsOpen)
            return;
        foreach (var image in _replyButtonGifs)
        {
            if (image.Tag is string path)
                PlayGif(image, path, true);
        }
    }

    private void StopReplyButtonGifs()
    {
        foreach (var image in _replyButtonGifs)
        {
            if (image.Tag is string path)
                PlayGif(image, path, false);
        }
    }

    private Button ReplyCustomButton(ForgetTail tail)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var path = EmoteCatalog.FileFor(tail.Label);
        ImageSource? picture = path != null ? EmoteCatalog.Frame(path) : tail.Face;
        if (picture != null)
        {
            var image = new Image
            {
                Width = 22,
                Height = 22,
                Margin = new Thickness(0, 0, 6, 0),
                Stretch = Stretch.Uniform,
                Source = picture,
                Tag = path
            };
            if (path != null && path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                _replyButtonGifs.Add(image);
            row.Children.Add(image);
        }

        if (tail.Face == null || path != null)
            row.Children.Add(new TextBlock { Text = tail.Label, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Emoji") });
        var button = new Button
        {
            Content = row,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 4, 4),
            ToolTip = tail.Tip
        };
        button.Click += (_, _) =>
        {
            InsertReplyEmoteText(tail.Insert);
            LoadCreateFrom(tail);
        };
        return button;
    }
}