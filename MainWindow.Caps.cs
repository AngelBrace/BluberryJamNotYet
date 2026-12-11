using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private enum CapsChoice { Send, Lower, Edit }

    private readonly Dictionary<TextBox, string> _capsPass = new();
    private bool _capsAsking;

    private void NoteCapsTyping(TextBox box)
    {
        if (_capsPass.TryGetValue(box, out var kept) && !string.Equals(kept, box.Text, StringComparison.Ordinal))
            _capsPass.Remove(box);
    }

    // Null means leave the line in the box. Otherwise the text to send.
    private string? ReviewCaps(TextBox box, string text)
    {
        if (!IrcComposer.CapsFilter || text.Length == 0)
            return text;
        if (_capsAsking)
            return null;
        if (_capsPass.TryGetValue(box, out var same) && string.Equals(same, box.Text, StringComparison.Ordinal))
            return text;
        if (!AllCapsLine(text))
            return text;

        var start = box.SelectionStart;
        var length = box.SelectionLength;
        _capsAsking = true;
        CapsChoice choice;
        try
        {
            choice = AskCaps(box, text);
        }
        finally
        {
            _capsAsking = false;
        }

        if (choice == CapsChoice.Edit)
        {
            _capsPass[box] = box.Text;
            box.Dispatcher.BeginInvoke(() =>
            {
                box.Focus();
                Keyboard.Focus(box);
                var max = box.Text.Length;
                box.SelectionStart = Math.Min(start, max);
                box.SelectionLength = Math.Min(length, Math.Max(0, max - box.SelectionStart));
            });
            return null;
        }

        _capsPass.Remove(box);
        return choice == CapsChoice.Lower ? text.ToLowerInvariant() : text;
    }

    private CapsChoice AskCaps(TextBox box, string message)
    {
        // The compose box's own window. The main window is the Desktop while panels are popped out,
        // so it is the owner only when the box is already in it. ShowDialog disables every window
        // and Windows then activates that Desktop; Show keeps the panel in front, like Bluberry Messages.
        var owner = WindowOf(box);
        var dialog = new Window
        {
            Title = "All Caps Warning",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "ThemeWindow");
        dialog.SetResourceReference(Window.ForegroundProperty, "ThemeText");
        dialog.Resources = FloatTheme();
        dialog.SourceInitialized += (_, _) => PaintTitleBar(dialog);

        var heading = new TextBlock
        {
            Text = "All Caps Warning",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(16, 16, 16, 8),
            Focusable = true
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        var body = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            Margin = new Thickness(16, 0, 16, 12)
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        var scroller = new ScrollViewer
        {
            Content = body,
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var choice = CapsChoice.Edit;
        var send = CapsButton("Send Normally");
        var lower = CapsButton("Send Lowercase");
        var edit = CapsButton("Edit");
        edit.IsCancel = true;
        send.Click += (_, _) =>
        {
            choice = CapsChoice.Send;
            dialog.Close();
        };
        lower.Click += (_, _) =>
        {
            choice = CapsChoice.Lower;
            dialog.Close();
        };
        edit.Click += (_, _) =>
        {
            choice = CapsChoice.Edit;
            dialog.Close();
        };
        var buttons = new UniformGrid { Columns = 3, Margin = new Thickness(12, 0, 12, 16) };
        buttons.Children.Add(send);
        buttons.Children.Add(lower);
        buttons.Children.Add(edit);
        var root = new DockPanel();
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(heading);
        root.Children.Add(buttons);
        root.Children.Add(scroller);
        dialog.Content = root;
        dialog.ContentRendered += (_, _) => heading.Focus();
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            choice = CapsChoice.Edit;
            e.Handled = true;
            dialog.Close();
        };

        var open = true;
        var restoring = false;
        dialog.Closing += (_, _) => open = false;
        var frame = new DispatcherFrame();
        dialog.Closed += (_, _) => frame.Continue = false;
        // Owned by the compose window, so the warning stays above that panel. If the Desktop
        // still takes the foreground, put the warning back on the panel the user was typing in.
        void KeepOnPanel()
        {
            if (!open || restoring || ReferenceEquals(owner, this))
                return;
            if (!IsActive || dialog.IsActive)
                return;
            restoring = true;
            dialog.Activate();
            Dispatcher.BeginInvoke(() => restoring = false, DispatcherPriority.ApplicationIdle);
        }

        dialog.Deactivated += (_, _) => Dispatcher.BeginInvoke(KeepOnPanel, DispatcherPriority.Input);
        if (!ReferenceEquals(owner, this))
            owner.Activate();
        dialog.Show();
        Dispatcher.BeginInvoke(KeepOnPanel, DispatcherPriority.Input);
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            if (dialog.IsVisible)
                dialog.Close();
        }

        return choice;
    }

    private static Button CapsButton(string label) => new()
    {
        Content = label,
        Margin = new Thickness(4, 0, 4, 0),
        Padding = new Thickness(8, 4, 8, 4),
        MinHeight = 28
    };

    // A qualifying word has at least two letters and every letter is uppercase.
    // Title case (Hello) does not qualify. Digits, emoji, and punctuation are not letters and split words.
    // The warning fires only when one sentence has more than one qualifying word.
    private static bool AllCapsLine(string text)
    {
        var shouts = 0;
        var wordLetters = 0;
        var wordUpper = 0;

        void CloseWord()
        {
            if (wordLetters >= 2 && wordUpper == wordLetters)
                shouts++;
            wordLetters = 0;
            wordUpper = 0;
        }

        foreach (var c in text)
        {
            if (c is '.' or '!' or '?' or '\n' or '\r')
            {
                CloseWord();
                if (shouts > 1)
                    return true;
                shouts = 0;
                continue;
            }

            if (!char.IsLetter(c))
            {
                CloseWord();
                continue;
            }

            wordLetters++;
            if (char.IsUpper(c))
                wordUpper++;
        }

        CloseWord();
        return shouts > 1;
    }
}
