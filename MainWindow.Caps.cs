using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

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
        var owner = Window.GetWindow(box) ?? this;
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
            dialog.DialogResult = true;
        };
        lower.Click += (_, _) =>
        {
            choice = CapsChoice.Lower;
            dialog.DialogResult = true;
        };
        edit.Click += (_, _) =>
        {
            choice = CapsChoice.Edit;
            dialog.DialogResult = false;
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
        dialog.ShowDialog();
        return choice;
    }

    private static Button CapsButton(string label) => new()
    {
        Content = label,
        Margin = new Thickness(4, 0, 4, 0),
        Padding = new Thickness(8, 4, 8, 4),
        MinHeight = 28
    };

    // Letters only. A word is a run of letters. Two or more uppercase letters in a row,
    // or a message whose letters are all uppercase (a single letter does not), warns.
    private static bool AllCapsLine(string text)
    {
        var letters = 0;
        var upperLetters = 0;
        var wordLetters = 0;
        var wordUpper = 0;
        var shout = false;

        void CloseWord()
        {
            if (wordLetters >= 2 && wordUpper == wordLetters)
                shout = true;
            wordLetters = 0;
            wordUpper = 0;
        }

        foreach (var c in text)
        {
            if (!char.IsLetter(c))
            {
                CloseWord();
                continue;
            }

            letters++;
            wordLetters++;
            if (char.IsUpper(c))
            {
                upperLetters++;
                wordUpper++;
            }
        }

        CloseWord();
        if (shout)
            return true;
        return letters >= 2 && upperLetters == letters;
    }
}
