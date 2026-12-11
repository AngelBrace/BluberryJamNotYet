using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private const string BrowserSearchHome = "https://www.google.com/";
    private const string YouTubeChannelTab = "browser-youtube";
    private const int BrowserRecentCount = 25;
    private readonly List<BrowserBookmark> _bookmarks = new();

    private static readonly string BrowserDataFolder = Path.Combine(AppPaths.LocalRoot, "Browser");

    private CoreWebView2Environment? _browserEnvironment;
    private Task? _browserReady;
    private List<BrowserVisit>? _browserVisits;
    private DispatcherTimer? _browserSaveTimer;
    private readonly List<SideBrowser> _sideBrowsers = new();
    private int _sideBrowserNumber;

    private sealed class SideBrowser
    {
        public string Id { get; init; } = "";
        public Button Tab { get; init; } = null!;
        public WebView2 View { get; init; } = null!;
    }

    private Task EnsureBrowserAsync() => _browserReady ??= EnsureBrowserCoreAsync();

    private async Task<CoreWebView2Environment> GetWebViewEnvironmentAsync()
    {
        if (_browserEnvironment != null)
            return _browserEnvironment;

        Directory.CreateDirectory(BrowserDataFolder);

        string? browserExecutableFolder = null;
        var fixedRuntimePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WebView2FixedRuntime");
        if (Directory.Exists(fixedRuntimePath) && File.Exists(Path.Combine(fixedRuntimePath, "msedgewebview2.exe")))
        {
            browserExecutableFolder = fixedRuntimePath;
            Logger.Log($"Using fixed WebView2 runtime from {fixedRuntimePath}");
        }
        else
        {
            Logger.Log("Using system Evergreen WebView2 runtime");
        }

        var options = new CoreWebView2EnvironmentOptions
        {
            AreBrowserExtensionsEnabled = true
        };

        _browserEnvironment = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder,
            BrowserDataFolder,
            options);

        return _browserEnvironment;
    }

    private async Task EnsureBrowserCoreAsync()
    {
        try
        {
            await ShowSplashStep("Browser");
            var environment = await GetWebViewEnvironmentAsync();
            await ShowSplashStep("Browser view");
            await BrowserView.EnsureCoreWebView2Async(environment);

            var core = BrowserView.CoreWebView2;
            await ShowSplashStep("Browser extensions");
            await EnsureBundledExtensionsAsync(core.Profile);
            WireBrowser(BrowserView);
            core.Navigate(BrowserHomePage());
        }
        catch (Exception ex)
        {
            _browserReady = null;
            Logger.Log(ex);
            StatusText.Text = "The Browser did not open. See Desktop\\BluberryJam-error.log";
        }
    }

    private async Task ReviveBrowser()
    {
        try
        {
            if (BrowserView.CoreWebView2 != null)
                return;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        if (_browserReady is { IsCompleted: false } pending)
        {
            await pending;
            return;
        }

        _browserReady = null;
        await EnsureBrowserAsync();
    }

    private void FlushBrowserHistory()
    {
        if (_browserSaveTimer?.IsEnabled != true)
            return;
        _browserSaveTimer.Stop();
        BrowserHistory.Save(BrowserVisits());
    }

    private string BrowserStartPage(string id)
    {
        if (id == "browser")
            return BrowserHomePage();
        if (id == YouTubeChannelTab)
        {
            var page = YouTubeChannelPage(DefaultName(YouTubeVideos));
            return page.Length == 0 ? BrowserSearchHome : page;
        }

        return BrowserSearchHome;
    }

    private string BrowserHomePage()
    {
        var channel = DefaultName(TwitchChannels).Trim();
        return channel.Length == 0
            ? BrowserSearchHome
            : "https://www.twitch.tv/" + Uri.EscapeDataString(channel.ToLowerInvariant());
    }

    private static bool IsWebAddress(string? text)
    {
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
    }

    private static string BrowserTarget(string text)
    {
        text = text.Trim();
        if (Uri.TryCreate(text, UriKind.Absolute, out var full) && full.Scheme is "http" or "https" or "file")
            return full.AbsoluteUri;

        if (!text.Contains(' '))
        {
            var local = text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase);
            if ((local || text.Contains('.'))
                && Uri.TryCreate((local ? "http://" : "https://") + text, UriKind.Absolute, out var site))
                return site.AbsoluteUri;
        }

        return "https://www.google.com/search?q=" + Uri.EscapeDataString(text);
    }

    private async void BrowserGoTo(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return;
        await OpenBrowserTabAsync(CurrentBrowserId());
        var view = ActiveBrowserView();
        var core = view.CoreWebView2;
        if (core == null)
            return;
        try
        {
            core.Navigate(address);
            view.Focus();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = $"The Browser could not open {address}.";
        }
    }

    private void WireBrowser(WebView2 view)
    {
        var core = view.CoreWebView2;
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(e.Uri))
                core.Navigate(e.Uri);
        };
        core.SourceChanged += (_, _) => BrowserSurfaceChanged(view);
        core.HistoryChanged += (_, _) => BrowserSurfaceChanged(view);
        core.DocumentTitleChanged += (_, _) => BrowserTitleChanged(view);
    }

    private void BrowserSurfaceChanged(WebView2 view)
    {
        NoteRecordingNavigation(view);
        if (!ReferenceEquals(view, ActiveBrowserView()))
            return;
        var source = view.CoreWebView2?.Source ?? "";
        if (!BrowserAddress.IsKeyboardFocusWithin)
            BrowserAddress.Text = source;
        BrowserBack.IsEnabled = view.CoreWebView2?.CanGoBack == true;
        BrowserForward.IsEnabled = view.CoreWebView2?.CanGoForward == true;
        if (IsWebAddress(source))
            NoteBrowserVisit(source, view.CoreWebView2?.DocumentTitle ?? "");
    }

    private void BrowserTitleChanged(WebView2 view)
    {
        var core = view.CoreWebView2;
        if (core == null || !ReferenceEquals(view, BrowserView))
            return;
        var title = core.DocumentTitle ?? "";
        NoteBrowserTwitchTitle(core.Source ?? "", title);
        if (_floats.TryGetValue("browser", out var window))
            window.Title = title.Length == 0 ? "Browser" : $"Browser - {title}";

        var visits = BrowserVisits();
        if (visits.Count > 0 && visits[^1].Url == core.Source && visits[^1].Title != title)
        {
            visits[^1].Title = title;
            QueueBrowserSave();
        }
    }

    private void NoteBrowserVisit(string url, string title)
    {
        var visits = BrowserVisits();
        if (visits.Count > 0 && visits[^1].Url == url)
        {
            visits[^1].Time = DateTime.Now;
        }
        else
        {
            visits.Add(new BrowserVisit { Url = url, Title = title, Time = DateTime.Now });
            if (visits.Count > BrowserHistory.Limit)
                visits.RemoveRange(0, visits.Count - BrowserHistory.Limit);
        }

        QueueBrowserSave();
    }

    private List<BrowserVisit> BrowserVisits() => _browserVisits ??= BrowserHistory.Load();

    private void QueueBrowserSave()
    {
        if (_browserSaveTimer == null)
        {
            _browserSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _browserSaveTimer.Tick += (_, _) =>
            {
                _browserSaveTimer.Stop();
                BrowserHistory.Save(BrowserVisits());
            };
        }

        _browserSaveTimer.Stop();
        _browserSaveTimer.Start();
    }

    private void BrowserBack_Click(object sender, RoutedEventArgs e)
    {
        var core = ActiveBrowserView().CoreWebView2;
        if (core?.CanGoBack == true)
            core.GoBack();
    }

    private void BrowserForward_Click(object sender, RoutedEventArgs e)
    {
        var core = ActiveBrowserView().CoreWebView2;
        if (core?.CanGoForward == true)
            core.GoForward();
    }

    private void BrowserReload_Click(object sender, RoutedEventArgs e)
    {
        var core = ActiveBrowserView().CoreWebView2;
        if (core != null)
            core.Reload();
        else
            _ = OpenBrowserTabAsync(CurrentBrowserId());
    }

    private void BrowserHome_Click(object sender, RoutedEventArgs e) => BrowserGoTo(BrowserStartPage(CurrentBrowserId()));

    private void BrowserGo_Click(object sender, RoutedEventArgs e) => BrowserGoTo(BrowserTarget(BrowserAddress.Text));

    private void BrowserAddress_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            BrowserGoTo(BrowserTarget(BrowserAddress.Text));
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            BrowserAddress.Text = ActiveBrowserView().CoreWebView2?.Source ?? "";
            ActiveBrowserView().Focus();
            e.Handled = true;
        }
    }

    private void BrowserAddress_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(BrowserAddress.SelectAll, DispatcherPriority.Input);
    }

    private void BrowserPopOut_Click(object sender, RoutedEventArgs e)
    {
        FloatTab("browser", TabBrowser);
    }

    private void BrowserBookmarks_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        if (_bookmarks.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No bookmarks yet.", IsEnabled = false });
        foreach (var mark in _bookmarks)
            menu.Items.Add(BrowserBookmarkItem(mark));
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Bookmark this page" };
        add.Click += (_, _) => BookmarkThisPage();
        menu.Items.Add(add);
        if (_bookmarks.Count > 0)
        {
            var remove = new MenuItem { Header = "Remove" };
            foreach (var mark in _bookmarks.ToList())
            {
                var item = new MenuItem { Header = BookmarkLabel(mark), ToolTip = mark.Url };
                item.Click += (_, _) => RemoveBookmark(mark);
                remove.Items.Add(item);
            }

            menu.Items.Add(remove);
        }

        menu.IsOpen = true;
    }

    private MenuItem BrowserBookmarkItem(BrowserBookmark mark)
    {
        var item = new MenuItem { Header = BookmarkLabel(mark), ToolTip = mark.Url };
        item.Click += (_, _) => BrowserGoTo(mark.Url);
        return item;
    }

    private void BookmarkThisPage()
    {
        var core = ActiveBrowserView().CoreWebView2;
        var url = (core?.Source ?? BrowserAddress.Text ?? "").Trim();
        if (!IsWebAddress(url))
        {
            StatusText.Text = "Open a page before bookmarking it.";
            return;
        }

        if (_bookmarks.Any(item => item.Url.Equals(url, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText.Text = "That page is already bookmarked.";
            return;
        }

        var title = (core?.DocumentTitle ?? "").Trim();
        if (title.Length == 0)
            title = BookmarkName(url);
        _bookmarks.Add(new BrowserBookmark { Title = title, Url = url });
        SaveFavoriteLists();
        StatusText.Text = "Bookmarked " + title + ".";
    }

    private void RemoveBookmark(BrowserBookmark mark)
    {
        if (!_bookmarks.Remove(mark))
            return;
        SaveFavoriteLists();
        StatusText.Text = "Removed " + BookmarkLabel(mark) + ".";
    }

    private void LoadBookmarks(List<BrowserBookmark>? saved)
    {
        _bookmarks.Clear();
        var source = saved ?? BrowserBookmark.Defaults();
        foreach (var mark in source)
        {
            var url = (mark.Url ?? "").Trim();
            if (!IsBookmarkAddress(url))
                continue;
            if (_bookmarks.Any(item => item.Url.Equals(url, StringComparison.OrdinalIgnoreCase)))
                continue;
            var title = (mark.Title ?? "").Trim();
            _bookmarks.Add(new BrowserBookmark
            {
                Title = title.Length == 0 ? BookmarkName(url) : title,
                Url = url
            });
        }

        EnsureBubbleBookmarks();
    }

    private static bool IsBookmarkAddress(string url)
    {
        if (IsWebAddress(url))
            return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "file")
            return false;
        var name = Path.GetFileName(uri.LocalPath);
        return name.Equals("ChatBubbles.html", StringComparison.OrdinalIgnoreCase)
            || name.Equals("WordBubbles.html", StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureBubbleBookmarks()
    {
        PointBubble("Chat Bubbles", "ChatBubbles.html", "ChatBubbles.html#chat");
        PointBubble("Word Bubbles", "WordBubbles.html", "ChatBubbles.html#words");
    }

    private void PointBubble(string title, string matchFile, string target)
    {
        var hashAt = target.IndexOf('#');
        var file = hashAt >= 0 ? target[..hashAt] : target;
        var url = new Uri(BubblePath(file)).AbsoluteUri + (hashAt >= 0 ? target[hashAt..] : "");
        var existing = _bookmarks.FirstOrDefault(item =>
            item.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = _bookmarks.FirstOrDefault(item =>
                BookmarkFileName(item.Url).Equals(matchFile, StringComparison.OrdinalIgnoreCase)
                && !IsOtherBubble(title, item));
        }
        if (existing == null && title.Equals("Word Bubbles", StringComparison.OrdinalIgnoreCase))
        {
            existing = _bookmarks.FirstOrDefault(item =>
                IsWordBubbleTarget(item.Url)
                && !item.Title.Equals("Chat Bubbles", StringComparison.OrdinalIgnoreCase));
        }
        if (existing != null)
        {
            existing.Url = url;
            return;
        }
        _bookmarks.Add(new BrowserBookmark { Title = title, Url = url });
    }

    private static bool IsOtherBubble(string title, BrowserBookmark item)
    {
        if (title.Equals("Chat Bubbles", StringComparison.OrdinalIgnoreCase))
            return item.Title.Equals("Word Bubbles", StringComparison.OrdinalIgnoreCase) || IsWordBubbleTarget(item.Url);
        if (title.Equals("Word Bubbles", StringComparison.OrdinalIgnoreCase))
            return item.Title.Equals("Chat Bubbles", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static string BookmarkFileName(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return "";
        var cut = url;
        var hash = cut.IndexOf('#');
        if (hash >= 0)
            cut = cut[..hash];
        var query = cut.IndexOf('?');
        if (query >= 0)
            cut = cut[..query];
        if (Uri.TryCreate(cut, UriKind.Absolute, out var uri))
            return Path.GetFileName(uri.LocalPath);
        return Path.GetFileName(cut);
    }

    private static bool IsWordBubbleTarget(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        var hashAt = url.IndexOf('#');
        if (hashAt >= 0)
        {
            var hash = url[(hashAt + 1)..];
            if (hash.Equals("words", StringComparison.OrdinalIgnoreCase)
                || hash.Equals("word", StringComparison.OrdinalIgnoreCase)
                || hash.Equals("wordbubbles", StringComparison.OrdinalIgnoreCase)
                || hash.Equals("word-bubbles", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        var queryAt = url.IndexOf('?');
        if (queryAt < 0)
            return false;
        var end = hashAt > queryAt ? hashAt : url.Length;
        var query = url.Substring(queryAt + 1, end - queryAt - 1);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.Split('=', 2);
            if (bits.Length == 2
                && bits[0].Equals("tab", StringComparison.OrdinalIgnoreCase)
                && (bits[1].Equals("words", StringComparison.OrdinalIgnoreCase)
                    || bits[1].Equals("word", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    private static string BubblePath(string file)
    {
        var nextToApp = Path.Combine(AppContext.BaseDirectory, file);
        if (File.Exists(nextToApp))
            return nextToApp;
        var inHelper = Path.Combine(AppContext.BaseDirectory, "DevHelper", file);
        if (File.Exists(inHelper))
            return inHelper;
        return nextToApp;
    }

    private void AddBubbleBookmark(string title, string file)
    {
        if (_bookmarks.Any(item => item.Title.Equals(title, StringComparison.OrdinalIgnoreCase)))
            return;
        var url = new Uri(BubblePath(file)).AbsoluteUri;
        if (_bookmarks.Any(item => item.Url.Equals(url, StringComparison.OrdinalIgnoreCase)))
            return;
        _bookmarks.Add(new BrowserBookmark { Title = title, Url = url });
    }

    private static string BookmarkLabel(BrowserBookmark mark)
    {
        var title = string.IsNullOrWhiteSpace(mark.Title) ? mark.Url : mark.Title;
        return title.Length > 70 ? title[..67] + "..." : title;
    }

    private static string BookmarkName(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var site))
            return url;
        var host = site.Host;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            host = host[4..];
        return host.Length == 0 ? url : host;
    }

    private void BrowserHistory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        var visits = BrowserVisits();
        if (visits.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No pages yet.", IsEnabled = false });
        }
        else
        {
            var recent = visits.AsEnumerable().Reverse()
                .DistinctBy(visit => visit.Url)
                .Take(BrowserRecentCount);
            foreach (var visit in recent)
                menu.Items.Add(BrowserVisitItem(visit, withTime: false));

            menu.Items.Add(new Separator());
            var days = new MenuItem { Header = "By day" };
            foreach (var day in visits.AsEnumerable().Reverse().GroupBy(visit => visit.Time.Date).Take(60))
            {
                var dayItem = new MenuItem { Header = day.Key.ToString("dddd, MMM d, yyyy") };
                foreach (var visit in day.Take(200))
                    dayItem.Items.Add(BrowserVisitItem(visit, withTime: true));
                days.Items.Add(dayItem);
            }

            menu.Items.Add(days);
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear history" };
            clear.Click += async (_, _) => await ClearBrowserHistory();
            menu.Items.Add(clear);
        }

        menu.IsOpen = true;
    }

    private MenuItem BrowserVisitItem(BrowserVisit visit, bool withTime)
    {
        var title = string.IsNullOrWhiteSpace(visit.Title) ? visit.Url : visit.Title;
        if (title.Length > 70)
            title = title[..67] + "...";
        var clock = visit.Time.ToString(LogStamp.TwelveHour ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture);
        var header = withTime ? $"{clock}   {title}" : title;
        var item = new MenuItem { Header = header, ToolTip = visit.Url };
        item.Click += (_, _) => BrowserGoTo(visit.Url);
        return item;
    }

    private async Task ClearBrowserHistory()
    {
        var answer = MessageBox.Show(
            "Clear the Browser history? Logins and extensions stay.",
            "BluberryJam",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
            return;

        BrowserVisits().Clear();
        BrowserHistory.Save(BrowserVisits());
        try
        {
            var profile = BrowserView.CoreWebView2?.Profile;
            if (profile != null)
                await profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.BrowsingHistory);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        StatusText.Text = "Browser history is clear.";
    }

    private async void BrowserExtensions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        await EnsureBrowserAsync();
        var profile = BrowserView.CoreWebView2?.Profile;
        if (profile == null)
            return;

        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        try
        {
            var extensions = await profile.GetBrowserExtensionsAsync();
            foreach (var extension in extensions.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
                menu.Items.Add(BrowserExtensionItem(extension));
            if (extensions.Count == 0)
                menu.Items.Add(new MenuItem { Header = "No extensions yet.", IsEnabled = false });
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            menu.Items.Add(new MenuItem { Header = "Extensions did not load.", IsEnabled = false });
        }

        menu.Items.Add(new Separator());
        var add = new MenuItem
        {
            Header = "Add extension folder...",
            ToolTip = "Pick an unpacked extension folder, the one with manifest.json in it."
        };
        add.Click += async (_, _) => await AddBrowserExtension(profile);
        menu.Items.Add(add);
        menu.IsOpen = true;
    }

    private MenuItem BrowserExtensionItem(CoreWebView2BrowserExtension extension)
    {
        var item = new MenuItem { Header = extension.IsEnabled ? extension.Name : $"{extension.Name} (off)" };
        var toggle = new MenuItem { Header = extension.IsEnabled ? "Turn off" : "Turn on" };
        toggle.Click += async (_, _) =>
        {
            try
            {
                var on = !extension.IsEnabled;
                await extension.EnableAsync(on);
                StatusText.Text = $"{extension.Name} is {(on ? "on" : "off")}. Reload the page to see it.";
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                StatusText.Text = $"{extension.Name} did not change.";
            }
        };
        var remove = new MenuItem { Header = "Remove" };
        remove.Click += async (_, _) =>
        {
            try
            {
                await extension.RemoveAsync();
                StatusText.Text = $"{extension.Name} is removed from the Browser.";
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                StatusText.Text = $"{extension.Name} stays in the Browser.";
            }
        };
        item.Items.Add(toggle);
        item.Items.Add(remove);
        return item;
    }

    private static bool IsBrowserTab(string id)
    {
        return id == "browser" || id.StartsWith("browser-", StringComparison.Ordinal);
    }

    private string CurrentBrowserId()
    {
        return IsBrowserTab(_currentTab) ? _currentTab : "browser";
    }

    private IEnumerable<string> BrowserScreenIds()
    {
        foreach (var child in TabButtons.Children)
        {
            if (child is Button { Tag: string id, Visibility: Visibility.Visible } && IsBrowserTab(id))
                yield return id;
        }
    }

    private WebView2 BrowserViewFor(string id)
    {
        if (id.StartsWith("browser-", StringComparison.Ordinal))
        {
            var side = _sideBrowsers.FirstOrDefault(item => item.Id == id);
            if (side != null)
                return side.View;
        }

        return BrowserView;
    }

    private WebView2 ActiveBrowserView() => BrowserViewFor(_currentTab);

    private void ShowBrowserSurface(string id)
    {
        if (_playingRecording)
        {
            BrowserView.Visibility = Visibility.Collapsed;
            foreach (var side in _sideBrowsers)
                side.View.Visibility = Visibility.Collapsed;
            RecordingPlayer.Visibility = Visibility.Visible;
        }
        else
        {
            BrowserView.Visibility = id == "browser" ? Visibility.Visible : Visibility.Collapsed;
            foreach (var side in _sideBrowsers)
                side.View.Visibility = side.Id == id ? Visibility.Visible : Visibility.Collapsed;
            RecordingPlayer.Visibility = Visibility.Collapsed;
        }
        if (id != _currentTab)
            return;
        BrowserClose.Visibility = id.StartsWith("browser-", StringComparison.Ordinal)
            ? Visibility.Visible
            : Visibility.Collapsed;
        var core = BrowserViewFor(id).CoreWebView2;
        if (!BrowserAddress.IsKeyboardFocusWithin)
            BrowserAddress.Text = core?.Source ?? "";
        BrowserBack.IsEnabled = core?.CanGoBack == true;
        BrowserForward.IsEnabled = core?.CanGoForward == true;
        RefreshRecordingList(null);
    }

    private void HighlightSideBrowsers(string id)
    {
        foreach (var side in _sideBrowsers)
            HighlightTab(side.Tab, side.Id == id);
    }

    private async Task OpenBrowserTabAsync(string id)
    {
        await EnsureBrowserAsync();
        if (id != "browser")
            await EnsureSideCoreAsync(id);
        ShowBrowserSurface(id);
    }

    private async Task EnsureSideCoreAsync(string id, string? start = null)
    {
        var side = _sideBrowsers.FirstOrDefault(item => item.Id == id);
        if (side == null || _browserEnvironment == null)
            return;
        if (side.View.CoreWebView2 != null)
        {
            if (!string.IsNullOrEmpty(start))
                side.View.CoreWebView2.Navigate(start);
            return;
        }
        await side.View.EnsureCoreWebView2Async(_browserEnvironment);
        if (side.View.CoreWebView2 == null)
            return;
        WireBrowser(side.View);
        side.View.CoreWebView2.Navigate(string.IsNullOrEmpty(start) ? BrowserSearchHome : start);
    }

    private async Task OpenYouTubeChannelTabAsync(string raw, bool show)
    {
        var page = YouTubeChannelPage(raw);
        if (page.Length == 0)
        {
            StatusText.Text = "That is not a YouTube channel. A live video link goes in Live YouTube Stream.";
            return;
        }

        await EnsureBrowserAsync();
        if (_browserEnvironment == null)
            return;

        if (_sideBrowsers.All(item => item.Id != YouTubeChannelTab))
        {
            var button = new Button
            {
                Content = BrandMark("YouTube"),
                Tag = YouTubeChannelTab,
                Margin = new Thickness(0, 2, 4, 2),
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x2D, 0x2D)),
                ToolTip = "The YouTube streaming channel. The live video is a link on this page."
            };
            button.Click += Tab_Click;
            StyleTab(button, false);
            var index = TabButtons.Children.IndexOf(TabBrowser);
            TabButtons.Children.Insert(Math.Max(0, index) + 1, button);
            var view = new WebView2 { Visibility = Visibility.Collapsed };
            BrowserHost.Children.Add(view);
            _sideBrowsers.Add(new SideBrowser { Id = YouTubeChannelTab, Tab = button, View = view });
        }

        await ShowSplashStep("YouTube channel");
        await EnsureSideCoreAsync(YouTubeChannelTab, page);
        if (!show)
            return;
        if (_floats.TryGetValue("browser", out var browserWindow))
        {
            browserWindow.Activate();
            ShowBrowserSurface(YouTubeChannelTab);
            HighlightSideBrowsers(YouTubeChannelTab);
        }
        else
            ShowTab(YouTubeChannelTab);
        StatusText.Text = "Opening the YouTube streaming channel.";
    }

    private async void BrowserNew_Click(object sender, RoutedEventArgs e)
    {
        await EnsureBrowserAsync();
        if (_browserEnvironment == null)
            return;

        var number = ++_sideBrowserNumber;
        var id = "browser-" + number;
        var button = new Button
        {
            Content = "Browser " + number,
            Tag = id,
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 4, 10, 4),
            ToolTip = "Another browser. It uses the same extensions."
        };
        button.Click += Tab_Click;
        StyleTab(button, false);
        var after = BrowserButton(CurrentBrowserId()) ?? TabBrowser;
        var index = TabButtons.Children.IndexOf(after);
        TabButtons.Children.Insert(index + 1, button);
        var view = new WebView2 { Visibility = Visibility.Collapsed };
        BrowserHost.Children.Add(view);
        _sideBrowsers.Add(new SideBrowser { Id = id, Tab = button, View = view });
        ShowTab(id);
        await EnsureSideCoreAsync(id);
        ShowBrowserSurface(id);
    }

    private async Task OpenLinkBrowserAsync(string url)
    {
        await EnsureBrowserAsync();
        if (_browserEnvironment == null)
        {
            StatusText.Text = "The browser is not ready yet.";
            return;
        }

        var number = ++_sideBrowserNumber;
        var id = "browser-" + number;
        var label = "Link";
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            label = uri.Host;
        var button = new Button
        {
            Content = label,
            Tag = id,
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 4, 10, 4),
            ToolTip = url
        };
        button.Click += Tab_Click;
        StyleTab(button, false);
        var after = BrowserButton(CurrentBrowserId()) ?? TabBrowser;
        var index = TabButtons.Children.IndexOf(after);
        TabButtons.Children.Insert(index + 1, button);
        var view = new WebView2 { Visibility = Visibility.Collapsed };
        BrowserHost.Children.Add(view);
        _sideBrowsers.Add(new SideBrowser { Id = id, Tab = button, View = view });
        if (_floats.TryGetValue("browser", out var window))
            window.Activate();
        ShowTab(id);
        await EnsureSideCoreAsync(id, url);
        ShowBrowserSurface(id);
    }

    private void BrowserClose_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentTab.StartsWith("browser-", StringComparison.Ordinal))
            return;
        var side = _sideBrowsers.FirstOrDefault(item => item.Id == _currentTab);
        if (side == null)
            return;
        var index = TabButtons.Children.IndexOf(side.Tab);
        var previous = "browser";
        if (index > 0 && TabButtons.Children[index - 1] is Button { Tag: string previousId } && IsBrowserTab(previousId))
            previous = previousId;
        TabButtons.Children.Remove(side.Tab);
        BrowserHost.Children.Remove(side.View);
        side.View.Dispose();
        _sideBrowsers.Remove(side);
        ShowTab(previous);
    }

    private Button? BrowserButton(string id)
    {
        if (id == "browser")
            return TabBrowser;
        return _sideBrowsers.FirstOrDefault(item => item.Id == id)?.Tab;
    }

    private static readonly (string Folder, string Name)[] BundledExtensions =
    [
        ("uBlock0.chromium", "uBlock Origin"),
        ("ChromeExtension", "SponsorBlock for YouTube - Skip Sponsorships"),
        ("return-youtube-dislike-chrome-4.1.2", "Return YouTube Dislike")
    ];

    private static async Task EnsureBundledExtensionsAsync(CoreWebView2Profile profile)
    {
        try
        {
            var installed = await profile.GetBrowserExtensionsAsync();
            var names = new HashSet<string>(installed.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var (folderName, extensionName) in BundledExtensions)
            {
                if (names.Contains(extensionName))
                    continue;
                var folder = Path.Combine(AppContext.BaseDirectory, "BrowserExtensions", folderName);
                if (!File.Exists(Path.Combine(folder, "manifest.json")))
                    continue;
                try
                {
                    var extension = await profile.AddBrowserExtensionAsync(folder);
                    if (!extension.IsEnabled)
                        await extension.EnableAsync(true);
                    names.Add(extension.Name);
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private async Task AddBrowserExtension(CoreWebView2Profile profile)
    {
        var dialog = new OpenFolderDialog { Title = "Pick an unpacked extension folder" };
        if (dialog.ShowDialog(this) != true)
            return;

        var folder = dialog.FolderName;
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            StatusText.Text = "That folder has no manifest.json. Pick the folder that holds it.";
            return;
        }

        try
        {
            var extension = await profile.AddBrowserExtensionAsync(folder);
            StatusText.Text = $"{extension.Name} is in the Browser. Reload the page to see it.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = $"The extension did not load: {ex.Message}";
        }
    }
}

public sealed class BrowserBookmark
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";

    public static List<BrowserBookmark> Defaults() =>
    [
        new() { Title = "Google", Url = "https://www.google.com/" },
        new() { Title = "Twitch", Url = "https://www.twitch.tv/" },
        new() { Title = "YouTube", Url = "https://www.youtube.com/" },
        new() { Title = "Discord", Url = "https://discord.com/login" },
        new() { Title = "Slither", Url = "http://slither.com/io" },
        new() { Title = "Moonlander", Url = "http://moonlander.seb.ly/" },
        new() { Title = "Pac-Man", Url = "https://www.google.com/logos/2010/pacman10-i.html" },
        new() { Title = "Torus", Url = "https://www.benjoffe.com/code/games/torus/" },
        new() { Title = "BluberryJam", Url = "https://angelbrace.github.io/BluberryJam-Guide/" }
    ];
}

public class BrowserVisit
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Time { get; set; }
}

public static class BrowserHistory
{
    public const int Limit = 5000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "browser-history.json");

    public static List<BrowserVisit> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new List<BrowserVisit>();
            return JsonSerializer.Deserialize<List<BrowserVisit>>(File.ReadAllText(FilePath), JsonOptions)
                   ?? new List<BrowserVisit>();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return new List<BrowserVisit>();
        }
    }

    public static void Save(List<BrowserVisit> visits)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(visits, JsonOptions));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }
}
