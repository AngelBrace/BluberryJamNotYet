using Microsoft.Web.WebView2.Wpf;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BluberryJam;

// Web is the second browser. Browser keeps the stream; new pages and links open here as tabs.
public partial class MainWindow
{
    private readonly List<WebTab> _webTabs = new();
    private WebTab? _webCurrent;

    private sealed class WebTab
    {
        public Button Tab { get; init; } = null!;
        public TextBlock Label { get; init; } = null!;
        public WebView2 View { get; init; } = null!;
    }

    private bool InWeb(object? sender)
    {
        return sender is DependencyObject item && (ReferenceEquals(item, WebPage) || WebPage.IsAncestorOf(item));
    }

    private WebTab? WebTabFor(WebView2 view) => _webTabs.FirstOrDefault(tab => ReferenceEquals(tab.View, view));

    private void ShowWeb()
    {
        if (_floats.TryGetValue("web", out var window))
        {
            window.Activate();
            return;
        }
        if (_currentTab != "web")
            ShowTab("web");
    }

    private async Task EnsureWebAsync()
    {
        if (_webTabs.Count == 0)
            await OpenWebTabAsync(null, show: false);
    }

    private async Task<WebTab?> OpenWebTabAsync(string? url, bool show)
    {
        await EnsureBrowserAsync();
        if (_browserEnvironment == null)
        {
            StatusText.Text = "The browser is not ready yet.";
            return null;
        }

        var label = new TextBlock
        {
            Text = "New tab",
            MaxWidth = 180,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var close = new Button
        {
            Content = "✕",
            Width = 20,
            Height = 20,
            Padding = new Thickness(0),
            Margin = new Thickness(8, 0, 0, 0),
            FontSize = 10,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ToolTip = "Close this tab."
        };
        close.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(label);
        row.Children.Add(close);
        var button = new Button
        {
            Content = row,
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 3, 4, 3)
        };
        var view = new WebView2 { Visibility = Visibility.Collapsed };
        var tab = new WebTab { Tab = button, Label = label, View = view };
        button.Click += (_, _) => SelectWebTab(tab);
        button.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Middle)
                CloseWebTab(tab);
        };
        close.Click += (_, e) =>
        {
            e.Handled = true;
            CloseWebTab(tab);
        };

        var index = _webCurrent == null ? _webTabs.Count : _webTabs.IndexOf(_webCurrent) + 1;
        _webTabs.Insert(index, tab);
        WebTabRow.Children.Insert(index, button);
        WebHost.Children.Add(view);
        SelectWebTab(tab);
        if (show)
            ShowWeb();

        try
        {
            await view.EnsureCoreWebView2Async(_browserEnvironment);
            if (view.CoreWebView2 == null)
                return tab;
            view.ZoomFactor = ReadabilityFactor;
            WireBrowser(view);
            view.CoreWebView2.Navigate(string.IsNullOrEmpty(url) ? BrowserSearchHome : url);
            button.BringIntoView();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "That Web tab did not open.";
        }

        return tab;
    }

    private void SelectWebTab(WebTab tab)
    {
        _webCurrent = tab;
        foreach (var item in _webTabs)
        {
            item.View.Visibility = ReferenceEquals(item, tab) ? Visibility.Visible : Visibility.Collapsed;
            HighlightTab(item.Tab, ReferenceEquals(item, tab));
        }
        WebEmpty.Visibility = Visibility.Collapsed;
        PaintWebBar();
    }

    private void CloseWebTab(WebTab tab)
    {
        var index = _webTabs.IndexOf(tab);
        if (index < 0)
            return;
        _webTabs.RemoveAt(index);
        WebTabRow.Children.Remove(tab.Tab);
        WebHost.Children.Remove(tab.View);
        tab.View.Dispose();
        if (!ReferenceEquals(_webCurrent, tab))
            return;

        _webCurrent = null;
        if (_webTabs.Count > 0)
        {
            SelectWebTab(_webTabs[Math.Min(index, _webTabs.Count - 1)]);
            return;
        }

        WebEmpty.Visibility = Visibility.Visible;
        PaintWebBar();
    }

    private void PaintWebBar()
    {
        var core = _webCurrent?.View.CoreWebView2;
        if (!WebAddress.IsKeyboardFocusWithin)
            WebAddress.Text = core?.Source ?? "";
        WebBack.IsEnabled = core?.CanGoBack == true;
        WebForward.IsEnabled = core?.CanGoForward == true;
        PaintWebTitle();
    }

    private void PaintWebTitle()
    {
        if (!_floats.TryGetValue("web", out var window))
            return;
        var title = _webCurrent?.View.CoreWebView2?.DocumentTitle ?? "";
        window.Title = title.Length == 0 ? "Web" : $"Web - {title}";
    }

    private void WebTitleChanged(WebTab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core == null)
            return;
        var title = (core.DocumentTitle ?? "").Trim();
        tab.Label.Text = title.Length == 0 ? BookmarkName(core.Source ?? "") : title;
        tab.Tab.ToolTip = core.Source;
        if (ReferenceEquals(tab, _webCurrent))
            PaintWebTitle();

        var visits = BrowserVisits();
        if (visits.Count > 0 && visits[^1].Url == core.Source && visits[^1].Title != title)
        {
            visits[^1].Title = title;
            QueueBrowserSave();
        }
    }
}
