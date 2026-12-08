using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BluberryJam;

public sealed class PanelLook
{
    public int Font { get; set; }
    public int Height { get; set; }
}

public partial class MainWindow
{
    private static readonly string[] PanelKeys = { "messages", "highlights", "copied", "notes", "log" };
    private readonly Dictionary<string, PanelLook> _panelLooks = new(StringComparer.Ordinal);
    private string _panelGearKey = "";
    private bool _panelGearReady;

    private IEnumerable<ItemsControl> PanelLists(string key) => key switch
    {
        "messages" => new ItemsControl[] { ChatList, UserList },
        "highlights" => new ItemsControl[] { HighlightFeedList, LinkList },
        "copied" => new ItemsControl[] { CopiedList },
        "notes" => new ItemsControl[] { NotesList },
        "log" => new ItemsControl[] { LogViewerList },
        _ => Array.Empty<ItemsControl>()
    };

    private static string PanelTitle(string key) => key switch
    {
        "messages" => "Messages",
        "highlights" => "Highlights",
        "copied" => "Copied",
        "notes" => "Notes",
        "log" => "LogViewer",
        _ => "Panel"
    };

    private void ApplyPanelLooks()
    {
        foreach (var key in PanelKeys)
            ApplyPanelLook(key);
    }

    private void ApplyPanelLook(string key)
    {
        _panelLooks.TryGetValue(key, out var look);
        foreach (var list in PanelLists(key))
        {
            if (list == null)
                continue;
            if (look == null)
            {
                list.Resources.Remove("RowScale");
                list.Resources.Remove("MessagePad");
                list.Resources.Remove("CardPad");
                continue;
            }

            var factor = ReadabilityFactor;
            var scale = look.Font / (double)Math.Max(1, _messageFont);
            var transform = new ScaleTransform(scale, scale);
            transform.Freeze();
            list.Resources["RowScale"] = transform;
            list.Resources["MessagePad"] = new Thickness(8 * factor / scale, look.Height * factor / scale, 8 * factor / scale, look.Height * factor / scale);
            list.Resources["CardPad"] = new Thickness(10 / scale, look.Height / scale, 10 / scale, look.Height / scale);
        }
    }

    private void PanelGear_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } button)
            return;
        _panelGearKey = key;
        _panelGearReady = false;
        var look = _panelLooks.TryGetValue(key, out var kept) ? kept : null;
        var font = look?.Font ?? _messageFont;
        var height = look?.Height ?? _messageHeight;
        PanelFontSlider.Maximum = MessageFonts.Length - 1;
        PanelHeightSlider.Maximum = MessageHeights.Length - 1;
        PanelFontSlider.Value = Math.Max(0, Array.IndexOf(MessageFonts, font));
        PanelHeightSlider.Value = Math.Max(0, Array.IndexOf(MessageHeights, height));
        PanelGearTitle.Text = PanelTitle(key) + " Settings";
        PaintPanelGear(font, height);
        PanelGearPopup.PlacementTarget = button;
        _panelGearReady = true;
        PanelGearPopup.IsOpen = true;
    }

    private void PaintPanelGear(int font, int height)
    {
        PanelFontLabel.Text = font.ToString();
        PanelHeightLabel.Text = height.ToString();
        PanelSampleName.FontSize = font;
        PanelSampleText.FontSize = font;
    }

    private void PanelGearSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_panelGearReady || _panelGearKey.Length == 0)
            return;
        var font = MessageFonts[Math.Clamp((int)Math.Round(PanelFontSlider.Value), 0, MessageFonts.Length - 1)];
        var height = MessageHeights[Math.Clamp((int)Math.Round(PanelHeightSlider.Value), 0, MessageHeights.Length - 1)];
        _panelLooks[_panelGearKey] = new PanelLook { Font = font, Height = height };
        PaintPanelGear(font, height);
        ApplyPanelLook(_panelGearKey);
        ScheduleIrcSave();
    }

    private void PanelGearReset_Click(object sender, RoutedEventArgs e)
    {
        if (_panelGearKey.Length == 0)
            return;
        _panelLooks.Remove(_panelGearKey);
        ApplyPanelLook(_panelGearKey);
        _panelGearReady = false;
        PanelFontSlider.Value = Math.Max(0, Array.IndexOf(MessageFonts, _messageFont));
        PanelHeightSlider.Value = Math.Max(0, Array.IndexOf(MessageHeights, _messageHeight));
        PaintPanelGear(_messageFont, _messageHeight);
        _panelGearReady = true;
        ScheduleIrcSave();
        StatusText.Text = $"{PanelTitle(_panelGearKey)} uses the Setup size again.";
    }

    private void PanelGearClose_Click(object sender, RoutedEventArgs e)
    {
        PanelGearPopup.IsOpen = false;
    }
}
