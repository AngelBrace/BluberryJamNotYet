using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private ChatMessage? _picked;
    private readonly List<ChatMessage> _held = new();

    private void ChatRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (_swipeMoved || _swipeAnim || sender is not FrameworkElement row)
            return;
        if (IsInside(row, PracticeList))
        {
            if (FindMessage(row) is { } practice)
                OpenPracticeCopy(practice, row);
            e.Handled = true;
            return;
        }

        if (IsInside(row, HighlightFeedList))
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift
                && FindMessage(row) is { } highlight)
                ViewHighlight(highlight);
            e.Handled = true;
            return;
        }

        if (!IsInside(row, ChatList))
            return;
        if (FindMessage(row) is not { } msg)
            return;
        PickMessage(msg);
        e.Handled = true;
    }

    private void PickMessage(ChatMessage msg)
    {
        if (ReferenceEquals(_picked, msg))
        {
            ReleasePick(scroll: true);
            return;
        }

        if (_picked != null)
            _picked.Picked = false;
        _picked = msg;
        msg.Picked = true;
        UpdateLatestText();
        CenterInList(msg);
        StatusText.Text = "Holding new lines. Press Latest to catch up.";
    }

    private void ReleasePick(bool scroll)
    {
        var holding = _picked != null || _held.Count > 0;
        if (_picked != null)
        {
            _picked.Picked = false;
            _picked = null;
        }

        if (_held.Count > 0)
        {
            var ordered = _held
                .Select((msg, index) => (msg, index, at: LogStamp.TryRead(msg.Time, out var time) ? time : DateTime.MaxValue))
                .OrderBy(item => item.at)
                .ThenBy(item => item.index)
                .Select(item => item.msg)
                .ToList();
            _held.Clear();
            foreach (var msg in ordered)
                Messages.Add(msg);
        }

        UpdateLatestText();
        if (!holding)
            return;
        if (scroll)
        {
            ScrollListToEnd(ChatList);
            LatestButton.Visibility = Visibility.Collapsed;
        }

        StatusText.Text = $"{Messages.Count} messages";
    }

    private void UpdateLatestText()
    {
        LatestButton.Content = _held.Count > 0 ? $"Latest ({_held.Count})" : "Latest";
        if (_picked != null || _held.Count > 0)
            LatestButton.Visibility = Visibility.Visible;
    }

    private void CenterInList(ChatMessage msg)
    {
        if (!ChatList.IsVisible)
            return;

        void Center()
        {
            var scroll = ListScroll(ChatList);
            var index = ChatList.Items.IndexOf(msg);
            if (scroll == null || index < 0)
                return;
            scroll.ScrollToVerticalOffset(Math.Max(0, index - scroll.ViewportHeight / 2 + 0.5));
        }

        ScrollToMessage(ChatList, msg);
        Dispatcher.BeginInvoke(Center, DispatcherPriority.Loaded);
    }

    private void CenterPickedInList()
    {
        if (_picked != null)
            Dispatcher.BeginInvoke(() => { if (_picked != null) CenterInList(_picked); }, DispatcherPriority.Loaded);
    }
}
