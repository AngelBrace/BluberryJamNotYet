using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private static readonly (string Tab, string File)[] GuideShots =
    {
        ("all", "messages"),
        ("twitch-chat", "twitch-chat"),
        ("youtube-chat", "youtube-chat"),
        ("highlights", "highlights"),
        ("forget-me-not", "forgetmenot")
    };

    // Plays the whole demo script at once, saves one picture per tab and per Setup section, then closes.
    private async Task CaptureGuideAsync(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            WindowState = WindowState.Normal;
            Left = 0;
            Top = 0;
            Width = 1280;
            Height = 800;

            var end = _demoScript[^1].At;
            var now = DateTime.Now;
            foreach (var line in _demoScript)
                QueueLive(DemoMessage(line, now.AddSeconds(line.At - end)));
            await Settle(2500);
            RepoolHighlights();

            foreach (var (tab, file) in GuideShots)
            {
                ShowTab(tab);
                await Settle(1500);
                if (Content is FrameworkElement root)
                    SavePng(Render(root, Background), Path.Combine(folder, file + ".png"));
            }

            ShowTab("setup");
            await Settle(1500);
            SaveSetupSections(folder);
            Logger.Log($"Guide capture saved to {folder}");
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
        finally
        {
            Close();
            Application.Current.Shutdown();
        }
    }

    private async Task Settle(int ms)
    {
        await Task.Delay(ms);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private void SaveSetupSections(string folder)
    {
        const double scale = 2;
        var background = (Brush)FindResource("ThemeWindow");

        // Each band starts at a divider line and is named by the first heading under it.
        var bands = new List<(double Top, string Name)>();
        foreach (UIElement child in SetupBody.Children)
        {
            if (child.Visibility != Visibility.Visible)
                continue;
            if (child is Border { Height: 1 } line)
                bands.Add((line.TranslatePoint(new Point(0, 0), SetupBody).Y, ""));
            else if (bands.Count > 0 && bands[^1].Name.Length == 0
                     && child is TextBlock title && title.FontWeight >= FontWeights.SemiBold)
                bands[^1] = (bands[^1].Top, Slug(title.Text));
        }

        // Rendering the panel itself keeps text sharp at any height. The bitmap includes the panel's own offset (its margin).
        var offset = VisualTreeHelper.GetOffset(SetupBody);
        var fullWidth = offset.X + SetupBody.ActualWidth;
        var fullHeight = offset.Y + SetupBody.ActualHeight;
        var fill = new DrawingVisual();
        using (var draw = fill.RenderOpen())
            draw.DrawRectangle(background, null, new Rect(0, 0, fullWidth, fullHeight));
        var page = new RenderTargetBitmap((int)Math.Ceiling(fullWidth * scale), (int)Math.Ceiling(fullHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        page.Render(fill);
        page.Render(SetupBody);

        for (var i = 0; i < bands.Count; i++)
        {
            var top = bands[i].Top;
            var bottom = i + 1 < bands.Count ? bands[i + 1].Top : SetupBody.ActualHeight;
            if (bands[i].Name.Length == 0 || bottom - top < 10)
                continue;
            var x = (int)(offset.X * scale);
            var y = (int)((offset.Y + top) * scale);
            var w = Math.Min((int)(SetupBody.ActualWidth * scale), page.PixelWidth - x);
            var h = Math.Min((int)((bottom - top) * scale), page.PixelHeight - y);
            SavePng(new CroppedBitmap(page, new Int32Rect(x, y, w, h)), Path.Combine(folder, "setup-" + bands[i].Name + ".png"));
        }
    }

    private static BitmapSource Render(FrameworkElement element, Brush? background)
    {
        var width = Math.Max(1, Math.Ceiling(element.ActualWidth));
        var height = Math.Max(1, Math.Ceiling(element.ActualHeight));
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(background ?? Brushes.Black, null, new Rect(0, 0, width, height));
            draw.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void SavePng(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static string Slug(string text)
    {
        var chars = text.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray();
        var slug = new string(chars);
        while (slug.Contains("--"))
            slug = slug.Replace("--", "-");
        return slug.Trim('-');
    }
}
