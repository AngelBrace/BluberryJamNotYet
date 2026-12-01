using System.Windows;
using System.Windows.Controls;

namespace BluberryJam;

// Inline emote picker (Recent / Channel / Emoji / ASCII). Same layout and paint logic as the
// IrcCompose PickerPanel, but the host decides what a pick does through Picked.
public partial class EmotePickerPanel : UserControl
{
    private string _group = "Channel";
    private string _paintKey = "";
    private bool _filling;

    public EmotePickerPanel()
    {
        InitializeComponent();
        EmoteTileAnimator.Watch(TileScroll);
    }

    public event Action<EmoteTile>? Picked;
    public event Action? Closed;
    public Func<IReadOnlyList<string>>? RecentProvider { get; set; }

    public bool IsShown => Visibility == Visibility.Visible;

    // Floated panels live in other windows, so fall back to the app's main window.
    private MainWindow? Host => Window.GetWindow(this) as MainWindow ?? Application.Current?.MainWindow as MainWindow;

    public void Open()
    {
        EmoteCatalog.Reload();
        Visibility = Visibility.Visible;
        ShowGroup(_group);
        _ = RefreshTiers();
        Search.Focus();
    }

    public void Close()
    {
        if (!IsShown)
            return;
        MainWindow.PlayEmoteGifs(this, false);
        Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    public void Preload()
    {
        if (Tiles == null || Tiles.Children.Count > 0)
            return;
        ShowGroup(_group);
    }

    public void InvalidatePaint() => _paintKey = "";

    public void RefreshAscii()
    {
        if (IsShown && _group == "ASCII")
            PaintTiles();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async Task RefreshTiers()
    {
        try
        {
            var changed = await EmoteCatalog.RefreshTiersAsync();
            if (changed && IsShown && _group == "Channel")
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

    private void EditAscii_Click(object sender, RoutedEventArgs e) => Host?.OpenAsciiFile();

    private void Group_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group })
            ShowGroup(group);
    }

    private void ShowGroup(string group)
    {
        _group = group;
        if (Host is { } window)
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

    private void Use(EmoteTile tile) => Picked?.Invoke(tile);
}
