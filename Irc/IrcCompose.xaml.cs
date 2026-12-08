using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BluberryJam;

public partial class IrcCompose : UserControl
{
    private const int FaveLimit = 200;
    private const int QuickLimit = 60;
    private static readonly SolidColorBrush Purple = Frozen(0xFF, 0x91, 0x46, 0xFF);
    private static readonly SolidColorBrush Lit = Frozen(0x66, 0x91, 0x46, 0xFF);
    private readonly List<string> _history = new();
    private readonly List<string> _fave = new();
    private readonly List<string> _quick = new();
    private readonly DispatcherTimer _noteTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private string _group = "Channel";
    private string _paintKey = "";
    private int _recall = -1;
    private string _draft = "";
    private bool _sending;
    private bool _filling;
    private static readonly int[] FontSizes = { 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28 };
    private static readonly int[] EditSizes = { 12, 14, 16, 18, 20, 24, 28 };
    private static readonly int[] LineSpaces = { 0, 2, 4, 6, 8, 10, 12, 14, 16, 20, 24, 28, 32 };
    private bool _practice;
    private bool _overLimit;
    private readonly List<Image> _buttonGifs = new();

    public IrcCompose()
    {
        InitializeComponent();
        EmoteTileAnimator.Watch(PickerScroll);
        _noteTimer.Tick += (_, _) => ShowNote("");
        ButtonsPopup.Opened += (_, _) => PlayButtonGifs();
        ButtonsPopup.Closed += (_, _) => StopButtonGifs();
    }

    public bool Practice
    {
        get => _practice;
        set
        {
            _practice = value;
            if (!value || Box == null)
                return;
            Box.MaxLength = 0;
            EmotesBtn.Visibility = Visibility.Collapsed;
            PickerPanel.Visibility = Visibility.Collapsed;
            CatalogBtn.Visibility = Visibility.Visible;
            Box.SpellCheck.IsEnabled = true;
            Box.Language = System.Windows.Markup.XmlLanguage.GetLanguage("en-US");
            EnterBtn.ToolTip = "Post this message on the practice screen. It is not sent to chat.";
            ChatterText.Text = "No room";
            HashMark.Cursor = System.Windows.Input.Cursors.Hand;
            HashMark.ToolTip = PlainText
                ? "Plain editor. Click for a fake chat room."
                : "Fake chat room. Click for a plain editor.";
        }
    }

    public bool PlainText { get; private set; }
    public event Action? PlainChanged;
    public event Action? CatalogRequested;

    private void Catalog_Click(object sender, RoutedEventArgs e) => CatalogRequested?.Invoke();

    private void Hash_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!Practice)
            return;
        PlainText = !PlainText;
        ApplyPlainMode();
        PlainChanged?.Invoke();
        e.Handled = true;
    }

    private void ApplyPlainMode()
    {
        var plain = PlainText;
        HashText.Text = plain ? "abc" : "#";
        HashText.FontSize = plain ? 11 : 15;
        HashMark.ToolTip = plain
            ? "Plain editor. Click for a fake chat room."
            : "Fake chat room. Click for a plain editor.";
        if (!Practice || ComposeLine == null)
            return;
        ComposeLine.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        ComposeTools.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        SendRow.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        if (plain)
        {
            PickerPanel.Visibility = Visibility.Collapsed;
            FavePanel.Visibility = Visibility.Collapsed;
            QuickPanel.Visibility = Visibility.Collapsed;
            ButtonsPopup.IsOpen = false;
            ShowNote("");
            return;
        }

        MeBtn.Visibility = ShowMe ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = "Send a message";
        Hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public Func<string, Task<string?>>? SendHandler { get; set; }

    // A local slash command. True means the line was consumed and must not be sent.
    public Func<string, bool>? LocalCommand { get; set; }

    // Returns the line to send, or null when the user keeps editing.
    public Func<TextBox, string, string?>? ReviewLine { get; set; }
    public event Action<TextBox>? LineEdited;
    public Func<IReadOnlyList<ForgetTail>>? ButtonsProvider { get; set; }
    public event Action<string>? ButtonRemoved;
    public event Action<ForgetTail>? ButtonPicked;
    public Func<IReadOnlyList<string>>? RecentProvider { get; set; }
    public Func<IReadOnlyList<string>>? MentionProvider { get; set; }
    public Action<string>? UsedEmote { get; set; }

    public event Action? ListsChanged;
    public event Action? ChromeChanged;
    public event Action? SettingsChanged;
    public event Action<bool>? AppearanceChanged;
    public event Action? ClearRequested;
    public event Action? BoxFocused;

    public IReadOnlyList<string> Fave => _fave;
    public IReadOnlyList<string> Quick => _quick;
    public string ReplyId { get; private set; } = "";
    public string ReplyName { get; private set; } = "";
    public event Action? ReplyChanged;

    public bool ShowJoins
    {
        get => JoinToggle.IsChecked == true;
        set
        {
            _filling = true;
            JoinToggle.IsChecked = value;
            _filling = false;
        }
    }

    public bool ShowParts
    {
        get => PartToggle.IsChecked == true;
        set
        {
            _filling = true;
            PartToggle.IsChecked = value;
            _filling = false;
        }
    }

    public bool ShowNickList
    {
        get => NickToggle.IsChecked != false;
        set
        {
            _filling = true;
            NickToggle.IsChecked = value;
            _filling = false;
        }
    }

    public bool NickBadges
    {
        get => NickBadgeToggle.IsChecked == true;
        set
        {
            _filling = true;
            NickBadgeToggle.IsChecked = value;
            _filling = false;
        }
    }

    public bool ShowGifs
    {
        get => GifToggle.IsChecked != false;
        set
        {
            _filling = true;
            GifToggle.IsChecked = value;
            _filling = false;
        }
    }

    public event Action? GifsChanged;

    public bool ShowMe
    {
        get => MeToggle.IsChecked != false;
        set
        {
            _filling = true;
            MeToggle.IsChecked = value;
            MeBtn.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _filling = false;
        }
    }

    public bool CapsFilter
    {
        get => CapsToggle.IsChecked == true;
        set
        {
            _filling = true;
            CapsToggle.IsChecked = value;
            _filling = false;
        }
    }

    public int ChatFont => FontSizes[Math.Clamp((int)Math.Round(FontSlider.Value), 0, FontSizes.Length - 1)];

    public int EditSize => EditSizes[Math.Clamp((int)Math.Round(EditSlider.Value), 0, EditSizes.Length - 1)];

    public int LineSpace => LineSpaces[Math.Clamp((int)Math.Round(SpaceSlider.Value), 0, LineSpaces.Length - 1)];

    public bool ReadableColors => ColorToggle.IsChecked != false;

    public bool ShowTimestamps => TimeToggle.IsChecked != false;

    public int ReplyStyle => ReplyMode == null ? 0 : Math.Clamp(ReplyMode.SelectedIndex, 0, 2);

    public bool RepliesExpanded => ReplyStyle == 0;

    public bool ClassicMarks => NameStyle.SelectedIndex == 1;

    public void SetAppearance(int font, bool readableColors, bool showTime, int replyStyle, int lineSpace, bool classicMarks, int editSize = 14)
    {
        var index = Array.IndexOf(FontSizes, font);
        if (index < 0)
            index = Array.IndexOf(FontSizes, 14);
        var space = Array.IndexOf(LineSpaces, lineSpace);
        if (space < 0)
            space = Array.IndexOf(LineSpaces, 6);
        var edit = Array.IndexOf(EditSizes, editSize);
        if (edit < 0)
            edit = Array.IndexOf(EditSizes, 14);
        _filling = true;
        FontSlider.Value = index;
        SpaceSlider.Value = space;
        EditSlider.Value = edit;
        ColorToggle.IsChecked = readableColors;
        TimeToggle.IsChecked = showTime;
        ReplyMode.SelectedIndex = Math.Clamp(replyStyle, 0, 2);
        NameStyle.SelectedIndex = classicMarks ? 1 : 0;
        _filling = false;
        PaintSample();
        ApplyEditSize();
    }

    public void CopyGearFrom(IrcCompose other)
    {
        ShowJoins = other.ShowJoins;
        ShowParts = other.ShowParts;
        ShowNickList = other.ShowNickList;
        NickBadges = other.NickBadges;
        ShowGifs = other.ShowGifs;
        ShowMe = other.ShowMe;
        CapsFilter = other.CapsFilter;
        SetAppearance(other.ChatFont, other.ReadableColors, other.ShowTimestamps, other.ReplyStyle, other.LineSpace, other.ClassicMarks, other.EditSize);
    }

    public void SetLists(IEnumerable<string>? fave, IEnumerable<string>? quick)
    {
        _fave.Clear();
        _quick.Clear();
        foreach (var token in (fave ?? Array.Empty<string>()).Where(item => !string.IsNullOrWhiteSpace(item)).Distinct().Take(FaveLimit))
            _fave.Add(token);
        foreach (var token in (quick ?? Array.Empty<string>()).Where(item => !string.IsNullOrWhiteSpace(item)).Distinct().Take(QuickLimit))
            _quick.Add(token);
        PaintList("fave");
        PaintList("quick");
    }

    public void ShowChatters(int count) => ChatterText.Text = count > 0 ? $"{count} names" : "";

    public void FocusBox() => Box.Focus();

    public void ShowNote(string text)
    {
        _noteTimer.Stop();
        NoteText.Text = text;
        NoteText.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (text.Length > 0)
            _noteTimer.Start();
    }

    public void Put(string token)
    {
        var limit = Practice ? 0 : IrcMonitor.MessageLimit;
        if (!MainWindow.InsertTextBoxToken(Box, token, limit))
            ShowNote($"Twitch allows {IrcMonitor.MessageLimit} characters in a message.");
    }

    public void SetLine(string text, bool focus = true)
    {
        var line = text ?? "";
        if (line.Length > IrcMonitor.MessageLimit)
            line = line[..IrcMonitor.MessageLimit];
        Box.Text = line;
        Box.CaretIndex = Box.Text.Length;
        if (focus)
            Box.Focus();
    }

    private Brush Themed(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private void Box_Focus(object sender, KeyboardFocusChangedEventArgs e)
    {
        Compose.BorderBrush = Box.IsKeyboardFocusWithin ? Purple : Themed("ThemeBorder", Brushes.Gray);
        if (Box.IsKeyboardFocusWithin)
            BoxFocused?.Invoke();
    }

    private void Box_TextChanged(object sender, TextChangedEventArgs e)
    {
        LineEdited?.Invoke(Box);
        if (Hint == null || CountText == null)
            return;
        Hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = $"{Box.Text.Length}/{IrcMonitor.MessageLimit}";
        CountText.Foreground = Box.Text.Length >= 450 ? Brushes.Orange : Themed("ThemeMuted", Brushes.Gray);
        if (!Practice)
            return;
        if (Box.Text.Length > IrcMonitor.MessageLimit)
        {
            if (_overLimit)
                return;
            _overLimit = true;
            ShowNote($"Twitch allows {IrcMonitor.MessageLimit} characters in a message.");
            return;
        }

        _overLimit = false;
    }

    private async void Box_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SendNow();
            return;
        }

        if (e.Key == Key.Up && _history.Count > 0 && Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) == 0)
        {
            e.Handled = true;
            if (_recall < 0)
            {
                _draft = Box.Text;
                _recall = _history.Count;
            }

            if (_recall > 0)
                _recall--;
            Recall(_history[_recall]);
            return;
        }

        if (e.Key == Key.Down && _recall >= 0)
        {
            e.Handled = true;
            _recall++;
            if (_recall >= _history.Count)
            {
                _recall = -1;
                Recall(_draft);
            }
            else
                Recall(_history[_recall]);
        }
    }

    private void Recall(string text)
    {
        Box.Text = text;
        Box.CaretIndex = Box.Text.Length;
    }

    private async void Enter_Click(object sender, RoutedEventArgs e) => await SendNow();

    public Task SendLine() => SendNow();

    private async Task SendNow()
    {
        if (_sending)
            return;
        var posted = Box.Text.Trim();
        var remain = "";
        if (Practice)
            SplitPractice(Box.Text, out posted, out remain);
        if (posted.Length == 0)
            return;
        if (LocalCommand?.Invoke(posted) == true)
        {
            if (Practice)
            {
                Box.Text = remain;
                Box.CaretIndex = Box.Text.Length;
            }
            else
                Box.Clear();
            ShowNote("");
            Box.Focus();
            return;
        }

        if (ReviewLine != null)
        {
            var reviewed = ReviewLine(Box, posted);
            if (reviewed == null)
            {
                Box.Focus();
                return;
            }

            posted = reviewed;
            if (posted.Length == 0)
                return;
        }

        _sending = true;
        EnterBtn.IsEnabled = false;
        string? problem;
        try
        {
            problem = SendHandler == null ? "IRC is not connected." : await SendHandler(posted);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            problem = "The message did not go out.";
        }
        finally
        {
            _sending = false;
            EnterBtn.IsEnabled = true;
        }

        if (problem != null)
        {
            ShowNote(problem);
            Box.Focus();
            return;
        }

        if (_history.Count == 0 || !_history[^1].Equals(posted, StringComparison.Ordinal))
            _history.Add(posted);
        if (_history.Count > 50)
            _history.RemoveAt(0);
        _recall = -1;
        if (Practice)
        {
            Box.Text = remain;
            Box.CaretIndex = Box.Text.Length;
            ShowNote(remain.Length == 0
                ? ""
                : $"Twitch allows {IrcMonitor.MessageLimit} characters. Part 1 is posted. The rest stays in the line.");
        }
        else
        {
            Box.Clear();
            ShowNote("");
        }

        ClearReply();
        Box.Focus();
    }

    private static void SplitPractice(string raw, out string part, out string rest)
    {
        var text = (raw ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length <= IrcMonitor.MessageLimit)
        {
            part = text;
            rest = "";
            return;
        }

        var cut = text.LastIndexOf(' ', IrcMonitor.MessageLimit - 1);
        if (cut < IrcMonitor.MessageLimit - 80)
            cut = IrcMonitor.MessageLimit;
        part = text[..cut].TrimEnd();
        rest = text[cut..].TrimStart();
    }

    public void SetReply(string id, string name, bool focus = true)
    {
        ReplyId = id ?? "";
        ReplyName = name ?? "";
        ReplyLabel.Text = ReplyName.Length == 0 ? "Replying" : "Replying to " + ReplyName;
        ReplyBar.Visibility = ReplyId.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ReplyChanged?.Invoke();
        if (focus)
            Box.Focus();
    }

    public void ClearReply()
    {
        ReplyId = "";
        ReplyName = "";
        ReplyLabel.Text = "";
        ReplyBar.Visibility = Visibility.Collapsed;
        ReplyChanged?.Invoke();
    }

    private void ReplyClear_Click(object sender, RoutedEventArgs e) => ClearReply();

    public void ShowSendRoom(int left, int allowed)
    {
        if (RoomText == null)
            return;
        RoomText.Text = $"{left} of {allowed}";
    }

    private void Me_Click(object sender, RoutedEventArgs e)
    {
        if (!Box.Text.StartsWith("/me ", StringComparison.OrdinalIgnoreCase) && !Box.Text.Equals("/me", StringComparison.OrdinalIgnoreCase))
        {
            Box.Text = "/me " + Box.Text;
            Box.CaretIndex = Box.Text.Length;
        }
        Box.Focus();
    }

    private void Bits_Click(object sender, RoutedEventArgs e)
    {
        BitsPopup.IsOpen = !BitsPopup.IsOpen;
    }

    private void BitsPick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string amount })
            ApplyCheer(amount);
    }

    private void BitsCustom_Click(object sender, RoutedEventArgs e) => ApplyCheer(BitsCustom.Text);

    private void BitsCustom_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        ApplyCheer(BitsCustom.Text);
    }

    private void ApplyCheer(string amount)
    {
        if (!Cheer.TryApply(Box.Text, amount, out var line))
        {
            ShowNote("Enter a whole number of bits, at least 1.");
            return;
        }

        if (line.Length > IrcMonitor.MessageLimit)
        {
            ShowNote($"Twitch allows {IrcMonitor.MessageLimit} characters in a message.");
            return;
        }

        Box.Text = line;
        Box.CaretIndex = Box.Text.Length;
        BitsPopup.IsOpen = false;
        Box.Focus();
        ShowNote("Cheer is in the line. Enter sends it.");
    }

    private void Buttons_Click(object sender, RoutedEventArgs e)
    {
        if (ButtonsPopup.IsOpen)
        {
            ButtonsPopup.IsOpen = false;
            return;
        }

        FillButtons();
        ButtonsPopup.IsOpen = true;
    }

    private void ButtonsClose_Click(object sender, RoutedEventArgs e) => ButtonsPopup.IsOpen = false;

    public void RefreshButtons()
    {
        if (ButtonsPopup.IsOpen)
            FillButtons();
    }

    private void FillButtons()
    {
        StopButtonGifs();
        _buttonGifs.Clear();
        ButtonWrap.Children.Clear();
        EmoteCatalog.Reload();
        var list = ButtonsProvider?.Invoke() ?? Array.Empty<ForgetTail>();
        foreach (var tail in list)
            ButtonWrap.Children.Add(CustomButton(tail));
        ButtonsEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ButtonsPopup.IsOpen)
            PlayButtonGifs();
    }

    private void PlayButtonGifs()
    {
        if (!ButtonsPopup.IsOpen)
            return;
        foreach (var image in _buttonGifs)
        {
            if (image.Tag is string path)
                MainWindow.PlayGif(image, path, true);
        }
    }

    private void StopButtonGifs()
    {
        foreach (var image in _buttonGifs)
        {
            if (image.Tag is string path)
                MainWindow.PlayGif(image, path, false);
        }
    }

    private Button CustomButton(ForgetTail tail)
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
                _buttonGifs.Add(image);
            row.Children.Add(image);
        }

        row.Children.Add(new TextBlock { Text = tail.Label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 4, 4),
            ToolTip = tail.Insert
        };
        button.Click += (_, _) =>
        {
            Put(tail.Insert);
            ButtonPicked?.Invoke(tail);
        };
        button.PreviewMouseRightButtonUp += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
                return;
            ButtonRemoved?.Invoke(tail.Label);
            e.Handled = true;
        };
        return button;
    }

    private void Light(Button button, bool on) => button.Background = on ? Lit : Brushes.Transparent;

    private void Fave_Click(object sender, RoutedEventArgs e)
    {
        var open = FavePanel.Visibility != Visibility.Visible;
        if (!open)
            MainWindow.PlayEmoteGifs(FavePanel, false);
        FavePanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Light(FaveBtn, open);
        if (open)
        {
            EmoteCatalog.Reload();
            PaintList("fave");
        }
        ChromeChanged?.Invoke();
    }

    private void Quick_Click(object sender, RoutedEventArgs e)
    {
        var open = QuickPanel.Visibility != Visibility.Visible;
        if (!open)
            MainWindow.PlayEmoteGifs(QuickPanel, false);
        QuickPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Light(QuickBtn, open);
        if (open)
        {
            EmoteCatalog.Reload();
            PaintList("quick");
        }
        ChromeChanged?.Invoke();
    }

    private void Emotes_Click(object sender, RoutedEventArgs e)
    {
        if (PickerPanel.Visibility == Visibility.Visible)
        {
            PickerClose_Click(sender, e);
            return;
        }

        EmoteCatalog.Reload();
        PickerPanel.Visibility = Visibility.Visible;
        Light(EmotesBtn, true);
        ShowGroup(_group);
        _ = RefreshTiers();
        Search.Focus();
    }

    private void PickerClose_Click(object sender, RoutedEventArgs e)
    {
        MainWindow.PlayEmoteGifs(PickerPanel, false);
        PickerPanel.Visibility = Visibility.Collapsed;
        Light(EmotesBtn, false);
        Box.Focus();
    }

    private async Task RefreshTiers()
    {
        try
        {
            var changed = await EmoteCatalog.RefreshTiersAsync();
            if (changed && PickerPanel.Visibility == Visibility.Visible && _group == "Channel")
            {
                _paintKey = "";
                PaintTiles();
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    public void RefreshAscii()
    {
        if (PickerPanel.Visibility == Visibility.Visible && _group == "ASCII")
            PaintTiles();
    }

    private void EditAscii_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window)
            window.OpenAsciiFile();
    }

    private void Group_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group })
            ShowGroup(group);
    }

    private void ShowGroup(string group)
    {
        _group = group;
        if (Window.GetWindow(this) is MainWindow window)
        {
            window.HighlightTab(GroupRecent, group == "Recent");
            window.HighlightTab(GroupChannel, group == "Channel");
            window.HighlightTab(GroupEmoji, group == "Emoji");
            window.HighlightTab(GroupAscii, group == "ASCII");
        }
        var categories = group switch
        {
            "Emoji" => EmoteCatalog.EmojiCategories(),
            "ASCII" => EmoteCatalog.AsciiCategories(),
            _ => Array.Empty<string>()
        };
        _filling = true;
        Category.Items.Clear();
        foreach (var category in categories)
            Category.Items.Add(category);
        Category.SelectedIndex = categories.Count == 0 ? -1 : 0;
        Category.Visibility = categories.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _filling = false;
        PaintTiles();
    }

    private void Category_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling)
            PaintTiles();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => PaintTiles();

    internal void PreloadEmotes()
    {
        if (Tiles == null || Tiles.Children.Count > 0)
            return;
        ShowGroup(_group);
    }

    internal void InvalidateEmotePaint() => _paintKey = "";

    private void PaintTiles()
    {
        if (Tiles == null)
            return;
        var query = Search.Text?.Trim() ?? "";
        var category = Category.SelectedItem as string ?? "";
        var key = _group + "\n" + category + "\n" + query;
        if (key == _paintKey && Tiles.Children.Count > 0)
            return;
        _paintKey = key;
        Tiles.Children.Clear();
        EmoteTileAnimator.Request();
        if (_group == "Channel")
        {
            foreach (var section in EmoteCatalog.ChannelSections())
            {
                var found = section.Tiles.Where(tile => MainWindow.EmoteMatches(tile, query)).ToList();
                if (found.Count == 0)
                    continue;
                Tiles.Children.Add(MainWindow.EmoteTierBar(section.Title));
                var wrap = new WrapPanel();
                foreach (var tile in found)
                    wrap.Children.Add(MainWindow.EmoteTileButton(tile, Use));
                Tiles.Children.Add(wrap);
            }

            return;
        }

        IEnumerable<EmoteTile> tiles = _group switch
        {
            "Recent" => (RecentProvider?.Invoke() ?? Array.Empty<string>()).Select(EmoteCatalog.Describe),
            "Emoji" => EmoteCatalog.Emoji(),
            _ => EmoteCatalog.Ascii()
        };
        if (category.Length > 0 && query.Length == 0)
            tiles = tiles.Where(tile => tile.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
        var all = new WrapPanel();
        foreach (var tile in tiles.Where(tile => MainWindow.EmoteMatches(tile, query)).Take(600))
            all.Children.Add(MainWindow.EmoteTileButton(tile, Use));
        Tiles.Children.Add(all);
    }

    private void Use(EmoteTile tile)
    {
        UsedEmote?.Invoke(tile.Token);
        Put(tile.Token);
    }

    private List<string> ListFor(string list) => list == "fave" ? _fave : _quick;

    private bool ListOpen(string list) =>
        (list == "fave" ? FavePanel : QuickPanel).Visibility == Visibility.Visible;

    private Panel PanelFor(string list) => list == "fave" ? FaveTiles : QuickTiles;

    private void PaintList(string list)
    {
        var panel = PanelFor(list);
        panel.Children.Clear();
        var tokens = ListFor(list);
        for (var i = 0; i < tokens.Count; i++)
            panel.Children.Add(ListTile(list, tokens[i]));
        if (list == "quick")
            QuickHint.Visibility = tokens.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button ListTile(string list, string token)
    {
        var tile = EmoteCatalog.Describe(token);
        var button = MainWindow.EmoteTileButton(tile, Use, animate: ListOpen(list));
        button.ToolTip = (tile.Name == tile.Token ? tile.Name : $"{tile.Name}    {tile.Token}") + "\nShift+right-click removes it.";
        button.AllowDrop = true;
        button.DragOver += Panel_DragOver;
        button.Drop += (_, e) => DropInto(list, e, PanelFor(list).Children.IndexOf(button));
        button.PreviewMouseRightButtonUp += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
                return;
            e.Handled = true;
            if (ListFor(list).Remove(token))
            {
                PaintList(list);
                ListsChanged?.Invoke();
            }
        };
        return button;
    }

    private void Panel_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(MainWindow.EmoteDragFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Fave_Drop(object sender, DragEventArgs e) => DropInto("fave", e, -1);

    private void Quick_Drop(object sender, DragEventArgs e) => DropInto("quick", e, -1);

    private void DropInto(string list, DragEventArgs e, int index)
    {
        e.Handled = true;
        if (e.Data.GetData(MainWindow.EmoteDragFormat) is not string token || token.Length == 0)
            return;
        var target = ListFor(list);
        var old = target.IndexOf(token);
        if (old >= 0)
        {
            target.RemoveAt(old);
            if (index > old)
                index--;
        }
        else if (target.Count >= (list == "fave" ? FaveLimit : QuickLimit))
        {
            ShowNote(list == "fave" ? "Fave Emotes is full." : "Quick Emotes is full.");
            return;
        }

        if (index < 0 || index > target.Count)
            index = target.Count;
        target.Insert(index, token);
        PaintList(list);
        ListsChanged?.Invoke();
        if (list == "quick")
            QuickScroll.ScrollToRightEnd();
    }

    private void QuickScroll_Wheel(object sender, MouseWheelEventArgs e)
    {
        QuickScroll.ScrollToHorizontalOffset(QuickScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private void Gear_Click(object sender, RoutedEventArgs e)
    {
        if (GearPopup.IsOpen)
        {
            GearPopup.IsOpen = false;
            return;
        }

        PaintSample();
        FitGearCard();
        GearPopup.IsOpen = true;
    }

    private void FitGearCard()
    {
        var origin = GearBtn.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(GearBtn);
        if (source?.CompositionTarget != null)
            origin = source.CompositionTarget.TransformFromDevice.Transform(origin);
        GearCard.MaxHeight = Math.Max(240, origin.Y - 24);
    }

    private void GearClose_Click(object sender, RoutedEventArgs e) => GearPopup.IsOpen = false;

    private void FontSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        PaintSample();
        if (!_filling)
            AppearanceChanged?.Invoke(true);
    }

    private void EditSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        ApplyEditSize();
        if (!_filling)
            AppearanceChanged?.Invoke(true);
    }

    private void ApplyEditSize()
    {
        if (Box == null || EditSlider == null)
            return;
        var size = EditSize;
        Box.FontSize = size;
        if (Hint != null)
            Hint.FontSize = size;
        var height = size + 18;
        Box.MinHeight = height;
        Box.MaxHeight = Math.Max(84, size * 5);
        if (EnterBtn != null)
            EnterBtn.MinHeight = height;
        if (MeBtn != null)
            MeBtn.MinHeight = height;
        if (GearBtn != null)
        {
            GearBtn.MinHeight = height;
            GearBtn.MinWidth = height;
        }
    }

    private void SpaceSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SpaceLabel != null)
            SpaceLabel.Text = LineSpace.ToString();
        if (!_filling)
            AppearanceChanged?.Invoke(true);
    }

    private void SpaceDown_Click(object sender, RoutedEventArgs e) =>
        SpaceSlider.Value = Math.Max(SpaceSlider.Minimum, SpaceSlider.Value - 1);

    private void SpaceUp_Click(object sender, RoutedEventArgs e) =>
        SpaceSlider.Value = Math.Min(SpaceSlider.Maximum, SpaceSlider.Value + 1);

    private void ReplyMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && ReplyMode != null)
            AppearanceChanged?.Invoke(false);
    }

    private void NameStyle_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && NameStyle != null)
            AppearanceChanged?.Invoke(false);
    }

    private void Look_Changed(object sender, RoutedEventArgs e)
    {
        if (!_filling)
            AppearanceChanged?.Invoke(false);
    }

    private void PaintSample()
    {
        if (SampleName == null || SampleText == null || FontSlider == null)
            return;
        var size = ChatFont;
        SampleName.FontSize = size;
        SampleText.FontSize = size;
    }

    private void Setting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_filling)
            SettingsChanged?.Invoke();
    }

    private void GifToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_filling)
            GifsChanged?.Invoke();
    }

    private void MeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (MeBtn != null)
            MeBtn.Visibility = MeToggle.IsChecked != false ? Visibility.Visible : Visibility.Collapsed;
        Setting_Changed(sender, e);
    }

    public void RequestClear()
    {
        GearPopup.IsOpen = false;
        ClearRequested?.Invoke();
    }

    private static SolidColorBrush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
