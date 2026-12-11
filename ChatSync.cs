using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private ChatMessage? _picked;
    private ChatMessage? _jumped;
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
            e.Handled = true;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                return;
            if (FindMessage(row) is { } highlight)
                AckHighlight(highlight);
            return;
        }

        if (FindMessage(row) is not { } msg)
            return;
        if (msg.Jumped || msg.ReplyCue)
        {
            ClearRowMarks(msg);
            e.Handled = true;
            return;
        }

        if (!IsInside(row, ChatList))
            return;
        PickMessage(msg);
        e.Handled = true;
    }

    private void ChatRow_PreviewRightClick(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
            return;
        if (sender is not FrameworkElement row || !IsInside(row, HighlightFeedList))
            return;
        if (FindMessage(row) is not { } msg)
            return;
        ViewHighlight(msg);
        e.Handled = true;
    }

    private void ClearRowMarks(ChatMessage msg)
    {
        if (msg.Jumped)
        {
            msg.Jumped = false;
            if (ReferenceEquals(_jumped, msg))
                _jumped = null;
        }

        if (!msg.ReplyCue)
            return;
        msg.CueDismissed = true;
        RestyleSpeech(msg);
    }

    private void MarkJumped(ChatMessage msg)
    {
        if (!ReferenceEquals(_jumped, msg))
        {
            if (_jumped != null)
                _jumped.Jumped = false;
            _jumped = msg;
        }

        msg.Jumped = true;
    }

    private void ScrollMessageHome(ChatMessage msg)
    {
        void Try(ItemsControl list)
        {
            if (list.ItemsSource is System.Collections.IList rows && rows.Contains(msg))
                ScrollToMessage(list, msg);
        }

        Try(ChatList);
        Try(DuoTwitchList);
        Try(DuoYouTubeList);
        Try(TwitchIrcList);
        Try(UserList);
        Try(CopiedList);
        Try(LogViewerList);
        Try(PracticeList);
        Try(HighlightFeedList);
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
