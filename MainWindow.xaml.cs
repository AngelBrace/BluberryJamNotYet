using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfAnimatedGif;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow : Window
{
    public ObservableCollection<ChatMessage> Messages { get; } = new();
    public ObservableCollection<ChatMessage> HighlightFeed { get; } = new();
    public ObservableCollection<ChatMessage> NotesFeed { get; } = new();
    public ObservableCollection<ChatMessage> UserLines { get; } = new();
    public ObservableCollection<ChatMessage> Copied { get; } = new();
    private readonly DispatcherTimer _titleTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private DispatcherTimer? _floatSaveTimer;
    private bool _liveBatch;
    private readonly List<ChatMessage> _liveQueue = new();
    private bool _liveQueued;
    private bool _batchYouTube;
    private int _batchYouTubeLines;
    private bool _gifHold;
    private bool _batchFollowLog;
    private bool _batchFollowUser;
    private bool _batchShowLatest;
    private bool _batchFollowHighlights;
    private bool _swipeTracking;
    private bool _fingerDown;
    private bool _swipeMoved;
    private bool _swipeAnim;
    private bool _swipeDetached;
    private Point _swipeDown;
    private double _swipeLastX;
    private double _swipeX;
    private int _swipeIndex;
    private string _pairKey = "";
    private string _ghostId = "";
    private string _liveId = "";
    private Image? _swipeGhost;
    private readonly Border?[] _swipeCovers = new Border?[2];
    private readonly Dictionary<WebView2, Task> _viewReady = new();
    private readonly HashSet<string> _loggedKeys = new();
    private DateTime? _stampCursor;
    private readonly List<ChatMessage> _pendingLive = new();
    private bool _historyReady;
    private int _logLoad;
    private DateTime _openLogDay;
    private int _keptForgetStart = 7;
    private DateTime _windowStart = DateTime.Today;
    private DateTime _ownHelloAt = DateTime.MinValue;
    private DateTime _ownGoodbyeAt = DateTime.MinValue;
    private int _speechHold;
    private readonly Dictionary<string, string> _berrySeen = new(StringComparer.OrdinalIgnoreCase);
    private bool _buttonsWaiting;
    private DateTime? _streamEndedAt;
    private DateTime _dayHeldFor;
    private bool _dayRollBusy;
    private bool _forgetRollPending;
    private bool _forgetRolledOnOpen;
    private int _titleMisses;
    private DateTime? _forgetHistoryFor;
    private List<ChatMessage> _forgetHistory = new();
    private string _keptLogStart = "";
    private string _lastBlueUser = "";
    private readonly List<ChatMessage> _blueCueRows = new();
    private DateTime _lastBlueAt;
    private readonly DispatcherTimer _dayTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _forgetQuietTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _holdNumbers;
    private int _twitchNumbers;
    private int _youTubeNumbers;
    private int _savedLogGeneration;
    private ScrollViewer? _chatScroll;
    private readonly List<ChatMessage> _logMatches = new();
    private readonly List<ChatMessage> _userMatches = new();
    private int _logMatchIndex = -1;
    private int _userMatchIndex = -1;
    private ChatMessage? _highlighted;
    private string _highlightQuery = "";
    private string _userPanelName = "";
    private ChatMessage? _sharedSource;
    private readonly ObservableCollection<ChatMessage> _youTubePool = new();
    private readonly ObservableCollection<ChatMessage> _eventTwitchPool = new();
    private ChatMessage? _duoHintTarget;
    private readonly ObservableCollection<ChatMessage> _shown = new();
    private bool _poolQuiet;
    private string _currentTab = "all";
    private string _highlightFeed = "highlights";
    private bool _messagesRemoved;
    public static readonly RoutedCommand OpenSetupCommand = new();
    public static readonly RoutedCommand FloatTabCommand = new();
    public static readonly RoutedCommand DockTabCommand = new();

    private readonly Dictionary<string, Window> _floats = new();
    private readonly Dictionary<string, FloatSpot> _floatSpots = new();
    private readonly FloatDock _floatDock = new();
    private Point _tabDragOrigin;
    private bool _tabDragged;
    private bool _appClosing;
    public ObservableCollection<ForgetTail> ForgetCustomButtons { get; } = new() { new("Nice") };
    private readonly List<string> _emoteRecent = new();
    private string _emoteGroup = "Channel";
    private TextBox? _replyEmoteBox;

    public MainWindow()
    {
        SourceInitialized += (_, _) => PaintTitleBar(this);
        InitializeComponent();
        WatchIrcRowOrder();
        SoundVolumeSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(SoundVolume_DragStarted));
        SoundVolumeSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(SoundVolume_DragCompleted));
        IrcComposer.ReplyChanged += PaintDuoReply;
        NoteSplash("Window");
        if (!_nickTabRegistered)
        {
            _nickTabRegistered = true;
            EventManager.RegisterClassHandler(typeof(TextBox), Keyboard.PreviewKeyDownEvent, new KeyEventHandler(NickTab_KeyDown));
        }
        ChatList.ItemsSource = _shown;
        ChannelBox.ItemsSource = TwitchChannels;
        TwitchList.ItemsSource = TwitchChannels;
        YouTubeList.ItemsSource = YouTubeVideos;
        UserList.ItemsSource = UserLines;
        CopiedList.ItemsSource = Copied;
        HighlightList.ItemsSource = HighlightRows;
        HighlightFeedList.ItemsSource = _unseenHighlights["highlights"];
        NotesList.ItemsSource = _people;
        CollectionViewSource.GetDefaultView(_people).Filter = NoteFilter;
        LinkList.ItemsSource = _linkRows;
        _linkView = CollectionViewSource.GetDefaultView(_linkRows);
        _linkView.Filter = LinkRowVisible;
        ForgetButtonsPopup.Opened += (_, _) => PlayForgetButtonGifs();
        ForgetButtonsPopup.Closed += (_, _) => StopForgetButtonGifs();
        LogViewerList.ItemsSource = SavedLog;
        _forgetTwitch.Icon = "pack://application:,,,/twitchIcon.png";
        _forgetYouTube.Icon = "pack://application:,,,/youtubeIcon.png";
        _forgetTwitchGreen = ViewOf(_forgetTwitch.GreenNames);
        _forgetTwitchBlue = ViewOf(_forgetTwitch.BlueNames);
        _forgetTwitchGrey = ViewOf(_forgetTwitch.GreyNames);
        _forgetTwitchPink = ViewOf(_forgetTwitch.PinkNames);
        _forgetYouTubeGreen = ViewOf(_forgetYouTube.GreenNames);
        _forgetYouTubeBlue = ViewOf(_forgetYouTube.BlueNames);
        _forgetYouTubeGrey = ViewOf(_forgetYouTube.GreyNames);
        _forgetYouTubePink = ViewOf(_forgetYouTube.PinkNames);
        _forgetTwitch.Changed += RefreshForgetCounts;
        _forgetYouTube.Changed += RefreshForgetCounts;
        _forgetMeTimer.Tick += (_, _) =>
        {
            _forgetMeTimer.Stop();
            ApplyForgetMe(save: true);
        };
        ChatterNotes.Load();
        LinkBook.Load();
        ShowForgetBuilder();
        _dayTimer.Tick += (_, _) =>
        {
            ForgetWindowTick();
            RefreshNoteClocks();
        };
        _dayTimer.Start();
        _forgetQuietTimer.Tick += (_, _) => ForgetQuietTick();
        _forgetQuietTimer.Start();
        ShowForgetPlatform();
        CommandBindings.Add(new CommandBinding(OpenSetupCommand, OpenSetup_Executed, OpenSetup_CanExecute));
        CommandBindings.Add(new CommandBinding(FloatTabCommand, FloatTab_Executed, FloatTab_CanExecute));
        CommandBindings.Add(new CommandBinding(DockTabCommand, DockTab_Executed, DockTab_CanExecute));
        InputBindings.Add(new KeyBinding(OpenSetupCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift));
        InputBindings.Add(new KeyBinding(FloatTabCommand, Key.F, ModifierKeys.Control | ModifierKeys.Shift));
        InputBindings.Add(new KeyBinding(DockTabCommand, Key.X, ModifierKeys.Control | ModifierKeys.Shift));

        PreviewGotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is TextBoxBase)
                HoldGifs(true);
        };
        PreviewLostKeyboardFocus += (_, e) =>
        {
            if (e.OldFocus is TextBoxBase && e.NewFocus is not TextBoxBase)
                HoldGifs(false);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (_currentTab == "scratch" && _scratchView == "paint"
                && Keyboard.FocusedElement is not TextBoxBase
                && PaintPad.HandleKeyDown(e))
            {
                e.Handled = true;
                return;
            }

            // Ctrl+Up / Ctrl+Down move between search checkmarks
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
                && e.Key is Key.Up or Key.Down
                && Keyboard.FocusedElement is not TextBoxBase
                && _logMatches.Count > 0)
            {
                MoveLogMatch(e.Key == Key.Up ? -1 : 1);
                e.Handled = true;
                return;
            }

            if (e.Key is Key.PageUp or Key.PageDown
                && Keyboard.FocusedElement is not TextBoxBase)
            {
                var list = ActiveChatList();
                if (list != null)
                {
                    var viewer = ListScroll(list);
                    if (viewer != null)
                    {
                        var page = viewer.ViewportHeight * 0.9;
                        var delta = e.Key == Key.PageUp ? -page : page;
                        viewer.ScrollToVerticalOffset(Math.Max(0, viewer.VerticalOffset + delta));
                        e.Handled = true;
                        return;
                    }
                }
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
                && Keyboard.FocusedElement is not TextBoxBase)
            {
                if (e.Key is Key.OemPlus or Key.Add)
                {
                    NudgeReadability(1);
                    e.Handled = true;
                    return;
                }

                if (e.Key is Key.OemMinus or Key.Subtract)
                {
                    NudgeReadability(-1);
                    e.Handled = true;
                    return;
                }

                if (e.Key is Key.D0 or Key.NumPad0)
                {
                    SetReadability(100);
                    e.Handled = true;
                    return;
                }
            }
        };
        PreviewKeyUp += (_, e) =>
        {
            if (_currentTab == "scratch" && _scratchView == "paint" && PaintPad.HandleKeyUp(e))
                e.Handled = true;
        };
        _chatGifTimer.Tick += (_, _) => AdvanceChatGifs();
        Messages.CollectionChanged += (_, e) =>
        {
            NoteMessageNumbers(e);
            if (!_poolQuiet)
                MirrorPools(e);
        };
        LoadFavoriteLists();
        WirePracticeComposer();
        IrcComposer.LocalCommand = line => TryHandleSlashTimer(line, TimerIrc) || TryHandleSlashIgnore(line);
        PracticeComposer.LocalCommand = line => TryHandleSlashTimer(line, TimerNoRoom) || TryHandleSlashIgnore(line);
        IrcComposer.ReviewLine = ReviewCaps;
        PracticeComposer.ReviewLine = ReviewCaps;
        IrcComposer.LineEdited += NoteCapsTyping;
        PracticeComposer.LineEdited += NoteCapsTyping;
        EmoteStore.Stored += OnChatGifStored;
        IrcComposer.GifsChanged += () => ApplyShowGifs(IrcComposer.ShowGifs);
        PracticeComposer.GifsChanged += () => ApplyShowGifs(PracticeComposer.ShowGifs);
        WireTwitchEmotePicker();
        EmoteTileAnimator.Watch(EmoteScroll);
        ShowScratchView(_scratchView);
        NoteSplash("Log writer");
        ChatLog.Start();
        NoteSplash("Emote files");
        EmoteStore.Start();
        EmoteCatalog.Warmed += () => _ = Dispatcher.InvokeAsync(async () =>
        {
            await ShowSplashStep("Emote panels");
            PreloadEmotePanels();
        }, DispatcherPriority.Background);
        NoteSplash("Emote pictures");
        EmoteCatalog.Warm();
        Closing += Window_Closing;
        Loaded += Window_Loaded;
        Activated += (_, _) => RefreshAsciiPicker();
        NoteSplash("Home tab");
        ShowTab(HomeRoom());
        StatusText.Text = "Opening today's log…";
        _saveReady = true;
    }

    private void NoteSplash(string process)
    {
        if (StartupSplash.Visibility != Visibility.Visible)
            return;
        var line = DateTime.Now.ToString("h:mm:ss.fff tt", CultureInfo.CurrentCulture) + "  " + process;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendSplash(line));
            return;
        }

        AppendSplash(line);
    }

    private void AppendSplash(string line)
    {
        if (StartupSplash.Visibility != Visibility.Visible)
            return;
        StartupStep.Text = StartupStep.Text.Length == 0 ? line : StartupStep.Text + Environment.NewLine + line;
    }

    private async Task ShowSplashStep(string process)
    {
        if (StartupSplash.Visibility != Visibility.Visible)
            return;
        NoteSplash(process);
        await Dispatcher.Yield(DispatcherPriority.Render);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            WatchChatScroll();
            LatestButton.Visibility = Visibility.Collapsed;
            if (_displayAngle != 0 || _displayWidth > 0)
                ApplyDisplay(_displayAngle, _displayWidth, _displayHeight);
            await RestoreTodayAsync();
            if (AppPaths.Demo)
            {
                StartDemo();
                return;
            }
            await OpenSavedRoomsAsync();
            await ShowSplashStep("IRC");
            PrepareIrc();
            await FinishOpeningForgetDayAsync();
        }
        finally
        {
            StartupSplash.Visibility = Visibility.Collapsed;
        }
    }

    private async Task OpenSavedRoomsAsync()
    {
        var channel = DefaultName(TwitchChannels);
        var youTube = DefaultName(YouTubeVideos);
        if (string.IsNullOrEmpty(channel) && string.IsNullOrEmpty(youTube))
            return;

        try
        {
            if (_showTwitch && !string.IsNullOrEmpty(channel))
                await OpenTwitchAsync(channel, refill: true);
            if (_showYouTube && !string.IsNullOrEmpty(youTube))
            {
                await OpenYouTubeChannelTabAsync(youTube, show: false);
                BeginYouTubePeek(youTube);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static string DefaultName(IEnumerable<FavoriteItem> items)
    {
        foreach (var item in items)
        {
            if (item.IsDefault && !string.IsNullOrWhiteSpace(item.Name))
                return item.Name;
        }

        return "";
    }

    public ObservableCollection<FavoriteItem> TwitchChannels { get; } = new();
    public ObservableCollection<FavoriteItem> YouTubeVideos { get; } = new();
    private bool _settingDefault;
    private string _theme = "Dark";
    private readonly List<HighlightEntry> _highlights = new();
    private readonly Dictionary<string, ObservableCollection<ChatMessage>> _unseenHighlights = new(StringComparer.Ordinal)
    {
        ["highlights"] = new(),
        ["channel"] = new(),
        ["me"] = new(),
        ["system"] = new(),
        ["streamelements"] = new(),
        ["greetings"] = new(),
        ["partings"] = new(),
        ["gifts"] = new(),
        ["redeems"] = new(),
        ["raids"] = new(),
        ["bits"] = new(),
        ["announcements"] = new(),
        ["moderation"] = new(),
        ["follows"] = new(),
        ["polls"] = new(),
        ["predictions"] = new(),
        ["hypetrain"] = new()
    };
    private string _pooledMe = "";
    private readonly HashSet<ChatMessage> _dismissedHighlights = new();
    private readonly HashSet<string> _dismissedHighlightKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ackedHighlightKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ChatMessage>> _clearedHighlights = new(StringComparer.Ordinal);
    private List<ChatMessage>? _highlightSource;
    private List<ChatMessage> _todayLog = new();
    private string _todayLogDay = "";
    private DateTime _highlightHistoryFor;
    private int _highlightFillEpoch;
    private bool _showWordCount;
    private string _lastHighlightMode = "highlights";
    // Round-trips the old setting. The channel name is not painted from it.
    private bool _highlightChannel = true;
    private bool _highlightSounds = true;
    private bool _timerSounds = true;
    private bool _ircMentionSounds = true;
    private bool _streamTitleSounds = true;
    private int _soundVolume = 100;
    private bool _volumeDragging;
    private bool _clock12;
    private readonly ForgetMeNotBoard _forgetTwitch = new();
    private readonly ForgetMeNotBoard _forgetYouTube = new();
    private readonly List<string> _forgetHelloUndo = new();
    private readonly List<string> _forgetGoodbyeUndo = new();
    private string _supportBurstUser = "";
    private DateTime _supportBurst;
    private DateTime _systemChime;
    private DateTime _streamElementsChime;
    private readonly List<(string User, int Bits, DateTime At)> _cheerSeen = new();
    private readonly List<ChatMessage> _heldCheers = new();
    private DispatcherTimer? _cheerHold;
    private readonly DispatcherTimer _forgetMeTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private ICollectionView? _forgetTwitchGreen;
    private ICollectionView? _forgetTwitchBlue;
    private ICollectionView? _forgetTwitchGrey;
    private ICollectionView? _forgetTwitchPink;
    private ICollectionView? _forgetYouTubeGreen;
    private ICollectionView? _forgetYouTubeBlue;
    private ICollectionView? _forgetYouTubeGrey;
    private ICollectionView? _forgetYouTubePink;
    private readonly List<ChatMessage> _cuePaint = new();
    private bool _cuePaintQueued;
    private bool _forgetCopyArmed;
    private Point _forgetDragOrigin;
    private bool _forgetDragged;
    private bool _forgetTouch;
    private bool _forgetMeNot;
    private static bool _nickTabRegistered;
    private readonly HashSet<TextBox> _bareNick = new();
    private bool _duoTwitchChat;
    private bool _duoYouTubeChat;
    private YouTubeLive? _youTubeLive;
    private string _youTubeVideoId = "";
    private bool _showTwitch = true;
    private bool _showYouTube = true;
    private bool _showIrc = true;
    private int _duoWaiting;
    private int _duoYouTubeWaiting;
    private bool _forgetArrivalBell = true;
    private bool _forgetTabReady;
    private readonly HashSet<string> _forgetOpenedGreen = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SolidColorBrush ForgetArrivalFace = FreezeForgetGreen();
    private bool _forgetCopyToChats;
    private bool _forgetEnterMode;
    private bool _bluberryAutoSend;
    private bool _giftAutoSend = true;
    private string _noteQuery = "";
    private readonly HashSet<string> _linkHidden = new(StringComparer.OrdinalIgnoreCase);
    private System.ComponentModel.ICollectionView? _linkView;
    private static readonly string[] LinkKinds = { "streamelements", "gif", "jpg", "png" };
    private Window? _berryPopup;
    private bool _nickTint;
    private bool _textShadow;
    private bool _forgetHello = true;
    private string _forgetPlatform = "twitch";
    private ForgetSessionData _forgetSession = new();
    private DispatcherTimer? _forgetSessionTimer;
    private string _forgetScannedMe = "\0";
    private string _forgetHelloLine = "";
    private string _forgetGoodbyeLine = "";
    private string _highlightPick = "Orange";
    public System.Collections.ObjectModel.ObservableCollection<HighlightRow> HighlightRows { get; } = new();
    private bool _saveDailyLogs = true;
    private bool _saveGreyLog = true;
    private int _displayAngle;
    private int _displayWidth;
    private int _displayHeight;
    private int _panelGapX;
    private int _panelGapY;
    private int _tabStep = 2;
    private int _messageFont = 14;
    private int _messageHeight = 8;
    private int _readability = 100;
    private static readonly int[] ReadabilitySteps = { 100, 125, 150, 175, 200 };
    private readonly List<string> _ircIgnored = new();
    private bool _settingMessageFont;
    private static readonly int[] MessageFonts = { 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28 };
    private static readonly int[] MessageHeights = { 0, 2, 4, 6, 8, 10, 12, 14, 16, 20, 24, 28, 32 };
    private readonly ChatMessage _messageSample = new()
    {
        Platform = "twitch",
        User = "Won_Won_99",
        Text = "IT TASTES LIKE SPACE AND PEPPERONI",
        Time = "22:17:35"
    };
    private static readonly (double Font, Thickness Pad, Thickness ClosePad)[] TabSteps =
    {
        (10, new Thickness(7, 2, 7, 2), new Thickness(6, 2, 6, 2)),
        (11, new Thickness(8, 3, 8, 3), new Thickness(6, 3, 6, 3)),
        (12, new Thickness(10, 4, 10, 4), new Thickness(8, 4, 8, 4)),
        (15, new Thickness(13, 6, 13, 6), new Thickness(10, 6, 10, 6)),
        (18, new Thickness(16, 8, 16, 8), new Thickness(12, 8, 12, 8))
    };
    private static readonly string[] TabStepNames = { "Smaller", "Small", "Normal", "Large", "Larger" };
    private bool _saveReady;
    private string _savedLogDay = "";
    private CancellationTokenSource? _vodChat;
    public ObservableCollection<ChatMessage> SavedLog { get; } = new();
    private string _logView = "lines";
    private string _logPlatform = "all";
    private string _allPlatform = "all";

    private void LoadFavoriteLists()
    {
        NoteSplash("Settings");
        var lists = Favorites.Load();
        FillFavorites(TwitchChannels, lists.Twitch, FirstChoice(lists.DefaultTwitch, lists.LastTwitch));
        FillFavorites(YouTubeVideos, lists.YouTube, lists.DefaultYouTube ?? "");
        if (lists.WindowWidth >= 400 && lists.WindowHeight >= 300)
        {
            Width = lists.WindowWidth;
            Height = lists.WindowHeight;
        }

        _currentMessagesWidth = lists.CurrentMessagesWidth;
        _currentMessagesHeight = lists.CurrentMessagesHeight;

        var twitchDefault = DefaultName(TwitchChannels);
        EmoteCatalog.SetChannel(twitchDefault);
        if (!string.IsNullOrEmpty(twitchDefault))
            ChannelBox.Text = twitchDefault;
        ApplyTheme(lists.Theme);
        _saveDailyLogs = lists.SaveDailyLogs ?? true;
        SaveLogToggle.IsChecked = _saveDailyLogs;
        _saveGreyLog = lists.SaveGreyLog ?? true;
        GreyLogToggle.IsChecked = _saveGreyLog;
        _displayAngle = lists.DisplayAngle is 90 or 180 or 270 ? lists.DisplayAngle : 0;
        _displayWidth = lists.DisplayWidth;
        _displayHeight = lists.DisplayHeight;
        _panelGapX = Math.Clamp(lists.PanelGapX, -16, 96);
        _panelGapY = Math.Clamp(lists.PanelGapY, 0, 96);
        ApplyPanelGap();
        _tabStep = lists.TabStep is >= 0 and <= 4 ? lists.TabStep.Value : 2;
        _messageFont = lists.MessageFont is int font && MessageFonts.Contains(font) ? font : 14;
        _messageHeight = lists.MessageHeight is int height && MessageHeights.Contains(height) ? height : 8;
        _readability = SnapReadability(lists.Readability);
        _highlightChannel = lists.HighlightChannel;
        _highlightSounds = lists.HighlightSounds;
        _timerSounds = lists.TimerSounds;
        _ircMentionSounds = lists.IrcMentionSounds;
        _streamTitleSounds = lists.StreamTitleSounds;
        _soundVolume = Math.Clamp(lists.SoundVolume, 0, 100);
        Highlights.Volume = _soundVolume;
        _clock12 = lists.Clock12Hour;
        TwitchClientIdBox.Text = lists.TwitchClientId ?? "";
        _showTwitch = lists.ShowTwitch ?? true;
        _showYouTube = lists.ShowYouTube ?? true;
        if (!_showTwitch && !_showYouTube)
            _showTwitch = true;
        _allPlatform = lists.AllPlatform is "twitch" or "youtube" or "all" ? lists.AllPlatform : "all";
        _showIrc = lists.ShowIrc ?? true;
        ShowTwitchToggle.IsChecked = _showTwitch;
        ShowYouTubeToggle.IsChecked = _showYouTube;
        ShowIrcToggle.IsChecked = _showIrc;
        ShowIrcToggle.Visibility = IrcExtension.Installed ? Visibility.Visible : Visibility.Collapsed;
        LogStamp.TwelveHour = _clock12;
        Clock12Toggle.IsChecked = _clock12;
        _highlights.Clear();
        foreach (var entry in lists.Highlights ?? new List<HighlightEntry>())
        {
            var word = (entry.Word ?? "").Trim();
            if (word.Length == 0)
                continue;
            _highlights.RemoveAll(item => item.Word.Equals(word, StringComparison.OrdinalIgnoreCase));
            _highlights.Add(new HighlightEntry
            {
                Word = word,
                Color = Highlights.Canonical(entry.Color),
                Note = Highlights.NoteForColor(entry.Color)
            });
        }
        TouchHighlightRules();
        ShowHighlightRows();
        HighlightSoundsToggle.IsChecked = _highlightSounds;
        SoundVolumeSlider.Value = _soundVolume;
        SoundVolumeReadout.Text = _soundVolume.ToString(CultureInfo.InvariantCulture) + "%";
        _forgetMeNot = lists.ForgetMeNot;
        ForgetToggle.IsChecked = _forgetMeNot;
        _duoTwitchChat = lists.DuoTwitchChat;
        ApplyDuoTwitchChat();
        _duoYouTubeChat = lists.DuoYouTubeChat;
        ApplyDuoYouTubeChat();
        ApplyRooms();
        _forgetArrivalBell = lists.ForgetArrivalBell;
        ForgetArrivalToggle.IsChecked = _forgetArrivalBell;
        _forgetCopyToChats = lists.ForgetCopyToChats == true;
        ForgetCopyToChats.IsChecked = _forgetCopyToChats;
        _forgetEnterMode = lists.ForgetEnterMode == true;
        ForgetEnterMode.IsChecked = _forgetEnterMode;
        _bluberryAutoSend = lists.BluberryAutoSend == true;
        ShowBerryEditors(lists.BluberryMessages);
        _giftAutoSend = lists.GiftAutoSend ?? true;
        GiftQuickLines.Text = string.Join('\n', BluberryMessages.Kept(lists.GiftQuickReplies, BluberryMessages.DefaultGifts));
        PaintBerrySendMode();
        _linkHidden.Clear();
        foreach (var kind in lists.LinkHidden ?? new List<string>())
        {
            if (LinkKinds.Contains(kind))
                _linkHidden.Add(kind);
        }
        PaintLinkFilters();
        _panelLooks.Clear();
        foreach (var pair in lists.PanelLooks ?? new Dictionary<string, PanelLook>())
        {
            if (pair.Value == null || pair.Key.Length == 0)
                continue;
            if (!MessageFonts.Contains(pair.Value.Font) || !MessageHeights.Contains(pair.Value.Height))
                continue;
            _panelLooks[pair.Key] = pair.Value;
        }
        _giftSingle = lists.GiftNoticesSingle;
        PaintGiftFold();
        _nickTint = lists.NickTint;
        NickTintToggle.IsChecked = _nickTint;
        _textShadow = lists.TextShadow;
        TextShadowToggle.IsChecked = _textShadow;
        var forgetMe = (lists.ForgetMeNotMe ?? "").Trim();
        if (forgetMe.Length == 0)
            forgetMe = DefaultName(TwitchChannels);
        ForgetMeBox.Text = forgetMe;
        AlsoKnownBox.Text = lists.AlsoKnownAs ?? "";
        _showWordCount = lists.ShowWordCount;
        WordCountToggle.IsChecked = _showWordCount;
        _statsSpokenWords = lists.StatsSpokenWords;
        StatsSpokenToggle.IsChecked = _statsSpokenWords;
        ForgetHelloWords.Text = string.IsNullOrWhiteSpace(lists.ForgetHelloWords)
            ? ForgetMeNotBoard.DefaultHelloWords
            : lists.ForgetHelloWords.Trim();
        ForgetGoodbyeWords.Text = GreetingList(lists.ForgetGoodbyeWords, ForgetMeNotBoard.DefaultGoodbyeWords, "blu9Byee, byes, bye, goodbye");
        ApplyGreetingWords();
        SupportReplyBox.Text = WinReply(lists.SupportReply, emptyIsDefault: true);
        TipReplyBox.Text = lists.TipReply == null ? "@nick W" : lists.TipReply;
        LoadNotices(lists.Notices);
        LoadBookmarks(lists.Bookmarks);
        _forgetTwitch.Me = forgetMe;
        _forgetYouTube.Me = forgetMe;
        SyncOwnNicks();
        _keptForgetStart = lists.ForgetMeNotStart is >= 0 and <= 23 ? lists.ForgetMeNotStart : 7;
        _keptLogStart = lists.LogStart ?? "";
        LoadForgetSession(lists);
        ResolveOpeningWindow(lists.ForgetWindowStart);
        FillForgetWindow();
        NoteSplash("Emote names");
        EmoteCatalog.Reload();
        if (lists.ForgetCustomButtons != null)
        {
            ForgetCustomButtons.Clear();
            foreach (var label in lists.ForgetCustomButtons)
            {
                var text = (label ?? "").Trim();
                if (text.Length == 0)
                    continue;
                var tail = new ForgetTail(text);
                if (tail.Label.Length == 0)
                    continue;
                if (EmoteCatalog.IsEmoteName(tail.Label))
                    continue;   // conflicts with an emote or emoji; not allowed as a custom button
                if (ForgetCustomButtons.Any(item => item.Label.Equals(tail.Label, StringComparison.OrdinalIgnoreCase)))
                    continue;
                ForgetCustomButtons.Add(tail);
            }
        }

        foreach (var button in ForgetCustomButtons)
            button.RefreshPicture();
        _emoteRecent.Clear();
        if (lists.ForgetRecent != null)
        {
            foreach (var token in lists.ForgetRecent)
            {
                var text = (token ?? "").Trim();
                if (text.Length == 0 || _emoteRecent.Any(item => item.Equals(text, StringComparison.Ordinal)))
                    continue;
                _emoteRecent.Add(text);
                if (_emoteRecent.Count == 30)
                    break;
            }
        }
        IrcComposer.SetLists(lists.IrcFaveEmotes, lists.IrcQuickEmotes);
        IrcComposer.ShowJoins = lists.IrcShowJoins;
        IrcComposer.ShowParts = lists.IrcShowParts;
        var replyStyle = lists.IrcReplyStyle ?? (lists.IrcRepliesExpanded == false ? 1 : 0);
        IrcComposer.SetAppearance(
            lists.IrcFont == 0 ? 14 : lists.IrcFont,
            lists.IrcReadableColors ?? true,
            lists.IrcShowTime ?? true,
            replyStyle,
            lists.IrcLineSpace ?? 6,
            lists.IrcClassicMarks ?? false,
            lists.IrcEditSize == 0 ? 14 : lists.IrcEditSize);
        IrcComposer.ShowNickList = lists.IrcShowNicks ?? true;
        IrcComposer.NickBadges = lists.IrcNickBadges ?? false;
        IrcComposer.ShowMe = lists.IrcShowMe ?? true;
        IrcComposer.CapsFilter = lists.CapsFilter;
        _showChatGifs = lists.ShowChatGifs ?? true;
        DuoShowGifs.IsChecked = _showChatGifs;
        IrcComposer.ShowGifs = _showChatGifs;
        ApplyNickColumn();
        _ircIgnored.Clear();
        foreach (var name in lists.IrcIgnored ?? new List<string>())
        {
            var text = (name ?? "").Trim().TrimStart('@');
            if (text.Length == 0 || _ircIgnored.Any(item => item.Equals(text, StringComparison.OrdinalIgnoreCase)))
                continue;
            _ircIgnored.Add(text);
        }
        ShowIgnoreSetup();
        _floatSpots.Clear();
        foreach (var spot in lists.Floats ?? new List<FloatSpot>())
        {
            if (spot.Tab is "twitch-chat" or "youtube-chat" or "forget-me-not" or "browser" or "twitch-irc" or "highlights"
                && spot.Width >= 360 && spot.Height >= 280)
                _floatSpots[spot.Tab] = spot;
        }
        ApplyForgetTab();
        MarkHighlightPick(_highlightPick);
        HighlightDisplay();
        ApplyTabSize();
        ApplyMessageChrome();
        ApplyReadabilityChrome();
        ApplyLook(_messageSample);
        MessagePreview.Content = _messageSample;
        PaintSoundToggles();
    }

    private static void FillFavorites(ObservableCollection<FavoriteItem> target, IEnumerable<string> names, string preferred)
    {
        var marked = false;
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            var isDefault = !marked && name.Equals(preferred, StringComparison.OrdinalIgnoreCase);
            if (isDefault)
                marked = true;
            target.Add(new FavoriteItem(name, isDefault));
        }

        if (!marked && target.Count == 1)
            target[0].IsDefault = true;
    }

    private static string FirstChoice(string preferred, string fallback)
    {
        return string.IsNullOrWhiteSpace(preferred) ? fallback : preferred;
    }

    private void SaveFavoriteLists()
    {
        Favorites.Save(new FavoriteLists
        {
            Twitch = TwitchChannels.Select(item => item.Name).ToList(),
            YouTube = YouTubeVideos.Select(item => item.Name).ToList(),
            DefaultTwitch = DefaultName(TwitchChannels),
            DefaultYouTube = DefaultName(YouTubeVideos),
            WindowWidth = ActualWidth > 0 ? ActualWidth : Width,
            WindowHeight = ActualHeight > 0 ? ActualHeight : Height,
            CurrentMessagesWidth = _currentMessagesWidth,
            CurrentMessagesHeight = _currentMessagesHeight,
            LastTwitch = ChannelBox.Text.Trim(),
            LastYouTube = LiveYouTubeBox.Text.Trim(),
            Theme = _theme,
            SaveDailyLogs = _saveDailyLogs,
            SaveGreyLog = _saveGreyLog,
            DisplayAngle = _displayAngle,
            DisplayWidth = _displayWidth,
            DisplayHeight = _displayHeight,
            PanelGapX = _panelGapX,
            PanelGapY = _panelGapY,
            TabStep = _tabStep,
            MessageFont = _messageFont,
            MessageHeight = _messageHeight,
            Readability = _readability,
            Highlights = _highlights.Select(item => new HighlightEntry { Word = item.Word, Color = item.Color, Note = Highlights.NoteForColor(item.Color) }).ToList(),
            HighlightChannel = _highlightChannel,
            HighlightSounds = _highlightSounds,
            SoundVolume = _soundVolume,
            TimerSounds = _timerSounds,
            IrcMentionSounds = _ircMentionSounds,
            StreamTitleSounds = _streamTitleSounds,
            Clock12Hour = _clock12,
            ForgetMeNot = _forgetMeNot,
            DuoTwitchChat = _duoTwitchChat,
            DuoYouTubeChat = _duoYouTubeChat,
            ShowTwitch = _showTwitch,
            ShowYouTube = _showYouTube,
            AllPlatform = _allPlatform,
            ShowIrc = _showIrc,
            ForgetArrivalBell = _forgetArrivalBell,
            ForgetCopyToChats = _forgetCopyToChats,
            ForgetEnterMode = _forgetEnterMode,
            PanelLooks = _panelLooks.Count == 0 ? null : new Dictionary<string, PanelLook>(_panelLooks),
            BluberryMessages = CurrentBerryLists(),
            BluberryAutoSend = _bluberryAutoSend,
            GiftQuickReplies = BluberryMessages.FromText(GiftQuickLines.Text),
            GiftAutoSend = _giftAutoSend,
            LinkHidden = _linkHidden.ToList(),
            GiftNoticesSingle = _giftSingle,
            NickTint = _nickTint,
            TextShadow = _textShadow,
            ForgetMeNotMe = ForgetMeNameToSave(),
            AlsoKnownAs = AlsoKnownBox.Text.Trim(),
            ShowWordCount = _showWordCount,
            StatsSpokenWords = _statsSpokenWords,
            ForgetHelloWords = ForgetHelloWords.Text.Trim(),
            TwitchClientId = TwitchClientIdBox.Text.Trim(),
            ForgetGoodbyeWords = ForgetGoodbyeWords.Text.Trim(),
            SupportReply = SupportReplyText(),
            TipReply = (TipReplyBox.Text ?? "").Trim(),
            ForgetMeNotStart = _keptForgetStart,
            ForgetWindowStart = _windowStart,
            LogStart = _keptLogStart,
            ForgetCustomButtons = ForgetCustomButtons.Select(item => item.Source).ToList(),
            ForgetRecent = _emoteRecent.ToList(),
            IrcShowJoins = IrcComposer.ShowJoins,
            IrcShowParts = IrcComposer.ShowParts,
            IrcShowNicks = IrcComposer.ShowNickList,
            IrcNickBadges = IrcComposer.NickBadges,
            IrcShowMe = IrcComposer.ShowMe,
            CapsFilter = IrcComposer.CapsFilter,
            IrcFont = IrcComposer.ChatFont,
            IrcEditSize = IrcComposer.EditSize,
            IrcLineSpace = IrcComposer.LineSpace,
            IrcClassicMarks = IrcComposer.ClassicMarks,
            IrcReadableColors = IrcComposer.ReadableColors,
            IrcShowTime = IrcComposer.ShowTimestamps,
            ShowChatGifs = _showChatGifs,
            IrcRepliesExpanded = IrcComposer.RepliesExpanded,
            IrcReplyStyle = IrcComposer.ReplyStyle,
            IrcFaveEmotes = IrcComposer.Fave.ToList(),
            IrcQuickEmotes = IrcComposer.Quick.ToList(),
            IrcIgnored = _ircIgnored.ToList(),
            Notices = NoticeChoices(),
            Bookmarks = _bookmarks.Select(item => new BrowserBookmark { Title = item.Title, Url = item.Url }).ToList(),
            Floats = _floatSpots.Values.ToList()
        });
    }

    private void TabSmaller_Click(object sender, RoutedEventArgs e) => SetTabStep(_tabStep - 1);

    private void TabNormal_Click(object sender, RoutedEventArgs e) => SetTabStep(2);

    private void TabLarger_Click(object sender, RoutedEventArgs e) => SetTabStep(_tabStep + 1);

    private void SetTabStep(int step)
    {
        step = Math.Clamp(step, 0, TabSteps.Length - 1);
        if (step == _tabStep)
            return;
        _tabStep = step;
        ApplyTabSize();
        SaveFavoriteLists();
        StatusText.Text = $"Tab buttons are {TabStepNames[_tabStep].ToLowerInvariant()}.";
    }

    private void ApplyTabSize()
    {
        foreach (var button in new[] { TabAll, TabTwitchChat, TabYouTubeChat, TabTwitchIrc, TabHighlights, TabForget, TabBrowser, TabScratch })
            StyleTab(button, false);
        foreach (var side in _sideBrowsers)
            StyleTab(side.Tab, false);
        TabSizeLabel.Text = TabStepNames[_tabStep];
        RefreshLogViewerTab();
    }

    private void StyleTab(Button button, bool close)
    {
        var step = TabSteps[_tabStep];
        var factor = ReadabilityFactor;
        button.FontSize = step.Font * factor;
        var pad = close ? step.ClosePad : step.Pad;
        button.Padding = new Thickness(pad.Left * factor, pad.Top * factor, pad.Right * factor, pad.Bottom * factor);
    }

    private double ReadabilityFactor => _readability / 100.0;

    private double MessageFontSize => Math.Round(_messageFont * ReadabilityFactor, 1);

    private double IrcRowFont => Math.Round(IrcComposer.ChatFont * ReadabilityFactor, 1);

    private static int SnapReadability(int value)
    {
        var best = 100;
        var gap = int.MaxValue;
        foreach (var step in ReadabilitySteps)
        {
            var distance = Math.Abs(step - value);
            if (distance < gap)
            {
                gap = distance;
                best = step;
            }
        }

        return best;
    }

    private void ReadabilitySmaller_Click(object sender, RoutedEventArgs e) => NudgeReadability(-1);

    private void ReadabilityNormal_Click(object sender, RoutedEventArgs e) => SetReadability(100);

    private void ReadabilityLarger_Click(object sender, RoutedEventArgs e) => NudgeReadability(1);

    private void NudgeReadability(int step)
    {
        var index = Array.IndexOf(ReadabilitySteps, _readability);
        if (index < 0)
            index = 0;
        SetReadability(ReadabilitySteps[Math.Clamp(index + step, 0, ReadabilitySteps.Length - 1)]);
    }

    private void SetReadability(int percent)
    {
        percent = SnapReadability(percent);
        if (percent == _readability && ReadabilityLabel.Text == percent + "%")
            return;
        _readability = percent;
        ApplyTabSize();
        ApplyMessageChrome();
        ApplyReadabilityChrome();
        RestyleMessages();
        if (_saveReady)
            SaveFavoriteLists();
        StatusText.Text = $"Readability is {_readability}%.";
    }

    private void ApplyReadabilityChrome()
    {
        var factor = ReadabilityFactor;
        var scale = factor == 1 ? Transform.Identity : new ScaleTransform(factor, factor);
        foreach (var element in new FrameworkElement[]
        {
            SetupBody, StatusBar, LogTools, HighlightBar, ForgetBar, ScratchBar, CopiedBar,
            LogViewerBar, TwitchChatBar, BrowserBar, YouTubeBar,
            TwitchIrcBar, TwitchIrcCodePanel, IrcComposer, PracticeComposer, TwitchEmotePicker,
            LatestButton, ResetButton, TwitchIrcLatest
        })
            element.LayoutTransform = scale;
        MessagePreview.LayoutTransform = factor == 1
            ? Transform.Identity
            : new ScaleTransform(1 / factor, 1 / factor);
        if (ReadabilityLabel != null)
            ReadabilityLabel.Text = _readability + "%";
        try { TwitchView.ZoomFactor = factor; } catch { /* the page is not open yet */ }
        try { YouTubeView.ZoomFactor = factor; } catch { /* the page is not open yet */ }
        try { BrowserView.ZoomFactor = factor; } catch { /* the page is not open yet */ }
    }

    private void Clock12_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || Clock12Toggle.IsChecked is not bool on || on == _clock12)
            return;
        _clock12 = on;
        LogStamp.TwelveHour = on;
        SaveFavoriteLists();
        RefreshGiftClocks();
        RefreshHighlightedViews();
        RefreshNoteClocks();
        StatusText.Text = on ? "Message times use 12-hour clock." : "Message times use 24-hour clock.";
    }

    private void ApplyMessageChrome()
    {
        _settingMessageFont = true;
        MessageFontBox.Items.Clear();
        foreach (var size in MessageFonts)
            MessageFontBox.Items.Add(size);
        MessageFontBox.SelectedItem = _messageFont;
        _settingMessageFont = false;
        var factor = ReadabilityFactor;
        Resources["MessagePad"] = new Thickness(8 * factor, _messageHeight * factor, 8 * factor, _messageHeight * factor);
        MessageHeightLabel.Text = _messageHeight.ToString();
        MessageTaller.IsEnabled = _messageHeight < MessageHeights[^1];
        MessageShorter.IsEnabled = _messageHeight > MessageHeights[0];
        ApplyPanelLooks();
    }

    private void MessageFont_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_settingMessageFont || !_saveReady || MessageFontBox.SelectedItem is not int size || size == _messageFont)
            return;
        _messageFont = size;
        RestyleMessages();
        SaveFavoriteLists();
        StatusText.Text = $"Message text is {_messageFont}.";
    }

    private void MessageTaller_Click(object sender, RoutedEventArgs e) => NudgeMessageHeight(1);

    private void MessageShorter_Click(object sender, RoutedEventArgs e) => NudgeMessageHeight(-1);

    private void NudgeMessageHeight(int step)
    {
        var index = Array.IndexOf(MessageHeights, _messageHeight);
        if (index < 0)
            index = Array.IndexOf(MessageHeights, 8);
        var next = Math.Clamp(index + step, 0, MessageHeights.Length - 1);
        if (next == index)
            return;
        _messageHeight = MessageHeights[next];
        ApplyMessageChrome();
        SaveFavoriteLists();
        StatusText.Text = $"Message height is {_messageHeight}.";
    }

    private void RestyleMessages()
    {
        var marked = _highlighted;
        var query = _highlightQuery;
        foreach (var msg in Messages)
            ApplyLook(msg);
        foreach (var msg in Copied)
        {
            if (!Messages.Contains(msg))
                ApplyLook(msg);
        }
        foreach (var msg in SavedLog)
            ApplyLook(msg);
        foreach (var msg in UserLines)
            ApplyLook(msg);
        RestyleIrcRows();
        RestyleTimerLines();
        ApplyLook(_messageSample);
        if (marked != null && query.Length > 0)
            HighlightMessage(marked, query);
    }

    private double MessageTimeSize => Math.Max(9 * ReadabilityFactor, MessageFontSize - 2 * ReadabilityFactor);

    private double MessageImage(double sizeAt14) => Math.Round(sizeAt14 * MessageFontSize / 14.0, 1);

    private void DisplayAngle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag || !int.TryParse(tag, out var angle))
            return;
        ApplyDisplay(angle, _displayWidth, _displayHeight);
    }

    private void DisplaySize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag)
            return;
        var parts = tag.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height))
            return;
        ApplyDisplay(_displayAngle, width, height);
    }

    private void PanelGap_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || tag.Length < 2)
            return;
        var step = tag[1] == '+' ? 4 : -4;
        if (tag[0] == 'h')
            _panelGapX = Math.Clamp(_panelGapX + step, -16, 96);
        else
            _panelGapY = Math.Clamp(_panelGapY + step, 0, 96);
        ApplyPanelGap();
        if (_saveReady)
            SaveFavoriteLists();
        StatusText.Text = _panelGapX == 0 && _panelGapY == 0
            ? "Panels touch when they latch."
            : _panelGapX < 0
                ? $"Side by side overlaps the window borders by {-_panelGapX}. One above another leaves {_panelGapY}."
                : $"Side by side leaves {_panelGapX}. One above another leaves {_panelGapY}.";
    }

    private void ApplyPanelGap()
    {
        _floatDock.Horizontal = _panelGapX;
        _floatDock.Vertical = _panelGapY;
        if (PanelGapHorizontal != null)
            PanelGapHorizontal.Text = _panelGapX.ToString();
        if (PanelGapVertical != null)
            PanelGapVertical.Text = _panelGapY.ToString();
    }

    private void ApplyDisplay(int angle, int width, int height)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (!DisplayMode.TryApply(handle, angle, width, height, out var message))
        {
            StatusText.Text = message;
            return;
        }

        _displayAngle = angle;
        _displayWidth = width;
        _displayHeight = height;
        HighlightDisplay();
        SaveFavoriteLists();
        Dispatcher.BeginInvoke(BringWindowOntoScreen);
        StatusText.Text = message;
    }

    private void HighlightDisplay()
    {
        HighlightTab(DisplayNormal, _displayAngle == 0);
        HighlightTab(DisplayPortrait, _displayAngle == 90);
        HighlightTab(DisplayUpside, _displayAngle == 180);
        HighlightTab(DisplayPortraitFlipped, _displayAngle == 270);
        HighlightTab(SizeMonitor, _displayWidth == 0);
        HighlightTab(Size720, _displayWidth == 1280 && _displayHeight == 720);
        HighlightTab(Size900, _displayWidth == 1600 && _displayHeight == 900);
        HighlightTab(Size1080, _displayWidth == 1920 && _displayHeight == 1080);
        HighlightTab(Size1440, _displayWidth == 2560 && _displayHeight == 1440);
    }

    private void BringWindowOntoScreen()
    {
        if (WindowState == WindowState.Maximized)
            return;
        var area = SystemParameters.WorkArea;
        if (Width > area.Width)
            Width = area.Width;
        if (Height > area.Height)
            Height = area.Height;
        if (Left < area.Left)
            Left = area.Left;
        if (Top < area.Top)
            Top = area.Top;
        if (Left + Width > area.Right)
            Left = Math.Max(area.Left, area.Right - Width);
        if (Top + Height > area.Bottom)
            Top = Math.Max(area.Top, area.Bottom - Height);
    }

    private void SaveLog_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || SaveLogToggle.IsChecked is not bool)
            return;
        _saveDailyLogs = SaveLogToggle.IsChecked == true;
        SaveFavoriteLists();
        StatusText.Text = _saveDailyLogs
            ? "Daily logs are on."
            : "Daily logs are off. This window still shows chat.";
    }

    private void GreyLog_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || GreyLogToggle.IsChecked is not bool)
            return;
        _saveGreyLog = GreyLogToggle.IsChecked == true;
        SaveFavoriteLists();
        StatusText.Text = _saveGreyLog
            ? "The Grey button log is on."
            : "The Grey button log is off.";
    }

    private int _savedListLoad;

    private async void RefreshSavedLogs()
    {
        var selected = (SavedLogList.SelectedItem as SavedLogDay)?.Day;
        var ticket = ++_savedListLoad;
        var days = ChatLog.Days();
        List<SavedLogDay> rows;
        try
        {
            rows = await Task.Run(() =>
            {
                var list = new List<SavedLogDay>(days.Count);
                foreach (var day in days)
                    list.Add(new SavedLogDay(day, ChatLog.SizeText(day)));
                return list;
            });
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return;
        }

        if (ticket != _savedListLoad)
            return;

        SavedLogList.Items.Clear();
        foreach (var row in rows)
            SavedLogList.Items.Add(row);
        SavedLogDay? pick = null;
        if (!string.IsNullOrEmpty(selected))
        {
            foreach (SavedLogDay row in SavedLogList.Items)
            {
                if (row.Day == selected)
                {
                    pick = row;
                    break;
                }
            }
        }

        if (pick != null)
            SavedLogList.SelectedItem = pick;
        else if (SavedLogList.Items.Count > 0)
            SavedLogList.SelectedIndex = 0;
    }

    private async void OpenSavedLog_Click(object sender, RoutedEventArgs e)
    {
        if (SavedLogList.SelectedItem is not SavedLogDay choice)
        {
            StatusText.Text = "Pick a saved day first.";
            return;
        }

        var day = choice.Day;

        var generation = ++_savedLogGeneration;
        ShowLogProgress("Opening log", $"Reading {day}", determinate: true);
        StatusText.Text = "Opening log…";
        List<ChatMessage> loaded;
        try
        {
            var read = new Progress<(long Read, long Total)>(step => NoteLogRead(generation, day, step));
            loaded = await Task.Run(() => ChatLog.Load(day, read));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            if (generation == _savedLogGeneration)
                FailLogProgress("That log could not be read.");
            return;
        }

        if (generation != _savedLogGeneration)
            return;

        await ShowSavedLogAsync(day, loaded, generation);
        if (generation != _savedLogGeneration)
            return;
        StatusText.Text = $"LogViewer {day}. {SavedLog.Count} saved lines. This is not live chat.";
    }

    private async Task ShowSavedLogAsync(string label, List<ChatMessage> loaded, int generation)
    {
        SavedLog.Clear();
        var added = 0;
        foreach (var msg in loaded)
        {
            try
            {
                ApplyLook(msg);
                SavedLog.Add(msg);
                msg.SetListNumber(SavedLog.Count);
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }

            if (++added % 250 == 0 || added == loaded.Count)
            {
                NoteLogShow(generation, added, loaded.Count);
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }

        if (generation != _savedLogGeneration)
            return;

        _savedLogDay = label;
        LogViewerTitle.Text = $"LogViewer {label}";
        ResetLogClouds();
        HideLogProgress();
        ShowTab("log-viewer");
        NoteLogViewerStats();
    }

    private void ShowLogProgress(string title, string status, bool determinate)
    {
        LogProgressTitle.Text = title;
        LogProgressStatus.Text = status;
        LogProgressBar.IsIndeterminate = !determinate;
        LogProgressBar.Value = 0;
        LogProgressCancel.Content = "Cancel";
        LogProgressCard.Visibility = Visibility.Visible;
    }

    private void HideLogProgress()
    {
        LogProgressCard.Visibility = Visibility.Collapsed;
        LogProgressBar.IsIndeterminate = false;
        LogProgressBar.Value = 0;
    }

    private void FailLogProgress(string message)
    {
        LogProgressStatus.Text = message;
        LogProgressBar.IsIndeterminate = false;
        LogProgressBar.Value = 0;
        LogProgressCancel.Content = "Close";
        LogProgressCard.Visibility = Visibility.Visible;
        StatusText.Text = message;
    }

    private void NoteLogRead(int generation, string day, (long Read, long Total) step)
    {
        if (generation != _savedLogGeneration)
            return;
        var percent = step.Total <= 0 ? 100 : (int)Math.Clamp(step.Read * 100 / step.Total, 0, 100);
        LogProgressBar.IsIndeterminate = false;
        LogProgressBar.Value = percent;
        LogProgressStatus.Text = $"Reading {day}";
    }

    private void NoteVodProgress(int generation, string text)
    {
        StatusText.Text = text;
        if (generation != _savedLogGeneration)
            return;
        LogProgressBar.IsIndeterminate = true;
        LogProgressStatus.Text = text;
    }

    private void NoteLogShow(int generation, int added, int total)
    {
        if (generation != _savedLogGeneration)
            return;
        LogProgressBar.IsIndeterminate = false;
        LogProgressBar.Value = total == 0 ? 100 : added * 100.0 / total;
        LogProgressStatus.Text = total == 0
            ? "Showing 0 lines."
            : $"Showing {added:N0} of {total:N0}";
    }

    private void LogProgressCancel_Click(object sender, RoutedEventArgs e)
    {
        if (LogProgressCancel.Content as string == "Close")
        {
            HideLogProgress();
            return;
        }

        _savedLogGeneration++;
        _vodChat?.Cancel();
        HideLogProgress();
        StatusText.Text = "Log open cancelled.";
    }

    private async void FetchVodChat_Click(object sender, RoutedEventArgs e)
    {
        if (!TryVodTime(VodStartBox.Text, out var start, "start") || !TryVodTime(VodEndBox.Text, out var end, "end"))
            return;
        if (start.HasValue && end.HasValue && end.Value <= start.Value)
        {
            StatusText.Text = "The end time is before the start.";
            return;
        }

        _vodChat?.Cancel();
        var cts = new CancellationTokenSource();
        _vodChat = cts;
        var generation = ++_savedLogGeneration;
        var link = VodBox.Text.Trim();
        ShowLogProgress("Past Twitch chat", "Fetching past Twitch chat…", determinate: false);
        var progress = new Progress<string>(text => NoteVodProgress(generation, text));
        StatusText.Text = "Fetching past Twitch chat…";
        try
        {
            var result = await Task.Run(() => VodChat.Fetch(link, start, end, progress, cts.Token), cts.Token);
            if (generation != _savedLogGeneration)
                return;
            if (result.Messages.Count == 0)
            {
                FailLogProgress("That chat had no lines in that range.");
                return;
            }

            if (generation == _savedLogGeneration)
            {
                LogProgressBar.IsIndeterminate = true;
                LogProgressStatus.Text = "Saving the chat…";
            }
            await Task.Run(() => ChatLog.WriteNamed(result.Stem, result.Messages));
            if (generation != _savedLogGeneration)
                return;
            await ShowSavedLogAsync(result.Id, result.Messages, generation);
            if (generation == _savedLogGeneration)
                StatusText.Text = $"LogViewer {result.Id}. {result.Messages.Count} lines. Saved for the word bubbles page.";
        }
        catch (OperationCanceledException)
        {
            if (generation == _savedLogGeneration)
            {
                HideLogProgress();
                StatusText.Text = "Past chat fetch was cancelled.";
            }
        }
        catch (VodChatException ex)
        {
            if (generation == _savedLogGeneration)
                FailLogProgress(ex.Message);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            if (generation == _savedLogGeneration)
                FailLogProgress("Twitch did not return that chat.");
        }
        finally
        {
            if (ReferenceEquals(_vodChat, cts))
                _vodChat = null;
            cts.Dispose();
        }
    }

    private bool TryVodTime(string text, out double? seconds, string label)
    {
        seconds = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (VodChat.TryParseTime(text, out var parsed))
        {
            seconds = parsed;
            return true;
        }

        StatusText.Text = $"The {label} time could not be read. Use 1:30:00 or seconds.";
        return false;
    }

    private void CancelVodChat_Click(object sender, RoutedEventArgs e)
    {
        if (_vodChat == null)
        {
            StatusText.Text = "No past chat fetch is running.";
            return;
        }

        _vodChat.Cancel();
        StatusText.Text = "Cancelling past chat…";
    }

    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ChatLog.Folder);
            Process.Start(new ProcessStartInfo(ChatLog.Folder) { UseShellExecute = true });
            StatusText.Text = "Opened Documents\\BluberryJam\\Logs.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Could not open the logs folder.";
        }
    }

    private void OpenRecordingsFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(RecordingFolder.Folder);
            Process.Start(new ProcessStartInfo(RecordingFolder.Folder) { UseShellExecute = true });
            StatusText.Text = "Opened Documents\\BluberryJam\\Recordings.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Could not open the recordings folder.";
        }
    }

    private void OpenErrorLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(Logger.FilePath))
                Logger.Reset();
            Process.Start(new ProcessStartInfo(Logger.FilePath) { UseShellExecute = true });
            StatusText.Text = "Opened " + Logger.ShownPath + ".";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Could not open the error log.";
        }
    }


    private void CloseLogViewer()
    {
        _savedLogDay = "";
        SavedLog.Clear();
        LogViewerTitle.Text = "LogViewer";
        ResetLogClouds();
        var wasViewer = _currentTab == "log-viewer";
        if (wasViewer)
            ShowTab(HomeRoom());
        else
            RefreshLogViewerTab();
        if (!wasViewer || _currentTab != "scratch")
            NoteLogViewerStats();
    }

    private void ResetLogClouds()
    {
        _logView = "lines";
        _logPlatform = "all";
        ApplyLogView();
    }

    private void LogView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode })
            return;
        _logView = mode;
        ApplyLogView();
    }

    private void ApplyLogView()
    {
        var saved = CollectionViewSource.GetDefaultView(SavedLog);
        saved.Filter = item => item is ChatMessage msg && LogPlatformMatches(msg) && (_logView != "notes" || !string.IsNullOrWhiteSpace(msg.Note));
        LogViewerList.Visibility = Visibility.Visible;
        HighlightTab(LogPlatformAll, _logPlatform == "all");
        HighlightTab(LogPlatformTwitch, _logPlatform == "twitch");
        HighlightTab(LogPlatformYouTube, _logPlatform == "youtube");
        HighlightTab(LogViewLines, _logView == "lines");
        HighlightTab(LogViewNotes, _logView == "notes");
    }

    private bool LogPlatformMatches(ChatMessage msg)
    {
        return _logPlatform is not ("twitch" or "youtube")
            || msg.Platform.Equals(_logPlatform, StringComparison.OrdinalIgnoreCase);
    }

    private void LogPlatform_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string scope })
            return;
        _logPlatform = scope;
        ApplyLogView();
    }

    private void AllPlatform_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string scope })
            return;
        _allPlatform = scope;
        ApplyAllPlatform(scroll: true);
        SaveFavoriteLists();
    }

    private ObservableCollection<ChatMessage> AllPoolSource() => _allPlatform switch
    {
        "twitch" => _eventTwitchPool,
        "youtube" => _youTubePool,
        _ => _shown
    };

    private void BindAllList()
    {
        var pool = AllPoolSource();
        if (!ReferenceEquals(ChatList.ItemsSource, pool))
            ChatList.ItemsSource = pool;
        HighlightTab(AllPlatformAll, _allPlatform == "all");
        HighlightTab(AllPlatformTwitch, _allPlatform == "twitch");
        HighlightTab(AllPlatformYouTube, _allPlatform == "youtube");
    }

    private void ApplyAllPlatform(bool scroll = false)
    {
        BindAllList();
        if (!string.IsNullOrWhiteSpace(SearchBox.Text))
            FindLogMatches();
        UpdateResetButton();
        if (scroll && _currentTab == "all" && IsNearBottom(ChatList))
            ScrollListToEnd(ChatList);
    }


    private void RefreshLogViewerTab()
    {
        LogViewerTab.Children.Clear();
        if (string.IsNullOrEmpty(_savedLogDay))
            return;

        var open = new Button
        {
            Content = $"LogViewer {_savedLogDay}",
            Tag = "log-viewer",
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "Saved log. This is not live chat."
        };
        StyleTab(open, false);
        open.Click += (_, _) => ShowTab("log-viewer");
        var close = new Button
        {
            Content = "×",
            Margin = new Thickness(2, 0, 0, 0),
            ToolTip = "Close LogViewer"
        };
        StyleTab(close, true);
        close.Click += (_, _) => CloseLogViewer();
        LogViewerTab.Children.Add(open);
        LogViewerTab.Children.Add(close);
        HighlightTab(open, _currentTab == "log-viewer");
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _appClosing = true;
        StopRecordingForExit();
        FlushIrcLive();
        _forgetMeTimer.Stop();
        _floatSaveTimer?.Stop();
        foreach (var pair in _floats.ToList())
            RememberFloat(pair.Key, pair.Value);
        foreach (var window in _floats.Values.ToList())
            window.Close();
        _floats.Clear();
        FlushBrowserHistory();
        FlushLive();
        SaveFavoriteLists();
        SaveForgetSession();
        ChatterNotes.Flush(wait: true);
        LinkBook.Flush(wait: true);
        ChatLog.FlushAndClose();
        _eventSub?.Stop();
        _irc?.Stop();
        _youTubeLive?.Stop();
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string name)
            return;
        ApplyTheme(name);
        SaveFavoriteLists();
        StatusText.Text = $"{_theme} background.";
    }

    private void ApplyTheme(string name)
    {
        var palette = Themes.Palette(name);
        _theme = palette.Name;
        PaintBrush("ThemeWindow", palette.Window);
        PaintBrush("ThemeBar", palette.Bar);
        PaintBrush("ThemeText", palette.Text);
        PaintBrush("ThemeInk", Themes.BubbleLabel(palette.Bar));
        PaintBrush("ThemeMuted", palette.Muted);
        PaintBrush("ThemeBorder", palette.Border);
        SyncSystemColors(palette);
        PaintOpenTitleBars();
        PaintFloatIcons();
        HighlightTab(ThemeDark, _theme == "Dark");
        HighlightTab(ThemeMonochrome, _theme == "Monochrome");
        HighlightTab(ThemeWhite, _theme == "White");
        HighlightTab(ThemePink, _theme == "Pink");
        HighlightTab(ThemeTwitch, _theme == "Twitch");
        HighlightTab(ThemeYouTube, _theme == "YouTube");
        HighlightTab(ThemeAurora, _theme == "Aurora");
        HighlightTab(ThemeHeat, _theme == "Heat");
        HighlightTab(ThemeInk, _theme == "Ink");
        HighlightTab(ThemeBluSky, _theme == "BluSky");
        RefreshTabChrome();
        foreach (var msg in Messages)
            ApplyLook(msg);
        foreach (var msg in Copied)
        {
            if (!Messages.Contains(msg))
                ApplyLook(msg);
        }
        foreach (var msg in SavedLog)
            ApplyLook(msg);
        RestyleIrcRows();
        RestyleTimerLines();
        ApplyLook(_messageSample);
        PaintThemeButtons(this);
        foreach (var window in _floats.Values)
            PaintThemeButtons(window);
    }

    private void PaintThemeButtons(DependencyObject root)
    {
        if (root is Button button)
            ThemeButtonFace(button);
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            PaintThemeButtons(VisualTreeHelper.GetChild(root, i));
    }

    private static void ThemeButtonFace(Button button)
    {
        if (button.ReadLocalValue(FrameworkElement.StyleProperty) != DependencyProperty.UnsetValue)
            return;
        if (button.ReadLocalValue(Control.TemplateProperty) != DependencyProperty.UnsetValue || FromTemplate(button, Control.TemplateProperty))
            return;
        if (button.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue && !FromTemplate(button, Control.BackgroundProperty))
            button.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
        if (button.ReadLocalValue(Control.ForegroundProperty) == DependencyProperty.UnsetValue && !FromTemplate(button, Control.ForegroundProperty))
            button.SetResourceReference(Control.ForegroundProperty, "ThemeInk");
    }

    // Values from a DataTemplate (bindings such as the ForgetMeNot faces) are not local, so ReadLocalValue misses them.
    private static bool FromTemplate(Button button, DependencyProperty property) =>
        DependencyPropertyHelper.GetValueSource(button, property).BaseValueSource
            is BaseValueSource.ParentTemplate or BaseValueSource.ParentTemplateTrigger;

    private void RefreshTabChrome()
    {
        PaintForgetTab(_currentTab == "forget-me-not");
        PaintHighlightTab(_currentTab == "highlights");
        if (_currentTab == "log-viewer")
            ApplyLogView();
        PaintStatsSource();
        HighlightDisplay();
        NoteHighlightArrival();
    }

    private void PaintBrush(string key, Color color)
    {
        var resources = Application.Current.Resources;
        if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private void SyncSystemColors(ThemePalette palette)
    {
        PaintSystemBrush(SystemColors.WindowBrushKey, palette.Bar);
        PaintSystemBrush(SystemColors.WindowTextBrushKey, palette.Text);
        PaintSystemBrush(SystemColors.ControlBrushKey, palette.Bar);
        PaintSystemBrush(SystemColors.ControlTextBrushKey, palette.Text);
        PaintSystemBrush(SystemColors.HighlightBrushKey, palette.Border);
        PaintSystemBrush(SystemColors.HighlightTextBrushKey, palette.Text);
    }

    private static void PaintSystemBrush(object key, Color color)
    {
        var resources = Application.Current.Resources;
        if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
            brush.Color = color;
        else
            resources[key] = new SolidColorBrush(color);
    }

    private void Remember(ObservableCollection<FavoriteItem> list, string value)
    {
        if (!list.Any(item => item.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))
            list.Add(new FavoriteItem(value, list.Count == 0));
        SaveFavoriteLists();
    }

    private void TwitchDefault_Checked(object sender, RoutedEventArgs e)
    {
        ChooseDefault(sender, TwitchChannels, "Twitch channel");
    }

    private void YouTubeDefault_Checked(object sender, RoutedEventArgs e)
    {
        ChooseDefault(sender, YouTubeVideos, "YouTube channel");
    }

    private void TwitchDefault_Unchecked(object sender, RoutedEventArgs e)
    {
        ClearDefault(sender, "Twitch channel");
    }

    private void YouTubeDefault_Unchecked(object sender, RoutedEventArgs e)
    {
        ClearDefault(sender, "YouTube channel");
    }

    private void ChooseDefault(object sender, ObservableCollection<FavoriteItem> list, string kind)
    {
        if (_settingDefault || sender is not CheckBox { DataContext: FavoriteItem chosen })
            return;

        _settingDefault = true;
        foreach (var item in list)
            item.IsDefault = ReferenceEquals(item, chosen);
        _settingDefault = false;
        SaveFavoriteLists();
        StatusText.Text = $"{chosen.Name} is the default {kind}.";
        if (kind.StartsWith("Twitch", StringComparison.Ordinal))
        {
            RefreshHighlightedViews();
            _ = OpenTwitchAsync(chosen.Name);
        }
        else if (kind.StartsWith("YouTube", StringComparison.Ordinal))
        {
            PinForgetOwners();
            RefreshHighlightedViews();
        }
    }

    private void ClearDefault(object sender, string kind)
    {
        if (_settingDefault || sender is not CheckBox { DataContext: FavoriteItem item } || item.IsDefault)
            return;

        SaveFavoriteLists();
        StatusText.Text = $"{item.Name} is no longer the default {kind}.";
        if (kind.StartsWith("YouTube", StringComparison.Ordinal))
        {
            PinForgetOwners();
            RefreshHighlightedViews();
        }
    }

    private void AddCopied(List<ChatMessage> copied)
    {
        foreach (var msg in copied)
        {
            try
            {
                ApplyLook(msg);
                Copied.Add(msg);
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }
    }

    private async Task RestoreTodayAsync()
    {
        ReleasePick(scroll: false);
        var epoch = ++_logLoad;
        List<ChatMessage> today;
        List<ChatMessage> copied;
        try
        {
            await ShowSplashStep("Reading the log");
            (today, copied) = await Task.Run(() =>
            {
                var messages = ChatLog.Load(DateTime.Now.ToString("yyyy-MM-dd"));
                var pad = ScratchPad.Load();
                return (messages, pad);
            });
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Today's log could not be read. BluberryJam is open.";
            today = new List<ChatMessage>();
            copied = new List<ChatMessage>();
        }

        if (epoch != _logLoad)
        {
            AddCopied(copied);
            return;
        }

        _todayLog = today;
        _todayLogDay = DateTime.Now.ToString("yyyy-MM-dd");
        today = today.Where(InSetTime).ToList();

        await ShowSplashStep("Drawing messages");
        var prepared = await PrepareTodayOffUiAsync(today, epoch);
        if (epoch != _logLoad)
        {
            AddCopied(copied);
            return;
        }

        _stampCursor = prepared.Stamp;
        foreach (var msg in prepared.Ready)
            _loggedKeys.Add(MessageKey(msg));
        foreach (var (piece, emoji) in prepared.Emoji)
            SupplyEmoji(piece, emoji);

        _poolQuiet = true;
        try
        {
            foreach (var msg in prepared.Ready)
                Messages.Add(msg);
        }
        finally
        {
            _poolQuiet = false;
            if (epoch == _logLoad)
            {
                await ShowSplashStep("Message lists");
                RebuildPools();
            }
        }

        if (epoch != _logLoad)
        {
            AddCopied(copied);
            return;
        }

        var pending = _pendingLive.ToList();
        _pendingLive.Clear();
        _historyReady = true;
        ApplyOwnerFromNames();
        foreach (var msg in pending)
            AcceptLive(msg);
        FlushBooks();
        SweepReplyStyles();

        _openLogDay = DateTime.Today;
        var shown = VisibleMessages().Count;
        if (_buttonsWaiting)
            StatusText.Text = "Buttons were cleared. Set a time to start again.";
        else if (shown > 0)
        {
            ScrollListToEnd(ChatList);
            StatusText.Text = ShownCountText(shown);
        }
        else if (Messages.Count == 0)
        {
            StatusText.Text = "Open Twitch chat and YouTube chat, then watch both on All.";
        }
        else
        {
            StatusText.Text = "No messages from this start.";
        }

        AddCopied(copied);

        if (_forgetMeNot)
        {
            if (!_buttonsWaiting)
                await LoadForgetHistoryAsync();
            await ShowSplashStep("ForgetMeNot");
            RescanForget();
        }

        if (_forgetRolledOnOpen)
        {
            _forgetRolledOnOpen = false;
            SaveFavoriteLists();
        }

        RenumberMessages();
        RenumberIrcRows();
        RebuildPools();
        LatestButton.Visibility = IsNearBottom(ChatList) ? Visibility.Collapsed : Visibility.Visible;
        NoteScratchStats();
        while (_cuePaint.Count > 0)
            PaintCueSlice();

        // The chat list is ready. Paint it before highlight history walks the rest of the log.
        await Dispatcher.Yield(DispatcherPriority.Render);
        if (StartupSplash.Visibility == Visibility.Visible)
            StartupSplash.Visibility = Visibility.Collapsed;
        await Dispatcher.Yield(DispatcherPriority.Render);

        await ShowSplashStep("Highlights");
        await FillHighlightHistoryAsync();
        RefreshNotes();
        if (_currentTab == "highlights")
            ScrollListToEnd(HighlightFeedList);
    }

    private readonly record struct RestoredLooks(List<ChatMessage> Ready, DateTime? Stamp, List<(ChatPiece Piece, string Emoji)> Emoji);

    private void ArmRestoreLook(int count)
    {
        _lookMe = MeName();
        _lookAlso = AlsoKnown().ToList();
        _lookChannel = HighlightChannelName();
        _lookRules = new List<HighlightRule>(ActiveHighlights());
        _nameLookback = new List<ChatMessage>(count);
        _emojiAfterLook = new List<(ChatPiece Piece, string Emoji)>();
        _lookOffUi = true;
    }

    private void DisarmRestoreLook()
    {
        _lookOffUi = false;
        _lookRules = null;
        _nameLookback = null;
        _emojiAfterLook = null;
    }

    private async Task<RestoredLooks> PrepareTodayOffUiAsync(List<ChatMessage> today, int epoch)
    {
        var stamp = _stampCursor;
        var keys = new HashSet<string>(_loggedKeys, StringComparer.Ordinal);
        var emojiWaiting = new List<(ChatPiece Piece, string Emoji)>();
        var prepared = new RestoredLooks(new List<ChatMessage>(), stamp, emojiWaiting);
        ArmRestoreLook(today.Count);
        try
        {
            try
            {
                prepared = await Task.Run(() => PrepareRestored(today, stamp, keys, epoch));
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                _lookOffUi = false;
                _emojiAfterLook = null;
                _nameLookback = new List<ChatMessage>(today.Count);
                keys = new HashSet<string>(_loggedKeys, StringComparer.Ordinal);
                prepared = PrepareRestored(today, _stampCursor, keys, epoch);
            }
        }
        finally
        {
            emojiWaiting = _emojiAfterLook ?? emojiWaiting;
            DisarmRestoreLook();
        }

        return new RestoredLooks(prepared.Ready, prepared.Stamp, emojiWaiting);
    }

    private RestoredLooks PrepareRestored(List<ChatMessage> today, DateTime? stamp, HashSet<string> keys, int epoch)
    {
        var ready = new List<ChatMessage>(today.Count);
        foreach (var msg in today)
        {
            if (epoch != _logLoad)
                break;
            try
            {
                LogStamp.Apply(msg, ref stamp);
                if (!keys.Add(MessageKey(msg)))
                    continue;
                ApplyLook(msg);
                _nameLookback?.Add(msg);
                ready.Add(msg);
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                // Dispatcher affinity has to rebuild the batch on the UI thread, or those lines would be dropped.
                if (!Dispatcher.CheckAccess() && ex is InvalidOperationException)
                    throw;
            }
        }

        return new RestoredLooks(ready, stamp, _emojiAfterLook ?? new List<(ChatPiece Piece, string Emoji)>());
    }

    private static string MessageKey(ChatMessage msg)
    {
        // The web page drops the space before an emote, so spacing must not split a line from its IRC twin.
        var text = string.Concat((msg.Text ?? "").Where(c => !char.IsWhiteSpace(c)));
        return $"{msg.Platform}\u001f{msg.User?.ToLowerInvariant()}\u001f{LogStamp.MinuteKey(msg.Time)}\u001f{text}";
    }

    private static bool BlankLine(ChatMessage msg)
    {
        if (!string.IsNullOrWhiteSpace(msg.Text))
            return false;
        return msg.Parts == null || msg.Parts.All(part =>
            !string.Equals(part.Type, "emote", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrEmpty(part.Src) && string.IsNullOrEmpty(part.Alt)));
    }

    private Task EnsureViewAsync(WebView2 view)
    {
        if (_viewReady.TryGetValue(view, out var pending))
            return pending;

        var ready = EnsureViewCoreAsync(view);
        _viewReady[view] = ready;
        return ready;
    }

    private async Task EnsureViewCoreAsync(WebView2 view)
    {
        try
        {
            var environment = await GetWebViewEnvironmentAsync();
            await view.EnsureCoreWebView2Async(environment);
            view.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;
            view.CoreWebView2.NavigationCompleted += WebViewNavigationCompleted;
            view.CoreWebView2.ContextMenuRequested += (_, args) => AddChatBoxMenu(view, args);
            var shown = (view == TwitchView && _currentTab == "twitch-chat")
                        || (view == YouTubeView && _currentTab == "youtube-chat");
            if (!shown)
                KeepControllerAwake(view);
            try { view.ZoomFactor = ReadabilityFactor; }
            catch { /* the view is not ready to zoom */ }
        }
        catch (Exception ex)
        {
            _viewReady.Remove(view);
            Logger.Log(ex);
            StatusText.Text = "Failed to open the page. See Desktop\\BluberryJam-error.log";
            MessageBox.Show($"Startup error: {ex.Message}", "BluberryJam", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AddChatBoxMenu(WebView2 view, CoreWebView2ContextMenuRequestedEventArgs args)
    {
        if (view == TwitchView || args.ContextMenuTarget.IsEditable != true)
            return;
        try
        {
            EmoteCatalog.Reload();
            var env = view.CoreWebView2.Environment;
            var index = 0;
            AddChatButtonMenu(env, args, view, ref index);
            var emotes = env.CreateContextMenuItem("Emotes", null, CoreWebView2ContextMenuItemKind.Submenu);
            var any = false;
            foreach (var section in EmoteCatalog.ChannelSections())
            {
                if (section.Title == "More" || section.Tiles.Count == 0)
                    continue;
                var group = env.CreateContextMenuItem(section.Title, null, CoreWebView2ContextMenuItemKind.Submenu);
                foreach (var tile in section.Tiles)
                    group.Children.Add(ChatTokenItem(env, view, tile.Token));
                emotes.Children.Add(group);
                any = true;
            }

            if (any)
            {
                args.MenuItems.Insert(index, emotes);
                index++;
            }

            if (index > 0)
                args.MenuItems.Insert(index, env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private void AddChatButtonMenu(CoreWebView2Environment env, CoreWebView2ContextMenuRequestedEventArgs args, WebView2 view, ref int index)
    {
        if (ForgetCustomButtons.Count == 0)
            return;
        var menu = env.CreateContextMenuItem("Buttons", null, CoreWebView2ContextMenuItemKind.Submenu);
        foreach (var button in ForgetCustomButtons)
            menu.Children.Add(ChatTokenItem(env, view, button.Insert, button.Label));
        args.MenuItems.Insert(index, menu);
        index++;
    }

    private CoreWebView2ContextMenuItem ChatTokenItem(CoreWebView2Environment env, WebView2 view, string token, string? shown = null)
    {
        var item = env.CreateContextMenuItem(string.IsNullOrEmpty(shown) ? token : shown, null, CoreWebView2ContextMenuItemKind.Command);
        item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => InsertChatToken(view, token));
        return item;
    }

    private async void InsertChatToken(WebView2 view, string token)
    {
        var core = view.CoreWebView2;
        if (core == null || token.Length == 0)
            return;
        var text = JsonSerializer.Serialize(token);
        var script = "(() => {"
            + " const text = " + text + " + ' ';"
            + " const target = document.querySelector('yt-live-chat-text-input-field-renderer #input')"
            + " || document.querySelector('[contenteditable=\"true\"]');"
            + " if (!target) return 'missing';"
            + " target.focus();"
            + " if (document.execCommand('insertText', false, text)) return 'ok';"
            + " target.dispatchEvent(new InputEvent('beforeinput', { bubbles: true, cancelable: true, inputType: 'insertText', data: text }));"
            + " return 'ok';"
            + "})()";
        try
        {
            var raw = await core.ExecuteScriptAsync(script);
            StatusText.Text = raw != null && raw.Contains("missing", StringComparison.Ordinal)
                ? "Click the chat line, then choose it again."
                : $"Added {token} to the chat line.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "That did not go into the chat line.";
        }
    }

    private void Bubbles_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        menu.Items.Add(BubbleItem("Chat bubbles", "chat"));
        menu.Items.Add(BubbleItem("Word bubbles", "words"));
        menu.PlacementTarget = (FrameworkElement)sender;
        menu.IsOpen = true;
    }

    private MenuItem BubbleItem(string title, string tab)
    {
        var item = new MenuItem { Header = title };
        item.Click += (_, _) => OpenBubble(tab);
        return item;
    }

    private readonly Dictionary<string, Window> _bubbleWindows = new(StringComparer.OrdinalIgnoreCase);
    private string _bubbleTab = "chat";

    private async void OpenBubble(string tab)
    {
        tab = string.Equals(tab, "words", StringComparison.OrdinalIgnoreCase) ? "words" : "chat";
        _bubbleTab = tab;
        const string file = "ChatBubbles.html";
        var path = Path.Combine(AppContext.BaseDirectory, file);
        if (!File.Exists(path))
            path = Path.Combine(AppContext.BaseDirectory, "DevHelper", file);
        if (!File.Exists(path))
        {
            StatusText.Text = file + " was not found next to BluberryJam.";
            return;
        }
        var title = tab == "words" ? "Word bubbles" : "Chat bubbles";
        if (_bubbleWindows.TryGetValue(file, out var existing))
        {
            existing.Title = title;
            existing.Activate();
            if (existing.Content is Microsoft.Web.WebView2.Wpf.WebView2 open && open.CoreWebView2 != null)
            {
                var switchTab = System.Text.Json.JsonSerializer.Serialize(tab);
                _ = open.CoreWebView2.ExecuteScriptAsync("if (window.showBubbleTab) showBubbleTab(" + switchTab + ");");
            }
            return;
        }
        var lines = Messages
            .Where(item => item.User.Length > 0 && item.Text.Length > 0)
            .Select(item => $"[{item.Time}] {item.Platform} {item.User}: {item.Text.Replace("\n", " ")}")
            .ToList();
        var window = new Window
        {
            Title = title,
            Width = 900,
            Height = 700,
            MinWidth = 480,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        window.Content = view;
        window.Closed += (_, _) => _bubbleWindows.Remove(file);
        _bubbleWindows[file] = window;
        window.Show();
        PaintTitleBar(window);
        var env = await GetWebViewEnvironmentAsync();
        await view.EnsureCoreWebView2Async(env);
        void OnDone(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
        {
            view.CoreWebView2.NavigationCompleted -= OnDone;
            var payload = System.Text.Json.JsonSerializer.Serialize(string.Join("\n", lines));
            var openTab = System.Text.Json.JsonSerializer.Serialize(_bubbleTab);
            _ = view.CoreWebView2.ExecuteScriptAsync(
                "document.getElementById('log').value = " + payload
                + "; if (window.showBubbleTab) showBubbleTab(" + openTab + ", false); if (window.rebuild) rebuild();");
        }
        view.CoreWebView2.NavigationCompleted += OnDone;
        view.CoreWebView2.Navigate(new Uri(path).AbsoluteUri + "#" + tab);
        StatusText.Text = lines.Count + " lines packed.";
    }

    private async void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tab)
            return;

        if (_tabDragged)
        {
            _tabDragged = false;
            return;
        }

        if (_floats.TryGetValue(tab, out var floated))
        {
            floated.Activate();
            return;
        }

        if (tab == YouTubeChannelTab && _floats.TryGetValue("browser", out var browserWindow))
        {
            browserWindow.Activate();
            await OpenBrowserTabAsync(YouTubeChannelTab);
            HighlightSideBrowsers(YouTubeChannelTab);
            return;
        }

        ShowTab(tab);
        if (tab == "twitch-chat")
        {
            if (_duoTwitchChat)
                ScrollListToEnd(DuoTwitchList);
            else
                await EnsureViewAsync(TwitchView);
        }
        else if (tab == "youtube-chat")
        {
            if (_duoYouTubeChat)
                ScrollListToEnd(DuoYouTubeList);
            else
                await OpenYouTubePopoutAsync(CurrentYouTubeVideoId());
        }
        else if (IsBrowserTab(tab))
            await OpenBrowserTabAsync(tab);
    }

    private void ApplyDuoTwitchChat()
    {
        HighlightTab(TwitchChatPickWeb, !_duoTwitchChat);
        HighlightTab(TwitchChatPickDuo, _duoTwitchChat);
        TwitchView.Visibility = _duoTwitchChat ? Visibility.Collapsed : Visibility.Visible;
        DuoTwitchPane.Visibility = _duoTwitchChat ? Visibility.Visible : Visibility.Collapsed;
        TwitchEmotesBtn.Visibility = Visibility.Collapsed;
        TwitchEmotePicker.Close();
        if (!_duoTwitchChat)
            DuoTwitchEmotePicker.Close();
        if (!_duoTwitchChat)
            return;
        BindDuoTwitchList();
        Dispatcher.BeginInvoke(() => ScrollListToEnd(DuoTwitchList), DispatcherPriority.Loaded);
        EnsureGifTimer();
        ShowHeldTimerLines();
    }

    private void WireTwitchEmotePicker()
    {
        DuoTwitchEmotePicker.RecentProvider = () => _emoteRecent.ToList();
        DuoTwitchEmotePicker.Picked += PickDuoTwitchEmote;
        DuoTwitchEmotePicker.Closed += () => HighlightTab(DuoEmoteBtn, false);
    }

    // BluberryJam mode: "☺ Emotes" opens the inline picker docked above the chat line, like Twitch IRC Chat.
    private void DuoEmotes_Click(object sender, RoutedEventArgs e)
    {
        if (DuoTwitchEmotePicker.IsShown)
        {
            DuoTwitchEmotePicker.Close();
            return;
        }

        DuoTwitchEmotePicker.Open();
        HighlightTab(DuoEmoteBtn, true);
    }

    private void PickDuoTwitchEmote(EmoteTile tile)
    {
        if (!InsertTextBoxToken(DuoTwitchBox, tile.Token, 500))
        {
            StatusText.Text = "That would go over the Twitch limit of 500 characters.";
            return;
        }

        NoteEmoteRecent(tile.Token);
    }

    private void ApplyDuoYouTubeChat()
    {
        HighlightTab(YouTubeChatPickWeb, !_duoYouTubeChat);
        HighlightTab(YouTubeChatPickDuo, _duoYouTubeChat);
        YouTubeView.Visibility = _duoYouTubeChat ? Visibility.Collapsed : Visibility.Visible;
        DuoYouTubePane.Visibility = _duoYouTubeChat ? Visibility.Visible : Visibility.Collapsed;
        if (!_duoYouTubeChat)
        {
            if (_currentTab == "youtube-chat" || _floats.ContainsKey("youtube-chat"))
                _ = OpenYouTubePopoutAsync(CurrentYouTubeVideoId());
            return;
        }

        RestRoom(YouTubeView);
        if (DuoYouTubeList.ItemsSource == null)
            DuoYouTubeList.ItemsSource = _youTubePool;
        _ = EnsureViewAsync(YouTubeView);
        Dispatcher.BeginInvoke(() => ScrollListToEnd(DuoYouTubeList), DispatcherPriority.Loaded);
        EnsureGifTimer();
        ShowHeldTimerLines();
    }

    private void FollowDuoYouTube()
    {
        if (IsNearBottom(DuoYouTubeList))
        {
            _duoYouTubeWaiting = 0;
            ScrollListToEnd(DuoYouTubeList);
        }
        else
            _duoYouTubeWaiting++;
        DuoYouTubeLatest.Content = _duoYouTubeWaiting > 0 ? $"Latest ({_duoYouTubeWaiting})" : "Latest";
        DuoYouTubeLatest.Visibility = _duoYouTubeWaiting > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private string HomeRoom()
    {
        if (_showTwitch || _showYouTube)
            return "all";
        return "scratch";
    }

    private bool RoomOpen(string tab)
    {
        if (tab is "twitch" or "youtube")
            return false;
        if (tab is "twitch-chat")
            return _showTwitch;
        if (tab is "youtube-chat" || tab == YouTubeChannelTab)
            return _showYouTube;
        if (tab == "twitch-irc")
            return _showIrc && IrcExtension.Installed;
        if (tab == "all")
            return _showTwitch || _showYouTube;
        return true;
    }

    private void ApplyRooms()
    {
        var both = _showTwitch && _showYouTube;
        TabTwitchChat.Visibility = _showTwitch ? Visibility.Visible : Visibility.Collapsed;
        TabYouTubeChat.Visibility = _showYouTube ? Visibility.Visible : Visibility.Collapsed;
        TabAll.Visibility = _showTwitch || _showYouTube ? Visibility.Visible : Visibility.Collapsed;
        var irc = _showIrc && IrcExtension.Installed;
        TabTwitchIrc.Visibility = irc ? Visibility.Visible : Visibility.Collapsed;
        EventSubSetup.Visibility = Visibility.Visible;
        IrcSetup.Visibility = irc ? Visibility.Visible : Visibility.Collapsed;
        TwitchChatMode.Visibility = _showTwitch ? Visibility.Visible : Visibility.Collapsed;
        YouTubeChatMode.Visibility = _showYouTube ? Visibility.Visible : Visibility.Collapsed;


        foreach (var side in _sideBrowsers)
        {
            if (side.Id == YouTubeChannelTab)
                side.Tab.Visibility = _showYouTube ? Visibility.Visible : Visibility.Collapsed;
        }

        ForgetTwitch.Visibility = _showTwitch ? Visibility.Visible : Visibility.Collapsed;
        ForgetYouTube.Visibility = _showYouTube ? Visibility.Visible : Visibility.Collapsed;
        if (_forgetPlatform == "twitch" && !_showTwitch)
            _forgetPlatform = "youtube";
        if (_forgetPlatform == "youtube" && !_showYouTube)
            _forgetPlatform = "twitch";
        ShowForgetPlatform();

        LogPlatformAll.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        LogPlatformTwitch.Visibility = _showTwitch ? Visibility.Visible : Visibility.Collapsed;
        LogPlatformYouTube.Visibility = _showYouTube ? Visibility.Visible : Visibility.Collapsed;
        if (!_showTwitch && _logPlatform == "twitch")
            _logPlatform = "youtube";
        if (!_showYouTube && _logPlatform == "youtube")
            _logPlatform = "twitch";
        if (!both && _logPlatform == "all")
            _logPlatform = _showTwitch ? "twitch" : "youtube";
        ApplyLogView();

        AllPlatformAll.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        AllPlatformTwitch.Visibility = _showTwitch ? Visibility.Visible : Visibility.Collapsed;
        AllPlatformYouTube.Visibility = _showYouTube ? Visibility.Visible : Visibility.Collapsed;
        if (!_showTwitch && _allPlatform == "twitch")
            _allPlatform = "youtube";
        if (!_showYouTube && _allPlatform == "youtube")
            _allPlatform = "twitch";
        if (!both && _allPlatform == "all")
            _allPlatform = _showTwitch ? "twitch" : "youtube";

        if (!RoomOpen(_currentTab))
            ShowTab(HomeRoom());
        else
            RebuildPools();
        ApplyAllPlatform();
    }

    private static void RestRoom(WebView2? view)
    {
        try
        {
            if (view?.CoreWebView2 != null)
                view.CoreWebView2.Navigate("about:blank");
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private async void ShowTwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ShowTwitchToggle.IsChecked is not bool on || on == _showTwitch)
            return;
        if (!on && !_showYouTube)
        {
            ShowTwitchToggle.IsChecked = true;
            StatusText.Text = "Keep Twitch or YouTube on.";
            return;
        }

        _showTwitch = on;
        SaveFavoriteLists();
        ApplyRooms();
        if (on)
        {
            var channel = DefaultName(TwitchChannels);
            if (channel.Length > 0)
                await OpenTwitchAsync(channel);
        }
        else
            StopTwitchWebChat();
        StatusText.Text = on ? "Twitch is on." : "Twitch is off. Its tabs are hidden.";
    }

    private async void ShowYouTube_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ShowYouTubeToggle.IsChecked is not bool on || on == _showYouTube)
            return;
        if (!on && !_showTwitch)
        {
            ShowYouTubeToggle.IsChecked = true;
            StatusText.Text = "Keep Twitch or YouTube on.";
            return;
        }

        _showYouTube = on;
        SaveFavoriteLists();
        ApplyRooms();
        if (on)
        {
            var channel = DefaultName(YouTubeVideos);
            if (channel.Length > 0)
            {
                await OpenYouTubeChannelTabAsync(channel, show: false);
                BeginYouTubePeek(channel);
            }
        }
        else
        {
            _youTubeLive?.Stop();
            _youTubeLive = null;
            RestRoom(YouTubeView);
            foreach (var side in _sideBrowsers)
            {
                if (side.Id == YouTubeChannelTab)
                    RestRoom(side.View);
            }
        }

        StatusText.Text = on ? "YouTube is on." : "YouTube is off. Its tabs are hidden.";
    }

    private void ShowIrc_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ShowIrcToggle.IsChecked is not bool on || on == _showIrc)
            return;
        _showIrc = on;
        SaveFavoriteLists();
        ApplyRooms();
        if (on)
            PrepareIrc();
        else
        {
            _ircEpoch++;
            _irc?.Stop();
        }

        BindDuoTwitchList();

        StatusText.Text = on
            ? "Twitch IRC is on."
            : "Twitch IRC is off. Twitch chat stays on EventSub.";
    }

    private void DuoTwitchMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || sender is not Button { Tag: string mode })
            return;
        _duoTwitchChat = mode == "bluberryjam";
        ApplyDuoTwitchChat();
        SaveFavoriteLists();
        if (!_duoTwitchChat && (_currentTab == "twitch-chat" || _floats.ContainsKey("twitch-chat")))
            _ = EnsureViewAsync(TwitchView);
        StatusText.Text = _duoTwitchChat
            ? "Twitch Chat is the BluberryJam list. Drag the tab down to pop it out. The oval Chat button sends."
            : "Twitch Chat is the Twitch web chat.";
    }

    private void DuoYouTubeMode_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || sender is not Button { Tag: string mode })
            return;
        _duoYouTubeChat = mode == "bluberryjam";
        ApplyDuoYouTubeChat();
        SaveFavoriteLists();
        if (!_duoYouTubeChat && (_currentTab == "youtube-chat" || _floats.ContainsKey("youtube-chat")))
            _ = EnsureViewAsync(YouTubeView);
        StatusText.Text = _duoYouTubeChat
            ? "YouTube Chat is the BluberryJam list. The YouTube icon sends. The web chat stays loaded."
            : "YouTube Chat is the YouTube web chat.";
    }

    private void DuoYouTubeBox_Changed(object sender, TextChangedEventArgs e)
    {
        NoteCapsTyping(DuoYouTubeBox);
        var text = DuoYouTubeBox.Text ?? "";
        DuoYouTubeHint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        DuoYouTubeCount.Text = $"{text.Length}/200";
    }

    private void DuoYouTubeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        _ = SendDuoYouTube();
    }

    private void DuoYouTubeSend_Click(object sender, RoutedEventArgs e) => _ = SendDuoYouTube();

    private void DuoYouTubeLatest_Click(object sender, RoutedEventArgs e)
    {
        _duoYouTubeWaiting = 0;
        DuoYouTubeLatest.Visibility = Visibility.Collapsed;
        ScrollListToEnd(DuoYouTubeList);
    }

    private async Task<bool> SendDuoYouTube()
    {
        var text = (DuoYouTubeBox.Text ?? "").Trim();
        if (text.Length == 0)
            return false;
        if (TryHandleSlashTimer(text, TimerYouTube) || TryHandleSlashIgnore(text))
        {
            DuoYouTubeBox.Clear();
            DuoYouTubeBox.Focus();
            return true;
        }
        if (!DuoYouTubeSend.IsEnabled)
            return false;
        var reviewed = ReviewCaps(DuoYouTubeBox, text);
        if (reviewed == null)
            return false;
        text = reviewed;
        if (AppPaths.Demo)
        {
            SayDemo("youtube", text);
            DuoYouTubeBox.Clear();
            return true;
        }
        DuoYouTubeSend.IsEnabled = false;
        try
        {
            var problem = await SayYouTube(text);
            if (problem != null)
            {
                StatusText.Text = problem;
                DuoYouTubeBox.Focus();
                return false;
            }

            DuoYouTubeBox.Clear();
            StatusText.Text = "Sent.";
            return true;
        }
        finally
        {
            DuoYouTubeSend.IsEnabled = true;
        }
    }

    private async Task<string?> SayYouTube(string text)
    {
        await EnsureViewAsync(YouTubeView);
        var core = YouTubeView.CoreWebView2;
        if (core == null)
            return "YouTube chat is not open yet.";
        var videoId = CurrentYouTubeVideoId();
        var source = core.Source ?? "";
        if (videoId == null
            || source.IndexOf("youtube.com/live_chat", StringComparison.OrdinalIgnoreCase) < 0
            || source.IndexOf(videoId, StringComparison.Ordinal) < 0)
        {
            if (videoId == null)
                return "Paste a live video link and click Go. That opens the chat.";
            await OpenYouTubePopoutAsync(videoId);
            core = YouTubeView.CoreWebView2;
            source = core?.Source ?? "";
            if (core == null || source.IndexOf("youtube.com/live_chat", StringComparison.OrdinalIgnoreCase) < 0)
                return "YouTube chat is not open yet.";
        }

        var json = JsonSerializer.Serialize(text);
        var script = "(() => {"
            + " const text = " + json + ";"
            + " const roots = [];"
            + " const seen = new Set();"
            + " const walk = (node) => {"
            + "  if (!node || seen.has(node)) return;"
            + "  seen.add(node);"
            + "  roots.push(node);"
            + "  const list = node.querySelectorAll ? node.querySelectorAll('*') : [];"
            + "  for (const el of list) if (el.shadowRoot) walk(el.shadowRoot);"
            + " };"
            + " walk(document);"
            + " let box = null;"
            + " for (const root of roots) {"
            + "  box = root.querySelector && root.querySelector('#input[contenteditable], div#input');"
            + "  if (box) break;"
            + " }"
            + " if (!box) return 'The YouTube chat box is not on the page. Sign in on YouTube chat, then click Go again.';"
            + " box.focus();"
            + " const sel = window.getSelection();"
            + " if (sel) {"
            + "  const range = document.createRange();"
            + "  range.selectNodeContents(box);"
            + "  sel.removeAllRanges();"
            + "  sel.addRange(range);"
            + " }"
            + " document.execCommand('insertText', false, text);"
            + " box.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));"
            + " let button = null;"
            + " for (const root of roots) {"
            + "  button = root.querySelector && root.querySelector('#send-button button, button#send-button, #send-button');"
            + "  if (button) break;"
            + " }"
            + " if (!button) {"
            + "  box.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true }));"
            + "  return '';"
            + " }"
            + " const clickable = button.closest ? (button.closest('button') || button) : button;"
            + " if (clickable.disabled || clickable.getAttribute('aria-disabled') === 'true') return 'YouTube is not ready to send. Sign in on the YouTube chat.';"
            + " clickable.click();"
            + " return '';"
            + "})()";
        try
        {
            var raw = await core.ExecuteScriptAsync(script);
            if (string.IsNullOrWhiteSpace(raw) || raw == "null")
                return null;
            var problem = JsonSerializer.Deserialize<string>(raw);
            return string.IsNullOrEmpty(problem) ? null : problem;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return "YouTube did not take that message.";
        }
    }

    private void NickTab_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || sender is not TextBox box || box.IsReadOnly)
            return;
        var mods = Keyboard.Modifiers & ~ModifierKeys.Shift;
        if (mods != ModifierKeys.None)
            return;
        if (!NickComplete.Try(box, (Keyboard.Modifiers & ModifierKeys.Shift) != 0, NickChoices(), BareNick(box)))
            return;
        e.Handled = true;
    }

    private bool BareNick(TextBox box)
    {
        return _bareNick.Contains(box)
            || ReferenceEquals(box, SearchBox)
            || ReferenceEquals(box, UserSearchBox)
            || ReferenceEquals(box, LinkNickSearch)
            || ReferenceEquals(box, ForgetSearch)
            || ReferenceEquals(box, NotesFilter)
            || ReferenceEquals(box, DuoTwitchSearch)
            || ReferenceEquals(box, DuoYouTubeSearch)
            || ReferenceEquals(box, TwitchIrcFind)
            || ReferenceEquals(box, AlsoKnownBox)
            || ReferenceEquals(box, ForgetMeBox);
    }

    private List<string> NickChoices()
    {
        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Keep(string? name)
        {
            var nick = (name ?? "").Trim().TrimStart('@');
            if (nick.Length == 0 || nick.Any(char.IsWhiteSpace))
                return;
            if (!raw.TryGetValue(nick, out var kept))
            {
                raw[nick] = nick;
                return;
            }

            if (!kept.Any(char.IsUpper) && nick.Any(char.IsUpper))
                raw[nick] = nick;
        }

        foreach (var name in _irc?.MentionNames() ?? Array.Empty<string>())
            Keep(name);
        foreach (var msg in Messages)
            Keep(msg.User);
        foreach (var msg in _ircRows)
            Keep(msg.User);
        foreach (var msg in SavedLog)
            Keep(msg.User);
        foreach (var note in ChatterNotes.Listed())
        {
            Keep(note.Nick);
            Keep(note.Login);
            foreach (var old in note.FormerNicks)
                Keep(old);
            foreach (var aka in note.AlsoKnown)
                Keep(aka);
        }
        foreach (var board in new[] { _forgetTwitch, _forgetYouTube })
        {
            foreach (var chip in board.GreenNames)
                Keep(chip.Name);
            foreach (var chip in board.BlueNames)
                Keep(chip.Name);
            foreach (var chip in board.PinkNames)
                Keep(chip.Name);
            foreach (var chip in board.GreyNames)
                Keep(chip.Name);
        }

        return raw.Values.ToList();
    }

    private void DuoTwitchBox_Changed(object sender, TextChangedEventArgs e)
    {
        NoteCapsTyping(DuoTwitchBox);
        var text = DuoTwitchBox.Text ?? "";
        DuoTwitchHint.Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        DuoTwitchCount.Text = $"{text.Length}/500";
        PaintDuoReplyHint();
    }

    private void DuoTwitchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        _ = SendDuoTwitch();
    }

    private void BluberryJamSend_Click(object sender, RoutedEventArgs e) => _ = SendDuoTwitch();

    private async Task<bool> SendDuoTwitch()
    {
        var text = (DuoTwitchBox.Text ?? "").Trim();
        if (text.Length == 0)
            return false;
        if (TryHandleSlashTimer(text, TimerTwitch) || TryHandleSlashIgnore(text))
        {
            DuoTwitchBox.Clear();
            DuoTwitchBox.Focus();
            return true;
        }
        if (!BluberryJamSend.IsEnabled)
            return false;
        var reviewed = ReviewCaps(DuoTwitchBox, text);
        if (reviewed == null)
            return false;
        text = reviewed;
        if (AppPaths.Demo)
        {
            _ownRevealLive = false;
            SayDemo("twitch", text);
            DuoTwitchBox.Clear();
            FollowAfterSend();
            return true;
        }
        BluberryJamSend.IsEnabled = false;
        try
        {
            if (_irc?.Online != true)
                _ownRevealLive = false;
            var problem = _irc?.Online == true
                ? await SayIrc(text)
                : await EventSubClient.SendChatAsync(
                    EventSubAuth.Ready(),
                    IrcName(DefaultName(TwitchChannels)),
                    text,
                    IrcComposer.ReplyId);
            if (problem != null)
            {
                StatusText.Text = problem;
                DuoTwitchBox.Focus();
                return false;
            }

            DuoTwitchBox.Clear();
            IrcComposer.SetLine("", focus: false);
            IrcComposer.ClearReply();
            StatusText.Text = "Sent.";
            FollowAfterSend();
            return true;
        }
        finally
        {
            BluberryJamSend.IsEnabled = true;
        }
    }

    private void BindDuoTwitchList()
    {
        System.Collections.IEnumerable source = _showIrc ? _ircRows : _eventTwitchPool;
        if (!ReferenceEquals(DuoTwitchList.ItemsSource, source))
            DuoTwitchList.ItemsSource = source;
        ParkTwitchTimerLines();
        Dispatcher.BeginInvoke(() => ScrollListToEnd(DuoTwitchList), DispatcherPriority.Loaded);
    }

    private void ArmReply(string id, string name, bool duo)
    {
        IrcComposer.SetReply(id, name, focus: !duo);
        if (duo)
            DuoTwitchBox.Focus();
    }

    private void DuoReplyClear_Click(object sender, RoutedEventArgs e)
    {
        IrcComposer.ClearReply();
        DuoTwitchBox.Focus();
    }

    private void DuoReplyHint_Click(object sender, RoutedEventArgs e)
    {
        var target = _duoHintTarget;
        if (target == null || target.IrcId.Length == 0)
            return;
        ArmReply(target.IrcId, target.User ?? "", duo: true);
    }

    private void PaintDuoReply()
    {
        var id = IrcComposer.ReplyId;
        if (id.Length == 0)
        {
            DuoReplyBar.Visibility = Visibility.Collapsed;
            DuoReplyLabel.Text = "";
        }
        else
        {
            var name = (IrcComposer.ReplyName ?? "").Trim().TrimStart('@');
            DuoReplyLabel.Text = name.Length == 0 ? "Replying" : "Replying to @" + name;
            DuoReplyBar.Visibility = Visibility.Visible;
        }

        PaintDuoReplyHint();
    }

    private void PaintDuoReplyHint()
    {
        if (IrcComposer.ReplyId.Length > 0)
        {
            _duoHintTarget = null;
            DuoReplyHint.Visibility = Visibility.Collapsed;
            return;
        }

        var nick = MentionIn(DuoTwitchBox.Text ?? "");
        var target = nick.Length == 0 ? null : LatestReplyTarget(nick);
        _duoHintTarget = target;
        if (target == null)
        {
            DuoReplyHint.Visibility = Visibility.Collapsed;
            return;
        }

        var words = ChatMessage.ReadWords(target);
        if (words.Length > 80)
            words = words[..80].TrimEnd() + "...";
        var who = (target.User ?? nick).Trim().TrimStart('@');
        DuoReplyHintText.Text = words.Length == 0
            ? "Last from @" + who
            : "Last from @" + who + ": " + words;
        DuoReplyHint.Visibility = Visibility.Visible;
    }

    private ChatMessage? LatestReplyTarget(string nick)
    {
        IEnumerable<ChatMessage> rows = _showIrc ? _ircRows : _eventTwitchPool;
        ChatMessage? best = null;
        var bestAt = DateTime.MinValue;
        foreach (var msg in rows)
        {
            if (msg.IrcId.Length == 0)
                continue;
            if (msg.ChannelRole is "irc-join" or "irc-part" or "irc-notice" or "system")
                continue;
            var user = (msg.User ?? "").Trim().TrimStart('@');
            var login = (msg.Login ?? "").Trim().TrimStart('@');
            if (!user.Equals(nick, StringComparison.OrdinalIgnoreCase)
                && !login.Equals(nick, StringComparison.OrdinalIgnoreCase))
                continue;
            if (LogStamp.TryRead(msg.Time ?? "", out var at))
            {
                if (at < bestAt)
                    continue;
                best = msg;
                bestAt = at;
            }
            else if (best == null)
            {
                best = msg;
            }
        }

        return best;
    }

    private static string MentionIn(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            text ?? "",
            @"(?<![A-Za-z0-9_])@([A-Za-z0-9_]{1,25})");
        return match.Success ? match.Groups[1].Value : "";
    }

    private void DuoTwitchLatest_Click(object sender, RoutedEventArgs e)
    {
        _duoWaiting = 0;
        DuoTwitchLatest.Visibility = Visibility.Collapsed;
        ScrollListToEnd(DuoTwitchList);
    }

    private void DuoPoints_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "Channel points, the bonus chest, and the points balance stay on the Twitch web chat.";
    }

    private void DuoBits_Click(object sender, RoutedEventArgs e)
    {
        DuoBitsPopup.IsOpen = !DuoBitsPopup.IsOpen;
    }

    private void DuoBitsPick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string amount })
            ApplyDuoCheer(amount);
    }

    private void DuoBitsCustom_Click(object sender, RoutedEventArgs e) => ApplyDuoCheer(DuoBitsCustom.Text);

    private void DuoBitsCustom_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        ApplyDuoCheer(DuoBitsCustom.Text);
    }

    private void ApplyDuoCheer(string amount)
    {
        if (!Cheer.TryApply(DuoTwitchBox.Text, amount, out var line))
        {
            StatusText.Text = "Enter a whole number of bits, at least 1.";
            return;
        }

        if (line.Length > IrcMonitor.MessageLimit)
        {
            StatusText.Text = $"Twitch allows {IrcMonitor.MessageLimit} characters in a message.";
            return;
        }

        DuoTwitchBox.Text = line;
        DuoTwitchBox.CaretIndex = DuoTwitchBox.Text.Length;
        DuoBitsPopup.IsOpen = false;
        DuoTwitchBox.Focus();
        StatusText.Text = "Cheer is in the line. Chat sends it.";
    }

    private bool _duoShowTime = true;
    private bool _duoShowBadges = true;
    private bool _showChatGifs = true;
    private bool _gifSync;
    private int _duoReplyStyle;
    private bool _duoGearReady;

    private void DuoGear_Click(object sender, RoutedEventArgs e)
    {
        var cred = EventSubAuth.Ready();
        DuoGearStatus.Text = cred == null
            ? "EventSub: not connected. Open Setup to connect."
            : "EventSub: connected as " + cred.Login;
        _duoGearReady = false;
        DuoFontSlider.Value = _messageFont;
        DuoHeightSlider.Value = _messageHeight;
        DuoReplyMode.SelectedIndex = _duoReplyStyle;
        DuoSampleName.FontSize = _messageFont;
        DuoSampleText.FontSize = _messageFont;
        _duoGearReady = true;
        DuoGearPopup.IsOpen = true;
    }


    private void DuoFontSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_duoGearReady)
            return;
        var size = (int)Math.Round(DuoFontSlider.Value);
        if (!MessageFonts.Contains(size))
            size = MessageFonts.OrderBy(n => Math.Abs(n - size)).First();
        if (size == _messageFont)
            return;
        _messageFont = size;
        DuoSampleName.FontSize = size;
        DuoSampleText.FontSize = size;
        ApplyMessageChrome();
        RefreshRowsSoon();
        ScheduleIrcSave();
    }

    private void DuoHeightSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_duoGearReady)
            return;
        var height = (int)Math.Round(DuoHeightSlider.Value);
        if (!MessageHeights.Contains(height))
            height = MessageHeights.OrderBy(n => Math.Abs(n - height)).First();
        if (height == _messageHeight)
            return;
        _messageHeight = height;
        ApplyMessageChrome();
        ScheduleIrcSave();
    }

    private void DuoReplyMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_duoGearReady || DuoReplyMode.SelectedIndex < 0)
            return;
        _duoReplyStyle = DuoReplyMode.SelectedIndex;
        RefreshVisibleRows();
    }

    private void DuoOpenSetup_Click(object sender, RoutedEventArgs e)
    {
        DuoGearPopup.IsOpen = false;
        Setup_Click(sender, e);
    }

    private void DuoShowTime_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || DuoShowTime.IsChecked is not bool on)
            return;
        _duoShowTime = on;
        RefreshVisibleRows();
    }

    private void DuoShowBadges_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || DuoShowBadges.IsChecked is not bool on)
            return;
        _duoShowBadges = on;
        RefreshVisibleRows();
    }

    private void DuoShowGifs_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || DuoShowGifs.IsChecked is not bool on)
            return;
        ApplyShowGifs(on);
    }

    private void ApplyShowGifs(bool on)
    {
        if (_gifSync)
            return;
        _gifSync = true;
        _showChatGifs = on;
        DuoShowGifs.IsChecked = on;
        IrcComposer.ShowGifs = on;
        PracticeComposer.ShowGifs = on;
        _gifSync = false;
        RefreshVisibleRows();
        RestyleIrcRows();
        RestylePractice();
        if (_saveReady)
            SaveFavoriteLists();
    }

    private void OnChatGifStored(string url)
    {
        if (_appClosing)
            return;
        try
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_appClosing)
                    RestyleGif(url);
            });
        }
        catch
        {
            /* the window is closing */
        }
    }

    private void RestyleGif(string url)
    {
        RestyleGif(Messages, url);
        RestyleGif(SavedLog, url);
        RestyleGif(Copied, url);
        RestyleGif(_held, url);
        RestyleGif(_ircRows, url);
        RestyleGif(PracticeRows, url);
    }

    private void RestyleGif(IEnumerable<ChatMessage> rows, string url)
    {
        foreach (var msg in rows)
        {
            if (msg.Parts.Any(part => part.Type == "gif" && part.Src == url))
                ApplyLook(msg);
        }
    }

    private void RefreshVisibleRows()
    {
        _rowRefreshTimer?.Stop();
        foreach (var msg in Messages)
            ApplyLook(msg);
    }

    private DispatcherTimer? _rowRefreshTimer;

    // A slider sends a step per tick. The rows are rebuilt once it rests.
    private void RefreshRowsSoon()
    {
        if (_rowRefreshTimer == null)
        {
            _rowRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _rowRefreshTimer.Tick += (_, _) => RefreshVisibleRows();
        }
        _rowRefreshTimer.Stop();
        _rowRefreshTimer.Start();
    }

    private void Tab_DragDown(object sender, MouseButtonEventArgs e)
    {
        _tabDragOrigin = e.GetPosition(null);
        _tabDragged = false;
    }

    private void Tab_DragMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not Button { Tag: string tab })
            return;
        if (tab is not ("twitch-chat" or "youtube-chat" or "forget-me-not" or "browser" or "twitch-irc" or "highlights"))
            return;
        if (_floats.ContainsKey(tab))
            return;

        var pos = e.GetPosition(null);
        var dragX = pos.X - _tabDragOrigin.X;
        var dragY = pos.Y - _tabDragOrigin.Y;
        if (Math.Abs(dragY) < 16 || Math.Abs(dragY) <= Math.Abs(dragX))
            return;

        _tabDragged = true;
        FloatTab(tab, (Button)sender);
        e.Handled = true;
    }


    private void PaintOpenTitleBars()
    {
        PaintTitleBar(this);
        foreach (var window in _floats.Values)
            PaintTitleBar(window);
        foreach (var window in _bubbleWindows.Values)
            PaintTitleBar(window);
    }

    private void PaintTitleBar(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        var palette = Themes.Palette(_theme);
        var dark = Themes.LightChrome(palette.Name) ? 0 : 1;
        // 19 is the Windows 10 dark-title attribute. 20 is Windows 11. Setting both is safe.
        DwmSetWindowAttribute(handle, 19, ref dark, 4);
        DwmSetWindowAttribute(handle, 20, ref dark, 4);
        if (Environment.OSVersion.Version.Build >= 22000)
        {
            var caption = ColorRef(palette.Bar.R, palette.Bar.G, palette.Bar.B);
            var text = ColorRef(palette.Text.R, palette.Text.G, palette.Text.B);
            DwmSetWindowAttribute(handle, 35, ref caption, 4);
            DwmSetWindowAttribute(handle, 36, ref text, 4);
        }
    }

    private static int ColorRef(byte r, byte g, byte b) => r | (g << 8) | (b << 16);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void PaintFloatIcons()
    {
        foreach (var pair in _floats)
        {
            var icon = PanelIcon(pair.Key);
            if (icon != null)
                pair.Value.Icon = icon;
        }
    }

    private ImageSource? PanelIcon(string tab)
    {
        var file = tab switch
        {
            "forget-me-not" => "forgetmenotIcon.png",
            "highlights" => "highlightIcon.png",
            "twitch-irc" => "ircIcon.png",
            "browser" => "webIcon.png",
            "scratch" => "scratchpadIcon.png",
            _ => ""
        };
        if (file.Length == 0)
            return Application.Current.MainWindow?.Icon;
        return TintIcon("pack://application:,,,/Graphics/" + file, Themes.Palette(_theme).Text);
    }

    private static ImageSource? TintIcon(string uri, Color color)
    {
        try
        {
            var mask = new BitmapImage();
            mask.BeginInit();
            mask.UriSource = new Uri(uri);
            mask.CacheOption = BitmapCacheOption.OnLoad;
            mask.EndInit();
            mask.Freeze();
            if (mask.PixelWidth <= 0 || mask.PixelHeight <= 0)
                return mask;

            var visual = new DrawingVisual();
            using (var draw = visual.RenderOpen())
            {
                draw.PushOpacityMask(new ImageBrush(mask) { Stretch = Stretch.Fill });
                draw.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, mask.PixelWidth, mask.PixelHeight));
                draw.Pop();
            }

            var target = new RenderTargetBitmap(mask.PixelWidth, mask.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            target.Freeze();
            return target;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return null;
        }
    }

    private void FloatTab(string tab, Button source)
    {
        if (_floats.ContainsKey(tab))
        {
            _floats[tab].Activate();
            return;
        }

        var page = ScreenElement(tab);
        if (page.Parent is not Panel parent)
            return;

        if (_currentTab == tab)
            ShowTab(HomeRoom());

        parent.Children.Remove(page);
        PrepareFloatedPage(page);
        var theme = FloatTheme();
        var place = source.PointToScreen(new Point(0, source.ActualHeight));
        _floatSpots.TryGetValue(tab, out var remembered);
        var window = new Window
        {
            Title = FloatTitle(tab),
            Icon = PanelIcon(tab),
            Width = remembered?.Width ?? (tab is "forget-me-not" or "browser" ? 1100 : 520),
            Height = remembered?.Height ?? 760,
            MinWidth = 320,
            MinHeight = 240,
            ResizeMode = ResizeMode.CanResize,
            WindowStyle = WindowStyle.SingleBorderWindow,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = remembered?.Left ?? place.X,
            Top = remembered?.Top ?? place.Y,
            Resources = theme,
            Content = page
        };
        window.SetResourceReference(Window.BackgroundProperty, "ThemeWindow");
        window.SourceInitialized += (_, _) => PaintTitleBar(window);
        _floatDock.Attach(window, () => _floats.Values.Where(item => !ReferenceEquals(item, window)).ToList());
        window.LocationChanged += (_, _) => RememberFloat(tab, window);
        window.SizeChanged += (_, _) => RememberFloat(tab, window);
        window.StateChanged += (_, _) => RememberFloat(tab, window);
        window.Closing += (_, _) =>
        {
            if (_appClosing || !_floats.ContainsKey(tab))
                return;
            ReturnFloat(tab, show: true);
        };

        _floats[tab] = window;
        if (remembered?.Maximized == true)
            window.WindowState = WindowState.Maximized;
        window.Show();
        if (remembered != null && !remembered.Maximized)
        {
            window.Left = remembered.Left;
            window.Top = remembered.Top;
            window.Width = remembered.Width;
            window.Height = remembered.Height;
        }
        KeepFloatOnScreen(window);
        RememberFloat(tab, window);
        PaintThemeButtons(window);
        ReviveFloatedChat(tab);
        HighlightFloatedTabs();
        ShowFloatClose(tab, true);
        StatusText.Text = $"{FloatTitle(tab)} is in its own window. Hover its maximize button, or press Win+Z, for Snap Layouts. Click X to dock it back.";
        ShowHeldTimerLines();
    }


    private void OpenSetup_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = true;
        e.Handled = true;
    }

    private void OpenSetup_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        try
        {
            Setup_Click(this, new RoutedEventArgs());
        }
        catch (InvalidOperationException ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Setup is not ready yet.";
        }
        catch (UnauthorizedAccessException ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Setup could not read the log folder.";
        }
        catch (IOException ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Setup could not read the logs.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Could not open Setup.";
        }
        e.Handled = true;
    }

    private void FloatTab_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !string.IsNullOrEmpty(_currentTab) && _currentTab != "all" && !_floats.ContainsKey(_currentTab);
        e.Handled = true;
    }

    private void FloatTab_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        FloatCurrentTab();
        CommandManager.InvalidateRequerySuggested();
        e.Handled = true;
    }

    private void DockTab_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !string.IsNullOrEmpty(_currentTab) && _floats.ContainsKey(_currentTab);
        e.Handled = true;
    }

    private void DockTab_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        CloseCurrentFloat();
        CommandManager.InvalidateRequerySuggested();
        e.Handled = true;
    }

    private void FloatCurrentTab()
    {
        var tab = _currentTab;
        if (string.IsNullOrEmpty(tab) || tab == "all")
            return;
        var source = tab switch
        {
            "twitch-chat" => TabTwitchChat,
            "youtube-chat" => TabYouTubeChat,
            "highlights" => TabHighlights,
            "forget-me-not" => TabForget,
            "browser" => TabBrowser,
            "twitch-irc" => TabTwitchIrc,
            _ => null
        };
        if (source != null)
            FloatTab(tab, source);
    }

    private void CloseCurrentFloat()
    {
        var tab = _currentTab;
        if (!_floats.TryGetValue(tab, out var window))
            return;
        ReturnFloat(tab, show: true);
        window.Close();
    }

    private void FloatClose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tab } || !_floats.TryGetValue(tab, out var window))
            return;

        ReturnFloat(tab, show: true);
        window.Close();
    }

    private void ShowFloatClose(string tab, bool open)
    {
        var shown = open ? Visibility.Visible : Visibility.Collapsed;
        var button = tab switch
        {
            "twitch-chat" => TwitchFloatClose,
            "youtube-chat" => YouTubeFloatClose,
            "forget-me-not" => ForgetFloatClose,
            "browser" => BrowserFloatClose,
            "twitch-irc" => TwitchIrcFloatClose,
            "highlights" => HighlightFloatClose,
            _ => null
        };
        var desktop = tab switch
        {
            "twitch-chat" => TwitchDesktop,
            "youtube-chat" => YouTubeDesktop,
            "forget-me-not" => ForgetDesktop,
            "browser" => BrowserDesktop,
            "twitch-irc" => TwitchIrcDesktop,
            "highlights" => HighlightDesktop,
            _ => null
        };
        if (button != null)
            button.Visibility = shown;
        if (desktop != null)
            desktop.Visibility = shown;
    }

    private WindowState _desktopRestore = WindowState.Normal;
    private bool _desktopMode;

    private void Desktop_Click(object sender, RoutedEventArgs e)
    {
        if (_desktopMode)
        {
            LeaveDesktop();
            return;
        }

        var restored = false;
        if (_floats.Count == 0)
            restored = RestoreLastFloats();
        EnterDesktop(restored);
    }

    private bool RestoreLastFloats()
    {
        var restored = false;
        foreach (var spot in _floatSpots.Values.Where(item => item.Open).ToList())
        {
            if (!FloatAllowed(spot.Tab) || FloatSource(spot.Tab) is not Button source)
                continue;
            FloatTab(spot.Tab, source);
            if (_floats.ContainsKey(spot.Tab))
                restored = true;
        }

        return restored;
    }

    private bool FloatAllowed(string tab) => tab switch
    {
        "twitch-chat" => _showTwitch,
        "youtube-chat" => _showYouTube,
        "twitch-irc" => _showIrc && IrcExtension.Installed,
        "forget-me-not" => _forgetMeNot,
        "browser" or "highlights" => true,
        _ => false
    };

    private Button? FloatSource(string tab) => tab switch
    {
        "twitch-chat" => TabTwitchChat,
        "youtube-chat" => TabYouTubeChat,
        "forget-me-not" => TabForget,
        "browser" => TabBrowser,
        "twitch-irc" => TabTwitchIrc,
        "highlights" => TabHighlights,
        _ => null
    };

    private void EnterDesktop(bool restored = false)
    {
        if (_floats.Count == 0)
        {
            StatusText.Text = "No panels are open. Drag a tab down first.";
            return;
        }

        _desktopRestore = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        _desktopMode = true;
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        if (WindowState != WindowState.Maximized)
            WindowState = WindowState.Maximized;
        DesktopSurface.Visibility = Visibility.Visible;
        StatusText.Text = restored
            ? "The panels from last time are back, at the same size and place."
            : "The open panels are on the desktop.";
        Dispatcher.BeginInvoke(ShowDesktopPanels, DispatcherPriority.Background);
    }

    private void ShowDesktopPanels()
    {
        foreach (var pair in _floats)
        {
            var window = pair.Value;
            if (window.WindowState == WindowState.Minimized)
            {
                var maximized = _floatSpots.TryGetValue(pair.Key, out var spot) && spot.Maximized;
                window.WindowState = maximized ? WindowState.Maximized : WindowState.Normal;
            }

            if (!window.IsVisible)
                window.Show();
            window.Activate();
        }
    }

    private void LeaveDesktop()
    {
        _desktopMode = false;
        DesktopSurface.Visibility = Visibility.Collapsed;
        if (WindowState != _desktopRestore)
            WindowState = _desktopRestore;
        Activate();
        StatusText.Text = "BluberryJam is back.";
    }

    private void ReturnFloat(string tab, bool show)
    {
        if (!_floats.TryGetValue(tab, out var window))
            return;

        RememberFloat(tab, window);
        if (_floatSpots.TryGetValue(tab, out var closed))
            closed.Open = false;
        ShowFloatClose(tab, false);
        _floatSaveTimer?.Stop();
        if (_saveReady)
            SaveFavoriteLists();
        var page = ScreenElement(tab);
        if (page.Parent is Panel parent)
            parent.Children.Remove(page);
        else if (ReferenceEquals(window.Content, page))
            window.Content = null;
        ScreenHost.Children.Add(page);
        _floats.Remove(tab);

        if (show)
        {
            ShowTab(tab);
            ReviveFloatedChat(tab);
StatusText.Text = $"{FloatTitle(tab)} is back in BluberryJam.";
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        if (tab == "forget-me-not")
            ForgetPage.Visibility = Visibility.Collapsed;
        else if (tab == "browser")
            BrowserPage.Visibility = Visibility.Collapsed;
        else if (tab == "twitch-irc")
            TwitchIrcPage.Visibility = Visibility.Collapsed;
        else if (tab == "highlights")
            HighlightsPage.Visibility = Visibility.Collapsed;
        else if (tab == "twitch-chat")
            PlaceChatPage(TwitchPage, TwitchView, false);
        else if (tab == "youtube-chat")
            PlaceChatPage(YouTubePage, YouTubeView, false);
    }

    private void ReviveFloatedChat(string tab)
    {
        if (tab is "twitch-irc" or "twitch-chat")
        {
            FillIrcFromMessages();
            RefreshIrcRowsSoon(300);
        }
        if (tab == "twitch-chat")
        {
            if (_duoTwitchChat)
                Dispatcher.BeginInvoke(() => ScrollListToEnd(DuoTwitchList), DispatcherPriority.Loaded);
            else
                Dispatcher.BeginInvoke(() => _ = ReviveChatView(TwitchView), DispatcherPriority.Loaded);
        }
        else if (tab == "youtube-chat")
        {
            if (_duoYouTubeChat)
                Dispatcher.BeginInvoke(() => ScrollListToEnd(DuoYouTubeList), DispatcherPriority.Loaded);
            Dispatcher.BeginInvoke(() => _ = ReviveChatView(YouTubeView), DispatcherPriority.Loaded);
        }
        else if (tab == "browser")
            Dispatcher.BeginInvoke(() => _ = ReviveBrowser(), DispatcherPriority.Loaded);
        else if (tab == "twitch-irc")
            Dispatcher.BeginInvoke(() => ScrollListToEnd(TwitchIrcList), DispatcherPriority.Loaded);
        BrowserPopOut.Visibility = _floats.ContainsKey("browser") ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ReviveChatView(WebView2 view)
    {
        try
        {
            if (view.CoreWebView2 != null)
            {
                KeepControllerAwake(view);
                return;
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        var source = view.Source;
        _viewReady.Remove(view);
        await EnsureViewAsync(view);
        if (source != null && view.CoreWebView2 != null)
            view.Source = source;
        KeepControllerAwake(view);
    }

    private void PrepareFloatedPage(FrameworkElement page)
    {
        page.Visibility = Visibility.Visible;
        page.Width = double.NaN;
        page.Height = double.NaN;
        page.Margin = new Thickness(0);
        page.HorizontalAlignment = HorizontalAlignment.Stretch;
        page.VerticalAlignment = VerticalAlignment.Stretch;
        page.IsHitTestVisible = true;
        Panel.SetZIndex(page, 0);
    }

    private void HighlightFloatedTabs()
    {
        if (_floats.ContainsKey("twitch-chat"))
            HighlightTab(TabTwitchChat, true);
        if (_floats.ContainsKey("youtube-chat"))
            HighlightTab(TabYouTubeChat, true);
        if (_floats.ContainsKey("forget-me-not"))
            PaintForgetTab(true);
        if (_floats.ContainsKey("browser"))
            HighlightTab(TabBrowser, true);
        if (_floats.ContainsKey("twitch-irc"))
            HighlightTab(TabTwitchIrc, true);
        if (_floats.ContainsKey("highlights"))
            PaintHighlightTab(true);
    }

    private ResourceDictionary FloatTheme()
    {
        var theme = new ResourceDictionary { [typeof(Button)] = FloatButtonStyle() };
        if (Resources.Contains("MessagePad"))
            theme["MessagePad"] = Resources["MessagePad"];
        CopyFloatStyle(theme, typeof(TextBox));
        CopyFloatStyle(theme, typeof(ComboBox));
        CopyFloatStyle(theme, typeof(ComboBoxItem));
        CopyFloatStyle(theme, typeof(ListBoxItem));
        if (Resources.Contains("ThemeComboToggle"))
            theme["ThemeComboToggle"] = Resources["ThemeComboToggle"];
        return theme;
    }

    private void CopyFloatStyle(ResourceDictionary theme, Type target)
    {
        if (Resources.Contains(target))
            theme[target] = Resources[target];
    }

    private static Style FloatButtonStyle()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.SnapsToDevicePixelsProperty, true);
        var parent = new RelativeSource(RelativeSourceMode.TemplatedParent);
        border.SetBinding(Border.BackgroundProperty, new Binding(nameof(Control.Background)) { RelativeSource = parent });
        border.SetBinding(Border.BorderBrushProperty, new Binding(nameof(Control.BorderBrush)) { RelativeSource = parent });
        border.SetBinding(Border.BorderThicknessProperty, new Binding(nameof(Control.BorderThickness)) { RelativeSource = parent });
        border.SetBinding(Border.PaddingProperty, new Binding(nameof(Control.Padding)) { RelativeSource = parent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetBinding(ContentPresenter.HorizontalAlignmentProperty, new Binding(nameof(Control.HorizontalContentAlignment)) { RelativeSource = parent });
        presenter.SetBinding(ContentPresenter.VerticalAlignmentProperty, new Binding(nameof(Control.VerticalContentAlignment)) { RelativeSource = parent });
        presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        presenter.SetBinding(TextElement.ForegroundProperty, new Binding(nameof(Control.Foreground)) { RelativeSource = parent });
        border.AppendChild(presenter);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("ThemeInk")));
        style.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("ThemeBar")));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("ThemeBorder")));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static string FloatTitle(string tab)
    {
        if (tab == "youtube-chat")
            return "YouTube Chat";
        if (tab == "forget-me-not")
            return "ForgetMeNot";
        if (tab == "browser")
            return "Browser";
        if (tab == "twitch-irc")
            return "Twitch IRC Chat";
        if (tab == "highlights")
            return "Highlights";
        return "Twitch Chat";
    }

    private void RememberFloat(string tab, Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            return;

        var bounds = window.WindowState == WindowState.Maximized
            ? window.RestoreBounds
            : new Rect(window.Left, window.Top, window.Width, window.Height);
        if (bounds.Width < 360 || bounds.Height < 280)
            return;

        _floatSpots[tab] = new FloatSpot
        {
            Tab = tab,
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            Maximized = window.WindowState == WindowState.Maximized,
            Open = true
        };
        ScheduleFloatSave();
    }

    private void ScheduleFloatSave()
    {
        if (!_saveReady || _appClosing)
            return;
        if (_floatSaveTimer == null)
        {
            _floatSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _floatSaveTimer.Tick += (_, _) =>
            {
                _floatSaveTimer.Stop();
                if (_saveReady && !_appClosing)
                    SaveFavoriteLists();
            };
        }

        _floatSaveTimer.Stop();
        _floatSaveTimer.Start();
    }

    private static void KeepFloatOnScreen(Window window)
    {
        var area = new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
        if (area.Width < 1 || area.Height < 1)
            return;
        var bounds = new Rect(window.Left, window.Top, window.Width, window.Height);
        if (area.IntersectsWith(bounds))
            return;
        window.Width = Math.Min(window.Width, area.Width);
        window.Height = Math.Min(window.Height, area.Height);
        window.Left = Math.Clamp(window.Left, area.Left, area.Right - window.Width);
        window.Top = Math.Clamp(window.Top, area.Top, area.Bottom - window.Height);
    }

    private void ShowTab(string tab)
    {
        if (tab is "twitch" or "youtube")
            tab = "all";
        if (tab == "highlights" && PendingHighlightMode() is { } pending)
            _highlightFeed = pending;
        _currentTab = tab;
        if (tab == "twitch-irc" || (tab == "twitch-chat" && _duoTwitchChat))
            FillIrcFromMessages();
        if (tab == "twitch-chat")
            _replyHome = "twitch";
        else if (tab == "twitch-irc")
            _replyHome = "irc";
        bool showLog = tab == "all";
        LogHost.Visibility = showLog ? Visibility.Visible : Visibility.Collapsed;
        ScratchPage.Visibility = tab == "scratch" ? Visibility.Visible : Visibility.Collapsed;
        LogViewerPage.Visibility = tab == "log-viewer" ? Visibility.Visible : Visibility.Collapsed;
        if (!_floats.ContainsKey("highlights"))
            HighlightsPage.Visibility = tab == "highlights" ? Visibility.Visible : Visibility.Collapsed;
        if (!_floats.ContainsKey("forget-me-not"))
        {
            ForgetPage.Visibility = tab == "forget-me-not" ? Visibility.Visible : Visibility.Collapsed;
            if (tab != "forget-me-not")
                ForgetButtonsPopup.IsOpen = false;
            else if (_saveReady)
                FillForgetWindow();
        }
        if (!_floats.ContainsKey("browser"))
            BrowserPage.Visibility = IsBrowserTab(tab) ? Visibility.Visible : Visibility.Collapsed;
        if (!_floats.ContainsKey("web"))
            WebPage.Visibility = tab == "web" ? Visibility.Visible : Visibility.Collapsed;
        if (IsBrowserTab(tab))
            ShowBrowserSurface(tab);
        if (!_floats.ContainsKey("twitch-chat"))
            PlaceChatPage(TwitchPage, TwitchView, tab == "twitch-chat");
        if (!_floats.ContainsKey("youtube-chat"))
            PlaceChatPage(YouTubePage, YouTubeView, tab == "youtube-chat");
        SetupPage.Visibility = tab == "setup" ? Visibility.Visible : Visibility.Collapsed;
        if (!_floats.ContainsKey("twitch-irc"))
            TwitchIrcPage.Visibility = tab == "twitch-irc" ? Visibility.Visible : Visibility.Collapsed;
        if (tab == "twitch-irc")
        {
            if (_ircMonitor)
                ScrollIrcLogToEnd();
            else
                Dispatcher.BeginInvoke(() => ScrollListToEnd(TwitchIrcList), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        if (tab == "setup")
            Dispatcher.BeginInvoke(FitSetupWidth, System.Windows.Threading.DispatcherPriority.Loaded);

        if (showLog)
        {
            BindAllList();
            if (!string.IsNullOrWhiteSpace(SearchBox.Text))
                FindLogMatches();
            CenterPickedInList();
        }

        HighlightTab(TabAll, tab == "all");
        HighlightTab(TabScratch, tab == "scratch");
        HighlightTab(TabTwitchChat, tab == "twitch-chat");
        HighlightTab(TabTwitchIrc, tab == "twitch-irc");
        HighlightTab(TabYouTubeChat, tab == "youtube-chat");
        PaintHighlightTab(tab == "highlights");
        PaintForgetTab(tab == "forget-me-not");
        HighlightTab(TabBrowser, tab == "browser");
        HighlightSideBrowsers(tab);
        HighlightTab(SetupButton, tab == "setup");
        ShowHighlightMode();
        HighlightFloatedTabs();
        RefreshLogViewerTab();
        UpdateResetButton();
        if (tab == "highlights")
        {
            if (_historyReady && _highlightHistoryFor != _windowStart)
                _ = FillHighlightHistoryAsync();
            if (_highlightFeed != "timers")
                ScrollListToEnd(HighlightFeedList);
            if (_highlightFeed == "gifts" && GiftHost.Visibility == Visibility.Visible)
                GiftHost.ScrollToEnd();
        }
        if (tab == "scratch")
            ShowScratchView(_scratchView);
        EnsureGifTimer();
        ShowHeldTimerLines();
    }


    internal static object BrandMark(string label)
    {
        if (label.Equals("All", StringComparison.Ordinal))
            return BrandIcon("pack://application:,,,/BluberryJam.png");
        if (label.Equals("Twitch", StringComparison.Ordinal))
            return BrandIcon("pack://application:,,,/twitchIcon.png");
        if (label.Equals("YouTube", StringComparison.Ordinal))
            return BrandIcon("pack://application:,,,/youtubeIcon.png");

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var rest = label;
        if (rest.StartsWith("Twitch ", StringComparison.Ordinal))
        {
            panel.Children.Add(BrandIcon("pack://application:,,,/twitchIcon.png", gap: true));
            rest = rest["Twitch ".Length..];
        }
        else if (rest.StartsWith("YouTube ", StringComparison.Ordinal))
        {
            panel.Children.Add(BrandIcon("pack://application:,,,/youtubeIcon.png", gap: true));
            rest = rest["YouTube ".Length..];
        }

        panel.Children.Add(new TextBlock { Text = rest, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private static Image BrandIcon(string source, bool gap = false) => new()
    {
        Source = new BitmapImage(new Uri(source)),
        Width = 18,
        Height = 18,
        Stretch = Stretch.Uniform,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = gap ? new Thickness(0, 0, 6, 0) : new Thickness(0)
    };

    internal void HighlightTab(Button button, bool selected)
    {
        var palette = Themes.Palette(_theme);
        var tag = button.Tag as string ?? "";
        var content = button.Content as string ?? "";
        var youtube = tag.Contains("youtube", StringComparison.OrdinalIgnoreCase)
            || content.Contains("YouTube", StringComparison.Ordinal);
        if (youtube)
        {
            button.Background = new SolidColorBrush(selected ? palette.Border : palette.Bar);
            button.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x2D, 0x2D));
            return;
        }

        button.Background = new SolidColorBrush(selected ? palette.Border : palette.Bar);
        button.Foreground = new SolidColorBrush(palette.Text);
    }

    private void NoteHighlightArrival()
    {
        PaintHighlightTab(_currentTab == "highlights");
        PaintHighlightModes();
    }

    private void PaintHighlightTab(bool selected)
    {
        if (UnseenHighlightTotal() > 0)
        {
            TabHighlights.Background = Brushes.Orange;
            TabHighlights.Foreground = Brushes.Black;
            return;
        }

        HighlightTab(TabHighlights, selected);
    }

    private static SolidColorBrush FreezeForgetGreen()
    {
        var brush = new SolidColorBrush(Color.FromRgb(51, 204, 51));
        brush.Freeze();
        return brush;
    }

    private bool BoardHasFreshArrival(ForgetMeNotBoard board)
    {
        foreach (var chip in board.GreenNames)
        {
            if (!_forgetOpenedGreen.Contains(chip.Name))
                return true;
        }

        return false;
    }

    private void RememberOpenedArrivals()
    {
        _forgetOpenedGreen.Clear();
        foreach (var chip in _forgetTwitch.GreenNames)
            _forgetOpenedGreen.Add(chip.Name);
        foreach (var chip in _forgetYouTube.GreenNames)
            _forgetOpenedGreen.Add(chip.Name);
        _forgetTabReady = true;
    }

    private void PaintForgetTab(bool selected)
    {
        if (_forgetMeNot && _forgetTabReady && (BoardHasFreshArrival(_forgetTwitch) || BoardHasFreshArrival(_forgetYouTube)))
        {
            TabForget.Background = ForgetArrivalFace;
            TabForget.Foreground = Brushes.Black;
            return;
        }

        if (!_forgetMeNot)
        {
            HighlightTab(TabForget, selected);
            return;
        }

        var palette = Themes.Palette(_theme);
        TabForget.Background = new SolidColorBrush(palette.Bar);
        TabForget.Foreground = new SolidColorBrush(palette.Text);
    }

    private int UnseenHighlightTotal()
    {
        var count = _gifts.Count(item => !item.Replied);
        foreach (var mode in _unseenHighlights.Keys)
            count += UnreadHighlightCount(mode);
        count += _timers.Count;
        return count;
    }

    private int UnreadHighlightCount(string mode)
    {
        if (!_unseenHighlights.TryGetValue(mode, out var list))
            return 0;
        var count = 0;
        foreach (var msg in list)
        {
            if (!_ackedHighlightKeys.Contains(MessageKey(msg)))
                count++;
        }

        return count;
    }

    private int HighlightModeCount(string mode)
    {
        var rows = UnreadHighlightCount(mode);
        if (mode == "gifts")
            return rows + _gifts.Count(item => !item.Replied);
        return rows;
    }

    private string? PendingHighlightMode()
    {
        if (HighlightModeCount(_lastHighlightMode) > 0)
            return _lastHighlightMode;
        foreach (var mode in new[] { "highlights", "channel", "me", "system", "streamelements", "gifts", "redeems", "raids", "bits", "announcements", "moderation", "follows", "polls", "predictions", "hypetrain" })
        {
            if (HighlightModeCount(mode) > 0)
                return mode;
        }

        return null;
    }

    private void PaintHighlightModes()
    {
        PaintHighlightMode(HighlightModeHighlights, "highlights", "Highlights");
        var founder = FounderTabLabel();
        PaintHighlightMode(HighlightModeChannel, "channel", founder);
        var founderWho = FounderFeedName();
        HighlightModeChannel.ToolTip = founderWho.Length == 0
            ? "Messages from the channel founder."
            : $"Messages from {founderWho}.";
        PaintHighlightMode(HighlightModeMe, "me", "Me");
        PaintHighlightMode(HighlightModeSystem, "system", "System");
        PaintHighlightMode(HighlightModeStreamElements, "streamelements", "StreamElements");
        PaintHighlightMode(HighlightModeGreetings, "greetings", "Greetings");
        PaintHighlightMode(HighlightModePartings, "partings", "Partings");
        PaintHighlightMode(HighlightModeRedeems, "redeems", "Redeems");
        PaintHighlightMode(HighlightModeRaids, "raids", "Raids");
        PaintHighlightMode(HighlightModeBits, "bits", "Bits");
        PaintHighlightMode(HighlightModeAnnouncements, "announcements", "Announcements");
        PaintHighlightMode(HighlightModeModeration, "moderation", "Moderation");
        PaintHighlightMode(HighlightModeFollows, "follows", "Follows");
        PaintHighlightMode(HighlightModePolls, "polls", "Polls");
        PaintHighlightMode(HighlightModePredictions, "predictions", "Predictions");
        PaintHighlightMode(HighlightModeHype, "hypetrain", "Hype Train");
        PaintGiftTab();
        PaintLinkTab();
        PaintTimerTab();
    }

    private void PaintLinkTab()
    {
        if (HighlightModeLinks == null)
            return;
        var count = LinkBook.Count;
        HighlightModeLinks.Content = count > 1 ? $"Links {count}" : "Links";
        HighlightTab(HighlightModeLinks, _highlightFeed == "links");
    }

    private void PaintHighlightMode(Button button, string mode, string label)
    {
        var count = HighlightModeCount(mode);
        button.Content = count > 1 ? $"{label} {count}" : label;
        if (count > 0)
        {
            button.Background = Brushes.Orange;
            button.Foreground = Brushes.Black;
            return;
        }

        HighlightTab(button, _highlightFeed == mode);
    }

    private void ViewHighlight(ChatMessage msg)
    {
        _dismissedHighlights.Add(msg);
        _dismissedHighlightKeys.Add(MessageKey(msg));
        foreach (var list in _unseenHighlights.Values)
            list.Remove(msg);
        if (_currentTab == "highlights")
            HighlightFeedStatus.Text = HighlightFeedText();
        NoteHighlightArrival();
    }

    private void AckHighlight(ChatMessage msg)
    {
        if (msg.Jumped)
        {
            msg.Jumped = false;
            if (ReferenceEquals(_jumped, msg))
                _jumped = null;
        }

        var key = MessageKey(msg);
        var fresh = _ackedHighlightKeys.Add(key);
        var left = UnreadHighlightCount(_highlightFeed);
        if (_highlightFeed == "gifts")
            left += _gifts.Count(item => !item.Replied);
        if (fresh)
            NoteHighlightArrival();
        if (_currentTab == "highlights")
            HighlightFeedStatus.Text = HighlightFeedText();
        StatusText.Text = left == 0
            ? "That line is read."
            : left == 1
                ? "That line is read. 1 still waiting."
                : $"That line is read. {left} still waiting.";
    }


    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        if (_twitchWebChatOpen)
        {
            StopTwitchWebChat();
            return;
        }

        await OpenTwitchAsync(ChannelBox.Text);
    }

    private void UpdateTwitchGoButton()
    {
        if (TwitchGoBtn == null)
            return;
        TwitchGoBtn.Content = _twitchWebChatOpen ? "Stop Stream" : "Go";
    }

    private void StopTwitchWebChat()
    {
        ++_webHistoryEpoch;
        RestRoom(TwitchView);
        _twitchWebChatOpen = false;
        _titleWatch = "";
        _streamLive = false;
        _streamSeen = false;
        if (_titleTimer.IsEnabled)
            _titleTimer.Stop();
        TwitchStreamTitle.Text = "";
        TwitchStreamTitle.ToolTip = "The live stream title. It updates when Twitch does, and a chime plays when the stream goes live or the title changes.";
        UpdateTwitchGoButton();
        StatusText.Text = "Twitch web chat is closed.";
    }

    private async void YouTubeGo_Click(object sender, RoutedEventArgs e)
    {
        await OpenYouTubeAsync(LiveYouTubeBox.Text);
    }

    private async Task OpenTwitchAsync(string raw, bool refill = false)
    {
        await ShowSplashStep("Twitch WebView");
        await EnsureViewAsync(TwitchView);
        if (TwitchView.CoreWebView2 == null)
            return;

        var channel = NormalizeChannel(raw);
        if (string.IsNullOrEmpty(channel))
        {
            StatusText.Text = "Enter a Twitch channel login.";
            return;
        }

        Remember(TwitchChannels, channel);
        ChannelBox.Text = channel;
        EmoteCatalog.SetChannel(channel);
        PinForgetOwners();
        RefreshHighlightedViews();
        StatusText.Text = $"Opening {channel}…";
        await ShowSplashStep("Twitch history");
        var harvesting = false;
        if (refill)
        {
            harvesting = true;
            _splashHarvest.Clear();
            _twitchHarvest = true;
            _twitchScrapeClosed = false;
            _harvestIrcPending = _showIrc && IrcExtension.Installed;
            RevealTwitchForHarvest();
        }
        var history = ArmWebHistory();
        var count = 0;
        try
        {
            TwitchView.Source = new Uri($"https://www.twitch.tv/popout/{channel}/chat");
            ShowTwitchTitle(channel);
            count = await history;
        }
        finally
        {
            if (harvesting)
            {
                _twitchHarvest = false;
                _twitchScrapeClosed = true;
                RestoreTwitchAfterHarvest();
            }
        }
        StatusText.Text = count == 0
            ? $"Watching {channel}."
            : $"Web chat loaded {count} lines.";
        _twitchWebChatOpen = true;
        UpdateTwitchGoButton();
        if (!harvesting)
            return;
        _ = Dispatcher.BeginInvoke(() =>
        {
            ScrollListToEnd(ChatList);
            if (_duoTwitchChat)
                ScrollListToEnd(DuoTwitchList);
        }, DispatcherPriority.ApplicationIdle);
    }

    private void RevealTwitchForHarvest()
    {
        if (_floats.ContainsKey("twitch-chat"))
            return;
        // WebView2 paints over the splash. Park the page off-screen with a real size so the rows still lay out.
        PlaceChatPage(TwitchPage, TwitchView, false);
        TwitchView.Visibility = Visibility.Visible;
    }

    private void RestoreTwitchAfterHarvest()
    {
        if (_duoTwitchChat)
            ApplyDuoTwitchChat();
        ShowTab(_currentTab);
    }

    private TaskCompletionSource<int>? _webHistory;
    private int _webHistoryEpoch;
    private bool _twitchWebChatOpen;
    private bool _twitchHarvest;
    private bool _twitchScrapeClosed;
    private bool _harvestIrcPending;
    private readonly List<ChatMessage> _splashHarvest = new();

    private Task<int> ArmWebHistory()
    {
        var wait = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _webHistory = wait;
        var epoch = ++_webHistoryEpoch;
        _ = Task.Run(async () =>
        {
            await Task.Delay(12000);
            if (epoch == _webHistoryEpoch)
                wait.TrySetResult(0);
        });
        return wait.Task;
    }

    private void FinishWebHistory(int count)
    {
        _webHistory?.TrySetResult(count);
    }

    private string _titleWatch = "";
    private bool _streamLive;
    private bool _streamSeen;
    private string _titleChime = "";
    private DateTime _titleChimeAt;

    private void ShowTwitchTitle(string channel)
    {
        var saved = _forgetSession.TwitchTitle ?? "";
        TwitchStreamTitle.Text = saved;
        TwitchStreamTitle.ToolTip = saved.Length == 0 ? "The title of the live stream." : saved;
        if (!channel.Equals(_titleWatch, StringComparison.OrdinalIgnoreCase))
        {
            _titleWatch = channel;
            _streamLive = false;
            _streamSeen = false;
        }

        if (!_titleTimer.IsEnabled)
        {
            _titleTimer.Tick += (_, _) => _ = RefreshTwitchTitleAsync();
            _titleTimer.Start();
        }

        _ = RefreshTwitchTitleAsync();
    }

    private async Task RefreshTwitchTitleAsync()
    {
        var channel = _titleWatch;
        if (channel.Length == 0)
            return;
        string state;
        string title;
        try
        {
            (state, title) = await Task.Run(() => LookupTwitchTitle(channel));
        }
        catch
        {
            NoteTitleMiss();
            return;
        }

        if (!channel.Equals(_titleWatch, StringComparison.OrdinalIgnoreCase))
            return;
        if (state == "error")
        {
            NoteTitleMiss();
            return;
        }
        if (state == "missing")
        {
            TwitchStreamTitle.Text = "No such channel.";
            TwitchStreamTitle.ToolTip = "No such channel.";
            _titleMisses = 0;
            ReleaseForgetRollWait();
            return;
        }

        if (state == "offline")
        {
            var wasLive = _streamLive;
            _streamLive = false;
            _streamSeen = true;
            if ((_forgetSession.TwitchTitle ?? "").Length == 0)
            {
                TwitchStreamTitle.Text = "Offline.";
                TwitchStreamTitle.ToolTip = "Offline.";
            }

            if (wasLive && _historyReady)
                ArmStreamEnd();
            _titleMisses = 0;
            ReleaseForgetRollWait();
            return;
        }

        _titleMisses = 0;
        var cameLive = _streamSeen && !_streamLive;
        _streamLive = true;
        _streamSeen = true;
        _forgetRollPending = false;
        CancelSessionEnd();
        PublishStreamTitle(title, cameLive);
    }

    private static (string State, string Title) LookupTwitchTitle(string channel)
    {
        try
        {
            var body = "{\"query\":\"query($l:String!){user(login:$l){stream{title}}}\",\"variables\":{\"l\":"
                + JsonSerializer.Serialize(channel) + "}}";
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql");
            request.Headers.TryAddWithoutValidation("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko");
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = new HttpClient { Timeout = TimeSpan.FromSeconds(8) }.Send(request);
            using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            if (!doc.RootElement.TryGetProperty("data", out var data)
                || !data.TryGetProperty("user", out var user))
                return ("error", "");
            if (user.ValueKind == JsonValueKind.Null)
                return ("missing", "");
            if (user.ValueKind == JsonValueKind.Object
                && user.TryGetProperty("stream", out var stream)
                && stream.ValueKind == JsonValueKind.Object
                && stream.TryGetProperty("title", out var found))
                return ("live", (found.GetString() ?? "").Trim());
            return ("offline", "");
        }
        catch
        {
            return ("error", "");
        }
    }

    private static string? StreamElementsTitle(string text)
    {
        const string marker = "changed the title to \"";
        var at = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return null;
        var start = at + marker.Length;
        var end = text.LastIndexOf('"');
        if (end <= start)
            return null;
        var title = text[start..end].Trim();
        return title.Length == 0 ? null : title;
    }

    private void CatchUpStreamTitle()
    {
        var latest = "";
        foreach (var day in new[] { DateTime.Today.AddDays(-1), DateTime.Today })
        {
            foreach (var msg in ChatLog.Load(day.ToString("yyyy-MM-dd")))
            {
                if (!msg.IsStreamElements)
                    continue;
                var title = StreamElementsTitle(msg.Text ?? "");
                if (title != null)
                    latest = title;
            }
        }

        if (latest.Length == 0 || latest == _forgetSession.TwitchTitle)
            return;
        _forgetSession.TwitchTitle = latest;
        SaveForgetSession();
    }

    private void NoteStreamTitle(ChatMessage msg)
    {
        if (!msg.IsStreamElements)
            return;
        var title = StreamElementsTitle(msg.Text ?? "");
        if (title == null || title == _forgetSession.TwitchTitle)
            return;
        ApplyTwitchTitle(title);
    }

    private void NoteBrowserTwitchTitle(string source, string documentTitle)
    {
        if (!TwitchChannelHome(source, out var channel))
            return;
        var open = ChannelBox == null ? "" : ChannelBox.Text.Trim();
        if (open.Length == 0 || !open.Equals(channel, StringComparison.OrdinalIgnoreCase))
            return;
        var title = TwitchDocumentTitle(documentTitle, channel);
        if (title == null)
            return;
        ApplyTwitchTitle(title);
    }

    private void ApplyTwitchTitle(string title) => PublishStreamTitle(title, cameLive: false);

    private void PublishStreamTitle(string title, bool cameLive)
    {
        if (title.Length == 0)
            return;
        var previous = _forgetSession.TwitchTitle ?? "";
        var changed = previous.Length > 0 && !previous.Equals(title, StringComparison.Ordinal);
        if (!previous.Equals(title, StringComparison.Ordinal))
        {
            _forgetSession.TwitchTitle = title;
            SaveForgetSessionSoon();
        }

        TwitchStreamTitle.Text = title;
        TwitchStreamTitle.ToolTip = title;
        if (cameLive)
            ChimeStreamTitle("Live: " + title);
        else if (changed)
            ChimeStreamTitle("Stream title: " + title);
    }

    private void ChimeStreamTitle(string status)
    {
        StatusText.Text = status;
        if (status.Equals(_titleChime, StringComparison.Ordinal)
            && DateTime.Now - _titleChimeAt < TimeSpan.FromSeconds(20))
            return;
        _titleChime = status;
        _titleChimeAt = DateTime.Now;
        if (_streamTitleSounds)
            Highlights.PlayChord(new[] { "So", "High Do" });
    }

    private static bool TwitchChannelHome(string source, out string channel)
    {
        channel = "";
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
            return false;
        if (!uri.Host.EndsWith("twitch.tv", StringComparison.OrdinalIgnoreCase))
            return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 1 || TwitchSitePages.Contains(parts[0]))
            return false;
        channel = parts[0];
        return true;
    }

    private static readonly HashSet<string> TwitchSitePages = new(StringComparer.OrdinalIgnoreCase)
    {
        "directory", "search", "settings", "subscriptions", "inventory", "wallet", "downloads",
        "turbo", "jobs", "messages", "friends", "dashboard", "drops", "videos", "clips", "login", "signup"
    };

    private static string? TwitchDocumentTitle(string documentTitle, string channel)
    {
        var title = (documentTitle ?? "").Trim();
        const string suffix = " - Twitch";
        if (!title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return null;
        var body = title[..^suffix.Length].Trim();
        if (body.Length == 0 || body.Equals(channel, StringComparison.OrdinalIgnoreCase))
            return null;
        return body;
    }

    private async Task OpenYouTubeAsync(string raw)
    {
        var videoId = LiveVideoId(raw);
        if (videoId == null)
        {
            StatusText.Text = "Paste the live video link, then click Go. That opens the chat.";
            return;
        }

        LiveYouTubeBox.Text = raw.Trim();
        _youTubeVideoId = videoId;
        ShowYouTubeTitle(videoId);
        BeginYouTubePeek(raw.Trim());
        if (YouTubeWebWanted())
            await OpenYouTubePopoutAsync(videoId);
        else
            StatusText.Text = "YouTube chat is listening.";
    }

    private void BeginYouTubePeek(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            return;
        _youTubeLive?.Stop();
        var live = new YouTubeLive();
        _youTubeLive = live;
        live.Start(
            target,
            YouTubeCookieHeader,
            msg => Dispatcher.BeginInvoke(() => QueueLive(msg)),
            text => Dispatcher.BeginInvoke(() =>
            {
                if (!_appClosing)
                    StatusText.Text = text;
            }),
            id => Dispatcher.BeginInvoke(() => RememberYouTubeVideo(id)));
    }

    private void RememberYouTubeVideo(string videoId)
    {
        var changed = !string.Equals(_youTubeVideoId, videoId, StringComparison.Ordinal);
        _youTubeVideoId = videoId;
        if (changed || LiveVideoId(LiveYouTubeBox.Text) == null)
            LiveYouTubeBox.Text = "https://www.youtube.com/watch?v=" + videoId;
        if (changed)
            ShowYouTubeTitle(videoId);
        if (YouTubeWebWanted())
            _ = OpenYouTubePopoutAsync(videoId);
    }

    private string? CurrentYouTubeVideoId()
    {
        return _youTubeVideoId.Length == 11 ? _youTubeVideoId : LiveVideoId(LiveYouTubeBox.Text);
    }

    private bool YouTubeWebWanted()
    {
        return !_duoYouTubeChat
            && (_currentTab == "youtube-chat" || _floats.ContainsKey("youtube-chat"));
    }

    private async Task OpenYouTubePopoutAsync(string? videoId)
    {
        if (string.IsNullOrEmpty(videoId))
            return;
        await EnsureViewAsync(YouTubeView);
        var core = YouTubeView.CoreWebView2;
        if (core == null)
            return;
        var source = core.Source ?? "";
        if (source.Contains("live_chat", StringComparison.OrdinalIgnoreCase)
            && source.Contains(videoId, StringComparison.Ordinal))
            return;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNav(object? sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            core.NavigationCompleted -= OnNav;
            done.TrySetResult(args.IsSuccess);
        }

        core.NavigationCompleted += OnNav;
        YouTubeView.Source = new Uri("https://www.youtube.com/live_chat?is_popout=1&v=" + Uri.EscapeDataString(videoId));
        await Task.WhenAny(done.Task, Task.Delay(15000));
        core.NavigationCompleted -= OnNav;
    }

    private async Task<string> YouTubeCookieHeader(CancellationToken cancel)
    {
        return await Dispatcher.InvokeAsync(async () =>
        {
            cancel.ThrowIfCancellationRequested();
            await EnsureViewAsync(YouTubeView);
            var core = YouTubeView.CoreWebView2;
            if (core == null)
                return "";
            var list = await core.CookieManager.GetCookiesAsync("https://www.youtube.com");
            return string.Join("; ", list.Select(cookie => cookie.Name + "=" + cookie.Value));
        }).Task.Unwrap();
    }

    private void ShowYouTubeTitle(string videoId)
    {
        var asked = videoId;
        YouTubeStreamTitle.Text = "";
        YouTubeStreamTitle.ToolTip = "The title of the live video.";
        _ = Task.Run(() =>
        {
            var title = "";
            try
            {
                var url = "https://www.youtube.com/oembed?format=json&url="
                    + Uri.EscapeDataString($"https://www.youtube.com/watch?v={videoId}");
                var response = new HttpClient { Timeout = TimeSpan.FromSeconds(8) }.GetStringAsync(url).GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(response);
                if (doc.RootElement.TryGetProperty("title", out var found))
                    title = found.GetString() ?? "";
            }
            catch
            {
                title = "";
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (!string.Equals(LiveVideoId(LiveYouTubeBox.Text), asked, StringComparison.OrdinalIgnoreCase))
                    return;
                YouTubeStreamTitle.Text = title;
                YouTubeStreamTitle.ToolTip = title.Length == 0 ? "The title of the live video." : title;
            });
        });
    }

    private int _emoteDownload;

    private async void DownloadEmotes_Click(object sender, RoutedEventArgs e)
    {
        if (Interlocked.Exchange(ref _emoteDownload, 1) == 1)
            return;
        DownloadEmotes.IsEnabled = false;
        var channel = IrcName(DefaultName(TwitchChannels));
        try
        {
            if (channel.Length == 0)
            {
                StatusText.Text = "Check a Twitch channel, then download its emotes.";
                return;
            }

            StatusText.Text = "Looking up emotes for " + channel + "…";
            var pictures = await Task.Run(() => EmoteCatalog.Pictures(channel));
            if (pictures.Count == 0)
            {
                StatusText.Text = "No emote pictures found for " + channel + ".";
                return;
            }

            var result = await Task.Run(() => EmoteStore.Download(pictures, (done, total) =>
                Dispatcher.BeginInvoke(() => StatusText.Text = "Downloading emotes " + done + " of " + total + "…")));
            EmoteCatalog.Reload();
            await Task.Run(() =>
            {
                var thread = new Thread(EmoteCatalog.WarmFiles) { IsBackground = true, Name = "BluberryJam emote pictures" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                thread.Join();
            });
            _emotePaintKey = "";
            IrcComposer.InvalidateEmotePaint();
            PracticeComposer.InvalidateEmotePaint();
            TwitchEmotePicker.InvalidatePaint();
            DuoTwitchEmotePicker.InvalidatePaint();
            var note = "Saved " + result.Saved + " emote pictures for " + channel + ". " + result.Already + " were already here.";
            if (result.Missed > 0)
                note += " " + result.Missed + " could not be downloaded.";
            StatusText.Text = note;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Emote download stopped.";
        }
        finally
        {
            DownloadEmotes.IsEnabled = true;
            Interlocked.Exchange(ref _emoteDownload, 0);
        }
    }

    private void AddTwitch_Click(object sender, RoutedEventArgs e)
    {
        var channel = NormalizeChannel(TwitchEntry.Text);
        if (string.IsNullOrEmpty(channel))
        {
            StatusText.Text = "Enter a Twitch channel login.";
            return;
        }

        Remember(TwitchChannels, channel);
        TwitchEntry.Text = "";
        ChannelBox.Text = channel;
        EmoteCatalog.SetChannel(channel);
        PinForgetOwners();
        RefreshHighlightedViews();
        StatusText.Text = $"Saved Twitch channel {channel}.";
    }

    private void AddYouTube_Click(object sender, RoutedEventArgs e)
    {
        var page = YouTubeChannelPage(YouTubeEntry.Text);
        if (page.Length == 0)
        {
            StatusText.Text = "Enter a YouTube channel, such as @BluKitsune9. A live video link goes in Live YouTube Stream.";
            return;
        }

        Remember(YouTubeVideos, page);
        YouTubeEntry.Text = "";
        PinForgetOwners();
        RefreshHighlightedViews();
        StatusText.Text = "Saved the YouTube streaming channel.";
    }

    private async void OpenTwitchFavorite_Click(object sender, RoutedEventArgs e)
    {
        var raw = (TwitchList.SelectedItem as FavoriteItem)?.Name;
        if (string.IsNullOrWhiteSpace(raw))
            raw = TwitchEntry.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            StatusText.Text = "Choose a Twitch channel.";
            return;
        }

        ShowTab("twitch-chat");
        await OpenTwitchAsync(raw);
    }

    private async void OpenYouTubeFavorite_Click(object sender, RoutedEventArgs e)
    {
        var raw = (YouTubeList.SelectedItem as FavoriteItem)?.Name;
        if (string.IsNullOrWhiteSpace(raw))
            raw = YouTubeEntry.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            StatusText.Text = "Choose a YouTube channel.";
            return;
        }

        await OpenYouTubeChannelTabAsync(raw, show: true);
    }

    private void RemoveTwitch_Click(object sender, RoutedEventArgs e)
    {
        if (TwitchList.SelectedItem is not FavoriteItem channel)
        {
            StatusText.Text = "Choose a Twitch channel to remove.";
            return;
        }

        TwitchChannels.Remove(channel);
        SaveFavoriteLists();
        StatusText.Text = $"Removed Twitch channel {channel.Name}.";
    }

    private void RemoveYouTube_Click(object sender, RoutedEventArgs e)
    {
        if (YouTubeList.SelectedItem is not FavoriteItem video)
        {
            StatusText.Text = "Choose a YouTube channel to remove.";
            return;
        }

        YouTubeVideos.Remove(video);
        SaveFavoriteLists();
        PinForgetOwners();
        RefreshHighlightedViews();
        StatusText.Text = $"Removed the YouTube channel {video.Name}.";
    }

    private static string NormalizeChannel(string raw)
    {
        var value = raw.Trim().TrimStart('@');
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return value;

        if (!uri.Host.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase))
            return value;

        var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (seg.Length >= 2 && seg[0].Equals("popout", StringComparison.OrdinalIgnoreCase))
            return seg[1];
        if (seg.Length >= 1 && !seg[0].Equals("popout", StringComparison.OrdinalIgnoreCase))
            return seg[0];
        return value;
    }

    private static string? LiveVideoId(string raw)
    {
        var id = NormalizeVideoId(raw);
        if (id.Length == 11 && id.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'))
            return id;
        return null;
    }

    private static string YouTubeChannelPage(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0)
            return "";
        if (!value.Contains("://", StringComparison.Ordinal) && !value.Contains('.', StringComparison.Ordinal))
        {
            var handle = value.TrimStart('@');
            return handle.Length == 0 || handle.Any(ch => char.IsWhiteSpace(ch) || ch == '/')
                ? ""
                : "https://www.youtube.com/@" + handle + "/streams";
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return "";
        if (!uri.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase))
            return "";
        if (!string.IsNullOrEmpty(QueryValue(uri.Query, "v")))
            return "";

        var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (seg.Length == 0)
            return "";
        if (seg[0] is "watch" or "live" or "shorts" or "embed" or "playlist" or "clip")
            return "";

        string root;
        if (seg[0].StartsWith('@'))
            root = seg[0];
        else if (seg.Length >= 2 && seg[0] is "channel" or "c" or "user")
            root = seg[0] + "/" + seg[1];
        else
            return "";
        return "https://www.youtube.com/" + root + "/streams";
    }

    private static string NormalizeVideoId(string raw)
    {
        var value = raw.Trim();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return value;

        var videoId = QueryValue(uri.Query, "v");
        if (!string.IsNullOrEmpty(videoId))
            return videoId;

        var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase) && seg.Length >= 1)
            return seg[0];
        if (seg.Length >= 2 && (seg[0].Equals("live", StringComparison.OrdinalIgnoreCase)
                                || seg[0].Equals("shorts", StringComparison.OrdinalIgnoreCase)
                                || seg[0].Equals("embed", StringComparison.OrdinalIgnoreCase)))
            return seg[1];
        return value;
    }

    private static string? QueryValue(string query, string key)
    {
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0].Equals(key, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(pair[1]);
        }
        return null;
    }

    private async void WebViewNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (sender is not CoreWebView2 core)
            return;

        var label = YouTubeView.CoreWebView2 != null && core == YouTubeView.CoreWebView2
            ? "YouTube"
            : "Twitch";

            if (!args.IsSuccess)
            {
                if (label == "Twitch")
                    FinishWebHistory(0);
                var reason = args.WebErrorStatus.ToString();
            if (args.HttpStatusCode > 0)
                reason += $", HTTP {args.HttpStatusCode}";
            Logger.Log($"Navigation failed for {label}: {reason}");
            if (args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                StatusText.Text = $"{label} page failed to load.";
            return;
        }

        // Live Twitch chat is EventSub. This injection is the one splash refill.
        if (label == "Twitch" && !_twitchHarvest)
            return;

        try
        {
            var scriptPath = Path.Combine(AppContext.BaseDirectory, "scraper.js");
            if (!File.Exists(scriptPath))
            {
                Logger.Log($"Scraper missing: {scriptPath}");
                StatusText.Text = "scraper.js was not found next to BluberryJam.exe";
                if (label == "Twitch")
                    FinishWebHistory(0);
                return;
            }

            string script = await File.ReadAllTextAsync(scriptPath);
            await core.ExecuteScriptAsync(script);
            StatusText.Text = label == "Twitch"
                ? "Reading the Twitch page…"
                : $"Watching {label} chat…";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Scraper failed. See Desktop\\BluberryJam-error.log";
            if (label == "Twitch")
                FinishWebHistory(0);
        }
    }

    private void OnUi(Action action)
    {
        if (Dispatcher.CheckAccess())
            action();
        else
            Dispatcher.BeginInvoke(action);
    }

    private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var json = e.TryGetWebMessageAsString();
            if (json.Contains("\"Kind\":\"web-history\"", StringComparison.Ordinal))
            {
                var count = 0;
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("Count", out var number))
                        count = number.GetInt32();
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                }

                OnUi(() => FinishWebHistory(count));
                return;
            }
            if (_twitchScrapeClosed && json.Contains("\"Platform\":\"twitch\"", StringComparison.Ordinal))
                return;
            if (json.Contains("\"Kind\":\"system\"", StringComparison.Ordinal))
            {
                var notice = JsonSerializer.Deserialize<SystemNotice>(json);
                if (notice == null || string.IsNullOrWhiteSpace(notice.Text))
                    return;
                OnUi(() => AcceptSystem(notice));
                return;
            }
            if (json.Contains("\"Kind\":\"support\"", StringComparison.Ordinal))
            {
                var alert = JsonSerializer.Deserialize<SupportAlert>(json);
                if (alert != null && !string.IsNullOrWhiteSpace(alert.User))
                    OnUi(() => NoteSupport(alert.User));
                return;
            }
            var msg = JsonSerializer.Deserialize<ChatMessage>(json);
            if (msg == null) return;
            if (json.Contains("\"Kind\":\"streamelements\"", StringComparison.Ordinal))
                msg.ChannelRole = "streamelements";

            OnUi(() => QueueLive(msg));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private void AcceptSystem(SystemNotice notice)
    {
        if (notice.Support && !string.IsNullOrWhiteSpace(notice.User))
            NoteSupport(notice.User);
        var msg = new ChatMessage
        {
            Platform = "twitch",
            User = "System",
            Text = notice.Text.Trim(),
            Time = notice.Time ?? "",
            ChannelRole = "system"
        };
        if (!_historyReady)
        {
            _pendingLive.Add(msg);
            return;
        }

        QueueLive(msg);
    }

    private void QueueLive(ChatMessage msg)
    {
        if (!_historyReady)
        {
            _pendingLive.Add(msg);
            return;
        }

        if (_twitchHarvest && msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
            _splashHarvest.Add(msg);
        _liveQueue.Add(msg);
        if (_liveQueued)
            return;
        _liveQueued = true;
        Dispatcher.BeginInvoke(FlushLive, DispatcherPriority.Background);
    }

    private const int LiveBatchSize = 40;

    private void FlushLive()
    {
        _liveQueued = false;
        if (_liveQueue.Count == 0)
            return;

        // One layout pass. A flood continues on the next background turn.
        var take = Math.Min(_liveQueue.Count, LiveBatchSize);
        var lines = new ChatMessage[take];
        _liveQueue.CopyTo(0, lines, 0, take);
        _liveQueue.RemoveRange(0, take);
        if (_liveQueue.Count > 0 && !_liveQueued)
        {
            _liveQueued = true;
            Dispatcher.BeginInvoke(FlushLive, DispatcherPriority.Background);
        }
        var chatScroll = ListScroll(ChatList);
        var chatOffset = chatScroll?.VerticalOffset ?? 0;
        var youtubeBound = ReferenceEquals(DuoYouTubeList.ItemsSource, _youTubePool);
        var eventBound = !_showIrc && ReferenceEquals(DuoTwitchList.ItemsSource, _eventTwitchPool);
        var followEvent = eventBound && IsNearBottom(DuoTwitchList);
        var youtubeScroll = youtubeBound ? ListScroll(DuoYouTubeList) : null;
        var youtubeOffset = youtubeScroll?.VerticalOffset ?? 0;
        _liveBatch = true;
        _poolQuiet = true;
        _batchFollowLog = IsNearBottom(ChatList);
        _batchFollowUser = UserPanel.Visibility == Visibility.Visible && IsNearBottom(UserList);
        _batchFollowHighlights = IsNearBottom(HighlightFeedList);
        _batchShowLatest = false;
        _batchYouTube = _duoYouTubeChat && IsNearBottom(DuoYouTubeList);
        _batchYouTubeLines = 0;
        try
        {
            foreach (var line in lines)
                AcceptLive(line);
        }
        finally
        {
            _liveBatch = false;
            _poolQuiet = false;
        }

        RebuildPools();
        if (eventBound && followEvent)
        {
            ScrollListToEnd(DuoTwitchList);
        }
        if (_batchFollowUser)
            ScrollListToEnd(UserList);
        if (_currentTab == "all")
        {
            if (_batchFollowLog)
            {
                ScrollListToEnd(ChatList);
            }
            else
            {
                chatScroll?.ScrollToVerticalOffset(chatOffset);
                if (_batchShowLatest)
                    LatestButton.Visibility = Visibility.Visible;
            }
        }
        if (_batchYouTube)
        {
            _duoYouTubeWaiting = 0;
            ScrollListToEnd(DuoYouTubeList);
            DuoYouTubeLatest.Content = "Latest";
            DuoYouTubeLatest.Visibility = Visibility.Collapsed;
        }
        else if (_batchYouTubeLines > 0)
        {
            youtubeScroll?.ScrollToVerticalOffset(youtubeOffset);
            _duoYouTubeWaiting += _batchYouTubeLines;
            DuoYouTubeLatest.Content = $"Latest ({_duoYouTubeWaiting})";
            DuoYouTubeLatest.Visibility = Visibility.Visible;
        }
        if (_batchFollowHighlights && _currentTab == "highlights" && _highlightFeed != "gifts" && _highlightFeed != "timers")
            ScrollListToEnd(HighlightFeedList);
        UpdateResetButton();
        StatusText.Text = _picked != null
            ? $"{Messages.Count} messages, {_held.Count} waiting"
            : $"{Messages.Count} messages";
        FlushBooks();
        NoteScratchStats();
    }

    private static void FlushBooks()
    {
        ChatterNotes.Flush(false);
        LinkBook.Flush(false);
    }

    private void AcceptLive(ChatMessage msg)
    {
        if (ChatLog.Skip(msg) || BlankLine(msg))
            return;
        if (string.IsNullOrEmpty(msg.ChannelRole) && msg.IsStreamElements)
            msg.ChannelRole = "streamelements";
        LogStamp.Apply(msg, ref _stampCursor);
        ReadBits(msg);
        if (msg.NoticeType == "cheer" && SeenCheer(msg))
            return;
        if (msg.Bits > 0 && msg.NoticeType != "cheer")
            AbsorbCheerTwin(msg);
        ApplyLook(msg);
        StampWordCount(msg);
        if (!_loggedKeys.Add(MessageKey(msg)))
            return;

        RememberTodayLog(msg);
        NotePerson(ChatterNotes.Remember(msg));
        foreach (var link in LinkBook.Note(msg))
            NoteLink(link);

        var followLog = _liveBatch ? _batchFollowLog : IsNearBottom(ChatList);
        var followUser = _liveBatch ? _batchFollowUser : UserPanel.Visibility == Visibility.Visible && IsNearBottom(UserList);
        ForgetWindowTick();
        if (_saveDailyLogs)
            ChatLog.Enqueue(msg);
        var holding = _picked != null;
        if (holding)
            _held.Add(msg);
        else
        {
            Messages.Add(msg);
            if (_duoYouTubeChat
                && msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase)
                && (_currentTab == "youtube-chat" || _floats.ContainsKey("youtube-chat")))
            {
                if (_liveBatch)
                {
                    if (!_batchYouTube)
                        _batchYouTubeLines++;
                }
                else
                    FollowDuoYouTube();
            }
        }
        NoteStreamSignal(msg);
        if (_forgetMeNot && _historyReady)
            NoteForgetLive(msg);
        NoteLiveHighlights(msg);
        NoteStreamTitle(msg);
        if (UserPanel.Visibility == Visibility.Visible
            && msg.User.Equals(_userPanelName, StringComparison.OrdinalIgnoreCase)
            && InSetTime(msg))
        {
            UserLines.Add(msg);
            if (followUser && !_liveBatch)
                ScrollListToEnd(UserList);
        }
        if (_liveBatch)
        {
            if (holding)
                UpdateLatestText();
            else if (_currentTab == "all" && !followLog)
                _batchShowLatest = true;
            return;
        }

        NoteScratchStats();

        if (holding)
        {
            UpdateLatestText();
            StatusText.Text = $"{Messages.Count} messages, {_held.Count} waiting";
            return;
        }

        if (_currentTab == "all")
        {
            if (followLog)
            {
                ScrollListToEnd(ChatList);
            }
            else
                LatestButton.Visibility = Visibility.Visible;
        }
        UpdateResetButton();
        StatusText.Text = $"{Messages.Count} messages";
    }

    private readonly Dictionary<Color, SolidColorBrush> _frozenBrushes = new();
    private readonly object _brushGate = new();
    // Snapshots taken on the UI thread so today's log can build pieces off the dispatcher.
    private bool _lookOffUi;
    private string _lookMe = "";
    private List<string> _lookAlso = new();
    private string _lookChannel = "";
    private List<HighlightRule>? _lookRules;
    private List<ChatMessage>? _nameLookback;
    private List<(ChatPiece Piece, string Emoji)>? _emojiAfterLook;

    private bool LookOffDispatcher => _lookOffUi && !Dispatcher.CheckAccess();

    private SolidColorBrush Freeze(Color color)
    {
        lock (_brushGate)
        {
            if (_frozenBrushes.TryGetValue(color, out var brush))
                return brush;
            brush = new SolidColorBrush(color);
            if (brush.CanFreeze)
                brush.Freeze();
            _frozenBrushes[color] = brush;
            return brush;
        }
    }

    private void ApplyLook(ChatMessage msg)
    {
        ReadBits(msg);
        PaintMessageChrome(msg);
        FinishMessageLook(msg);
        RememberOwnReply(msg, restyle: _speechHold == 0);
    }

    private void PaintMessageChrome(ChatMessage msg)
    {
        if (msg.ChannelRole == "plain")
        {
            msg.Icon = "";
            msg.Background = Brushes.Transparent;
            msg.Accent = Brushes.Transparent;
            msg.NickOutline = false;
            msg.NickEdge = Brushes.Transparent;
            msg.ForgetCue = "";
            msg.RowGap = new Thickness(6, 2, 6, 2);
            msg.NotifyRowChrome();
            return;
        }

        msg.Icon = msg.Platform == "twitch"
            ? "pack://application:,,,/twitchIcon.png"
            : msg.Platform == "youtube"
            ? "pack://application:,,,/youtubeIcon.png"
            : "";

        if (msg.FromIrc)
        {
            msg.RowGap = new Thickness(6, IrcComposer.LineSpace, 6, IrcComposer.LineSpace);
            var notice = msg.ChannelRole == "irc-notice";
            if (msg.IrcMine)
                msg.Background = Freeze(Color.FromArgb(0x33, 0x91, 0x46, 0xFF));
            else if (msg.IrcMention)
                msg.Background = Freeze(Color.FromArgb(0x44, 0xC9, 0xA2, 0x27));
            else
                msg.Background = notice
                    ? Freeze(Color.FromArgb(0x33, 0x91, 0x46, 0xFF))
                    : Brushes.Transparent;
            msg.Accent = notice ? Brushes.MediumPurple : Brushes.Transparent;
        }
        else if (msg.IsSystemNotice || msg.IsStreamElements)
        {
            msg.Background = Freeze(Color.FromRgb(0x13, 0x24, 0x28));
            msg.Accent = Freeze(Highlights.Fill("Aquamarine"));
        }
        else
        {
            msg.Background = msg.Platform == "twitch"
                ? Freeze(Color.FromArgb(0x22, 0x91, 0x46, 0xFF))
                : Freeze(Color.FromRgb(0x1A, 0x1A, 0x1A));
            msg.Accent = msg.Platform == "twitch"
                ? Brushes.MediumPurple
                : Brushes.Red;
        }

        if (!msg.IsSystemNotice && !msg.IsStreamElements && ForgetMeNotBoard.IsBot(msg.User ?? ""))
            msg.Accent = Freeze(Highlights.Fill("Aquamarine"));

        var cue = ForgetSpeechCue(msg);
        msg.ForgetCue = cue;
        if (msg.FromIrc && cue == ForgetPerson.Pink)
            msg.Background = ForgetCueBrush.PinkRow;
        msg.NickOutline = false;
        msg.NickEdge = Brushes.Transparent;
        if (UseNickOutline(msg))
        {
            var onLight = !msg.IsChannelButton && Themes.LightChrome(_theme) && msg.Platform == "twitch";
            if (TryNickColor(msg, onLight, out var nick))
            {
                var brushes = NickBrushes(nick);
                msg.NickEdge = brushes.Ink;
                msg.NickOutline = true;
                if (cue == ForgetPerson.Green)
                    msg.Background = ForgetCueBrush.GreenRow;
                else if (_nickTint && !(msg.FromIrc && cue == ForgetPerson.Pink))
                    msg.Background = brushes.Tint;
            }
        }
        msg.NotifyRowChrome();
    }

    private List<ChatPiece> BuildPieces(ChatMessage msg)
    {
        var pieces = new List<ChatPiece>();
        if (msg.ChannelRole == "plain")
        {
            var plainInk = Freeze(Themes.LightChrome(_theme)
                ? Color.FromRgb(0x1A, 0x1A, 0x1A)
                : Color.FromRgb(0xEF, 0xEF, 0xF1));
            pieces.Add(ChatPiece.Words(msg.Text ?? "", MessageFontSize, FontWeights.Normal, plainInk));
            return pieces;
        }

        var onLight = !msg.IsChannelButton && Themes.LightChrome(_theme) && msg.Platform == "twitch";
        var textBrush = Freeze(msg.IsStreamElements
            ? Color.FromRgb(0xF7, 0xF7, 0xFF)
            : msg.IsSystemNotice
                ? Color.FromRgb(0xEF, 0xEF, 0xF1)
                : onLight
                    ? Color.FromRgb(0x1A, 0x1A, 0x1A)
                    : Color.FromRgb(0xEF, 0xEF, 0xF1));
        var timeBrush = Freeze(msg.IsChannelButton
            ? Color.FromRgb(0xC4, 0xB6, 0xDC)
            : onLight
                ? Color.FromRgb(0x4A, 0x4A, 0x4A)
                : Color.FromRgb(0xAA, 0xAA, 0xAA));
        var subBrush = Freeze(onLight
            ? Color.FromRgb(0x6E, 0x32, 0xC9)
            : Color.FromRgb(0xBF, 0x94, 0xFF));

        var shadowInk = TextShadowInk();
        var font = msg.FromIrc ? IrcRowFont : MessageFontSize;
        var timeSize = msg.FromIrc ? Math.Max(9 * ReadabilityFactor, font - 2 * ReadabilityFactor) : MessageTimeSize;
        double RowImage(double sizeAt14) => Math.Round(sizeAt14 * font / 14.0, 1);

        if (msg.ChannelRole is "irc-join" or "irc-part")
            textBrush = timeBrush;

        var showTime = !string.IsNullOrEmpty(msg.Time) && (msg.FromIrc ? IrcComposer.ShowTimestamps : _duoShowTime || msg.IsSystemNotice || msg.Bits > 0);
        if (showTime && !string.IsNullOrEmpty(msg.Icon))
        {
            var plat = string.Equals(msg.Platform, "youtube", StringComparison.OrdinalIgnoreCase) ? "YouTube" : "Twitch";
            pieces.Add(ChatPiece.Image(msg.Icon, RowImage(16), plat));
        }
        if (BerryChatter(msg))
            pieces.Add(BerryPiece(msg, RowImage(16)));
        if (showTime)
        {
            var clock = ChatPiece.Words(LogStamp.RowClock(msg.Time), timeSize, FontWeights.Normal, timeBrush);
            clock.Tip = LogStamp.RowWhen(msg.Time);
            pieces.Add(clock);
        }

        var badgeCount = 0;
        var classic = msg.FromIrc && IrcComposer.ClassicMarks;
        var showBadges = !classic && (msg.FromIrc || _duoShowBadges);
        if (showBadges && msg.Badges != null)
        {
            foreach (var badge in msg.Badges)
            {
                if (string.IsNullOrEmpty(badge.Src)) continue;
                pieces.Add(ChatPiece.Image(EmoteStore.Resolve(badge.Src, badge.Alt), RowImage(18), badge.Alt));
                badgeCount++;
            }
        }

        // Badges off: do not borrow nick-list pictures. Badges on and this line has none: one user, not the whole room.
        if (showBadges && badgeCount == 0 && _irc != null && !string.IsNullOrEmpty(msg.User))
        {
            try
            {
                if (_irc.TryNickPictures(msg.User, out var pics))
                {
                    foreach (var pic in pics)
                    {
                        if (string.IsNullOrEmpty(pic.Url)) continue;
                        pieces.Add(ChatPiece.Image(pic.Url, RowImage(18), "badge"));
                        badgeCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
        }

        if (badgeCount == 0 && !string.IsNullOrEmpty(msg.SubYears))
            pieces.Add(ChatPiece.Words(msg.SubYears, timeSize, FontWeights.SemiBold, subBrush));

        if (!string.IsNullOrEmpty(msg.User))
        {
            var nameInk = textBrush;
            if ((msg.NickOutline || msg.NameColor.Length > 0) && TryNickColor(msg, onLight, out var nick))
                nameInk = NickBrushes(nick).Ink;

            var name = ChatPiece.Name(msg.User, nameInk, font);
            var shown = msg.User;
            if (classic && msg.IrcMarks.Length > 0)
                shown = msg.IrcMarks + msg.User;
            name.Text = msg.IsAction ? shown : shown + ":";
            if (msg.IsAction)
                textBrush = nameInk;

            var mine = string.Equals(msg.User, MeName(), StringComparison.OrdinalIgnoreCase);
            var saved = msg.IsChannelButton || mine ? null : Highlights.ColorForWhole(msg.User, ActiveHighlights());
            if (msg.IsSystemNotice || ForgetMeNotBoard.IsBot(msg.User ?? ""))
                saved = "Aquamarine";
            if (saved != null)
            {
                name.SavedHighlight = true;
                name.HighlightBrush = Freeze(Highlights.Fill(saved));
                name.Foreground = Freeze(Highlights.DarkLetters(saved) ? Colors.Black : Colors.White);
                RememberHighlightNote(saved);
            }

            name.Tip = NickTip(msg);
            if (classic && msg.IrcMarks.Length > 0)
                name.Tip = IrcMarkTip(msg.IrcMarks) + "\n\n" + name.Tip;
            Shade(name, shadowInk);
            pieces.Add(name);
        }

        var messageParts = VisibleParts(msg, out var replyLine);
        if (!string.IsNullOrEmpty(msg.ReplyUser))
        {
            var who = msg.ReplyUser.Trim().TrimStart('@');
            var style = msg.FromIrc ? IrcComposer.ReplyStyle : _duoReplyStyle;
            switch (style)
            {
                case 1:
                    replyLine = "Replying to @" + who;
                    break;
                case 2:
                    replyLine = "";
                    var arrow = ChatPiece.Words("→ ", timeSize, FontWeights.Normal, timeBrush);
                    Shade(arrow, shadowInk);
                    pieces.Add(arrow);
                    var parent = ChatPiece.Mention(who, timeBrush, timeSize);
                    parent.Tip = NickTip(msg);
                    Shade(parent, shadowInk);
                    pieces.Add(parent);
                    break;
            }
        }
        if (!string.IsNullOrEmpty(replyLine))
            AddTextPieces(pieces, replyLine, timeSize, FontWeights.Normal, timeBrush, false, shadowInk);

        if (messageParts.Count > 0)
        {
            foreach (var part in messageParts)
            {
                if (part.Type == "gif")
                {
                    var title = part.Content.Length > 0 ? part.Content : "GIF";
                    if (_showChatGifs && ChatGifs.Allowed(part.Src) && EmoteStore.TryFile(part.Src, out var file))
                        pieces.Add(ChatPiece.Image(file, RowImage(96), title));
                    else
                    {
                        if (_showChatGifs && ChatGifs.Allowed(part.Src))
                            EmoteStore.Ensure(part.Src, title);
                        AddTextPieces(pieces, title, font, FontWeights.Normal, textBrush, true, shadowInk);
                    }
                }
                else if (part.Type == "emote" && !string.IsNullOrEmpty(part.Src))
                    pieces.Add(ChatPiece.Image(EmoteStore.Resolve(part.Src, string.IsNullOrEmpty(part.Alt) ? part.Content : part.Alt), RowImage(28), part.Alt));
                else if (part.Type == "link" && !string.IsNullOrEmpty(part.Content))
                {
                    var link = ChatPiece.Link(part.Content, font, textBrush);
                    Shade(link, shadowInk);
                    pieces.Add(link);
                }
                else if (!string.IsNullOrEmpty(part.Content))
                {
                    if (msg.IsChannelButton)
                    {
                        var words = ChatPiece.Words(part.Content, font, FontWeights.Normal, textBrush);
                        Shade(words, shadowInk);
                        pieces.Add(words);
                    }
                    else
                        AddTextPieces(pieces, part.Content, font, FontWeights.Normal, textBrush, true, shadowInk);
                }
            }
        }
        else if (string.IsNullOrEmpty(replyLine) && !string.IsNullOrEmpty(msg.Text))
        {
            if (msg.TimerHome.Length > 0)
                AddTimerNoticePieces(pieces, msg.Text, font, textBrush, shadowInk);
            else if (msg.IsChannelButton)
            {
                var words = ChatPiece.Words(msg.Text, font, FontWeights.Normal, textBrush);
                Shade(words, shadowInk);
                pieces.Add(words);
            }
            else
                AddTextPieces(pieces, msg.Text, font, FontWeights.Normal, textBrush, true, shadowInk);
        }

        msg.TimeBrush = timeBrush;
        msg.TimeSize = timeSize;
        StyleSpeechPieces(msg, pieces);
        return pieces;
    }

    private void StyleSpeechPieces(ChatMessage msg, IList<ChatPiece> pieces)
    {
        var italic = SpeechItalic(msg);
        var under = SpeechUnderline(msg);
        msg.ReplyCue = under;
        var pastName = false;
        foreach (var piece in pieces)
        {
            if (!pastName)
            {
                if (piece.ShowName == Visibility.Visible)
                    pastName = true;
                continue;
            }

            if (piece.ShowText != Visibility.Visible && piece.ShowHighlight != Visibility.Visible && piece.ShowLink != Visibility.Visible)
                continue;
            piece.FontStyle = italic ? FontStyles.Italic : FontStyles.Normal;
            piece.Underline = under;
        }
    }

    private static bool SpeechItalic(ChatMessage msg)
    {
        return msg.ForgetCue is ForgetPerson.Green or ForgetPerson.Pink or ForgetPerson.Grey;
    }

    private bool SpeechUnderline(ChatMessage msg)
    {
        if (LookOffDispatcher || msg.CueDismissed || msg.IsChannelButton)
            return false;
        var name = (msg.User ?? "").Trim();
        if (name.Length == 0 || IsOwnSpeaker(msg))
            return false;
        if (!LogStamp.TryRead(msg.Time, out var at))
            return false;
        if (at < _windowStart)
            return false;
        var hello = MatchesRoomWord(msg, ForgetHelloWords?.Text);
        var bye = MatchesRoomWord(msg, ForgetGoodbyeWords?.Text);
        if (!hello && !bye)
            return false;
        var helloDone = !hello || at <= _ownHelloAt;
        var byeDone = !bye || at <= _ownGoodbyeAt;
        return !(helloDone && byeDone);
    }

    private void RestyleSpeech(ChatMessage msg)
    {
        if (msg.Pieces.Count == 0)
            return;
        StyleSpeechPieces(msg, msg.Pieces);
    }

    private static bool UseNickOutline(ChatMessage msg)
    {
        if (msg.IsChannelButton || msg.IsSystemNotice || msg.IsStreamElements)
            return false;
        if (msg.ChannelRole is "irc-join" or "irc-part" or "irc-notice")
            return false;
        var name = (msg.User ?? "").Trim();
        return name.Length > 0 && !ForgetMeNotBoard.IsBot(name);
    }

    private bool TryNickColor(ChatMessage msg, bool onLight, out Color color)
    {
        color = default;
        var raw = msg.NameColor ?? "";
        if (raw.Length == 0 || ChatterNotes.PageInk(raw))
        {
            raw = SeenNickColor(msg.User);
            if (raw.Length == 0)
                raw = ChatterNotes.KnownColor(msg.User);
            if (raw.Length == 0)
            {
                var login = string.IsNullOrWhiteSpace(msg.Login) ? msg.User : msg.Login;
                raw = DefaultIrcColor(login ?? "");
            }
            msg.NameColor = raw;
        }

        try
        {
            color = (Color)ColorConverter.ConvertFromString(raw);
            if (!msg.FromIrc || IrcComposer.ReadableColors)
                color = ReadableName(color, onLight);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            return false;
        }
    }

    private string SeenNickColor(string? user)
    {
        // While today's log is prepared before it is added, earlier lines in that batch stand in for Messages.
        if (_nameLookback != null && (!_lookOffUi || !Dispatcher.CheckAccess()))
        {
            var found = NickColorIn(_nameLookback, user);
            if (found.Length > 0)
                return found;
        }

        return NickColorIn(Messages, user);
    }

    private static string NickColorIn(IReadOnlyList<ChatMessage> rows, string? user)
    {
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var other = rows[i];
            if (other.NameColor.Length > 0 && !ChatterNotes.PageInk(other.NameColor)
                && string.Equals(other.User, user, StringComparison.OrdinalIgnoreCase))
                return other.NameColor;
        }

        return "";
    }

    private readonly Dictionary<string, (SolidColorBrush Ink, SolidColorBrush Tint)> _nickBrushes = new(StringComparer.OrdinalIgnoreCase);

    private (SolidColorBrush Ink, SolidColorBrush Tint) NickBrushes(Color color)
    {
        var key = color.ToString();
        lock (_brushGate)
        {
            if (_nickBrushes.TryGetValue(key, out var cached))
                return cached;
            var made = (Ink: Freeze(color), Tint: Freeze(Color.FromArgb(0x33, color.R, color.G, color.B)));
            _nickBrushes[key] = made;
            return made;
        }
    }

    // Per thread, so a background restore and a live line can build pieces at the same time.
    [ThreadStatic]
    private static List<string>? _liveNotes;

    private void FinishMessageLook(ChatMessage msg)
    {
        msg.LiveNotes.Clear();
        _liveNotes = msg.LiveNotes;
        msg.Pieces = BuildPieces(msg);
        _liveNotes = null;
        if (ReferenceEquals(msg, _messageSample))
            msg.SetListNumber(1);
    }

    private void RememberHighlightNote(string color)
    {
        var note = Highlights.NoteForColor(color);
        if (_liveNotes != null && Highlights.Frequency(note) > 0)
            _liveNotes.Add(note);
    }

    private SolidColorBrush TextShadowInk()
    {
        return Freeze(Themes.LightChrome(_theme)
            ? Color.FromRgb(0x40, 0x40, 0x40)
            : Colors.Black);
    }

    private void Shade(ChatPiece piece, Brush ink)
    {
        if (!_textShadow)
            return;
        piece.Shadow = true;
        piece.ShadowBrush = ink;
    }

    private void AddTimerNoticePieces(List<ChatPiece> pieces, string text, double font, Brush textBrush, Brush shadowInk)
    {
        var index = 0;
        if (TryReadEmoji(text, 0, out var emoji, out var next))
        {
            var picture = ChatPiece.Image("", Math.Round(22 * font / 14.0, 1), emoji);
            pieces.Add(picture);
            SupplyEmoji(picture, emoji);
            index = next;
            if (index < text.Length && text[index] == ' ')
                index++;
        }

        if (index < text.Length)
        {
            var words = ChatPiece.Words(text[index..], font, FontWeights.Normal, textBrush);
            Shade(words, shadowInk);
            pieces.Add(words);
        }
    }

    private void AddTextPieces(List<ChatPiece> pieces, string text, double size, FontWeight weight, Brush brush, bool shadow, Brush shadowInk)
    {
        shadow = shadow && _textShadow;
        var plain = new System.Text.StringBuilder();
        var index = 0;
        while (index < text.Length)
        {
            if (TryReadEmoji(text, index, out var emoji, out var next))
            {
                if (plain.Length > 0)
                {
                    AddHighlightedPieces(pieces, plain.ToString(), size, weight, brush, shadow, shadowInk);
                    plain.Clear();
                }

                var emojiPiece = ChatPiece.Image("", Math.Round(22 * size / 14.0, 1), emoji);
                pieces.Add(emojiPiece);
                SupplyEmoji(emojiPiece, emoji);
                index = next;
                continue;
            }

            plain.Append(text[index]);
            index++;
        }

        if (plain.Length > 0)
            AddHighlightedPieces(pieces, plain.ToString(), size, weight, brush, shadow, shadowInk);
    }

    private void AddHighlightedPieces(List<ChatPiece> pieces, string text, double size, FontWeight weight, Brush brush, bool shadow, Brush shadowInk)
    {
        text = Highlights.Compose(text);
        var matches = Highlights.Matches(text, ActiveHighlights());
        if (matches.Count > 0)
            matches.RemoveAll(match => OverlapsForeignMention(text, match.Start, match.Length));
        if (matches.Count == 0)
        {
            AddWrappedWords(pieces, text, size, weight, brush, false, null, shadow, shadowInk);
            return;
        }

        var cursor = 0;
        foreach (var match in matches)
        {
            if (match.Start > cursor)
                AddWrappedWords(pieces, text[cursor..match.Start], size, weight, brush, false, null, shadow, shadowInk);
            RememberHighlightNote(match.Color);
            AddWrappedWords(pieces, text.Substring(match.Start, match.Length), size,
                weight,
                Freeze(Highlights.DarkLetters(match.Color) ? Colors.Black : Colors.White),
                true,
                Freeze(Highlights.Fill(match.Color)),
                false,
                shadowInk);
            cursor = match.Start + match.Length;
        }

        if (cursor < text.Length)
            AddWrappedWords(pieces, text[cursor..], size, weight, brush, false, null, shadow, shadowInk);
    }

    private void AddWrappedWords(List<ChatPiece> pieces, string text, double size, FontWeight weight, Brush brush, bool highlight, Brush? fill, bool shadow, Brush shadowInk)
    {
        var index = 0;
        while (index < text.Length)
        {
            var start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]))
                index++;
            while (index < text.Length && char.IsWhiteSpace(text[index]))
                index++;
            if (index == start)
                break;
            AddWordToken(pieces, text[start..index], size, weight, brush, highlight, fill, shadow, shadowInk);
        }
    }

    private void AddWordToken(List<ChatPiece> pieces, string token, double size, FontWeight weight, Brush brush, bool highlight, Brush? fill, bool shadow, Brush shadowInk)
    {
        var cursor = 0;
        var plainFrom = 0;
        while (cursor < token.Length)
        {
            var at = token.IndexOf('@', cursor);
            if (at < 0)
                break;
            if (!MentionAt(token, at, out var end, out var nick) || IsOwnNick(nick))
            {
                cursor = at + 1;
                continue;
            }

            if (at > plainFrom)
                AddPlainWord(pieces, token[plainFrom..at], size, weight, brush, highlight, fill, shadow, shadowInk);
            var mention = ChatPiece.Mention(nick, brush, size);
            if (highlight && fill != null)
            {
                mention.SavedHighlight = true;
                mention.HighlightBrush = fill;
            }
            else
            {
                var color = Highlights.ColorForWhole(nick, ActiveHighlights());
                if (color != null)
                {
                    mention.SavedHighlight = true;
                    mention.HighlightBrush = Freeze(Highlights.Fill(color));
                    mention.Foreground = Freeze(Highlights.DarkLetters(color) ? Colors.Black : Colors.White);
                    RememberHighlightNote(color);
                }
            }

            if (shadow)
            {
                mention.Shadow = true;
                mention.ShadowBrush = shadowInk;
            }

            pieces.Add(mention);
            cursor = end;
            plainFrom = end;
        }

        if (plainFrom == 0)
            AddPlainWord(pieces, token, size, weight, brush, highlight, fill, shadow, shadowInk);
        else if (plainFrom < token.Length && !IsAllWhite(token, plainFrom))
            AddPlainWord(pieces, token[plainFrom..], size, weight, brush, highlight, fill, shadow, shadowInk);
    }

    private static void AddPlainWord(List<ChatPiece> pieces, string token, double size, FontWeight weight, Brush brush, bool highlight, Brush? fill, bool shadow, Brush shadowInk)
    {
        var piece = ChatPiece.Words(token, size, weight, brush);
        if (highlight && fill != null)
        {
            piece.SavedHighlight = true;
            piece.HighlightBrush = fill;
        }

        if (shadow)
        {
            piece.Shadow = true;
            piece.ShadowBrush = shadowInk;
        }

        pieces.Add(piece);
    }

    private static bool IsAllWhite(string text, int from)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
                return false;
        }

        return true;
    }

    private int _highlightRuleVersion;
    private int _cachedHighlightVersion = -1;
    private string _cachedHighlightExtra = "";
    private List<HighlightRule> _cachedHighlights = new();
    private int _categoryRuleVersion = -1;
    private string _categoryRuleExtra = "";
    private List<HighlightRule> _meCategoryRules = new();
    private List<HighlightRule> _wordCategoryRules = new();

    private void TouchHighlightRules()
    {
        _highlightRuleVersion++;
    }

    private List<HighlightRule> ActiveHighlights()
    {
        if (LookOffDispatcher && _lookRules != null)
            return _lookRules;

        var extra = MeName() + "\n" + (AlsoKnownBox?.Text ?? "");
        if (_cachedHighlightVersion == _highlightRuleVersion && extra == _cachedHighlightExtra)
            return _cachedHighlights;

        _cachedHighlightVersion = _highlightRuleVersion;
        _cachedHighlightExtra = extra;
        var rules = new List<HighlightRule>();
        foreach (var entry in _highlights)
        {
            if (!string.IsNullOrWhiteSpace(entry.Word))
                rules.Add(new HighlightRule(entry.Word.Trim(), Highlights.Canonical(entry.Color), Highlights.NoteForColor(entry.Color)));
        }

        var me = MeName();
        if (me.Length > 0 && !rules.Any(rule => rule.Word.Equals(me, StringComparison.OrdinalIgnoreCase)))
            rules.Add(new HighlightRule(me, "Light pink", Highlights.NoteForColor("Light pink")));
        foreach (var name in AlsoKnown())
        {
            if (!rules.Any(rule => rule.Word.Equals(name, StringComparison.OrdinalIgnoreCase)))
                rules.Add(new HighlightRule(name, "Light pink", Highlights.NoteForColor("Light pink")));
        }

        _cachedHighlights = rules;
        return rules;
    }

    private string HighlightChannelName()
    {
        if (LookOffDispatcher)
            return _lookChannel;

        var channel = ChannelBox == null ? "" : ChannelBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(channel))
            channel = DefaultName(TwitchChannels);
        return (channel ?? "").Trim();
    }

    private static string BareFounderNick(string? raw) => (raw ?? "").Trim().TrimStart('@', '#');

    private static bool SameFounder(string? left, string? right)
    {
        var a = BareFounderNick(left);
        var b = BareFounderNick(right);
        return a.Length > 0 && a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    private string TwitchFounderNick() => BareFounderNick(HighlightChannelName());

    private string YouTubeFounderNick() => YouTubeOwnerNick();

    private string FounderTabLabel()
    {
        var twitch = TwitchFounderNick();
        if (twitch.Length > 0)
            return twitch;
        var youtube = YouTubeFounderNick();
        return youtube.Length > 0 ? youtube : "Channel";
    }

    private string FounderFeedName()
    {
        var twitch = TwitchFounderNick();
        var youtube = YouTubeFounderNick();
        if (twitch.Length == 0)
            return youtube;
        if (youtube.Length == 0 || SameFounder(twitch, youtube))
            return twitch;
        return twitch + " and " + youtube;
    }

    private static bool AuthoredByFounder(ChatMessage msg, string founder) =>
        SameFounder(msg.Login, founder) || SameFounder(msg.User, founder);

    private IEnumerable<string> AlsoKnown()
    {
        if (LookOffDispatcher)
            return _lookAlso;

        return (AlsoKnownBox?.Text ?? "")
            .Split(new[] { ',', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(name => name.Trim().TrimStart('@'))
            .Where(name => name.Length > 0);
    }

    private void AlsoKnown_LostFocus(object sender, RoutedEventArgs e)
    {
        SyncOwnNicks();
        PinForgetOwners();
        SaveFavoriteLists();
    }

    private static string GreetingList(string? saved, string current, string previous)
    {
        var text = (saved ?? "").Trim();
        if (text.Length == 0 || SameWords(text, previous))
            return current;
        return text;
    }

    private static bool SameWords(string left, string right)
    {
        return Key(left) == Key(right);
        static string Key(string raw) => string.Join(",", raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part => part.ToLowerInvariant()));
    }

    private void WordCount_Changed(object sender, RoutedEventArgs e)
    {
        _showWordCount = WordCountToggle.IsChecked == true;
        ApplyWordCounts();
        SaveFavoriteLists();
    }

    private void StampWordCount(ChatMessage msg)
    {
        if (!_showWordCount || msg.IsChannelButton || string.IsNullOrWhiteSpace(msg.User))
        {
            msg.WordCount = 0;
            return;
        }
        if (msg.WordCount > 0)
            return;
        msg.WordCount = ChatMessage.ReadWords(msg).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private void ApplyWordCounts()
    {
        foreach (var msg in Messages)
            StampWordCount(msg);
    }

    private string MeName()
    {
        if (LookOffDispatcher)
            return _lookMe;
        return ForgetMeBox == null ? "" : ForgetMeBox.Text.Trim().TrimStart('@');
    }

    private bool IsMeNameWord(string? word)
    {
        var me = MeName();
        word = (word ?? "").Trim().TrimStart('@');
        return me.Length > 0 && word.Length >= 3 && me.StartsWith(word, StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureCategoryRules()
    {
        var extra = MeName();
        if (_categoryRuleVersion == _highlightRuleVersion && extra == _categoryRuleExtra)
            return;

        _categoryRuleVersion = _highlightRuleVersion;
        _categoryRuleExtra = extra;
        _meCategoryRules = _highlights
            .Where(entry => IsMeNameWord(entry.Word))
            .Select(entry => new HighlightRule(entry.Word.Trim(), Highlights.Canonical(entry.Color), Highlights.NoteForColor(entry.Color)))
            .ToList();
        _wordCategoryRules = _highlights
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Word) && !IsMeNameWord(entry.Word))
            .Select(entry => new HighlightRule(entry.Word.Trim(), Highlights.Canonical(entry.Color), Highlights.NoteForColor(entry.Color)))
            .ToList();
    }

    private bool MatchesMe(ChatMessage msg)
    {
        EnsureCategoryRules();
        var me = MeName();
        if (me.Length == 0)
            return false;
        if ((msg.User ?? "").Trim().Equals(me, StringComparison.OrdinalIgnoreCase))
            return false;
        if (MentionsName(msg, me) || AlsoKnown().Any(name => MentionsName(msg, name)))
            return true;
        return _meCategoryRules.Count > 0 && IsHighlightLine(msg, _meCategoryRules);
    }

    private bool MatchesHighlightWords(ChatMessage msg)
    {
        EnsureCategoryRules();
        return IsHighlightLine(msg, _wordCategoryRules);
    }

    private bool MatchesChannel(ChatMessage msg)
    {
        if (msg.IsSystemNotice || msg.IsStreamElements || msg.IsChannelButton)
            return false;
        if (msg.ChannelRole is "irc-join" or "irc-part" or "irc-notice" or "plain")
            return false;
        if ((msg.NoticeType ?? "").Length > 0 || (msg.TimerHome ?? "").Length > 0)
            return false;

        if (msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
            return AuthoredByFounder(msg, YouTubeFounderNick());
        if (msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
            return AuthoredByFounder(msg, TwitchFounderNick());
        return false;
    }


    private bool MatchesRoomWord(ChatMessage msg, string? words)
    {
        if (Directed(msg))
            return false;
        var list = (words ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => word.Length > 0)
            .ToArray();
        if (list.Length == 0)
            return false;
        var text = msg.Text ?? "";
        if (list.Any(word => Highlights.WholeWord(text, word)))
            return true;
        if (msg.Parts == null)
            return false;
        foreach (var part in msg.Parts)
        {
            var name = string.Equals(part.Type, "emote", StringComparison.OrdinalIgnoreCase)
                ? (part.Alt.Length > 0 ? part.Alt : part.Content)
                : part.Content;
            if (list.Any(word => Highlights.WholeWord(name, word)))
                return true;
        }
        return false;
    }

    private static bool Directed(ChatMessage msg)
    {
        if ((msg.ReplyUser ?? "").Trim().Length > 0)
            return true;
        var text = msg.Text ?? "";
        return text.Contains('@');
    }

    private static int ReadBits(ChatMessage msg)
    {
        if (msg.Bits > 0)
            return msg.Bits;
        var text = msg.Text ?? "";
        var match = System.Text.RegularExpressions.Regex.Match(text, @"\((\d+) bits\)\s*$");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var bits) || bits < 1)
            return 0;
        msg.Bits = bits;
        return bits;
    }

    private static bool QuietStreamEvent(ChatMessage msg)
    {
        var kind = msg.NoticeType ?? "";
        return kind is "poll_progress" or "prediction_progress" or "hype_progress";
    }

    private string? EventHome(ChatMessage msg)
    {
        var kind = msg.NoticeType ?? "";
        var home = kind switch
        {
            "redeem" => "redeems",
            "raid" or "shared_chat_raid" => "raids",
            "cheer" or "bits_badge_tier" or "shared_chat_bits_badge_tier" => "bits",
            "announcement" or "shared_chat_announcement" => "announcements",
            "message_delete" or "clear_user" or "chat_clear" => "moderation",
            "follow" => "follows",
            "poll_begin" or "poll_progress" or "poll_end" => "polls",
            "prediction_begin" or "prediction_progress" or "prediction_lock" or "prediction_end" => "predictions",
            "hype_begin" or "hype_progress" or "hype_end" => "hypetrain",
            _ => ""
        };
        if (home.Length == 0 && msg.IsSystemNotice)
            home = LegacyEventHome(msg.Text ?? "");
        if (home == "bits" && kind is "bits_badge_tier" or "shared_chat_bits_badge_tier" && CheerUserSeen(msg))
            return "";
        return home.Length == 0 ? null : home;
    }

    private static string LegacyEventHome(string text)
    {
        if (text.Contains(" is raiding", StringComparison.OrdinalIgnoreCase) || text.Equals("A raid.", StringComparison.OrdinalIgnoreCase))
            return "raids";
        if (text.StartsWith("Announcement.", StringComparison.OrdinalIgnoreCase))
            return "announcements";
        if (text.Contains("message was removed", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Message deleted", StringComparison.OrdinalIgnoreCase)
            || text.Contains("messages were cleared", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Messages cleared", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Chat was cleared", StringComparison.OrdinalIgnoreCase)
            || text.Equals("Chat cleared.", StringComparison.OrdinalIgnoreCase))
            return "moderation";
        return "";
    }

    private DateTime CheerAt(ChatMessage msg) =>
        LogStamp.TryRead(msg.Time ?? "", out var at) ? at : DateTime.Now;

    private bool SeenCheer(ChatMessage msg)
    {
        var at = CheerAt(msg);
        var user = msg.User ?? "";
        foreach (var row in _cheerSeen)
        {
            if (row.Bits == msg.Bits
                && string.Equals(row.User, user, StringComparison.OrdinalIgnoreCase)
                && Math.Abs((row.At - at).TotalSeconds) <= 20)
                return true;
        }

        return false;
    }

    private bool CheerUserSeen(ChatMessage msg)
    {
        var at = CheerAt(msg);
        var user = msg.User ?? "";
        if (user.Length == 0 || user.Equals("System", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var row in _cheerSeen)
        {
            if (string.Equals(row.User, user, StringComparison.OrdinalIgnoreCase)
                && Math.Abs((row.At - at).TotalSeconds) <= 20)
                return true;
        }

        return false;
    }

    private bool ClaimCheer(ChatMessage msg)
    {
        if (msg.Bits <= 0 || SeenCheer(msg))
            return false;
        _cheerSeen.Add((msg.User ?? "", msg.Bits, CheerAt(msg)));
        return true;
    }

    private void AbsorbCheerTwin(ChatMessage chat)
    {
        if (chat.Bits <= 0)
            return;
        var at = CheerAt(chat);
        for (var i = _cheerSeen.Count - 1; i >= 0; i--)
        {
            var row = _cheerSeen[i];
            if (row.Bits == chat.Bits
                && string.Equals(row.User, chat.User, StringComparison.OrdinalIgnoreCase)
                && Math.Abs((row.At - at).TotalSeconds) <= 20)
                _cheerSeen.RemoveAt(i);
        }

        for (var i = Messages.Count - 1; i >= 0; i--)
        {
            var row = Messages[i];
            if (row.NoticeType != "cheer" || row.Bits != chat.Bits)
                continue;
            if (!string.Equals(row.User, chat.User, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Math.Abs((CheerAt(row) - at).TotalSeconds) > 20)
                continue;
            Messages.RemoveAt(i);
            foreach (var list in _unseenHighlights.Values)
                list.Remove(row);
            _dismissedHighlights.Remove(row);
        }
    }

    private void DropBadgeRows(ChatMessage cheer)
    {
        if (!_unseenHighlights.TryGetValue("bits", out var bits))
            return;
        for (var i = bits.Count - 1; i >= 0; i--)
        {
            var row = bits[i];
            if (row.NoticeType is not ("bits_badge_tier" or "shared_chat_bits_badge_tier"))
                continue;
            if (!string.Equals(row.User, cheer.User, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Math.Abs((CheerAt(row) - CheerAt(cheer)).TotalSeconds) > 20)
                continue;
            bits.RemoveAt(i);
        }
    }

    private void HoldCheer(ChatMessage msg)
    {
        if (_appClosing)
            return;
        ReadBits(msg);
        if (SeenCheer(msg))
            return;
        _heldCheers.Add(msg);
        _cheerHold ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _cheerHold.Stop();
        _cheerHold.Tick -= ReleaseHeldCheers;
        _cheerHold.Tick += ReleaseHeldCheers;
        _cheerHold.Start();
    }

    private void ReleaseHeldCheers(object? sender, EventArgs e)
    {
        _cheerHold?.Stop();
        if (_appClosing)
        {
            _heldCheers.Clear();
            return;
        }

        var due = _heldCheers.ToArray();
        _heldCheers.Clear();
        foreach (var msg in due)
        {
            if (SeenCheer(msg))
                continue;
            QueueLive(msg);
        }
    }

    private string? HighlightHome(ChatMessage msg)
    {
        var filed = EventHome(msg);
        if (filed != null)
            return filed.Length == 0 ? null : filed;
        // Gift and sub notices are System lines. Gifts/Subs keeps the reply button, not this row.
        if (msg.IsSystemNotice && TrySubGiftActor(msg.Text ?? "", out _))
            return "system";
        if (MatchesChannel(msg))
            return "channel";
        if (MatchesMe(msg))
            return "me";
        if (msg.IsSystemNotice)
            return "system";
        if (msg.IsStreamElements)
            return "streamelements";
        if (MatchesRoomWord(msg, ForgetHelloWords?.Text))
            return "greetings";
        if (MatchesRoomWord(msg, ForgetGoodbyeWords?.Text))
            return "partings";
        if (MatchesHighlightWords(msg))
            return "highlights";
        if (msg.Bits > 0)
            return "bits";
        return null;
    }

    private bool QueueUnseenHighlight(ChatMessage msg, bool remember = true)
    {
        if (_dismissedHighlights.Contains(msg) || _dismissedHighlightKeys.Contains(MessageKey(msg)))
            return false;
        ReadBits(msg);
        var home = HighlightHome(msg);
        if (home == "bits" && msg.NoticeType == "cheer" && SeenCheer(msg))
            home = null;
        var queued = false;
        if (home != null && _unseenHighlights.TryGetValue(home, out var list))
        {
            if (home == "gifts")
            {
                if (!QueueSubGift(list, msg))
                    return false;
                if (remember)
                    _lastHighlightMode = home;
                return true;
            }
            if (!list.Contains(msg))
            {
                list.Add(msg);
                queued = true;
                if (remember)
                    _lastHighlightMode = home;
            }
        }

        if (msg.Bits > 0 && msg.NoticeType is not ("bits_badge_tier" or "shared_chat_bits_badge_tier"))
        {
            var first = ClaimCheer(msg);
            if (first)
                DropBadgeRows(msg);
            if (first && home != "bits" && _unseenHighlights.TryGetValue("bits", out var bits) && !bits.Contains(msg))
            {
                bits.Add(msg);
                queued = true;
                if (remember && home == null)
                    _lastHighlightMode = "bits";
            }
        }

        return queued;
    }

    private static bool QueueSubGift(ObservableCollection<ChatMessage> list, ChatMessage msg)
    {
        if (!TrySubGiftActor(msg.Text ?? "", out var actor))
            return false;
        var rank = SubGiftRank(msg.Text ?? "");
        for (var i = 0; i < list.Count; i++)
        {
            if (!TrySubGiftActor(list[i].Text ?? "", out var held) || !held.Equals(actor, StringComparison.OrdinalIgnoreCase))
                continue;
            if (SubGiftRank(list[i].Text ?? "") >= rank)
                return false;
            list[i] = msg;
            return true;
        }

        list.Add(msg);
        return true;
    }

    private static bool TrySubGiftActor(string text, out string actor)
    {
        actor = "";
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var gift = text.Contains("gift", StringComparison.OrdinalIgnoreCase)
            && text.Contains("sub", StringComparison.OrdinalIgnoreCase);
        var sub = text.Contains("subscribed", StringComparison.OrdinalIgnoreCase);
        if (!gift && !sub)
            return false;
        if (text.StartsWith("an anonymous", StringComparison.OrdinalIgnoreCase))
        {
            actor = "anonymous";
            return true;
        }

        var lead = System.Text.RegularExpressions.Regex.Match(text, @"^@?([A-Za-z0-9_]{1,25})\b");
        if (!lead.Success || lead.Groups[1].Value.Length < 2)
            return false;
        actor = lead.Groups[1].Value;
        return true;
    }

    private static int SubGiftRank(string text)
    {
        if (text.Contains("is gifting", StringComparison.OrdinalIgnoreCase))
            return 3;
        if (text.Contains("given", StringComparison.OrdinalIgnoreCase)
            || text.Contains("gifted a total", StringComparison.OrdinalIgnoreCase)
            || text.Contains("in the channel", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 1;
    }

    private static bool MentionsName(ChatMessage msg, string name)
    {
        if ((msg.User ?? "").Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            return false;
        if (ForgetMeNotBoard.Mentions(name, "", msg.ReplyUser ?? ""))
            return true;
        return HighlightSurfaces(msg).Skip(1).Any(text => ForgetMeNotBoard.Mentions(name, text, ""));
    }

    private bool Watching(string platform)
    {
        var youtube = platform.Equals("youtube", StringComparison.OrdinalIgnoreCase);
        if (youtube)
            return _currentTab == "youtube-chat" || _floats.ContainsKey("youtube-chat");
        return _currentTab is "twitch-chat" or "twitch-irc"
            || _floats.ContainsKey("twitch-chat")
            || _floats.ContainsKey("twitch-irc");
    }

    private void NoteLiveHighlights(ChatMessage msg)
    {
        if (!Watching(msg.Platform))
            return;
        var queued = QueueUnseenHighlight(msg);
        if (queued && _currentTab == "highlights"
            && _unseenHighlights.TryGetValue(_highlightFeed, out var shown)
            && shown.Contains(msg))
        {
            var follow = _liveBatch ? _batchFollowHighlights : IsNearBottom(HighlightFeedList);
            if (follow && !_liveBatch)
                ScrollListToEnd(HighlightFeedList);
            HighlightFeedStatus.Text = HighlightFeedText();
        }

        if (queued)
            NoteHighlightArrival();

        if (msg.IsSystemNotice)
        {
            if (_highlightSounds && !QuietStreamEvent(msg))
                PlaySystemChime();
            return;
        }

        if (msg.IsStreamElements)
        {
            NoteTip(msg);
            if (_highlightSounds)
                PlayStreamElementsChime();
            return;
        }

        if (_highlightSounds && HighlightHome(msg) == "greetings")
        {
            Highlights.PlayChord(new[] { "Do", "Mi", "So" });
            return;
        }
        if (_highlightSounds && HighlightHome(msg) == "partings")
        {
            Highlights.PlayChord(new[] { "La", "Fa", "Re" });
            return;
        }

        if (_highlightSounds && msg.LiveNotes.Count > 0)
            Highlights.PlayNotes(msg.LiveNotes);
    }

    private static IEnumerable<string> HighlightSurfaces(ChatMessage msg)
    {
        yield return msg.User ?? "";
        if (!string.IsNullOrEmpty(msg.ReplyUser) || !string.IsNullOrEmpty(msg.ReplyText))
            yield return ChatMessage.ShortReply(msg.ReplyUser, msg.ReplyText);
        if (msg.Parts is { Count: > 0 })
        {
            foreach (var part in msg.Parts)
            {
                if (!string.Equals(part.Type, "emote", StringComparison.OrdinalIgnoreCase))
                    yield return part.Content ?? "";
            }
        }
        else
        {
            yield return msg.Text ?? "";
        }
    }

    private void PlaySystemChime()
    {
        var now = DateTime.UtcNow;
        if ((now - _systemChime).TotalSeconds < 2)
            return;
        _systemChime = now;
        Highlights.PlayBrightG();
    }

    private void PlayStreamElementsChime()
    {
        var now = DateTime.UtcNow;
        if ((now - _streamElementsChime).TotalSeconds < 2)
            return;
        _streamElementsChime = now;
        Highlights.PlayStreamElementsChime();
    }

    private static bool IsHighlightLine(ChatMessage msg, IReadOnlyList<HighlightRule> rules)
    {
        if (rules.Count == 0)
            return false;
        foreach (var text in HighlightSurfaces(msg))
        {
            if (Highlights.Matches(text, rules).Count > 0)
                return true;
        }
        return false;
    }

    private void ShowHighlightPool()
    {
        if (!_unseenHighlights.TryGetValue(_highlightFeed, out var pool))
            return;
        if (!ReferenceEquals(HighlightFeedList.ItemsSource, pool))
            HighlightFeedList.ItemsSource = pool;
        HighlightFeedStatus.Text = HighlightFeedText();
    }

    private void RepoolHighlights()
    {
        if (_highlightSource != null && _highlightHistoryFor == _windowStart)
        {
            var source = MergeHighlightLines(_highlightSource, Messages);
            source = MergeHighlightLines(source, _held);
            source = MergeHighlightLines(source, _noticeLog);
            _highlightSource = source;
            ApplyHighlightSource(source);
            return;
        }

        ApplyHighlightSource(MergeHighlightLines(Messages, _held));
        if (_historyReady && _highlightHistoryFor != _windowStart)
            _ = FillHighlightHistoryAsync();
    }

    private void RememberTodayLog(ChatMessage msg)
    {
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        if (!day.Equals(_todayLogDay, StringComparison.Ordinal))
        {
            _todayLog = new List<ChatMessage>();
            _todayLogDay = day;
        }

        _todayLog.Add(msg);
    }

    // todayLines is the log RestoreTodayAsync already parsed. Null means that cache is not for today, so read the files.
    private static List<ChatMessage> HighlightLinesSince(DateTime start, List<ChatMessage>? todayLines)
    {
        if (todayLines == null)
            return ChatLog.LoadSince(start);
        var logged = start.Date < DateTime.Today
            ? ChatLog.LoadBeforeToday(start)
            : new List<ChatMessage>();
        foreach (var msg in todayLines)
        {
            if (LogStamp.TryRead(msg.Time, out var at) && at >= start)
                logged.Add(msg);
        }

        return logged;
    }

    // Highlights use the ForgetMeNot hour (_windowStart), including yesterday's log when that hour is still yesterday.
    // Today's lines are the ones RestoreTodayAsync already read. Earlier days are loaded only when that hour is still yesterday.
    private async Task FillHighlightHistoryAsync()
    {
        var epoch = ++_highlightFillEpoch;
        var start = _windowStart;
        var todayStamp = DateTime.Now.ToString("yyyy-MM-dd");
        var todayLines = _todayLogDay == todayStamp ? _todayLog.ToList() : null;
        List<ChatMessage> logged;
        try
        {
            logged = await Task.Run(() => HighlightLinesSince(start, todayLines));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return;
        }

        if (epoch != _highlightFillEpoch || start != _windowStart)
            return;

        var loggedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var msg in logged)
            loggedKeys.Add(MessageKey(msg));
        _noticeLog.RemoveAll(msg => loggedKeys.Contains(MessageKey(msg)));

        var source = MergeHighlightLines(Messages, _held);
        source = MergeHighlightLines(source, _noticeLog);
        source = MergeHighlightLines(source, logged);
        _highlightSource = source;
        _highlightHistoryFor = start;
        ApplyHighlightSource(source);
    }

    private void RebuildHighlightHistory(List<ChatMessage> loggedAndMemory)
    {
        _highlightFillEpoch++;
        _dismissedHighlightKeys.Clear();
        _dismissedHighlights.Clear();
        _ackedHighlightKeys.Clear();
        foreach (var cleared in _clearedHighlights.Values)
            cleared.Clear();
        _dismissedGiftKeys.Clear();
        ForgetClearedGifts();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var msg in loggedAndMemory)
            seen.Add(MessageKey(msg));
        _noticeLog.RemoveAll(msg => seen.Contains(MessageKey(msg)));
        var source = MergeHighlightLines(loggedAndMemory, _noticeLog);
        _highlightSource = source;
        _highlightHistoryFor = _windowStart;
        ClearGiftButtons();
        ApplyHighlightSource(source);
    }

    private static List<ChatMessage> MergeHighlightLines(IEnumerable<ChatMessage> first, IEnumerable<ChatMessage> second)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var source = new List<ChatMessage>();
        void Take(IEnumerable<ChatMessage> rows)
        {
            foreach (var msg in rows)
            {
                if (seen.Add(MessageKey(msg)))
                    source.Add(msg);
            }
        }

        Take(first);
        Take(second);
        return source;
    }

    private void ApplyHighlightSource(List<ChatMessage> source)
    {
        _cheerSeen.Clear();
        foreach (var list in _unseenHighlights.Values)
            list.Clear();

        var live = new HashSet<ChatMessage>();
        foreach (var msg in Messages)
            live.Add(msg);
        foreach (var msg in _held)
            live.Add(msg);

        var lines = new List<ChatMessage>();
        foreach (var msg in source)
        {
            if (InHighlightWindow(msg))
                lines.Add(msg);
        }

        lines.Sort((a, b) =>
        {
            var aOk = LogStamp.TryRead(a.Time, out var aAt);
            var bOk = LogStamp.TryRead(b.Time, out var bAt);
            if (aOk && bOk)
                return aAt.CompareTo(bAt);
            if (aOk)
                return -1;
            if (bOk)
                return 1;
            return 0;
        });

        foreach (var msg in lines)
        {
            if (_dismissedHighlightKeys.Contains(MessageKey(msg)))
                continue;
            ReadBits(msg);
            if (HighlightHome(msg) == null && msg.Bits <= 0)
                continue;
            if (!live.Contains(msg))
                ApplyLook(msg);
            QueueUnseenHighlight(msg, remember: false);
        }

        RestoreGiftButtons(lines);
        TrimGiftButtons();
        _pooledMe = MeName();
        NoteHighlightArrival();
        ShowHighlightPool();
    }

    private bool InHighlightWindow(ChatMessage msg)
    {
        if (!LogStamp.TryRead(msg.Time, out var at))
            return false;
        return at >= _windowStart && at <= DateTime.Now.AddMinutes(2);
    }

    private string HighlightFeedText()
    {
        var count = _unseenHighlights.TryGetValue(_highlightFeed, out var pool) ? pool.Count : 0;
        return _highlightFeed switch
        {
            "channel" when FounderFeedName().Length == 0 => "Open a channel to see the founder's messages.",
            "channel" => count == 0
                ? $"No messages from {FounderFeedName()} yet."
                : $"{count} messages from {FounderFeedName()}, oldest first.",
            "me" when ForgetMeBox.Text.Trim().Length == 0 => "Enter your name under Me in Setup.",
            "me" => count == 0
                ? "No lines mention you yet."
                : $"{count} lines mention or reply to you, oldest first.",
            "system" => count == 0
                ? "No System lines yet."
                : $"{count} System lines, oldest first.",
            "gifts" => count == 0
                ? (_gifts.Count == 0 ? "No gifts or subs yet." : GiftStatusText())
                : $"{count} gifts and subs, one line for each person, oldest first.",
            "streamelements" => count == 0
                ? "No StreamElements lines yet."
                : $"{count} StreamElements lines, oldest first.",
            "greetings" => count == 0
                ? "No room hellos yet."
                : $"{count} room hellos, oldest first.",
            "partings" => count == 0
                ? "No room goodbyes yet."
                : $"{count} room goodbyes, oldest first.",
            "redeems" => count == 0
                ? "No redeems yet."
                : $"{count} redeems, oldest first.",
            "raids" => count == 0
                ? "No raids yet."
                : $"{count} raids, oldest first.",
            "bits" => count == 0
                ? "No cheers yet."
                : $"{count} cheers, oldest first.",
            "announcements" => count == 0
                ? "No announcements yet."
                : $"{count} announcements, oldest first.",
            "moderation" => count == 0
                ? "No moderation lines yet."
                : $"{count} moderation lines, oldest first.",
            "follows" => count == 0
                ? "No follows yet."
                : $"{count} follows, oldest first.",
            "polls" => count == 0
                ? "No polls yet."
                : $"{count} poll lines, oldest first.",
            "predictions" => count == 0
                ? "No predictions yet."
                : $"{count} prediction lines, oldest first.",
            "hypetrain" => count == 0
                ? "No hype trains yet."
                : $"{count} hype train lines, oldest first.",
            "timers" => TimerFeedText(),
            _ => count == 0
                ? "No highlight lines yet."
                : $"{count} highlight lines, oldest first."
        };
    }

    private void HighlightClear_Click(object sender, RoutedEventArgs e)
    {
        if (_highlightFeed == "links")
        {
            StatusText.Text = "Links stay until you hold Shift and right-click one.";
            return;
        }

        if (_highlightFeed == "timers")
        {
            StatusText.Text = "Timers stay until you hold Shift and right-click one.";
            return;
        }

        if (_highlightFeed == "gifts")
        {
            var rows = _unseenHighlights.TryGetValue("gifts", out var giftPool) ? giftPool.Count : 0;
            var replies = _gifts.Count;
            if (rows + replies == 0)
            {
                StatusText.Text = "Nothing to clear.";
                return;
            }

            if (giftPool != null)
            {
                if (!_clearedHighlights.TryGetValue("gifts", out var giftKept))
                {
                    giftKept = new List<ChatMessage>();
                    _clearedHighlights["gifts"] = giftKept;
                }

                foreach (var msg in giftPool)
                {
                    _dismissedHighlights.Add(msg);
                    _dismissedHighlightKeys.Add(MessageKey(msg));
                    giftKept.Add(msg);
                }

                giftPool.Clear();
            }

            foreach (var ping in _gifts)
            {
                var key = ping.Key.Length > 0 ? ping.Key : GiftButtonKey(ping.NoticeId, ping.Nick, ping.Arrived);
                if (key.Length > 0)
                    _dismissedGiftKeys.Add(key);
                _clearedGifts.Add(ping);
            }

            foreach (var pair in _giftFolds)
                _clearedGiftFolds.Add((pair.Key, pair.Value));
            ClearGiftButtons();
            HighlightFeedStatus.Text = HighlightFeedText();
            NoteHighlightArrival();
            var count = rows + replies;
            StatusText.Text = count == 1 ? "Cleared 1." : $"Cleared {count}.";
            return;
        }

        if (!_unseenHighlights.TryGetValue(_highlightFeed, out var pool) || pool.Count == 0)
        {
            StatusText.Text = "Nothing to clear.";
            return;
        }

        var cleared = pool.Count;
        if (!_clearedHighlights.TryGetValue(_highlightFeed, out var kept))
        {
            kept = new List<ChatMessage>();
            _clearedHighlights[_highlightFeed] = kept;
        }
        foreach (var msg in pool)
        {
            _dismissedHighlights.Add(msg);
            _dismissedHighlightKeys.Add(MessageKey(msg));
            kept.Add(msg);
        }
        pool.Clear();
        HighlightFeedStatus.Text = HighlightFeedText();
        NoteHighlightArrival();
        StatusText.Text = cleared == 1 ? "Cleared 1." : $"Cleared {cleared}.";
    }


    private void HighlightReset_Click(object sender, RoutedEventArgs e)
    {
        if (_highlightFeed == "links")
        {
            StatusText.Text = "Links stay until you hold Shift and right-click one.";
            return;
        }

        if (_highlightFeed == "timers")
        {
            StatusText.Text = "Timers stay until you hold Shift and right-click one.";
            return;
        }

        var hasRows = _clearedHighlights.TryGetValue(_highlightFeed, out var cleared) && cleared.Count > 0;
        var hasGifts = _highlightFeed == "gifts" && _clearedGifts.Count > 0;
        if (!hasRows && !hasGifts)
        {
            StatusText.Text = "Nothing to reset.";
            return;
        }

        var back = 0;
        if (hasRows && _unseenHighlights.TryGetValue(_highlightFeed, out var pool))
        {
            back = cleared!.Count;
            foreach (var msg in cleared)
            {
                _dismissedHighlights.Remove(msg);
                _dismissedHighlightKeys.Remove(MessageKey(msg));
                _ackedHighlightKeys.Remove(MessageKey(msg));
                if (!pool.Contains(msg))
                    pool.Add(msg);
            }

            cleared.Clear();
        }

        if (hasGifts)
            back += RestoreClearedGifts();
        if (back == 0)
        {
            StatusText.Text = "Nothing to reset.";
            return;
        }

        HighlightFeedStatus.Text = HighlightFeedText();
        NoteHighlightArrival();
        StatusText.Text = back == 1 ? "Brought 1 back." : $"Brought {back} back.";
    }

    private void HighlightMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode })
            return;
        if (mode != _highlightFeed)
            _highlightFeed = mode;
        ShowHighlightMode();
        if (_currentTab != "highlights")
            return;
        if (_highlightFeed == "links")
        {
            ScrollListToEnd(LinkList);
            return;
        }
        if (_highlightFeed == "timers")
            return;
        ScrollListToEnd(HighlightFeedList);
        if (_highlightFeed == "gifts" && GiftHost.Visibility == Visibility.Visible)
            GiftHost.ScrollToEnd();
    }

    private void ShowHighlightMode()
    {
        var links = _highlightFeed == "links";
        var timers = _highlightFeed == "timers";
        if (LinkList != null)
            LinkList.Visibility = links ? Visibility.Visible : Visibility.Collapsed;
        if (TimerHost != null)
            TimerHost.Visibility = timers ? Visibility.Visible : Visibility.Collapsed;
        HighlightFeedList.Visibility = links || timers ? Visibility.Collapsed : Visibility.Visible;
        LinkFilters.Visibility = links ? Visibility.Visible : Visibility.Collapsed;
        if (links)
        {
            EnsureLinkRows();
            GiftHost.Visibility = Visibility.Collapsed;
            HighlightFeedStatus.Text = LinkCaption();
            PaintHighlightModes();
            return;
        }

        if (timers)
        {
            GiftHost.Visibility = Visibility.Collapsed;
            HighlightFeedStatus.Text = TimerFeedText();
            PaintHighlightModes();
            return;
        }

        var gifts = _highlightFeed == "gifts";
        GiftHost.Visibility = gifts && _gifts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowHighlightPool();
        PaintHighlightModes();
    }

    private readonly ObservableCollection<ChatterNote> _people = new();
    private readonly ObservableCollection<SavedLink> _linkRows = new();
    private bool _linksFilled;

    private void NotePerson(Noted noted)
    {
        if (noted.Dropped != null)
            _people.Remove(noted.Dropped);
        if (noted.Note != null)
            PaintNoteBerry(noted.Note);
        if (noted.Note == null || !NotesOpen())
            return;
        if (noted.Created)
            _people.Insert(0, noted.Note);
        else if (noted.Changed && !_people.Contains(noted.Note))
            _people.Insert(0, noted.Note);
        if (noted.Created)
            NotesStatus.Text = PeopleStatus();
    }

    private bool NotesOpen() => _scratchView == "notes" && (_currentTab == "scratch" || _floats.ContainsKey("scratch"));

    private void NoteLink(SavedLink link)
    {
        PaintLinkTab();
        if (_linksFilled)
            _linkRows.Add(link);
        if (_highlightFeed == "links")
            HighlightFeedStatus.Text = LinkCaption();
    }

    private static string PeopleStatus()
    {
        var count = ChatterNotes.Count;
        return count == 0
            ? "No one here yet. People appear as they speak."
            : count == 1
                ? "1 person. Click the nickname to edit the note."
                : $"{count} people, last seen at the top. Click a nickname to edit the note.";
    }

    private void ShowPeople()
    {
        _people.Clear();
        foreach (var person in ChatterNotes.Listed())
        {
            PaintNoteBerry(person);
            person.RefreshClock();
            _people.Add(person);
        }
        NotesStatus.Text = PeopleStatus();
    }

    private void RefreshNoteClocks()
    {
        if (!NotesOpen())
            return;
        foreach (var note in _people)
            note.RefreshClock();
    }

    private bool NoteFilter(object item)
    {
        if (item is not ChatterNote note)
            return false;
        var term = _noteQuery;
        if (term.Length == 0)
            return true;
        if (note.Nick.Contains(term, StringComparison.OrdinalIgnoreCase))
            return true;
        if (note.Login.Contains(term, StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var aka in note.AlsoKnown)
        {
            if (aka.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        foreach (var former in note.FormerNicks)
        {
            if (former.Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void NotesFilter_Changed(object sender, TextChangedEventArgs e)
    {
        _noteQuery = (sender as TextBox)?.Text?.Trim() ?? "";
        CollectionViewSource.GetDefaultView(_people).Refresh();
        if (NotesStatus != null && _scratchView == "notes")
            NotesStatus.Text = PeopleStatus();
    }

    private void PaintNoteBerries()
    {
        foreach (var note in _people)
            PaintNoteBerry(note);
    }

    private void PaintNoteBerry(ChatterNote note) => note.PaintBerry(BerryStateFor(note));

    private string BerryStateFor(ChatterNote note)
    {
        var boards = new List<ForgetMeNotBoard>();
        if (note.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
            boards.Add(_forgetYouTube);
        else if (note.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
            boards.Add(_forgetTwitch);
        else
        {
            boards.Add(_forgetTwitch);
            boards.Add(_forgetYouTube);
        }

        var names = new List<string> { note.Nick, note.Login };
        names.AddRange(note.AlsoKnown);
        names.AddRange(note.FormerNicks);
        foreach (var board in boards)
        {
            foreach (var name in names)
            {
                if (name.Length == 0)
                    continue;
                if (board.IsOwnerName(name))
                    return board.OwnerInRoom ? ForgetPerson.Gold : ForgetPerson.Blue;
                var state = board.StateOf(name);
                if (state.Length > 0)
                    return state;
            }
        }

        return "";
    }

    private bool LinkRowVisible(object item)
    {
        if (item is not SavedLink link || _linkHidden.Contains(LinkBook.Kind(link)))
            return false;
        var term = LinkNickSearch?.Text.Trim() ?? "";
        return term.Length == 0 || link.Nick.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private void PaintLinkFilters()
    {
        foreach (var box in new CheckBox[] { LinkShowStreamElements, LinkShowGif, LinkShowJpg, LinkShowPng })
        {
            if (box == null)
                continue;
            box.IsChecked = box.Tag is string kind && !_linkHidden.Contains(kind);
        }
    }

    private void LinkFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string kind } box)
            return;
        if (box.IsChecked == true)
            _linkHidden.Remove(kind);
        else
            _linkHidden.Add(kind);
        _linkView?.Refresh();
        if (_highlightFeed == "links")
            HighlightFeedStatus.Text = LinkCaption();
        SaveFavoriteLists();
    }

    private void LinkNickSearch_Changed(object sender, TextChangedEventArgs e)
    {
        _linkView?.Refresh();
        if (_highlightFeed == "links")
            HighlightFeedStatus.Text = LinkCaption();
    }

    private string LinkCaption()
    {
        var nick = LinkNickSearch?.Text.Trim() ?? "";
        if ((_linkHidden.Count == 0 && nick.Length == 0) || _linkView == null)
            return LinkBook.Caption();
        var shown = 0;
        foreach (var _ in _linkView)
            shown++;
        return $"{shown} of {LinkBook.Count} links shown. Click one to open it here. Hold Shift and right-click to remove it.";
    }

    private bool StreamHoldsDay()
    {
        if (_streamLive || _streamEndedAt.HasValue)
            return true;
        if (_forgetRollPending && !_streamSeen)
            return true;
        if (!_streamSeen && _forgetSession.LastTwitch != default)
            return DateTime.Now - _forgetSession.LastTwitch < ForgetSession.QuietGap;
        return false;
    }

    private void RefreshNotes()
    {
        if (_scratchView == "notes")
            ShowPeople();
        if (_logView == "notes")
            CollectionViewSource.GetDefaultView(SavedLog).Refresh();
    }

    private void PersonNote_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ChatterNote note } element)
            return;
        EditChatterNote(note, element);
    }

    private void EnsureLinkRows()
    {
        if (_linksFilled)
            return;
        _linksFilled = true;
        _linkRows.Clear();
        foreach (var link in LinkBook.Rows)
            _linkRows.Add(link);
    }

    private void LinkOpen_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SavedLink link } || link.Url.Length == 0)
            return;
        _ = OpenLinkBrowserAsync(link.Url);
        e.Handled = true;
    }

    private void LinkRemove_Click(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
            return;
        if (sender is not FrameworkElement { DataContext: SavedLink link })
            return;
        LinkBook.Remove(link);
        _linkRows.Remove(link);
        PaintLinkTab();
        if (_highlightFeed == "links")
            HighlightFeedStatus.Text = LinkCaption();
        e.Handled = true;
    }

    private void ShowHighlightRows()
    {
        HighlightRows.Clear();
        foreach (var entry in _highlights)
        {
            HighlightRows.Add(new HighlightRow
            {
                Word = entry.Word,
                Color = entry.Color,
                Note = Highlights.NoteForColor(entry.Color),
                Sample = new SolidColorBrush(Highlights.Fill(entry.Color)),
                Ink = new SolidColorBrush(Highlights.DarkLetters(entry.Color) ? Colors.Black : Colors.White)
            });
        }
    }

    private void MarkHighlightPick(string color)
    {
        _highlightPick = Highlights.Canonical(color);
        if (HighlightColorBar == null)
            return;
        foreach (var child in HighlightColorBar.Children)
        {
            if (child is not Button button || button.Tag is not string name)
                continue;
            var chosen = Highlights.Canonical(name);
            var selected = chosen == _highlightPick;
            button.Background = new SolidColorBrush(Highlights.Fill(chosen));
            button.Foreground = new SolidColorBrush(Highlights.DarkLetters(chosen) ? Colors.Black : Colors.White);
            button.BorderBrush = selected ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x78));
            button.BorderThickness = new Thickness(selected ? 3 : 1);
        }
    }

    private void PickHighlight_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string color })
        {
            MarkHighlightPick(color);
            var note = Highlights.NoteForColor(color);
            StatusText.Text = $"{_highlightPick} plays {note}.";
            Highlights.PlayNotes(new[] { note });
        }
    }

    private void AddHighlight_Click(object sender, RoutedEventArgs e)
    {
        var word = HighlightWordBox.Text.Trim();
        if (word.Length == 0)
        {
            StatusText.Text = "Enter a word to highlight.";
            return;
        }

        _highlights.RemoveAll(item => item.Word.Equals(word, StringComparison.OrdinalIgnoreCase));
        _highlights.Add(new HighlightEntry { Word = word, Color = _highlightPick, Note = Highlights.NoteForColor(_highlightPick) });
        TouchHighlightRules();
        HighlightWordBox.Clear();
        ShowHighlightRows();
        SaveFavoriteLists();
        RefreshHighlightedViews();
        StatusText.Text = $"{word} is {_highlightPick}, {Highlights.NoteForColor(_highlightPick)}.";
    }

    private void RemoveHighlight_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string word })
            return;
        _highlights.RemoveAll(item => item.Word.Equals(word, StringComparison.OrdinalIgnoreCase));
        TouchHighlightRules();
        ShowHighlightRows();
        SaveFavoriteLists();
        RefreshHighlightedViews();
        StatusText.Text = $"Removed {word}.";
    }

    private void HighlightSounds_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || HighlightSoundsToggle.IsChecked is not bool on)
            return;
        _highlightSounds = on;
        PaintSoundToggles();
        SaveFavoriteLists();
        StatusText.Text = _highlightSounds
            ? "Highlight sounds are on."
            : "Highlight sounds are off.";
    }

    private void HighlightSoundIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        HighlightSoundsToggle.IsChecked = !_highlightSounds;
    }

    private void ForgetSoundIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        ForgetArrivalToggle.IsChecked = !_forgetArrivalBell;
    }

    private void TimerSoundIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        _timerSounds = !_timerSounds;
        PaintSoundToggles();
        SaveFavoriteLists();
        StatusText.Text = _timerSounds ? "Timer chime is on." : "Timer chime is off.";
    }

    private void IrcMentionSoundIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        _ircMentionSounds = !_ircMentionSounds;
        PaintSoundToggles();
        SaveFavoriteLists();
        StatusText.Text = _ircMentionSounds ? "IRC mention sound is on." : "IRC mention sound is off.";
    }

    private void StreamTitleSoundIcon_Click(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        _streamTitleSounds = !_streamTitleSounds;
        PaintSoundToggles();
        SaveFavoriteLists();
        StatusText.Text = _streamTitleSounds ? "Stream title chime is on." : "Stream title chime is off.";
    }

    private void PaintSoundToggles()
    {
        PaintSoundButton(HighlightSoundBtn, _highlightSounds, "Highlight sounds are on.", "Highlight sounds are off.");
        PaintSoundButton(ForgetSoundBtn, _forgetArrivalBell, "Arrival bell is on.", "Arrival bell is off.");
        PaintSoundButton(TimerSoundBtn, _timerSounds, "Timer chime is on.", "Timer chime is off.");
        PaintSoundButton(IrcMentionSoundBtn, _ircMentionSounds, "IRC mention sound is on.", "IRC mention sound is off.");
        PaintSoundButton(StreamTitleSoundBtn, _streamTitleSounds, "Stream title chime is on.", "Stream title chime is off.");
    }

    private static void PaintSoundButton(Button button, bool on, string onTip, string offTip)
    {
        button.Content = on ? "\uE767" : "\uE74F";
        button.ToolTip = on ? onTip : offTip;
        button.Opacity = on ? 1 : 0.45;
    }

    private void SoundVolume_DragStarted(object sender, DragStartedEventArgs e) => _volumeDragging = true;

    private void SoundVolume_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _volumeDragging = false;
        CommitSoundVolume();
    }

    private void SoundVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_saveReady)
            return;
        var volume = ReadSoundVolume();
        Highlights.Volume = volume;
        SoundVolumeReadout.Text = volume.ToString(CultureInfo.InvariantCulture) + "%";
        if (_volumeDragging)
            return;
        if (volume == _soundVolume)
            return;
        _soundVolume = volume;
        SaveFavoriteLists();
        PreviewSoundVolume();
    }

    private void CommitSoundVolume()
    {
        if (!_saveReady)
            return;
        var volume = ReadSoundVolume();
        Highlights.Volume = volume;
        SoundVolumeReadout.Text = volume.ToString(CultureInfo.InvariantCulture) + "%";
        if (volume == _soundVolume)
            return;
        _soundVolume = volume;
        SaveFavoriteLists();
        PreviewSoundVolume();
    }

    private int ReadSoundVolume() => (int)Math.Round(Math.Clamp(SoundVolumeSlider.Value, 0, 100));

    private void PreviewSoundVolume()
    {
        StatusText.Text = _soundVolume == 0
            ? "Sound volume is silent."
            : $"Sound volume is {_soundVolume}%.";
        if (_soundVolume <= 0)
            return;
        Highlights.PlayNotes(new[] { Highlights.NoteForColor(_highlightPick) });
    }

    private async void ForgetMeNot_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ForgetToggle.IsChecked is not bool on)
            return;

        _forgetMeNot = on;
        ApplyForgetTab();
        SaveFavoriteLists();
        if (on)
        {
            _forgetScannedMe = "\0";
            if (!_buttonsWaiting)
                await LoadForgetHistoryAsync();
            RescanForget();
            StatusText.Text = "ForgetMeNot is on.";
            return;
        }

        _forgetMeTimer.Stop();
        StatusText.Text = "ForgetMeNot is off.";
    }

    private void NickTint_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || NickTintToggle.IsChecked is not bool on || on == _nickTint)
            return;

        _nickTint = on;
        SaveFavoriteLists();
        RestyleNickLook();
        StatusText.Text = on
            ? "Rows use a light tint of the nickname color."
            : "Rows keep the nickname outline only.";
    }

    private void TextShadow_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || TextShadowToggle.IsChecked is not bool on || on == _textShadow)
            return;

        _textShadow = on;
        SaveFavoriteLists();
        RestyleNickLook();
        StatusText.Text = on
            ? "Nicknames and messages draw a shadow."
            : "Text shadow is off.";
    }

    private void RestyleNickLook()
    {
        foreach (var msg in Messages)
            ApplyLook(msg);
        foreach (var msg in _ircRows)
            ApplyLook(msg);
        RestyleTimerLines();
        foreach (var msg in SavedLog)
            ApplyLook(msg);
        foreach (var msg in UserLines)
            ApplyLook(msg);
        foreach (var msg in Copied)
            ApplyLook(msg);
        ApplyLook(_messageSample);
    }

    private void ForgetCopyToChats_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ForgetCopyToChats.IsChecked is not bool on || on == _forgetCopyToChats)
            return;

        _forgetCopyToChats = on;
        SaveFavoriteLists();
        StatusText.Text = on
            ? "Copy also fills the Twitch Chat and Twitch IRC boxes."
            : "Copy only copies the line.";
    }

    private void ForgetArrival_Changed(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ForgetArrivalToggle.IsChecked is not bool on)
            return;

        _forgetArrivalBell = on;
        PaintSoundToggles();
        SaveFavoriteLists();
        StatusText.Text = _forgetArrivalBell
            ? "New green names play their own bell note."
            : "Arrival bells are off.";
    }

    private void ApplyForgetTab()
    {
        TabForget.Visibility = _forgetMeNot ? Visibility.Visible : Visibility.Collapsed;
        if (_forgetMeNot)
            StyleTab(TabForget, false);
        PaintForgetTab(_currentTab == "forget-me-not");
        if (!_forgetMeNot && _floats.ContainsKey("forget-me-not"))
            ReturnFloat("forget-me-not", show: false);
        if (!_forgetMeNot && _currentTab == "forget-me-not")
            ShowTab(HomeRoom());
    }

    private string ForgetMeNameToSave()
    {
        var name = ForgetMeBox.Text.Trim();
        var channel = DefaultName(TwitchChannels);
        if (name.Length == 0 || name.Equals(channel, StringComparison.OrdinalIgnoreCase))
            return "";
        return name;
    }

    private void ForgetMe_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_saveReady || !_forgetMeNot)
            return;

        _forgetMeTimer.Stop();
        _forgetMeTimer.Start();
    }

    private static string WinReply(string? reply, bool emptyIsDefault)
    {
        var text = (reply ?? "").Trim();
        return text.Length == 0 && emptyIsDefault ? "@nick W" : text;
    }

    private string SupportReplyText()
    {
        return WinReply(SupportReplyBox.Text, emptyIsDefault: true);
    }

    private void TipReply_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        SaveFavoriteLists();
    }

    private void SupportReply_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        var reply = SupportReplyText();
        if (!string.Equals(SupportReplyBox.Text, reply, StringComparison.Ordinal))
            SupportReplyBox.Text = reply;
        SaveFavoriteLists();
    }

    private static string FillSupportNick(string reply, string nick)
    {
        var at = "@" + nick;
        if (reply.IndexOf("@nick", StringComparison.OrdinalIgnoreCase) < 0)
            return at + " " + reply;
        var line = ReplaceSupportToken(reply, "@nickname", at);
        return ReplaceSupportToken(line, "@nick", at);
    }

    private static string ReplaceSupportToken(string text, string token, string name)
    {
        var index = 0;
        while (index < text.Length)
        {
            var at = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                return text;
            var end = at + token.Length;
            if (end < text.Length && char.IsLetterOrDigit(text[end]))
            {
                index = end;
                continue;
            }
            text = string.Concat(text.AsSpan(0, at), name, text.AsSpan(end));
            index = at + name.Length;
        }
        return text;
    }

    private void NoteSupport(string user)
    {
        var nick = (user ?? "").Trim().TrimStart('@');
        if (nick.Length == 0 || nick.Equals("anonymous", StringComparison.OrdinalIgnoreCase))
            return;

        var now = DateTime.UtcNow;
        if (nick.Equals(_supportBurstUser, StringComparison.OrdinalIgnoreCase)
            && (now - _supportBurst).TotalSeconds < 8)
            return;
        _supportBurst = now;
        _supportBurstUser = nick;

        var line = FillSupportNick(SupportReplyText(), nick);
        var current = ForgetLine.Text ?? "";
        if (!string.Equals(current, line, StringComparison.Ordinal))
        {
            if (current.Length > 0)
            {
                var stack = _forgetHello ? _forgetHelloUndo : _forgetGoodbyeUndo;
                stack.Add(current);
                if (stack.Count > 20)
                    stack.RemoveAt(0);
            }
            ForgetLine.Text = line;
        }

        ArmForgetCopy(false);
        StatusText.Text = $"{nick} gifted or subscribed. Copy is ready.";
    }

    private void ForgetGreetingWords_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;
        ApplyGreetingWords();
        SaveFavoriteLists();
    }

    private void ApplyGreetingWords()
    {
        var hello = ForgetHelloWords.Text.Trim();
        var goodbye = ForgetGoodbyeWords.Text.Trim();
        if (hello.Length == 0)
        {
            hello = ForgetMeNotBoard.DefaultHelloWords;
            ForgetHelloWords.Text = hello;
        }

        if (goodbye.Length == 0)
        {
            goodbye = ForgetMeNotBoard.DefaultGoodbyeWords;
            ForgetGoodbyeWords.Text = goodbye;
        }

        _forgetTwitch.SetGreetingWords(hello, goodbye);
        _forgetYouTube.SetGreetingWords(hello, goodbye);
        NoteScratchStats();
    }

    private void ForgetMe_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_saveReady)
            return;

        _forgetMeTimer.Stop();
        ApplyForgetMe(save: true);
    }

    private void ApplyForgetMe(bool save)
    {
        var me = ForgetMeBox.Text.Trim();
        _forgetTwitch.Me = me;
        _forgetYouTube.Me = me;
        SyncOwnNicks();
        PinForgetOwners();
        if (save)
            SaveFavoriteLists();
        if (_historyReady && !string.Equals(MeName(), _pooledMe, StringComparison.OrdinalIgnoreCase))
            RepoolHighlights();
        if (!_forgetMeNot || !_historyReady || me == _forgetScannedMe)
            return;

        RescanForget();
    }

    private sealed class WindowHour
    {
        public DateTime At { get; init; }
        public override string ToString() => At.ToString("yyyy MMMM d, h tt", CultureInfo.CurrentCulture);
    }

    private static DateTime WindowAnchorForNow(int hour)
    {
        var clock = hour is >= 0 and <= 23 ? hour : 7;
        var todayAt = DateTime.Today.AddHours(clock);
        return todayAt <= DateTime.Now ? todayAt : todayAt.AddDays(-1);
    }

    private static DateTime WindowStartFrom(DateTime saved, int hour, bool holdDay)
    {
        if (saved != default)
        {
            var at = TruncateHour(saved);
            if (holdDay)
                return at;
            return LatestDayBoundary(at, DateTime.Now);
        }

        return WindowAnchorForNow(hour);
    }

    // The hour that was set repeats every 24 hours. Latest one that is still <= now, and never earlier than start.
    private static DateTime LatestDayBoundary(DateTime start, DateTime now)
    {
        start = TruncateHour(start);
        if (now < start)
            return start;
        var todayAt = now.Date.AddHours(start.Hour);
        var candidate = todayAt <= now ? todayAt : todayAt.AddDays(-1);
        return candidate < start ? start : candidate;
    }

    private void ResolveOpeningWindow(DateTime saved)
    {
        var held = StreamHoldsDay();
        var savedAt = saved != default ? TruncateHour(saved) : default;
        var due = savedAt != default && !held && LatestDayBoundary(savedAt, DateTime.Now) > savedAt;
        if (due && WillSeeTwitchStream())
        {
            _forgetRollPending = true;
            _windowStart = savedAt;
        }
        else
        {
            _windowStart = WindowStartFrom(saved, _keptForgetStart, held);
            if (due)
                OpenedOnNewForgetDay();
        }

        _keptForgetStart = _windowStart.Hour;
    }

    private void OpenedOnNewForgetDay()
    {
        _forgetRolledOnOpen = true;
        _buttonsWaiting = false;
        _streamEndedAt = null;
        _forgetSession.ClearedAt = default;
        _forgetSession.SessionEnded = default;
    }

    private bool WillSeeTwitchStream() => _showTwitch && DefaultName(TwitchChannels).Length > 0;

    private async Task FinishOpeningForgetDayAsync()
    {
        if (!_forgetRollPending)
            return;
        if (_titleWatch.Length > 0 && !_streamSeen)
            return;
        _forgetRollPending = false;
        var boundary = LatestDayBoundary(_windowStart, DateTime.Now);
        if (boundary > _windowStart && !StreamHoldsDay())
            await RollForgetDayAsync(boundary);
    }

    private void ReleaseForgetRollWait()
    {
        if (!_historyReady)
            return;
        var pending = _forgetRollPending;
        _forgetRollPending = false;
        if (pending || LatestDayBoundary(_windowStart, DateTime.Now) > _windowStart)
            ConsiderForgetDayRoll(announceHold: false);
    }

    private void NoteTitleMiss()
    {
        if (++_titleMisses < 3)
            return;
        _titleMisses = 0;
        ReleaseForgetRollWait();
    }

    private void NoteStreamSignal(ChatMessage msg)
    {
        var text = (msg.Text ?? "").TrimStart();
        if (!IsStreamSignalUser(msg))
            return;
        if (LogStamp.TryRead(msg.Time, out var at) && DateTime.Now - at > TimeSpan.FromMinutes(2))
            return;
        if (text.StartsWith("Stream is live", StringComparison.Ordinal))
        {
            _streamSeen = true;
            _streamLive = true;
            _forgetRollPending = false;
            CancelSessionEnd();
            return;
        }

        if (!text.StartsWith("Stream is offline", StringComparison.Ordinal))
            return;
        var wasLive = _streamLive || !_streamSeen;
        _streamLive = false;
        _streamSeen = true;
        if (wasLive)
            ArmStreamEnd();
        ReleaseForgetRollWait();
    }

    private static bool IsStreamSignalUser(ChatMessage msg)
    {
        if (msg.IsSystemNotice)
            return true;
        var user = (msg.User ?? "").Trim();
        return user.Equals("System", StringComparison.OrdinalIgnoreCase)
            || user.Equals("BluberryJam", StringComparison.OrdinalIgnoreCase)
            || user.Equals("DuoChat", StringComparison.OrdinalIgnoreCase);
    }

    private static DateTime TruncateHour(DateTime at) => new(at.Year, at.Month, at.Day, at.Hour, 0, 0);

    private void FillForgetWindow()
    {
        var hour = TruncateHour(DateTime.Now);
        var selected = TruncateHour(_windowStart);
        ForgetWindow.Items.Clear();
        WindowHour? pick = null;
        for (var i = 0; i < 24; i++)
        {
            var item = new WindowHour { At = hour.AddHours(-i) };
            ForgetWindow.Items.Add(item);
            if (item.At == selected)
                pick = item;
        }

        if (pick == null)
        {
            pick = new WindowHour { At = selected };
            ForgetWindow.Items.Add(pick);
        }

        ForgetWindow.SelectedItem = pick;
    }

    private async void ForgetWindow_Set(object sender, RoutedEventArgs e)
    {
        if (!_saveReady || ForgetWindow.SelectedItem is not WindowHour hour)
            return;
        await ApplyWindowStartAsync(hour.At, manual: true);
    }

    private async Task ApplyWindowStartAsync(DateTime start, bool manual, string? banner = null)
    {
        if (!manual && StreamHoldsDay())
            return;
        var previousStart = _windowStart;
        var previousKept = _keptForgetStart;
        var wasWaiting = _buttonsWaiting;
        var previousEnded = _streamEndedAt;
        var previousCleared = _forgetSession.ClearedAt;
        var previousSessionEnded = _forgetSession.SessionEnded;
        var previousHistoryFor = _forgetHistoryFor;
        var previousHistory = _forgetHistory;
        _buttonsWaiting = false;
        _streamEndedAt = null;
        _windowStart = TruncateHour(start);
        _keptForgetStart = _windowStart.Hour;
        _forgetSession.ClearedAt = default;
        _forgetSession.SessionEnded = default;
        SaveFavoriteLists();
        _forgetHistoryFor = null;
        await LoadForgetHistoryAsync();
        if (!manual && StreamHoldsDay())
        {
            _windowStart = previousStart;
            _keptForgetStart = previousKept;
            _buttonsWaiting = wasWaiting;
            _streamEndedAt = previousEnded;
            _forgetSession.ClearedAt = previousCleared;
            _forgetSession.SessionEnded = previousSessionEnded;
            _forgetHistoryFor = previousHistoryFor;
            _forgetHistory = previousHistory;
            SaveFavoriteLists();
            FillForgetWindow();
            return;
        }

        RescanForget();
        ApplyOwnerFromNames();
        ReleasePick(scroll: false);
        for (var i = Messages.Count - 1; i >= 0; i--)
        {
            var msg = Messages[i];
            if (!LogStamp.TryRead(msg.Time, out var at) || at < _windowStart)
            {
                _loggedKeys.Remove(MessageKey(msg));
                Messages.RemoveAt(i);
            }
        }

        _stampCursor = null;
        UserLines.Clear();
        UserPanel.Visibility = Visibility.Collapsed;
        RebuildPools();
        RenumberMessages();
        RenumberIrcRows();
        RefreshForgetSpeech();
        RefillUserPanel();
        UpdateResetButton();
        FillForgetWindow();
        _openLogDay = DateTime.Today;
        await FillHighlightHistoryAsync();
        NoteScratchStats();
        var board = ActiveForget();
        StatusText.Text = banner
            ?? (manual
                ? $"Buttons start at {_windowStart.ToString("yyyy MMMM d, h tt", CultureInfo.CurrentCulture)}. Hellos {board.Hellos}, goodbyes {board.Goodbyes}."
                : $"Buttons start at {_windowStart.ToString("yyyy MMMM d, h tt", CultureInfo.CurrentCulture)}. Hellos {board.Hellos}, goodbyes {board.Goodbyes}.");
    }

    private async void ForgetRebuild_Click(object sender, RoutedEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
        {
            StatusText.Text = "Hold Shift and click Reset to rebuild the buttons from the log.";
            return;
        }

        await RebuildForgetFromLogAsync();
    }

    private async Task RebuildForgetFromLogAsync()
    {
        if (!_saveReady)
            return;
        var wasWaiting = _buttonsWaiting;
        _buttonsWaiting = false;
        _streamEndedAt = null;
        _forgetSession.ClearedAt = default;
        _forgetSession.SessionEnded = default;
        var start = _windowStart;
        List<ChatMessage> logged;
        try
        {
            logged = await Task.Run(() => ChatLog.LoadSince(start));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "The log could not be read.";
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var source = new List<ChatMessage>();
        foreach (var msg in logged)
        {
            if (seen.Add(MessageKey(msg)))
                source.Add(msg);
        }

        foreach (var msg in Messages)
        {
            if (seen.Add(MessageKey(msg)))
                source.Add(msg);
        }

        ReplayForget(source);
        if (wasWaiting)
            ApplyOwnerFromNames();
        ReleasePick(scroll: false);
        RebuildPools();
        RenumberMessages();
        RenumberIrcRows();
        RefreshForgetSpeech();
        RefillUserPanel();
        UpdateResetButton();
        RebuildHighlightHistory(source);
        var board = ActiveForget();
        StatusText.Text = $"Buttons rebuilt from the log. Hellos {board.Hellos}, goodbyes {board.Goodbyes}.";
    }

    private async Task LoadForgetHistoryAsync()
    {
        var start = _windowStart;
        if (_forgetHistoryFor == start)
            return;
        if (start.Date >= DateTime.Today)
        {
            _forgetHistory = new List<ChatMessage>();
            _forgetHistoryFor = start;
            return;
        }

        await ShowSplashStep("Earlier days");
        List<ChatMessage> older;
        try
        {
            older = await Task.Run(() => ChatLog.LoadBeforeToday(start));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            older = new List<ChatMessage>();
        }

        if (start != _windowStart)
            return;
        _forgetHistory = older;
        _forgetHistoryFor = start;
        NoteScratchStats();
    }

    private void RescanForget()
    {
        var me = ForgetMeBox.Text.Trim();
        _forgetTwitch.Me = me;
        _forgetYouTube.Me = me;
        PinForgetOwners();
        _forgetTabReady = false;
        _forgetTwitch.SetQuiet(true);
        _forgetYouTube.SetQuiet(true);
        _forgetTwitch.EndQuiet();
        _forgetYouTube.EndQuiet();
        var source = new List<ChatMessage>(_forgetHistory.Count + Messages.Count);
        source.AddRange(_forgetHistory);
        source.AddRange(Messages);
        ReplayForget(source, me, quiet: true);
    }

    private void ReplayForget(List<ChatMessage> source, string? me = null, bool quiet = false)
    {
        me ??= ForgetMeBox.Text.Trim();
        if (!quiet)
        {
            _forgetTwitch.Me = me;
            _forgetYouTube.Me = me;
            PinForgetOwners();
            _forgetTabReady = false;
            _forgetTwitch.SetQuiet(true);
            _forgetYouTube.SetQuiet(true);
            _forgetTwitch.EndQuiet();
            _forgetYouTube.EndQuiet();
        }

        var lines = new List<(ChatMessage Msg, DateTime At)>();
        foreach (var msg in source)
        {
            if (!InSetTime(msg) || !LogStamp.TryRead(msg.Time, out var at))
                continue;
            lines.Add((msg, at));
        }

        foreach (var msg in OwnerRoomLog())
        {
            if (!InSetTime(msg) || !LogStamp.TryRead(msg.Time, out var at))
                continue;
            lines.Add((msg, at));
        }

        _forgetTwitch.RoomClosedAt = _forgetSession.ClearedAt;
        _forgetYouTube.RoomClosedAt = _forgetSession.ClearedAt;
        lines.Sort((a, b) => a.At.CompareTo(b.At));
        foreach (var (msg, at) in lines)
        {
            // Speech, joins, and PARTs in this window count. A saved OwnerInRoom flag does not.
            NotePresence(msg, out _, liveRoom: true);
            if (msg.ChannelRole is "irc-join" or "irc-part")
                continue;
            if (at > _forgetSession.LastChat)
                _forgetSession.LastChat = at;
            if (IsTwitchLine(msg) && at > _forgetSession.LastTwitch)
                _forgetSession.LastTwitch = at;
        }

        _forgetTwitch.SetQuiet(false);
        _forgetYouTube.SetQuiet(false);
        _forgetScannedMe = me;
        ApplyOwnerFromNames();
        SaveForgetSession();
        RefreshForgetViews();
        RememberOpenedArrivals();
        PaintForgetTab(_currentTab == "forget-me-not" || _floats.ContainsKey("forget-me-not"));
    }

    private void LoadForgetSession(FavoriteLists lists)
    {
        if (ForgetSession.Exists)
        {
            _forgetSession = ForgetSession.Load();
        }
        else if (lists.ForgetHelloDay is { Length: > 0 } day
                 && (day == DateTime.Today.ToString("yyyy-MM-dd") || day == DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")))
        {
            _forgetSession = new ForgetSessionData
            {
                Started = DateTime.Now,
                LastChat = DateTime.Now,
                Twitch = new ForgetSessionSide
                {
                    Hello = lists.ForgetHelloTwitch ?? new(),
                    Goodbye = lists.ForgetGoodbyeTwitch ?? new()
                },
                YouTube = new ForgetSessionSide
                {
                    Hello = lists.ForgetHelloYouTube ?? new(),
                    Goodbye = lists.ForgetGoodbyeYouTube ?? new()
                }
            };
        }

        PinForgetOwners();
        _forgetTwitch.LoadSession(_forgetSession.Twitch);
        _forgetYouTube.LoadSession(_forgetSession.YouTube);
        _buttonsWaiting = _forgetSession.ClearedAt != default;
        if (!_buttonsWaiting && _forgetSession.SessionEnded != default)
        {
            _streamEndedAt = _forgetSession.SessionEnded;
            if (DateTime.Now - _forgetSession.SessionEnded >= ForgetSession.QuietGap)
            {
                _streamEndedAt = null;
                _buttonsWaiting = true;
                _forgetSession.ClearedAt = DateTime.Now;
                _forgetSession.SessionEnded = default;
                WriteGreyLog();
                _forgetTwitch.EndQuiet();
                _forgetYouTube.EndQuiet();
                SaveForgetSession();
            }
        }
        if (_forgetSession.TwitchTitle.Length == 0)
            CatchUpStreamTitle();
        if (!ForgetSession.Exists)
            SaveForgetSession();
    }

    private void SaveForgetSession()
    {
        _forgetSessionTimer?.Stop();
        _forgetSession.Twitch = _forgetTwitch.SaveSession();
        _forgetSession.YouTube = _forgetYouTube.SaveSession();
        ForgetSession.Save(_forgetSession, wait: _appClosing);
    }

    private void SaveForgetSessionSoon()
    {
        if (_forgetSessionTimer == null)
        {
            _forgetSessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _forgetSessionTimer.Tick += (_, _) => SaveForgetSession();
        }

        if (!_forgetSessionTimer.IsEnabled)
            _forgetSessionTimer.Start();
    }

    private void CancelSessionEnd()
    {
        _streamEndedAt = null;
        if (_forgetSession.SessionEnded == default)
            return;
        _forgetSession.SessionEndHandled = _forgetSession.SessionEnded;
        _forgetSession.SessionEnded = default;
        SaveForgetSession();
    }

    private void ArmStreamEnd()
    {
        if (_buttonsWaiting || _streamEndedAt != null)
            return;
        _streamEndedAt = DateTime.Now;
        _forgetSession.SessionEnded = _streamEndedAt.Value;
        SaveForgetSession();
        StatusText.Text = "The stream ended. Buttons clear in 15 minutes.";
    }

    private void WriteGreyLog()
    {
        if (!_saveGreyLog)
            return;
        var twitch = GreyLogLines("Twitch", _forgetTwitch);
        var youtube = GreyLogLines("YouTube", _forgetYouTube);
        if (twitch.Count == 0 && youtube.Count == 0)
            return;
        try
        {
            Directory.CreateDirectory(ChatLog.Folder);
            var path = Path.Combine(ChatLog.Folder, "GreyButtons.log");
            var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var body = new StringBuilder();
            body.Append('[').Append(stamp).AppendLine("] session end");
            foreach (var line in twitch)
                body.AppendLine(line);
            foreach (var line in youtube)
                body.AppendLine(line);
            File.AppendAllText(path, body.ToString());
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static List<string> GreyLogLines(string room, ForgetMeNotBoard board)
    {
        var lines = new List<string>();
        if (board.GreyNames.Count == 0)
            return lines;
        lines.Add(room);
        foreach (var chip in board.GreyNames)
        {
            var note = ChatterNotes.For(chip.Name);
            var marks = new List<string>();
            if (note.Friend)
                marks.Add("friend");
            if (note.Nice)
                marks.Add("nice");
            if (note.Naughty)
                marks.Add("naughty");
            var text = (note.Text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            var number = chip.Person.Index > 0 ? chip.Person.Index.ToString() : "-";
            var extra = text.Length == 0 && marks.Count == 0
                ? ""
                : "  " + string.Join(", ", marks.Concat(text.Length == 0 ? Array.Empty<string>() : new[] { text }));
            lines.Add($"  {chip.Name}  {number}{extra}");
        }

        return lines;
    }

    private void ClearButtonsAfterStream()
    {
        WriteGreyLog();
        _streamEndedAt = null;
        _buttonsWaiting = true;
        _forgetTwitch.EndQuiet();
        _forgetYouTube.EndQuiet();
        _forgetOpenedGreen.Clear();
        _forgetSession.ClearedAt = DateTime.Now;
        _forgetSession.SessionEnded = default;
        _forgetSession.SessionEndHandled = _forgetSession.ClearedAt;
        SaveForgetSession();
        ReleasePick(scroll: false);
        RebuildPools();
        RenumberMessages();
        RefreshForgetViews();
        PaintForgetTab(_currentTab == "forget-me-not" || _floats.ContainsKey("forget-me-not"));
        StatusText.Text = "The stream ended 15 minutes ago. Buttons were cleared. Set a time to start again.";
        ConsiderForgetDayRoll(announceHold: false);
    }

    private static bool IsSessionEndAnnouncement(ChatMessage msg)
    {
        var announced = msg.IsSystemNotice || msg.IsStreamElements || ForgetMeNotBoard.IsBot(msg.User ?? "");
        if (!announced)
            return false;
        var text = msg.Text ?? "";
        if (text.Contains("been offline", StringComparison.OrdinalIgnoreCase)
            || text.Contains("offline for", StringComparison.OrdinalIgnoreCase))
            return false;
        return System.Text.RegularExpressions.Regex.IsMatch(
            text,
            @"\b(went offline|goes offline|gone offline|now offline|stream (?:has |is )?ended|stream is over)\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static bool IsTwitchLine(ChatMessage msg) =>
        msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase);

    private void ClearMessages_Click(object sender, RoutedEventArgs e)
    {
        RebuildFromTimer();
        if (_currentTab == "all")
            ScrollListToEnd(ChatList);
    }

    private void RebuildFromTimer()
    {
        ReleasePick(scroll: false);
        RebuildPools();
        RenumberMessages();
        if (_forgetMeNot && _historyReady)
            RescanForget();
        RefillUserPanel();
        UpdateResetButton();
    }


    private List<ChatMessage> VisibleMessages()
    {
        var list = new List<ChatMessage>();
        foreach (var msg in Messages)
        {
            if (InSetTime(msg))
                list.Add(msg);
        }
        return list;
    }

    private void PinForgetOwners()
    {
        var channel = HighlightChannelName().Trim().TrimStart('@', '#');
        var aliases = new List<string>();
        if (channel.Length > 0)
        {
            Add(channel);
            Add(MeName());
            foreach (var known in AlsoKnown())
                Add(known);
        }

        _forgetTwitch.SetOwner(channel, aliases);
        _forgetYouTube.SetOwner(YouTubeOwnerNick(), null);

        void Add(string? raw)
        {
            var name = (raw ?? "").Trim().TrimStart('@', '#');
            if (name.Length == 0 || aliases.Exists(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return;
            aliases.Add(name);
        }
    }

    // NAMES wins when this connection has a list: missing from that list turns the owner blue.
    // A saved OwnerInRoom flag is not evidence. Log replay covers YouTube and EventSub when there is no list.
    private void ApplyOwnerFromNames()
    {
        if (_irc == null || !_forgetMeNot || !_historyReady || _buttonsWaiting)
            return;
        PinForgetOwners();
        if (_forgetTwitch.Owner.Length == 0)
            return;
        if (!_irc.TryNames(_forgetTwitch.IsOwnerName, out var here))
            return;
        if (_forgetTwitch.OwnerInRoom == here)
            return;
        _forgetTwitch.SetOwnerInRoom(here);
        SaveForgetSession();
    }

    private string YouTubeOwnerNick() => YouTubeChannelNick(DefaultName(YouTubeVideos));

    private static string YouTubeChannelNick(string raw)
    {
        var value = (raw ?? "").Trim();
        if (value.Length == 0)
            return "";
        if (!value.Contains("://", StringComparison.Ordinal) && !value.Contains('.', StringComparison.Ordinal))
            return BareChannelNick(value);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return "";
        if (!uri.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase))
            return "";
        var seg = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (seg.Length == 0)
            return "";
        if (seg[0].StartsWith('@'))
            return BareChannelNick(seg[0]);
        if (seg.Length >= 2 && (seg[0].Equals("c", StringComparison.OrdinalIgnoreCase) || seg[0].Equals("user", StringComparison.OrdinalIgnoreCase)))
            return BareChannelNick(seg[1]);
        return "";
    }

    private static string BareChannelNick(string raw)
    {
        var nick = (raw ?? "").Trim().TrimStart('@');
        if (nick.Length == 0 || nick.Length > 40)
            return "";
        foreach (var c in nick)
        {
            if (char.IsWhiteSpace(c) || c is '/' or '?' or '#' or '&')
                return "";
        }

        return nick;
    }

    private IEnumerable<ChatMessage> OwnerRoomLog()
    {
        var channel = HighlightChannelName().Trim().TrimStart('@', '#');
        if (channel.Length == 0 || _forgetTwitch.Owner.Length == 0)
            yield break;
        var days = new List<DateTime> { DateTime.Today };
        if (_windowStart.Date < DateTime.Today)
            days.Add(_windowStart.Date);
        foreach (var day in days)
        {
            foreach (var line in IrcLog.ReadChatHistory(channel, day))
            {
                if (line.Kind is not (IrcChatKind.Join or IrcChatKind.Part))
                    continue;
                var login = (line.Login ?? "").Trim();
                var display = (line.Display ?? "").Trim();
                if (!_forgetTwitch.IsOwnerName(login) && !_forgetTwitch.IsOwnerName(display))
                    continue;
                var at = line.At.LocalDateTime;
                var shown = display.Length > 0 ? display : login;
                if (shown.Length == 0)
                    continue;
                yield return new ChatMessage
                {
                    Platform = "twitch",
                    Login = login.Length > 0 ? login : shown,
                    User = shown,
                    Time = at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    ChannelRole = line.Kind == IrcChatKind.Join ? "irc-join" : "irc-part",
                    Text = shown + (line.Kind == IrcChatKind.Join ? " joined" : " left")
                };
            }
        }
    }

    private void SyncOwnNicks()
    {
        var names = new List<string>();
        Add(ForgetMeBox?.Text);
        foreach (var known in AlsoKnown())
            Add(known);
        Add(EventSubAuth.Ready()?.Login);
        Add(IrcAuth.Ready()?.Login);
        _forgetTwitch.SetOwn(names);
        _forgetYouTube.SetOwn(names);

        void Add(string? raw)
        {
            var name = (raw ?? "").Trim().TrimStart('@');
            if (name.Length == 0 || names.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return;
            names.Add(name);
        }
    }

    private void NoteForgetLive(ChatMessage msg)
    {
        if (_buttonsWaiting)
            return;
        SyncOwnNicks();
        PinForgetOwners();
        var at = LogStamp.TryRead(msg.Time, out var stamp) ? stamp : DateTime.Now;
        if (at < _windowStart)
            return;
        if (IsSessionEndAnnouncement(msg))
        {
            ArmStreamEnd();
            ConsiderForgetDayRoll(announceHold: false);
            return;
        }

        if (msg.ChannelRole is not ("irc-join" or "irc-part"))
        {
            if (IsTwitchLine(msg) && at > _forgetSession.LastTwitch)
                _forgetSession.LastTwitch = at;
            if (at > _forgetSession.LastChat)
                _forgetSession.LastChat = at;
        }
        bool greeted;
        bool recolored;
        var board = BoardFor(msg);
        if (board == null)
            greeted = NotePresence(msg, out recolored);
        else
            greeted = NotePresence(msg, out recolored);
        if (greeted || recolored || _forgetTwitch.HasArrivals || _forgetYouTube.HasArrivals)
            SaveForgetSession();
        else
            SaveForgetSessionSoon();
        PlayForgetArrivals();
        if (recolored || greeted)
            RefreshForgetSpeech();
        else
            NoteForgetCue(msg);
    }

    private void ForgetQuietTick()
    {
        if (_streamEndedAt == null || DateTime.Now - _streamEndedAt.Value < ForgetSession.QuietGap)
            return;
        ClearButtonsAfterStream();
    }

    private void ForgetWindowTick()
    {
        if (!_historyReady)
            return;

        if (!ForgetWindow.IsDropDownOpen)
            FillForgetWindow();
        ConsiderForgetDayRoll(announceHold: true);

        var today = DateTime.Today;
        if (_openLogDay == default || _openLogDay == today)
            return;
        _openLogDay = today;
    }

    private void ConsiderForgetDayRoll(bool announceHold)
    {
        if (!_historyReady || _dayRollBusy)
            return;
        var boundary = LatestDayBoundary(_windowStart, DateTime.Now);
        if (boundary <= _windowStart)
            return;
        if (StreamHoldsDay())
        {
            if (announceHold && !_forgetRollPending && _dayHeldFor != boundary)
            {
                _dayHeldFor = boundary;
                StatusText.Text = $"It is {boundary:h tt}, but the stream is still on. Buttons stay until 15 minutes after it ends.";
            }
            return;
        }

        _ = RollForgetDayAsync(boundary);
    }

    private async Task RollForgetDayAsync(DateTime boundary)
    {
        if (_dayRollBusy)
            return;
        _dayRollBusy = true;
        try
        {
            if (!_historyReady || boundary <= _windowStart || StreamHoldsDay())
                return;
            var text = $"It is {boundary:h tt}. Buttons and green arrivals now start at {boundary:MMMM d, h tt}.";
            await ApplyWindowStartAsync(boundary, manual: false, banner: text);
            if (_windowStart != TruncateHour(boundary))
                return;
            RebuildFromTimer();
            RefreshNotes();
        }
        finally
        {
            _dayRollBusy = false;
        }
    }

    private void PlayForgetArrivals()
    {
        var notes = new List<string>();
        foreach (var name in _forgetTwitch.TakeArrivals())
            notes.Add(Highlights.ArrivalNote(name));
        foreach (var name in _forgetYouTube.TakeArrivals())
            notes.Add(Highlights.ArrivalNote(name));
        if (!_forgetArrivalBell || notes.Count == 0)
            return;
        Highlights.PlayNotes(notes);
    }

    private bool NotePresence(ChatMessage msg, out bool recolored, bool liveRoom = true)
    {
        recolored = false;
        var board = BoardFor(msg);
        if (board == null)
            return false;
        var listed = board.NotePresence(msg, out recolored, liveRoom);
        if (liveRoom && !board.Quiet && board.OwnerMentionedGoodbye && ReferenceEquals(board, _forgetTwitch))
            ApplyOwnerFromNames();
        return listed;
    }

    private ForgetMeNotBoard? BoardFor(ChatMessage msg)
    {
        if (msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
            return _forgetTwitch;
        if (msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
            return _forgetYouTube;
        return null;
    }

    private ForgetMeNotBoard ActiveForget()
    {
        return _forgetPlatform == "youtube" ? _forgetYouTube : _forgetTwitch;
    }

    private ForgetMeNotBoard ForgetBoardForName(string name)
    {
        var active = ActiveForget();
        if (active.Knows(name))
            return active;
        var other = ReferenceEquals(active, _forgetTwitch) ? _forgetYouTube : _forgetTwitch;
        return other.Knows(name) ? other : active;
    }

    private void ForgetPlatform_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string platform })
            return;

        _forgetPlatform = platform;
        ShowForgetPlatform();
        RefreshForgetViews();
    }

    private void ShowForgetPlatform()
    {
        HighlightTab(ForgetTwitch, _forgetPlatform == "twitch");
        HighlightTab(ForgetYouTube, _forgetPlatform == "youtube");
        var youtube = _forgetPlatform == "youtube";
        ForgetGreen.ItemsSource = youtube ? _forgetYouTubeGreen : _forgetTwitchGreen;
        ForgetBlue.ItemsSource = youtube ? _forgetYouTubeBlue : _forgetTwitchBlue;
        ForgetGrey.ItemsSource = youtube ? _forgetYouTubeGrey : _forgetTwitchGrey;
        ForgetPink.ItemsSource = youtube ? _forgetYouTubePink : _forgetTwitchPink;
        RefreshForgetCounts();
    }

    private void ForgetName_Click(object sender, RoutedEventArgs e)
    {
        if (_forgetDragged)
        {
            _forgetDragged = false;
            return;
        }

        if (sender is not Button { DataContext: ForgetChip chip })
            return;

        AppendForgetToken("@" + chip.Name);
    }

    private void ForgetName_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { DataContext: ForgetChip chip } button)
            return;

        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
        {
            button.ContextMenu = null;
            AppendForgetToken("@" + chip.Name);
            return;
        }

        var nick = (chip.Name ?? "").Trim().TrimStart('@');
        if (nick.Length == 0)
            return;

        // Same shape as the IRC nick list: a nick with no chat line still opens the menu.
        // A real line, when one exists on this board, supplies the message id Reply needs.
        var message = FindMessageByNick(nick, _forgetPlatform) ?? new ChatMessage
        {
            User = nick,
            Platform = _forgetPlatform
        };
        if (string.IsNullOrWhiteSpace(message.Platform))
            message.Platform = _forgetPlatform;
        OpenUserMenu(nick, message, button, false);
    }

    private readonly List<Image> _forgetButtonGifs = new();

    private void ForgetButtons_Click(object sender, RoutedEventArgs e)
    {
        if (ForgetButtonsPopup.IsOpen)
        {
            ForgetButtonsPopup.IsOpen = false;
            return;
        }

        PaintForgetButtons();
        ForgetButtonsPopup.IsOpen = true;
    }

    private void ForgetButtonsClose_Click(object sender, RoutedEventArgs e) => ForgetButtonsPopup.IsOpen = false;

    private void PaintForgetButtons()
    {
        StopForgetButtonGifs();
        _forgetButtonGifs.Clear();
        ForgetButtonWrap.Children.Clear();
        EmoteCatalog.Reload();
        foreach (var tail in ForgetCustomButtons)
        {
            tail.RefreshPicture();
            ForgetButtonWrap.Children.Add(ForgetPopupButton(tail));
        }

        ForgetButtonsEmpty.Visibility = ForgetCustomButtons.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (ForgetButtonsPopup.IsOpen)
            PlayForgetButtonGifs();
    }

    private void PlayForgetButtonGifs()
    {
        if (!ForgetButtonsPopup.IsOpen)
            return;
        foreach (var image in _forgetButtonGifs)
        {
            if (image.Tag is string path)
                PlayGif(image, path, true);
        }
    }

    private void StopForgetButtonGifs()
    {
        foreach (var image in _forgetButtonGifs)
        {
            if (image.Tag is string path)
                PlayGif(image, path, false);
        }
    }

    private Button ForgetPopupButton(ForgetTail tail)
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
                _forgetButtonGifs.Add(image);
            row.Children.Add(image);
        }

        if (tail.Face == null || path != null)
            row.Children.Add(new TextBlock { Text = tail.Label, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Emoji") });
        var button = new Button
        {
            Content = row,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 4, 4),
            ToolTip = tail.Tip
        };
        button.Click += (_, _) =>
        {
            AppendForgetToken(tail.Insert);
            LoadCreateFrom(tail);
        };
        button.PreviewMouseRightButtonUp += ForgetCustom_RightClick;
        button.DataContext = tail;
        return button;
    }

    private void RefreshCustomPopups()
    {
        if (ForgetButtonsPopup.IsOpen)
            PaintForgetButtons();
        if (ReplyButtonsPopup.IsOpen)
            PaintReplyCustomButtons();
        IrcComposer.RefreshButtons();
        PracticeComposer.RefreshButtons();
        UpdateCreateHint();
    }

    private static string? CustomButtonProblem(string text)
    {
        EmoteCatalog.Reload();
        if (!EmoteCatalog.TrySplitButton(text, out var label, out var insert, out _))
            return "Type a name for the custom button.";
        if (insert.Length > 500)
            return "That button is over the Twitch limit of 500 characters.";
        if (EmoteCatalog.IsEmoteName(label))
            return "A custom button can't be named after an emote or emoji.";
        return null;
    }

    private void EmoteCreate_Click(object sender, RoutedEventArgs e)
    {
        var text = (EmoteCreateBox.Text ?? "").Trim();
        var problem = CustomButtonProblem(text);
        if (problem != null)
        {
            StatusText.Text = problem;
            return;
        }

        EmoteCatalog.TrySplitButton(text, out var label, out _, out _);
        var old = FindCustomButton(label);
        if (old != null && old.Source.Equals(text, StringComparison.Ordinal))
        {
            StatusText.Text = "That custom button is already there.";
            return;
        }

        if (old != null)
            ForgetCustomButtons[ForgetCustomButtons.IndexOf(old)] = new ForgetTail(text);   // same name: Create replaces it
        else
            ForgetCustomButtons.Add(new ForgetTail(text));
        EmoteCreateBox.Text = "";
        if (_saveReady)
            SaveFavoriteLists();
        StatusText.Text = old != null ? $"Updated {label}." : $"Added {label}.";
        RefreshCustomPopups();
    }

    private ForgetTail? FindCustomButton(string label) => label.Length == 0
        ? null
        : ForgetCustomButtons.FirstOrDefault(item => item.Label.Equals(label, StringComparison.OrdinalIgnoreCase));

    // The button whose name is the first word in the Create box, or null.
    private ForgetTail? CreateBoxMatch()
    {
        var text = (EmoteCreateBox.Text ?? "").Trim();
        return EmoteCatalog.TrySplitButton(text, out var label, out _, out _) ? FindCustomButton(label) : null;
    }

    // Typing a saved name shows its whole string under the box. Tab or a click loads it to edit; it never types for you.
    private void UpdateCreateHint()
    {
        if (EmoteCreateHint == null || EmoteCreateBox == null)
            return;
        var match = CreateBoxMatch();
        if (match == null)
        {
            EmoteCreateHint.Visibility = Visibility.Collapsed;
            EmoteCreateHint.Text = "";
            return;
        }

        var text = (EmoteCreateBox.Text ?? "").Trim();
        EmoteCreateHint.Text = match.Source.Equals(text, StringComparison.Ordinal)
            ? $"Editing {match.Label}. Create saves your changes."
            : $"Saved: {match.Source}    (Tab or click to load it. Create replaces it.)";
        EmoteCreateHint.ToolTip = match.Source;
        EmoteCreateHint.Visibility = Visibility.Visible;
    }

    private bool LoadCreateMatch()
    {
        var match = CreateBoxMatch();
        if (match == null || match.Source.Equals((EmoteCreateBox.Text ?? "").Trim(), StringComparison.Ordinal))
            return false;
        EmoteCreateBox.Text = match.Source;
        EmoteCreateBox.CaretIndex = EmoteCreateBox.Text.Length;
        EmoteCreateBox.Focus();
        return true;
    }

    // A custom button clicked while the Emotes panel is open also puts its whole string in Create to edit.
    private void LoadCreateFrom(ForgetTail tail)
    {
        if (!EmotePickerPopup.IsOpen)
            return;
        EmoteCreateBox.Text = tail.Source;
        EmoteCreateBox.CaretIndex = EmoteCreateBox.Text.Length;
        UpdateCreateHint();
    }

    private void EmoteCreate_TextChanged(object sender, TextChangedEventArgs e) => UpdateCreateHint();

    private void EmoteCreate_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None && LoadCreateMatch())
            e.Handled = true;
        else if (e.Key == Key.Enter)
        {
            EmoteCreate_Click(sender, e);
            e.Handled = true;
        }
    }

    private void EmoteCreateHint_Click(object sender, MouseButtonEventArgs e)
    {
        if (LoadCreateMatch())
            e.Handled = true;
    }

    // Only our emote tiles. Plain text (including moving a selection inside the box) is left to the TextBox.
    private static string? DraggedToken(IDataObject data)
    {
        var token = data.GetDataPresent(EmoteDragFormat) ? (data.GetData(EmoteDragFormat) as string)?.Trim() : null;
        return string.IsNullOrEmpty(token) ? null : token;
    }

    // Preview events: TextBox handles DragOver and Drop itself, so the plain events never reach us.
    private void EmoteCreate_DragOver(object sender, DragEventArgs e)
    {
        if (DraggedToken(e.Data) == null)
            return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void EmoteCreate_Drop(object sender, DragEventArgs e)
    {
        var token = DraggedToken(e.Data);
        if (token == null)
            return;
        e.Handled = true;
        var box = EmoteCreateBox;
        box.Focus();
        box.Select(DropIndex(box, e.GetPosition(box)), 0);
        InsertTextBoxToken(box, token);   // adds a space on either side when needed
    }

    // The character gap nearest the drop point, so a drop lands where the mouse is.
    private static int DropIndex(TextBox box, Point point)
    {
        var text = box.Text ?? "";
        var length = text.Length;
        var index = box.GetCharacterIndexFromPoint(point, true);
        if (index < 0)
            return length;
        var lead = box.GetRectFromCharacterIndex(index);
        var trail = box.GetRectFromCharacterIndex(index, true);
        if (point.X > (lead.Left + trail.Left) / 2)
            index++;
        index = Math.Clamp(index, 0, length);
        // Never land inside an emoji: step past a low surrogate, variation selector, or zero-width joiner.
        while (index > 0 && index < length
               && (char.IsLowSurrogate(text[index]) || text[index] == '\uFE0F' || text[index] == '\u200D'
                   || text[index - 1] == '\u200D'))
            index++;
        return index;
    }

    private void ForgetCustom_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != ModifierKeys.Shift)
            return;
        if (sender is not Button { DataContext: ForgetTail tail })
            return;

        RemoveCustomButton(tail.Label);
        e.Handled = true;
    }

    private void RemoveCustomButton(string label)
    {
        var tail = ForgetCustomButtons.FirstOrDefault(item => item.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
        if (tail == null || !ForgetCustomButtons.Remove(tail))
            return;
        if (_saveReady)
            SaveFavoriteLists();
        StatusText.Text = $"Removed {tail.Label}.";
        RefreshCustomPopups();
    }

    private void ForgetClear_Click(object sender, RoutedEventArgs e)
    {
        ForgetLine.Text = "";
        ArmForgetCopy(false);
        SaveForgetDraft();
    }

    private void AppendForgetToken(string token)
    {
        var text = ForgetLine.Text ?? "";
        if (token.StartsWith('@') && text.Contains(token, StringComparison.OrdinalIgnoreCase))
            return;

        InsertTextBoxToken(ForgetLine, token);
        SaveForgetDraft();
    }

    private bool _emoteFilling;
    private int _emoteTierTicket;
    private string _emotePaintKey = "";

    private void PreloadEmotePanels()
    {
        if (EmoteTiles.Children.Count == 0)
            ShowEmoteGroup(_emoteGroup);
        IrcComposer.PreloadEmotes();
        PracticeComposer.PreloadEmotes();
        TwitchEmotePicker.Preload();
        DuoTwitchEmotePicker.Preload();
    }

    private void EmotePicker_Click(object sender, RoutedEventArgs e)
    {
        _replyEmoteBox = null;
        CloseReplyMinorPopups();
        if (EmotePickerPopup.IsOpen)
        {
            EmotePickerPopup.IsOpen = false;
            return;
        }

        OpenEmoteCatalogCore();
    }

    private void OpenEmoteCatalogCore()
    {
        EmoteCatalog.Reload();
        foreach (var button in ForgetCustomButtons)
            button.RefreshPicture();
        ShowEmoteGroup(_emoteGroup);
        EmotePickerPopup.IsOpen = true;
        var ticket = ++_emoteTierTicket;
        _ = RefreshEmoteTiers(ticket);
    }

    private async Task RefreshEmoteTiers(int ticket)
    {
        var changed = await EmoteCatalog.RefreshTiersAsync();
        if (!changed || ticket != _emoteTierTicket || !EmotePickerPopup.IsOpen || _emoteGroup != "Channel")
            return;
        _emotePaintKey = "";
        PaintEmoteTiles();
    }

    private void EmotePickerClose_Click(object sender, RoutedEventArgs e) => EmotePickerPopup.IsOpen = false;

    // However the Emotes panel closes, empty its boxes so it opens fresh and unfiltered next time.
    private void EmotePickerPopup_Closed(object? sender, EventArgs e)
    {
        EmoteSearch.Text = "";   // EmoteSearch_Changed repaints the tiles unfiltered
        EmoteCreateBox.Text = "";
        UpdateCreateHint();
    }

    private void EmoteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group })
            ShowEmoteGroup(group);
    }

    private void ShowEmoteGroup(string group)
    {
        _emoteGroup = group;
        HighlightTab(EmoteRecent, group == "Recent");
        HighlightTab(EmoteChannel, group == "Channel");
        HighlightTab(EmoteEmoji, group == "Emoji");
        HighlightTab(EmoteAscii, group == "ASCII");
        var categories = group switch
        {
            "Emoji" => EmoteCatalog.EmojiCategories(),
            "ASCII" => EmoteCatalog.AsciiCategories(),
            _ => Array.Empty<string>()
        };
        _emoteFilling = true;
        EmoteCategory.Items.Clear();
        EmoteCategory.Items.Add("All");
        foreach (var category in categories)
            EmoteCategory.Items.Add(category);
        EmoteCategory.SelectedIndex = 0;
        EmoteCategory.Visibility = categories.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _emoteFilling = false;
        PaintEmoteTiles();
    }

    private void EmoteCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_emoteFilling)
            PaintEmoteTiles();
    }

    private void EmoteSearch_Changed(object sender, TextChangedEventArgs e) => PaintEmoteTiles();

    private void PaintEmoteTiles()
    {
        if (EmoteTiles == null)
            return;
        var query = EmoteSearch.Text?.Trim() ?? "";
        var category = EmoteCategory.SelectedItem as string ?? "All";
        var key = _emoteGroup + "\n" + category + "\n" + query;
        if (key == _emotePaintKey && EmoteTiles.Children.Count > 0)
            return;
        _emotePaintKey = key;
        EmoteTiles.Children.Clear();
        EmoteTileAnimator.Request();
        var shown = 0;
        if (_emoteGroup == "Channel")
        {
            foreach (var section in EmoteCatalog.ChannelSections())
            {
                var tiles = section.Tiles.Where(tile => EmoteMatches(tile, query)).ToList();
                if (tiles.Count == 0)
                    continue;
                EmoteTiles.Children.Add(EmoteTierBar(section.Title));
                var wrap = new WrapPanel();
                foreach (var tile in tiles)
                {
                    wrap.Children.Add(EmoteTileButton(tile));
                    shown++;
                }

                EmoteTiles.Children.Add(wrap);
            }
        }
        else
        {
            IEnumerable<EmoteTile> tiles = _emoteGroup switch
            {
                "Recent" => _emoteRecent.Select(EmoteCatalog.Describe),
                "Emoji" => EmoteCatalog.Emoji(),
                _ => EmoteCatalog.Ascii()
            };
            if (!category.Equals("All", StringComparison.OrdinalIgnoreCase))
                tiles = tiles.Where(tile => tile.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
            var wrap = new WrapPanel();
            foreach (var tile in tiles.Where(tile => EmoteMatches(tile, query)))
            {
                wrap.Children.Add(EmoteTileButton(tile));
                shown++;
            }

            EmoteTiles.Children.Add(wrap);
        }

        EmoteCount.Text = shown == 1 ? "1" : $"{shown}";
    }

    internal static bool EmoteMatches(EmoteTile tile, string query) =>
        query.Length == 0
        || tile.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || tile.Token.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static readonly SolidColorBrush EmoteTierBrush = MakeEmoteTierBrush();

    private static SolidColorBrush MakeEmoteTierBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0x9B, 0x65, 0xFF));
        brush.Freeze();
        return brush;
    }

    internal static Border EmoteTierBar(string title) => new()
    {
        Background = EmoteTierBrush,
        CornerRadius = new CornerRadius(4),
        Margin = new Thickness(0, 2, 4, 6),
        Padding = new Thickness(10, 5, 10, 5),
        Child = new TextBlock
        {
            Text = "▼  " + title,
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold
        }
    };

    private Button EmoteTileButton(EmoteTile tile) => EmoteTileButton(tile, UseEmote);

    internal static Button EmoteTileButton(EmoteTile tile, Action<EmoteTile> use, bool animate = false)
    {
        var button = new Button
        {
            Tag = tile.Token,
            ToolTip = tile.Name == tile.Token ? tile.Name : $"{tile.Name}    {tile.Token}",
            Margin = new Thickness(0, 0, 4, 4),
            Padding = new Thickness(4),
            MinWidth = 36,
            MinHeight = 36
        };
        if (tile.Face != null)
        {
            button.Content = new Image
            {
                Width = 32,
                Height = 32,
                Stretch = Stretch.Uniform,
                Source = tile.Face
            };
        }
        else if (!string.IsNullOrEmpty(tile.Picture))
        {
            var path = tile.Picture;
            var image = new Image
            {
                Width = 32,
                Height = 32,
                Stretch = Stretch.Uniform,
                Tag = path,
                Source = EmoteCatalog.Frame(path)
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
            RenderOptions.SetCachingHint(image, CachingHint.Cache);
            if (animate)
                PlayGif(image, path, true);
            else
            {
                image.MouseEnter += (_, _) => PlayGif(image, path, true);
                image.MouseLeave += (_, _) => PlayGif(image, path, false);
            }
            button.Content = image;
        }
            else
            {
                button.Content = new TextBlock
                {
                    Text = tile.Group == "ASCII" ? tile.Name : tile.Token,
                    FontFamily = new FontFamily("Segoe UI Emoji"),
                    FontSize = tile.Group == "ASCII" ? 13 : 20
                };
                if (tile.Group == "ASCII")
                    button.ToolTip = AsciiPopout(tile.Token);
            }

        button.Click += (_, _) => use(tile);

        Point? origin = null;
        button.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(button);
        button.PreviewMouseLeftButtonUp += (_, _) => origin = null;
        button.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || origin == null)
                return;
            var now = e.GetPosition(button);
            if (Math.Abs(now.X - origin.Value.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - origin.Value.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            origin = null;
            button.ReleaseMouseCapture();   // so the tile does not stay pressed and no Click fires after the drag
            var data = new DataObject(EmoteDragFormat, tile.Token);
            data.SetText(tile.Token);   // text fallback for other drop targets
            DragDrop.DoDragDrop(button, data, DragDropEffects.Copy);
        };
        return button;
    }

    internal const string EmoteDragFormat = "BluberryJam.Emote";

    internal double ChatTextSize(bool irc) => irc ? IrcRowFont : MessageFontSize;

    private static ToolTip AsciiPopout(string glyph)
    {
        var text = new TextBlock { Text = glyph, TextWrapping = TextWrapping.NoWrap };
        var tip = new ToolTip { Content = text, Padding = new Thickness(10, 6, 10, 6) };
        tip.Opened += (_, _) =>
        {
            if (Application.Current?.MainWindow is not MainWindow window)
                return;
            var irc = tip.PlacementTarget is DependencyObject source && HasAncestor<IrcCompose>(source);
            text.FontFamily = window.FontFamily;
            text.FontSize = window.ChatTextSize(irc);
            if (window.TryFindResource("ThemeText") is Brush ink)
                text.Foreground = ink;
            if (window.TryFindResource("ThemeWindow") is Brush paper)
                tip.Background = paper;
            if (window.TryFindResource("ThemeBorder") is Brush edge)
                tip.BorderBrush = edge;
        };
        return tip;
    }

    private static bool HasAncestor<T>(DependencyObject source) where T : DependencyObject
    {
        var current = source;
        while (current != null)
        {
            if (current is T)
                return true;
            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    internal void OpenAsciiFile()
    {
        try
        {
            var path = EmoteCatalog.AsciiFile();
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            StatusText.Text = "Opened ascii_emotes.txt. Save it, then come back. A line is | name | the faces | under a ### Category ### heading.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "Could not open ascii_emotes.txt.";
        }
    }

    private void EditAscii_Click(object sender, RoutedEventArgs e) => OpenAsciiFile();

    private void RefreshAsciiPicker()
    {
        if (!EmoteCatalog.AsciiNewer())
            return;
        if (EmotePickerPopup.IsOpen && _emoteGroup == "ASCII")
            PaintEmoteTiles();
        IrcComposer.RefreshAscii();
        TwitchEmotePicker.RefreshAscii();
        DuoTwitchEmotePicker.RefreshAscii();
    }

    private readonly DispatcherTimer _chatGifTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Dictionary<Image, ChatGifSlot> _chatGifs = new();
    private readonly Dictionary<string, (ImageSource[] Frames, int[] Delays)> _chatGifClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _chatGifPending = new(StringComparer.OrdinalIgnoreCase);

    private void ChatImage_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image image)
            WatchChatGif(image);
    }

    private void ChatImage_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image image)
            _chatGifs.Remove(image);
    }

    private void ChatImage_Context(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image image)
            WatchChatGif(image);
    }

    private void WatchChatGif(Image image)
    {
        var url = (image.DataContext as ChatPiece)?.ImageUrl ?? "";
        if (!url.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
        {
            if (_chatGifs.Remove(image))
                image.ClearValue(Image.SourceProperty);
            return;
        }

        _chatGifs[image] = new ChatGifSlot(url);
        EnsureChatGif(url);
        EnsureGifTimer();
    }

    private void HoldGifs(bool hold)
    {
        _gifHold = hold;
        if (hold)
            _chatGifTimer.Stop();
        else
            EnsureGifTimer();
    }

    private void EnsureGifTimer()
    {
        if (_gifHold)
            return;
        if (_chatGifs.Count > 0 && ChatListsOnScreen() && !_chatGifTimer.IsEnabled)
            _chatGifTimer.Start();
    }

    private bool ChatListsOnScreen()
    {
        return PageOnScreen(LogHost)
            || PageOnScreen(DuoTwitchPane)
            || PageOnScreen(DuoYouTubePane)
            || PageOnScreen(TwitchIrcPage)
            || PageOnScreen(UserPanel)
            || PageOnScreen(LogViewerPage)
            || PageOnScreen(HighlightsPage);
    }

    private static bool PageOnScreen(FrameworkElement page)
    {
        return page.Visibility == Visibility.Visible && page.IsVisible;
    }

    private void EnsureChatGif(string url)
    {
        if (_chatGifClips.ContainsKey(url) || !_chatGifPending.Add(url))
            return;
        Task.Run(() =>
        {
            var clip = EmoteCatalog.GifClip(url);
            Dispatcher.BeginInvoke(() =>
            {
                _chatGifPending.Remove(url);
                if (clip != null)
                    _chatGifClips[url] = clip.Value;
            });
        });
    }

    private void AdvanceChatGifs()
    {
        if (_chatGifs.Count == 0 || !ChatListsOnScreen())
        {
            _chatGifTimer.Stop();
            return;
        }

        var now = Environment.TickCount64;
        var nextDue = long.MaxValue;
        var drawing = false;
        List<Image>? gone = null;
        foreach (var pair in _chatGifs)
        {
            var image = pair.Key;
            if (image.Parent == null)
            {
                gone ??= new List<Image>();
                gone.Add(image);
                continue;
            }

            if (!image.IsVisible)
                continue;

            drawing = true;
            var slot = pair.Value;
            if (!_chatGifClips.TryGetValue(slot.Url, out var clip) || clip.Frames.Length == 0)
            {
                nextDue = Math.Min(nextDue, now + 40);
                continue;
            }

            if (now < slot.Next)
            {
                nextDue = Math.Min(nextDue, slot.Next);
                continue;
            }

            var index = slot.Index % clip.Frames.Length;
            var frame = clip.Frames[index];
            if (!ReferenceEquals(image.Source, frame))
                image.Source = frame;
            var delay = clip.Delays[index];
            slot.Index = index + 1;
            slot.Next = now + delay;
            nextDue = Math.Min(nextDue, slot.Next);
        }

        if (gone != null)
        {
            foreach (var image in gone)
                _chatGifs.Remove(image);
        }

        if (!drawing)
        {
            _chatGifTimer.Stop();
            return;
        }

        var wait = nextDue == long.MaxValue ? 40 : Math.Max(1, nextDue - Environment.TickCount64);
        _chatGifTimer.Interval = TimeSpan.FromMilliseconds(Math.Min(wait, 1000));
    }

    private sealed class ChatGifSlot
    {
        public ChatGifSlot(string url) => Url = url;
        public string Url { get; }
        public int Index { get; set; }
        public long Next { get; set; }
    }

    internal static void PlayGif(Image image, string path, bool play)
    {
        if (play && path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            ImageBehavior.SetAnimatedSource(image, EmoteCatalog.Movie(path));
        else
        {
            ImageBehavior.SetAnimatedSource(image, null);
            image.Source = EmoteCatalog.Frame(path);
        }
    }

    internal static void PlayEmoteGifs(DependencyObject root, bool play)
    {
        if (root is Image image && image.Tag is string path)
        {
            PlayGif(image, path, play);
            return;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            PlayEmoteGifs(VisualTreeHelper.GetChild(root, i), play);
    }

    internal static bool InsertTextBoxToken(TextBox box, string token, int maxLength = 0)
    {
        var text = box.Text ?? "";
        int start;
        int end;
        if (box.SelectionLength > 0)
        {
            start = box.SelectionStart;
            end = start + box.SelectionLength;
        }
        else
        {
            start = box.CaretIndex;
            if (start < 0 || start > text.Length)
                start = text.Length;
            end = start;
        }

        var before = text[..start];
        var after = text[end..];
        var gap = before.Length > 0 && !char.IsWhiteSpace(before[^1]) ? " " : "";
        var tail = after.Length > 0 && !char.IsWhiteSpace(after[0]) ? " " : "";
        var inserted = gap + token + tail;
        var next = before + inserted + after;
        if (maxLength > 0 && next.Length > maxLength)
            return false;
        box.Text = next;
        box.CaretIndex = before.Length + inserted.Length;
        box.SelectionLength = 0;
        box.Focus();
        return true;
    }

    private static void InsertReplyToken(TextBox box, string token) => InsertTextBoxToken(box, token);

    private void UseEmote(EmoteTile tile)
    {
        if (_replyEmoteBox != null)
        {
            var box = _replyEmoteBox;
            var keepOpen = IsNoRoomBox(box);   // No Room is for editing: stay open and aimed at it
            if (!keepOpen)
                _replyEmoteBox = null;
            InsertReplyToken(box, tile.Token);
            if (!keepOpen)
                EmotePickerPopup.IsOpen = false;
            NoteEmoteRecent(tile.Token);
            SaveReplyEmoteTarget(box);
            StatusText.Text = keepOpen ? $"Added {tile.Name} to No Room." : $"Added {tile.Name} to the reply.";
            return;
        }

        EmotePreview.Text = tile.Token;
        EmotePreview.ToolTip = tile.Name == tile.Token ? tile.Name : $"{tile.Name}    {tile.Token}";
        AppendForgetToken(tile.Token);
        _emoteRecent.RemoveAll(item => item.Equals(tile.Token, StringComparison.Ordinal));
        _emoteRecent.Insert(0, tile.Token);
        if (_emoteRecent.Count > 30)
            _emoteRecent.RemoveAt(30);
        if (_saveReady)
            SaveFavoriteLists();
        StatusText.Text = $"Added {tile.Name} to the line.";
    }

    private void ForgetName_Down(object sender, MouseButtonEventArgs e)
    {
        _forgetDragOrigin = e.GetPosition(null);
        _forgetDragged = false;
        _forgetTouch = e.StylusDevice != null || e.Device is TouchDevice;
    }

    private void ForgetName_Move(object sender, MouseEventArgs e)
    {
        if (_forgetTouch || e.LeftButton != MouseButtonState.Pressed || sender is not Button button || button.DataContext is not ForgetChip chip)
            return;
        if (ActiveForget().IsPinned(chip.Person))
            return;

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _forgetDragOrigin.X) < 8 && Math.Abs(pos.Y - _forgetDragOrigin.Y) < 8)
            return;

        _forgetDragged = true;
        DragDrop.DoDragDrop(button, new DataObject("BluberryJam.ForgetChip", chip), DragDropEffects.Move);
    }

    private void ForgetName_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_forgetTouch || _forgetDragged || sender is not Button { DataContext: ForgetChip chip })
            return;

        var pos = e.GetPosition(null);
        var dx = pos.X - _forgetDragOrigin.X;
        var dy = pos.Y - _forgetDragOrigin.Y;
        if (Math.Abs(dx) < 48 || Math.Abs(dx) < Math.Abs(dy))
            return;
        if (ActiveForget().IsPinned(chip.Person))
            return;

        _forgetDragged = true;
        ActiveForget().Nudge(chip, dx > 0 ? 1 : -1);
        RefreshForgetSpeech();
        SaveForgetSessionSoon();
    }

    private void ForgetColumn_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent("BluberryJam.ForgetChip") ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void ForgetColumn_Drop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string state })
            return;
        if (e.Data.GetData("BluberryJam.ForgetChip") is not ForgetChip chip)
            return;
        if (ActiveForget().IsPinned(chip.Person))
        {
            e.Handled = true;
            return;
        }

        ActiveForget().Move(chip.Person, state);
        RefreshForgetSpeech();
        SaveForgetSessionSoon();
        e.Handled = true;
    }

    private void ForgetMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode })
            return;

        SaveForgetDraft();
        _forgetHello = mode == "hello";
        ArmForgetCopy(false);
        ShowForgetBuilder();
    }

    private void ForgetBuild_Click(object sender, RoutedEventArgs e)
    {
        var stack = _forgetHello ? _forgetHelloUndo : _forgetGoodbyeUndo;
        stack.Add(ForgetLine.Text ?? "");
        if (stack.Count > 20)
            stack.RemoveAt(0);

        var prefix = ForgetPrefix.SelectedItem as string ?? "";
        var board = ActiveForget();
        ForgetLine.Text = _forgetHello ? board.BuildHello(prefix) : board.BuildGoodbye(prefix);
        SaveForgetDraft();
        if ((ForgetLine.Text ?? "").Trim().Length > 0)
            ArmForgetCopy(true);
    }

    private string FillChatBoxes(string text)
    {
        var line = text.Length > IrcMonitor.MessageLimit ? text[..IrcMonitor.MessageLimit] : text;
        DuoTwitchBox.Text = line;
        DuoTwitchBox.CaretIndex = DuoTwitchBox.Text.Length;
        IrcComposer.SetLine(line, focus: false);
        var clipped = line.Length < text.Length
            ? $" The boxes keep the first {IrcMonitor.MessageLimit} characters."
            : "";
        return " The line is in the BluberryJam box and the Twitch IRC box." + clipped;
    }

    private void ForgetEnterMode_Changed(object sender, RoutedEventArgs e)
    {
        if (ForgetEnterMode.IsChecked is not bool on)
            return;
        ForgetCopy.Content = on ? "Enter" : "Copy";
        ForgetCopy.ToolTip = on
            ? "Send the line to the open chat now. Twitch lines go out on IRC when it is connected, otherwise through EventSub."
            : "Copy the ForgetMeNot line.";
        if (!_saveReady || on == _forgetEnterMode)
            return;
        _forgetEnterMode = on;
        SaveFavoriteLists();
        StatusText.Text = on
            ? "The green button sends the ForgetMeNot line to the open chat."
            : "The green button copies the ForgetMeNot line.";
    }

    private void ForgetCopy_Click(object sender, RoutedEventArgs e)
    {
        var text = ForgetLine.Text ?? "";
        if (text.Length == 0)
        {
            StatusText.Text = "The ForgetMeNot line is empty.";
            return;
        }

        if (_forgetEnterMode)
        {
            _ = ForgetEnter(text);
            return;
        }

        if (!CopyToClipboard(text))
        {
            StatusText.Text = "The clipboard was busy. Try Copy again.";
            return;
        }

        try
        {
            var filled = "";
            if (_forgetCopyToChats)
                filled = FillChatBoxes(text);
            StatusText.Text = "Copied the ForgetMeNot line." + filled;
            ArmForgetCopy(false);
            var count = NoteForgetNames(text);
            if (count > 0)
            {
                StatusText.Text = (_forgetHello
                    ? $"Copied. {count} hello names saved for this session."
                    : $"Copied. {count} goodbye names saved for this session.") + filled;
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "The line was copied, but the names were not saved.";
        }
    }

    private async Task ForgetEnter(string text)
    {
        if (!ForgetCopy.IsEnabled)
            return;
        ForgetCopy.IsEnabled = false;
        try
        {
            if (TryHandleSlashIgnore(text))
            {
                ForgetLine.Text = "";
                ArmForgetCopy(false);
                SaveForgetDraft();
                return;
            }

            if (IsTimerCommand(text))
            {
                if (_forgetPlatform == "youtube")
                {
                    var line = text.Length > 200 ? text[..200] : text;
                    DuoYouTubeBox.Text = line;
                    DuoYouTubeBox.CaretIndex = line.Length;
                    await SendDuoYouTube();
                }
                else
                {
                    FillChatBoxes(text);
                    await SendDuoTwitch();
                    IrcComposer.SetLine("", focus: false);
                }

                ForgetLine.Text = "";
                ArmForgetCopy(false);
                SaveForgetDraft();
                return;
            }

            var youTube = _forgetPlatform == "youtube";
            bool sent;
            if (youTube)
            {
                var line = text.Length > 200 ? text[..200] : text;
                DuoYouTubeBox.Text = line;
                DuoYouTubeBox.CaretIndex = line.Length;
                if (!DuoYouTubeSend.IsEnabled)
                {
                    StatusText.Text = "The YouTube chat line is busy. Try Enter again.";
                    return;
                }
                sent = await SendDuoYouTube();
            }
            else
            {
                FillChatBoxes(text);
                IrcComposer.ClearReply();
                if (!BluberryJamSend.IsEnabled)
                {
                    StatusText.Text = "The Twitch chat line is busy. Try Enter again.";
                    return;
                }
                sent = await SendDuoTwitch();
            }

            if (!sent)
                return;
            ArmForgetCopy(false);
            var count = NoteForgetNames(text);
            var where = youTube ? "YouTube" : "Twitch";
            StatusText.Text = count == 0
                ? "Sent the ForgetMeNot line to " + where + "."
                : _forgetHello
                    ? $"Sent to {where}. {count} hello names saved for this session."
                    : $"Sent to {where}. {count} goodbye names saved for this session.";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "The ForgetMeNot line was not sent.";
        }
        finally
        {
            ForgetCopy.IsEnabled = true;
        }
    }

    private int NoteForgetNames(string text)
    {
        var names = ForgetMeNotBoard.ParseNicks(text);
        if (names.Count == 0)
            return 0;
        var now = DateTime.Now;
        foreach (var group in names.GroupBy(ForgetBoardForName))
        {
            using (BatchForgetBoard(group.Key))
            {
                if (_forgetHello)
                    group.Key.NoteHello(group, now);
                else
                    group.Key.NoteGoodbye(group, now);
            }

            if (!_forgetHello && ReferenceEquals(group.Key, _forgetTwitch) && group.Key.OwnerMentionedGoodbye)
                ApplyOwnerFromNames();
        }

        if (now > _forgetSession.LastChat)
            _forgetSession.LastChat = now;
        SaveForgetSession();
        RefreshForgetViews();
        return names.Count;
    }

    private void ForgetUndo_Click(object sender, RoutedEventArgs e)
    {
        var stack = _forgetHello ? _forgetHelloUndo : _forgetGoodbyeUndo;
        if (stack.Count == 0)
        {
            StatusText.Text = "Nothing to undo.";
            return;
        }

        ForgetLine.Text = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        ArmForgetCopy(false);
        SaveForgetDraft();
    }

    private void ForgetSearch_Changed(object sender, TextChangedEventArgs e)
    {
        RefreshForgetViews();
    }

    private void ShowForgetBuilder()
    {
        HighlightTab(ForgetHelloMode, _forgetHello);
        HighlightTab(ForgetGoodbyeMode, !_forgetHello);
        ForgetPrefix.Items.Clear();
        if (_forgetHello)
        {
            ForgetPrefix.Items.Add("Hello");
            ForgetPrefix.Items.Add("hi");
            ForgetPrefix.Items.Add("hey");
            ForgetLine.Text = _forgetHelloLine;
        }
        else
        {
            ForgetPrefix.Items.Add("Niters");
            ForgetPrefix.Items.Add("Byes");
            ForgetPrefix.Items.Add("Seeya");
            ForgetLine.Text = _forgetGoodbyeLine;
        }

        ForgetPrefix.SelectedIndex = 0;
    }

    private void SaveForgetDraft()
    {
        if (_forgetHello)
            _forgetHelloLine = ForgetLine.Text ?? "";
        else
            _forgetGoodbyeLine = ForgetLine.Text ?? "";
    }

    private void ArmForgetCopy(bool armed)
    {
        _forgetCopyArmed = armed;
        if (armed)
        {
            ForgetCopy.Background = new SolidColorBrush(Color.FromRgb(51, 204, 51));
            ForgetCopy.Foreground = Brushes.Black;
            return;
        }

        ForgetCopy.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
        ForgetCopy.SetResourceReference(Control.ForegroundProperty, "ThemeInk");
    }

    private ICollectionView ViewOf(System.Collections.ObjectModel.ObservableCollection<ForgetChip> people)
    {
        return new ListCollectionView(people) { Filter = FilterForgetName };
    }

    private bool FilterForgetName(object item)
    {
        var name = item is ForgetChip chip ? chip.Name : "";
        var term = ForgetSearch.Text.Trim();
        return term.Length == 0 || name.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshForgetViews()
    {
        _forgetTwitchGreen?.Refresh();
        _forgetTwitchBlue?.Refresh();
        _forgetTwitchGrey?.Refresh();
        _forgetTwitchPink?.Refresh();
        _forgetYouTubeGreen?.Refresh();
        _forgetYouTubeBlue?.Refresh();
        _forgetYouTubeGrey?.Refresh();
        _forgetYouTubePink?.Refresh();
        RefreshForgetCounts();
        RefreshForgetSpeech();
        PaintForgetTab(_currentTab == "forget-me-not" || _floats.ContainsKey("forget-me-not"));
    }

    private void RefreshForgetCounts()
    {
        var board = ActiveForget();
        ForgetGreenCount.Text = $"Green - Arrivals {board.Count(ForgetPerson.Green)}/{board.PeakGreen}";
        ForgetBlueCount.Text = $"Blue - Greeted {board.Count(ForgetPerson.Blue)}/{board.PeakBlue}";
        ForgetPinkCount.Text = $"Magenta - Parted {board.Count(ForgetPerson.Pink)}/{board.PeakPink}";
        ForgetGreyCount.Text = $"Grey - Unknowns {board.Count(ForgetPerson.Grey)}/{board.PeakGrey}";
        RefreshBerryBrushes();
        ForgetUnique.Text = $"Chatters {board.ChatterCount}/{board.PeakAll}   Hellos {board.Hellos}/{board.PeakHellos}   Goodbyes {board.Goodbyes}/{board.PeakGoodbyes}";
        PaintForgetTab(_currentTab == "forget-me-not" || _floats.ContainsKey("forget-me-not"));
        NoteBerryChanges();
    }

    private void RefreshForgetSpeech()
    {
        if (_forgetTwitch.Quiet && _forgetYouTube.Quiet)
            return;
        RememberLastBlue();
        _cuePaint.Clear();
        CollectCuePaint(Messages);
        CollectCuePaint(UserLines);
        CollectCuePaint(_ircRows);
        if (_cuePaint.Count == 0)
            return;
        PaintCueSlice();
        if (_cuePaint.Count == 0 || _cuePaintQueued)
            return;
        _cuePaintQueued = true;
        Dispatcher.BeginInvoke(PaintCueQueue, DispatcherPriority.Background);
    }

    private void CollectCuePaint(IEnumerable<ChatMessage> rows)
    {
        foreach (var row in rows)
        {
            if (ForgetSpeechCue(row) != row.ForgetCue)
                _cuePaint.Add(row);
        }
    }

    private void PaintCueSlice()
    {
        var take = Math.Min(40, _cuePaint.Count);
        for (var i = 0; i < take; i++)
        {
            var row = _cuePaint[i];
            if (ForgetSpeechCue(row) != row.ForgetCue)
                PaintMessageChrome(row);
        }

        _cuePaint.RemoveRange(0, take);
    }

    private void PaintCueQueue()
    {
        _cuePaintQueued = false;
        if (_cuePaint.Count == 0)
            return;
        PaintCueSlice();
        if (_cuePaint.Count == 0)
            return;
        _cuePaintQueued = true;
        Dispatcher.BeginInvoke(PaintCueQueue, DispatcherPriority.Background);
    }

    private static IDisposable BatchForgetBoard(ForgetMeNotBoard board) => new ForgetBoardBatch(board);

    private sealed class ForgetBoardBatch : IDisposable
    {
        private readonly ForgetMeNotBoard _board;
        private bool _done;

        public ForgetBoardBatch(ForgetMeNotBoard board)
        {
            _board = board;
            _board.BeginBatch();
        }

        public void Dispose()
        {
            if (_done)
                return;
            _done = true;
            _board.EndBatch();
        }
    }

    private void NoteForgetCue(ChatMessage msg)
    {
        if (_forgetTwitch.Quiet && _forgetYouTube.Quiet)
            return;
        var name = (msg.User ?? "").Trim();
        if (name.Length == 0 || msg.IsChannelButton || ForgetMeNotBoard.IsBot(name)
            || BoardFor(msg)?.StateOf(name) != ForgetPerson.Blue
            || !LogStamp.TryRead(msg.Time, out var at)
            || at < _lastBlueAt)
        {
            TouchForgetCue(msg);
            return;
        }

        var previous = _blueCueRows.ToArray();
        _lastBlueUser = name;
        _lastBlueAt = at;
        _blueCueRows.Clear();
        _blueCueRows.Add(msg);
        CollectBlueTail(Messages, msg, at);
        CollectBlueTail(_ircRows, msg, at);
        foreach (var row in previous)
            TouchForgetCue(row);
        foreach (var row in _blueCueRows)
            TouchForgetCue(row);
    }

    private void CollectBlueTail(IList<ChatMessage> rows, ChatMessage current, DateTime at)
    {
        var name = (current.User ?? "").Trim();
        var start = Math.Max(0, rows.Count - 40);
        for (var i = rows.Count - 1; i >= start; i--)
        {
            var row = rows[i];
            if (ReferenceEquals(row, current))
                continue;
            if (!name.Equals((row.User ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                continue;
            if (LogStamp.TryRead(row.Time, out var stamp) && stamp == at && !_blueCueRows.Contains(row))
                _blueCueRows.Add(row);
        }
    }

    private void TouchForgetCue(ChatMessage msg)
    {
        if (ForgetSpeechCue(msg) != msg.ForgetCue)
            PaintMessageChrome(msg);
        RestyleSpeech(msg);
    }

    private void RememberLastBlue()
    {
        _lastBlueUser = "";
        _lastBlueAt = DateTime.MinValue;
        _blueCueRows.Clear();
        ConsiderLastBlue(Messages);
        ConsiderLastBlue(_ircRows);
    }

    private void ConsiderLastBlue(IEnumerable<ChatMessage> rows)
    {
        foreach (var msg in rows)
        {
            var name = (msg.User ?? "").Trim();
            if (name.Length == 0 || msg.IsChannelButton || ForgetMeNotBoard.IsBot(name))
                continue;
            if (BoardFor(msg)?.StateOf(name) != ForgetPerson.Blue)
                continue;
            if (!LogStamp.TryRead(msg.Time, out var at) || at < _lastBlueAt)
                continue;
            if (at == _lastBlueAt && name.Equals(_lastBlueUser, StringComparison.OrdinalIgnoreCase))
            {
                if (!_blueCueRows.Contains(msg))
                    _blueCueRows.Add(msg);
                continue;
            }

            _lastBlueAt = at;
            _lastBlueUser = name;
            _blueCueRows.Clear();
            _blueCueRows.Add(msg);
        }
    }

    private string ForgetSpeechCue(ChatMessage msg)
    {
        var name = (msg.User ?? "").Trim();
        if (name.Length == 0 || msg.IsChannelButton || ForgetMeNotBoard.IsBot(name))
            return "";
        var state = BoardFor(msg)?.StateOf(name) ?? "";
        if (state is ForgetPerson.Pink or ForgetPerson.Green or ForgetPerson.Grey)
            return state;
        return "";
    }

    private bool IsOwnSpeaker(ChatMessage msg)
    {
        if (msg.IrcMine)
            return true;
        var user = (msg.User ?? "").Trim();
        if (user.Length == 0)
            return false;
        var me = MeName();
        if (me.Length > 0 && user.Equals(me, StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var name in AlsoKnown())
        {
            if (user.Equals(name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private void RememberOwnReply(ChatMessage msg, bool restyle)
    {
        if (LookOffDispatcher || !IsOwnSpeaker(msg))
            return;
        var board = BoardFor(msg) ?? _forgetTwitch;
        if (!LogStamp.TryRead(msg.Time, out var at))
            at = DateTime.Now;
        var text = msg.Text ?? "";
        var moved = false;
        if (board.SaysHello(text) && at > _ownHelloAt)
        {
            _ownHelloAt = at;
            moved = true;
        }

        if (board.SaysGoodbye(text) && at > _ownGoodbyeAt)
        {
            _ownGoodbyeAt = at;
            moved = true;
        }

        if (moved && restyle)
            RestyleReplyCues();
    }

    private void SweepReplyStyles()
    {
        if (LookOffDispatcher)
            return;
        _ownHelloAt = DateTime.MinValue;
        _ownGoodbyeAt = DateTime.MinValue;
        NoteOwnReplies(Messages);
        NoteOwnReplies(_ircRows);
        RestyleReplyCues();
    }

    private void NoteOwnReplies(IEnumerable<ChatMessage> rows)
    {
        foreach (var msg in rows)
            RememberOwnReply(msg, restyle: false);
    }

    private void RestyleReplyCues()
    {
        void Walk(IEnumerable<ChatMessage> rows)
        {
            foreach (var msg in rows)
                RestyleSpeech(msg);
        }

        Walk(Messages);
        Walk(_ircRows);
        Walk(Copied);
        Walk(UserLines);
        Walk(SavedLog);
    }

    private void NoteBerryChanges()
    {
        var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Take(ForgetMeNotBoard board, string platform)
        {
            void Add(System.Collections.ObjectModel.ObservableCollection<ForgetChip> chips)
            {
                foreach (var chip in chips)
                {
                    var shown = chip.Person.ShowGold ? ForgetPerson.Gold : chip.Person.State;
                    now[platform + "\u001f" + chip.Name] = shown;
                }
            }

            Add(board.GreenNames);
            Add(board.BlueNames);
            Add(board.GreyNames);
            Add(board.PinkNames);
        }

        Take(_forgetTwitch, "twitch");
        Take(_forgetYouTube, "youtube");
        foreach (var pair in now)
        {
            if (_berrySeen.TryGetValue(pair.Key, out var old))
            {
                if (old == pair.Value)
                    continue;
                _berrySeen[pair.Key] = pair.Value;
                var split = pair.Key.IndexOf('\u001f');
                if (split > 0)
                    DismissReplyFor(pair.Key[..split], pair.Key[(split + 1)..]);
                continue;
            }

            _berrySeen[pair.Key] = pair.Value;
        }
    }

    private void DismissReplyFor(string platform, string name)
    {
        void Walk(IEnumerable<ChatMessage> rows)
        {
            foreach (var msg in rows)
            {
                if (!name.Equals((msg.User ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;
                var home = msg.Platform ?? "";
                if (platform.Length > 0 && home.Length > 0
                    && !home.Equals(platform, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!msg.CueDismissed && (MatchesRoomWord(msg, ForgetHelloWords?.Text) || MatchesRoomWord(msg, ForgetGoodbyeWords?.Text)))
                    msg.CueDismissed = true;
                if (ForgetSpeechCue(msg) != msg.ForgetCue)
                    PaintMessageChrome(msg);
                RestyleSpeech(msg);
            }
        }

        Walk(Messages);
        Walk(_ircRows);
        Walk(Copied);
        Walk(UserLines);
    }

    private void RefreshHighlightedViews()
    {
        foreach (var msg in Messages)
            ApplyLook(msg);
        foreach (var msg in Copied)
        {
            if (!Messages.Contains(msg))
                ApplyLook(msg);
        }
        foreach (var msg in SavedLog)
            ApplyLook(msg);
        foreach (var msg in UserLines)
            ApplyLook(msg);
        RestyleIrcRows();
        RestyleTimerLines();
        ApplyLook(_messageSample);
        RepoolHighlights();
        RefreshNotes();
    }

    private void PaintHighlighted(TextBlock block, string text, Brush normal)
    {
        var matches = Highlights.Matches(text, ActiveHighlights());
        block.Inlines.Clear();
        if (matches.Count == 0)
        {
            block.Text = text;
            return;
        }

        block.Text = "";
        var cursor = 0;
        foreach (var match in matches)
        {
            if (match.Start > cursor)
                block.Inlines.Add(new System.Windows.Documents.Run(text[cursor..match.Start]) { Foreground = normal });
            var chip = new TextBlock
            {
                Text = text.Substring(match.Start, match.Length),
                Background = new SolidColorBrush(Highlights.Fill(match.Color)),
                Foreground = new SolidColorBrush(Highlights.DarkLetters(match.Color) ? Colors.Black : Colors.White),
                FontSize = block.FontSize
            };
            block.Inlines.Add(new System.Windows.Documents.InlineUIContainer(chip));
            cursor = match.Start + match.Length;
        }

        if (cursor < text.Length)
            block.Inlines.Add(new System.Windows.Documents.Run(text[cursor..]) { Foreground = normal });
    }

    private static readonly HttpClient EmojiHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly Dictionary<string, ImageSource> _emojiPictures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ChatPiece>> _emojiWaiters = new(StringComparer.Ordinal);
    private readonly HashSet<string> _emojiPending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _emojiMissing = new(StringComparer.Ordinal);

    private void SupplyEmoji(ChatPiece piece, string emoji)
    {
        if (_emojiAfterLook != null && !Dispatcher.CheckAccess())
        {
            _emojiAfterLook.Add((piece, emoji));
            return;
        }

        if (_emojiPictures.TryGetValue(emoji, out var ready))
        {
            piece.UsePicture(ready);
            return;
        }

        if (_emojiMissing.Contains(emoji))
            return;

        if (!_emojiWaiters.TryGetValue(emoji, out var waiters))
        {
            waiters = new List<ChatPiece>();
            _emojiWaiters[emoji] = waiters;
        }

        waiters.Add(piece);
        if (!_emojiPending.Add(emoji))
            return;

        var url = NotoEmojiUrl(emoji);
        Task.Run(() =>
        {
            ImageSource? picture = null;
            var missing = false;
            var folder = Path.Combine(AppPaths.LocalRoot, "Emoji");
            var key = EmojiCacheKey(url);
            var file = Path.Combine(folder, key + ".png");
            var miss = Path.Combine(folder, key + ".miss");
            try
            {
                if (File.Exists(miss))
                    missing = true;
                else if (!TryLoadEmojiFile(file, out picture))
                {
                    var bytes = EmojiHttp.GetByteArrayAsync(url).GetAwaiter().GetResult();
                    picture = DecodeEmoji(bytes);
                    TrySaveEmoji(folder, file, bytes);
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                // A missing glyph or a tier lock is not an error, and it should not be fetched again.
                missing = true;
                TrySaveEmoji(folder, miss, Array.Empty<byte>());
            }
            catch (HttpRequestException ex) when (ex.StatusCode != null)
            {
                missing = true;
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }

            Dispatcher.BeginInvoke(() =>
            {
                _emojiPending.Remove(emoji);
                if (missing)
                    _emojiMissing.Add(emoji);
                if (!_emojiWaiters.Remove(emoji, out var pending))
                    return;
                if (picture == null)
                    return;

                _emojiPictures[emoji] = picture;
                foreach (var item in pending)
                    item.UsePicture(picture);
            });
        });
    }

    private static string NotoEmojiUrl(string emoji)
    {
        var codes = new List<string>();
        foreach (var rune in emoji.EnumerateRunes())
        {
            if (rune.Value == 0xFE0F)
                continue;
            codes.Add(rune.Value.ToString("x"));
        }

        return $"https://fonts.gstatic.com/s/e/notoemoji/latest/{string.Join("_", codes)}/512.png";
    }

    // The file name is the URL, so a changed address cannot serve an older PNG.
    private static string EmojiCacheKey(string url)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(url));
        return Convert.ToHexString(hash);
    }

    private static bool TryLoadEmojiFile(string file, out ImageSource? picture)
    {
        picture = null;
        if (!File.Exists(file))
            return false;
        try
        {
            var bytes = File.ReadAllBytes(file);
            if (bytes.Length == 0)
                return false;
            picture = DecodeEmoji(bytes);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            try { File.Delete(file); }
            catch (Exception deleteEx) { Logger.Log(deleteEx); }
            return false;
        }
    }

    private static void TrySaveEmoji(string folder, string file, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var temp = file + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static ImageSource DecodeEmoji(byte[] bytes)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = new MemoryStream(bytes);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static bool TryReadEmoji(string text, int index, out string emoji, out int next)
    {
        emoji = "";
        next = index;
        if (!TryRune(text, index, out var first))
            return false;

        if (IsKeycapBase(first))
        {
            var keycap = index + first.Utf16SequenceLength;
            if (TryConsume(text, ref keycap, 0xFE0F) && TryConsume(text, ref keycap, 0x20E3))
            {
                emoji = text[index..keycap];
                next = keycap;
                return true;
            }
        }

        if (!IsEmojiBase(first))
            return false;

        var end = index + first.Utf16SequenceLength;
        if (IsRegional(first))
        {
            if (TryRune(text, end, out var flag) && IsRegional(flag))
                end += flag.Utf16SequenceLength;
            emoji = text[index..end];
            next = end;
            return true;
        }

        TryConsume(text, ref end, 0xFE0F);
        if (TryRune(text, end, out var tone) && IsSkinTone(tone))
            end += tone.Utf16SequenceLength;

        while (TryRune(text, end, out var joiner) && joiner.Value == 0x200D)
        {
            var linkedAt = end + joiner.Utf16SequenceLength;
            if (!TryRune(text, linkedAt, out var linked) || !IsEmojiBase(linked))
                break;
            end = linkedAt + linked.Utf16SequenceLength;
            TryConsume(text, ref end, 0xFE0F);
            if (TryRune(text, end, out var linkedTone) && IsSkinTone(linkedTone))
                end += linkedTone.Utf16SequenceLength;
        }

        emoji = text[index..end];
        next = end;
        return true;
    }

    private static bool TryConsume(string text, ref int index, int value)
    {
        if (!TryRune(text, index, out var rune) || rune.Value != value)
            return false;
        index += rune.Utf16SequenceLength;
        return true;
    }

    private static bool TryRune(string text, int index, out Rune rune)
    {
        if ((uint)index >= (uint)text.Length)
        {
            rune = default;
            return false;
        }

        return Rune.TryGetRuneAt(text, index, out rune);
    }

    private static bool IsKeycapBase(Rune rune)
    {
        var value = rune.Value;
        return value is '#' or '*' || value is >= '0' and <= '9';
    }

    private static bool IsRegional(Rune rune) => rune.Value is >= 0x1F1E6 and <= 0x1F1FF;

    private static bool IsSkinTone(Rune rune) => rune.Value is >= 0x1F3FB and <= 0x1F3FF;

    private static bool IsEmojiBase(Rune rune)
    {
        var value = rune.Value;
        return value is >= 0x1F1E6 and <= 0x1F1FF
            or >= 0x1F300 and <= 0x1FAFF
            or >= 0x2600 and <= 0x27BF
            or 0x00A9 or 0x00AE
            or >= 0x231A and <= 0x231B
            or >= 0x23E9 and <= 0x23F3
            or >= 0x25AA and <= 0x25FE
            or >= 0x2B05 and <= 0x2B55;
    }

    internal static List<ChatPart> VisibleMessageParts(ChatMessage msg)
    {
        return VisibleParts(msg, out _);
    }

    private static List<ChatPart> VisibleParts(ChatMessage msg, out string replyLine)
    {
        var parts = msg.Parts ?? new List<ChatPart>();
        if (!string.IsNullOrWhiteSpace(msg.ReplyUser) || !string.IsNullOrWhiteSpace(msg.ReplyText))
        {
            replyLine = ChatMessage.ShortReply(msg.ReplyUser, msg.ReplyText);
            return parts;
        }

        return SplitSavedReply(parts, out replyLine);
    }

    private static List<ChatPart> SplitSavedReply(List<ChatPart> parts, out string replyLine)
    {
        replyLine = "";
        var start = parts.FindIndex(part =>
            part.Type != "emote" && part.Content.Trim().StartsWith("Replying to", StringComparison.OrdinalIgnoreCase));
        if (start < 0)
            return parts;

        var cursor = start + 1;
        var replyUser = "";
        if (cursor < parts.Count && parts[cursor].Type != "emote" && parts[cursor].Content.TrimStart().StartsWith("@"))
        {
            replyUser = parts[cursor].Content.Trim().TrimStart('@');
            cursor++;
        }
        else
        {
            var label = parts[start].Content.Trim();
            var match = System.Text.RegularExpressions.Regex.Match(label, @"^Replying to\s+@?([A-Za-z0-9_]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (match.Success)
                replyUser = match.Groups[1].Value;
        }

        var rest = parts.Skip(cursor).ToList();
        var split = rest.FindIndex(part => part.Type == "emote" && !string.IsNullOrEmpty(part.Src));
        List<ChatPart> quote;
        List<ChatPart> message;
        if (split >= 0)
        {
            quote = rest.Take(split).ToList();
            message = rest.Skip(split).ToList();
        }
        else if (rest.Count > 1)
        {
            quote = rest.Take(rest.Count - 1).ToList();
            message = rest.Skip(rest.Count - 1).ToList();
        }
        else
        {
            quote = rest;
            message = new List<ChatPart>();
        }

        var preview = string.Join(" ", quote.Where(part => part.Type != "emote").Select(part => part.Content));
        if (string.IsNullOrWhiteSpace(replyUser) && string.IsNullOrWhiteSpace(preview))
            return parts;

        replyLine = ChatMessage.ShortReply(replyUser, preview);
        return parts.Take(start).Concat(message).ToList();
    }

    private void NoteMessageNumbers(NotifyCollectionChangedEventArgs e)
    {
        if (_holdNumbers)
            return;
        if (e.Action == NotifyCollectionChangedAction.Add
            && e.NewItems is { Count: 1 }
            && e.NewStartingIndex == Messages.Count - 1
            && e.NewItems[0] is ChatMessage msg
            && InSetTime(msg))
        {
            msg.SetListNumber(NextPlatformNumber(msg));
            StampWordCount(msg);
            return;
        }
    }

    private int NextPlatformNumber(ChatMessage msg)
    {
        if (msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
            return ++_youTubeNumbers;
        return ++_twitchNumbers;
    }


    private void RenumberIrcRows()
    {
        if (_ircNumbering)
            return;
        _ircNumbering = true;
        try
        {
            _ircNumber = 0;
            foreach (var msg in _ircRows)
            {
                if (msg.TimerHome.Length > 0 || msg.ChannelRole is "irc-join" or "irc-part" || !InSetTime(msg))
                {
                    msg.SetListNumber(0);
                    continue;
                }
                msg.SetListNumber(++_ircNumber);
            }
        }
        finally
        {
            _ircNumbering = false;
        }
    }
    private void RenumberMessages()
    {
        _twitchNumbers = 0;
        _youTubeNumbers = 0;
        foreach (var msg in Messages)
        {
            if (!InSetTime(msg))
            {
                msg.SetListNumber(0);
                continue;
            }

            msg.SetListNumber(NextPlatformNumber(msg));
        }
    }

    private bool ShowsInRooms(ChatMessage msg)
    {
        if (!InSetTime(msg))
            return false;
        if (msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
            return _showTwitch;
        if (msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
            return _showYouTube;
        return false;
    }

    private void MirrorPools(NotifyCollectionChangedEventArgs e)
    {
        if (_poolQuiet || e.Action == NotifyCollectionChangedAction.Reset)
        {
            if (!_poolQuiet && e.Action == NotifyCollectionChangedAction.Reset)
                RebuildPools();
            return;
        }

        if (e.OldItems != null)
        {
            foreach (ChatMessage msg in e.OldItems)
            {
                SyncPool(_youTubePool, msg, false);
                SyncPool(_eventTwitchPool, msg, false);
                SyncPool(_shown, msg, false);
            }
        }

        if (e.NewItems != null)
        {
            foreach (ChatMessage msg in e.NewItems)
                PlaceInPools(msg);
        }
    }



    private ItemsControl? ActiveChatList()
    {
        if (_currentTab == "twitch-chat" && _duoTwitchChat)
            return DuoTwitchList;
        if (_currentTab == "youtube-chat" && _duoYouTubeChat)
            return DuoYouTubeList;
        if (_currentTab == "twitch-irc")
            return TwitchIrcList;
        return ChatList;
    }

    private void RebuildPools()
    {
        var all = new List<ChatMessage>();
        var youtube = new List<ChatMessage>();
        var twitch = new List<ChatMessage>();
        foreach (var msg in Messages)
        {
            if (!ShowsInRooms(msg))
                continue;
            all.Add(msg);
            if (msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase))
                youtube.Add(msg);
            else if (msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase))
                twitch.Add(msg);
        }

        var keep = _poolQuiet;
        _poolQuiet = true;
        try
        {
            FillPool(_youTubePool, youtube);
            FillPool(_eventTwitchPool, twitch);
            FillPool(_shown, all);
            KeepTimerLines();
        }
        finally
        {
            _poolQuiet = keep;
        }

        BindAllList();
    }

    private static void FillPool(ObservableCollection<ChatMessage> pool, List<ChatMessage> items)
    {
        if (AlignPool(pool, items))
            return;
        pool.Clear();
        foreach (var item in items)
            pool.Add(item);
    }

    // Drop lines that fell off the front and append lines that are new.
    // A full clear rebuilds from the oldest row and the list has to travel to the newest.
    private static bool AlignPool(ObservableCollection<ChatMessage> pool, List<ChatMessage> items)
    {
        if (pool.Count == 0 || items.Count == 0)
            return false;
        var drop = -1;
        for (var i = 0; i < pool.Count; i++)
        {
            if (ReferenceEquals(pool[i], items[0]))
            {
                drop = i;
                break;
            }
        }

        if (drop < 0)
            return false;
        var kept = pool.Count - drop;
        if (kept > items.Count)
            return false;
        for (var i = 0; i < kept; i++)
        {
            if (!ReferenceEquals(pool[drop + i], items[i]))
                return false;
        }

        for (var i = 0; i < drop; i++)
            pool.RemoveAt(0);
        for (var i = kept; i < items.Count; i++)
            pool.Add(items[i]);
        return true;
    }

    private void PlaceInPools(ChatMessage msg)
    {
        if (_poolQuiet)
            return;
        var show = ShowsInRooms(msg);
        var youtube = msg.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase);
        var twitch = msg.Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase);
        SyncPool(_youTubePool, msg, show && youtube);
        SyncPool(_eventTwitchPool, msg, show && twitch);
        SyncPool(_shown, msg, show);
    }

    private static void SyncPool(ObservableCollection<ChatMessage> pool, ChatMessage msg, bool keep)
    {
        var index = pool.IndexOf(msg);
        if (!keep)
        {
            if (index >= 0)
                pool.RemoveAt(index);
            return;
        }

        if (index >= 0)
            return;
        pool.Insert(PoolIndex(pool, msg), msg);
    }

    private static int PoolIndex(ObservableCollection<ChatMessage> pool, ChatMessage msg)
    {
        if (!LogStamp.TryRead(msg.Time, out var when))
            return pool.Count;
        for (var i = pool.Count - 1; i >= 0; i--)
        {
            if (!LogStamp.TryRead(pool[i].Time, out var other) || other <= when)
                return i + 1;
        }

        return 0;
    }

    private bool InSetTime(ChatMessage msg)
    {
        if (!LogStamp.TryRead(msg.Time, out var at))
            return false;
        return !_buttonsWaiting && at >= _windowStart && at <= DateTime.Now.AddMinutes(2);
    }



    private static string LastChatAgo(DateTime at)
    {
        var span = DateTime.Now - at;
        if (span.TotalMinutes < 1)
            return "just now";
        if (span.TotalHours < 1)
        {
            var minutes = Math.Max(1, (int)span.TotalMinutes);
            return minutes == 1 ? "1 minute ago" : minutes + " minutes ago";
        }

        if (span.TotalHours < 24)
        {
            var hours = Math.Max(1, (int)span.TotalHours);
            return hours == 1 ? "1 hour ago" : hours + " hours ago";
        }

        var days = Math.Max(1, (int)span.TotalDays);
        return days == 1 ? "1 day ago" : days + " days ago";
    }

    private void Setup_Click(object sender, RoutedEventArgs e)
    {
        if (_desktopMode)
            LeaveDesktop();
        Activate();
        RefreshSavedLogs();
        ShowTab("setup");
    }

    private void TabStrip_SizeChanged(object sender, SizeChangedEventArgs e) => FitSetupWidth();

    private void SetupPage_SizeChanged(object sender, SizeChangedEventArgs e) => FitSetupWidth();

    private void FitSetupWidth()
    {
        if (TabScratch.ActualWidth <= 0 || SetupPage.ActualWidth <= 0)
            return;
        var copiedRight = TabScratch.TranslatePoint(new Point(TabScratch.ActualWidth, 0), SetupPage).X;
        var room = SetupPage.ActualWidth;
        var width = copiedRight - SetupBody.Margin.Left;
        var limit = room - SetupBody.Margin.Left - 4;
        if (limit > 0)
            width = Math.Min(width, limit);
        if (width < 360)
            width = limit > 0 ? Math.Min(360, limit) : 360;
        width = Math.Min(width, 760);
        if (double.IsNaN(width) || width <= 0 || Math.Abs(SetupBody.MaxWidth - width) < 1)
            return;
        SetupBody.MaxWidth = width;
    }

    private void Latest_Click(object sender, RoutedEventArgs e)
    {
        ReleasePick(scroll: true);
        ScrollListToEnd(ChatList);
        LatestButton.Visibility = Visibility.Collapsed;
    }

    private void Log_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var show = _picked != null || _held.Count > 0 || !IsNearBottom(ChatList);
        LatestButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WatchChatScroll()
    {
        var scroll = ListScroll(ChatList);
        if (scroll == null || ReferenceEquals(_chatScroll, scroll))
            return;
        if (_chatScroll != null)
            _chatScroll.ScrollChanged -= Log_ScrollChanged;
        _chatScroll = scroll;
        _chatScroll.ScrollChanged += Log_ScrollChanged;
    }

    private static ScrollViewer? ListScroll(ItemsControl list)
    {
        list.ApplyTemplate();
        return list.Template?.FindName("LogScroll", list) as ScrollViewer;
    }

    private static void ScrollListToEnd(ItemsControl list)
    {
        list.ApplyTemplate();
        var viewer = ListScroll(list);
        if (viewer != null && viewer.ScrollableHeight - viewer.VerticalOffset >= 1)
            viewer.ScrollToEnd();
        if (FindMap(list) is ChatMapPanel map)
            map.Stick();
    }

    private static ChatMapPanel? FindMap(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is ChatMapPanel map)
                return map;
            var found = FindMap(child);
            if (found != null)
                return found;
        }
        return null;
    }

    private void FollowAfterSend()
    {
        void Jump()
        {
            if (_ownRevealLive && _ownReveal != null && _ircRows.Contains(_ownReveal))
            {
                RevealIrcSend(_ownReveal);
                ScrollListToEnd(ChatList);
                ClearSendHold();
                return;
            }

            ScrollListToEnd(ChatList);
            ScrollListToEnd(DuoTwitchList);
            ScrollListToEnd(TwitchIrcList);
            LatestButton.Visibility = Visibility.Collapsed;
            DuoTwitchLatest.Visibility = Visibility.Collapsed;
        }
        Jump();
        Dispatcher.BeginInvoke(Jump, DispatcherPriority.Loaded);
    }

    private static void ScrollListToItem(ItemsControl list, int index)
    {
        if (index < 0)
            return;
        ListScroll(list)?.ScrollToVerticalOffset(index);
    }

    private void MarkSharedSource(ChatMessage selected)
    {
        if (_sharedSource != null && !ReferenceEquals(_sharedSource, selected))
            _sharedSource.SharedSource = false;
        _sharedSource = selected;
        selected.SharedSource = true;
    }

    private void ClearSharedSource()
    {
        if (_sharedSource != null)
            _sharedSource.SharedSource = false;
        _sharedSource = null;
    }

    private static bool IsNearBottom(ItemsControl list)
    {
        if (FindMap(list) is ChatMapPanel map)
            return map.AtEnd;
        var viewer = ListScroll(list);
        if (viewer == null)
            return true;
        return viewer.ScrollableHeight - viewer.VerticalOffset < 48;
    }

    private void Nick_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement element)
            return;
        var message = FindMessage(element);
        var user = NickFromPiece(element, message);
        if (string.IsNullOrWhiteSpace(user))
            return;
        if (element.DataContext is ChatPiece piece && piece.IsMention)
            Logger.Log($"Mention RMB: opening menu for @{user}");
        OpenUserMenu(user, message, element, IsInside(element, CopiedList));
        e.Handled = true;
    }

    private void ChatRow_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement row || FindMessage(row) is not { } message)
            return;
        if (message.TimerHome.Length > 0 && (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            RemoveTimerLine(message);
            StatusText.Text = "Removed the timer line.";
            e.Handled = true;
            return;
        }

        var user = message.User;
        if (string.IsNullOrWhiteSpace(user))
            return;
        OpenUserMenu(user, message, row, IsInside(row, CopiedList));
        e.Handled = true;
    }

    private static string? NickFromPiece(FrameworkElement element, ChatMessage? message)
    {
        if (element.DataContext is ChatPiece piece && (piece.IsName || piece.IsMention) && !string.IsNullOrWhiteSpace(piece.User))
            return piece.User;
        return message?.User;
    }

    private bool OverlapsForeignMention(string text, int start, int length)
    {
        var hitEnd = start + length;
        var from = Math.Max(0, start - 26);
        for (var i = from; i < hitEnd && i < text.Length; i++)
        {
            if (text[i] != '@')
                continue;
            if (!MentionAt(text, i, out var end, out var nick))
                continue;
            if (end <= start || i >= hitEnd)
                continue;
            if (!IsOwnNick(nick))
                return true;
        }

        return false;
    }

    private bool IsOwnNick(string nick)
    {
        var me = MeName();
        if (me.Length > 0 && nick.Equals(me, StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var name in AlsoKnown())
        {
            if (name.Equals(nick, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    // @ plus letters, digits, and underscores. An email or a trailing domain stays plain text.
    private static bool MentionAt(string text, int at, out int end, out string nick)
    {
        end = at;
        nick = "";
        if ((uint)at >= (uint)text.Length || text[at] != '@')
            return false;
        if (at > 0 && BlocksMention(text[at - 1]))
            return false;

        var i = at + 1;
        var start = i;
        while (i < text.Length && i - start < 25 && IsNickChar(text[i]))
            i++;
        if (i == start)
            return false;
        if (i < text.Length && IsNickChar(text[i]))
            return false;
        if (i < text.Length && text[i] == '.' && i + 1 < text.Length && char.IsLetter(text[i + 1]))
            return false;

        nick = text[start..i];
        end = i;
        return true;
    }

    private static bool BlocksMention(char c) =>
        c is '_' or '.' or '+' or '-' or '%' || char.IsLetterOrDigit(c);

    private static bool IsNickChar(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_';

    private ChatMessage ResolveMenuMessage(string user, ChatMessage? host)
    {
        var clean = user.Trim().TrimStart('@');
        if (host != null && string.Equals(host.User, clean, StringComparison.OrdinalIgnoreCase))
            return host;
        if (host != null && string.Equals(host.ReplyUser?.Trim().TrimStart('@'), clean, StringComparison.OrdinalIgnoreCase))
        {
            var found = FindMessageByNick(clean, host.Platform);
            if (found != null)
                return found;
            return new ChatMessage
            {
                User = clean,
                Text = host.ReplyText ?? "",
                Platform = host.Platform,
                FromIrc = host.FromIrc,
                ReplyParentId = host.ReplyParentId ?? "",
                ReplyUser = host.ReplyUser ?? "",
                ReplyText = host.ReplyText ?? ""
            };
        }

        var latest = FindMessageByNick(clean, host?.Platform);
        return latest ?? new ChatMessage { User = clean, Platform = host?.Platform ?? "twitch", FromIrc = host?.FromIrc ?? false };
    }

    private ChatMessage? FindMessageByNick(string nick, string? platform)
    {
        var name = nick.Trim().TrimStart('@');
        ChatMessage? best = null;
        var bestAt = DateTime.MinValue;
        void consider(IEnumerable<ChatMessage> rows)
        {
            foreach (var msg in rows)
            {
                if (!string.Equals(msg.User, name, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (platform != null && !string.Equals(msg.Platform, platform, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (LogStamp.TryRead(msg.Time ?? "", out var at))
                {
                    if (at >= bestAt)
                    {
                        best = msg;
                        bestAt = at;
                    }
                }
                else if (best == null)
                {
                    best = msg;
                }
            }
        }

        consider(Messages);
        consider(SavedLog);
        consider(_ircRows);
        consider(PracticeRows);
        consider(Copied);
        return best;
    }

    private void CopyIrcText(string text)
    {
        StatusText.Text = CopyToClipboard(text) ? "Copied." : "That text did not copy.";
    }

    private void ChatLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element || element.DataContext is not ChatPiece piece)
            return;
        var url = piece.Text.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "That link did not open.";
        }
    }

    private void Nick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement practiceName && IsInside(practiceName, PracticeList))
        {
            if (FindMessage(practiceName) is { } practice)
                OpenPracticeCopy(practice, practiceName);
            return;
        }

        if (sender is FrameworkElement ircName && IsInside(ircName, TwitchIrcList))
        {
            var speaker = FindMessage(ircName);
            var nick = NickFromPiece(ircName, speaker);
            if (!string.IsNullOrWhiteSpace(nick))
                IrcComposer.Put("@" + nick.Trim().TrimStart('@'));
            return;
        }

        if (sender is not FrameworkElement element || !IsInside(element, NotesList))
            return;
        var message = FindMessage(element);
        if (message == null || string.IsNullOrWhiteSpace(message.User))
            return;
        EditNote(message);
    }

    private void OpenUserMenu(string user, ChatMessage? host, FrameworkElement element, bool inScratch)
    {
        if (string.IsNullOrWhiteSpace(user))
            return;
        var message = ResolveMenuMessage(user, host);
        var onIrc = IsInside(element, TwitchIrcList) || IsInside(element, PracticeList) || message.FromIrc;
        var menu = new ContextMenu();
        var nick = (message.User ?? user).Trim().TrimStart('@');
        var header = new MenuItem
        {
            Header = "@" + nick,
            FontWeight = FontWeights.SemiBold,
            Focusable = false,
            IsHitTestVisible = false
        };
        System.Windows.Automation.AutomationProperties.SetName(header, "User " + nick);
        menu.Items.Add(header);
        menu.Items.Add(new Separator());
        var replyId = message.IrcId ?? "";
        var replyName = message.User ?? nick;
        if (host != null && replyId.Length == 0
            && string.Equals(host.ReplyUser?.Trim().TrimStart('@'), message.User?.Trim().TrimStart('@'), StringComparison.OrdinalIgnoreCase)
            && host.ReplyParentId.Length > 0)
        {
            replyId = host.ReplyParentId;
            replyName = host.ReplyUser ?? replyName;
        }
        if (replyId.Length > 0)
        {
            var ircSurface = IsInside(element, TwitchIrcList) || IsInside(element, PracticeList);
            menu.Items.Add(MenuItem("Reply", () => ArmReply(replyId, replyName, duo: !ircSurface)));
        }
        menu.Items.Add(MenuItem("Chat", () => OpenUserPanel(nick)));
        menu.Items.Add(MenuItem("Shared/Paired", () => OpenCommonalities(message)));
        var highlight = MenuItem("Highlight", () => ToggleNicknameHighlight(nick));
        highlight.IsCheckable = true;
        highlight.IsChecked = NicknameHighlighted(nick);
        menu.Items.Add(highlight);
        var noteOwner = Window.GetWindow(element) ?? this;
        if (element.DataContext is ForgetChip)
        {
            var notePlatform = string.IsNullOrWhiteSpace(message.Platform) ? _forgetPlatform : message.Platform;
            menu.Items.Add(MenuItem("Chatter Note", () => EditChatterNote(nick, notePlatform, noteOwner)));
        }
        else
            menu.Items.Add(MenuItem("Chatter Note", () => EditChatterNote(nick, noteOwner)));
        menu.Items.Add(MenuItem("Copy", () => CopyToScratch(message)));
        menu.Items.Add(MenuItem("Current messages", () => ShowCurrentMessages(message, element)));
        if (onIrc)
            menu.Items.Add(MenuItem("Ignore", () =>
            {
                if (ConfirmIgnore(nick, element))
                    IgnoreIrc(message);
            }));
        menu.Items.Add(MenuItem("Copy name", () => CopyIrcText(message.User)));
        var body = message.Text ?? "";
        if (body.Length == 0 && host != null
            && string.Equals(host.ReplyUser?.Trim().TrimStart('@'), message.User.Trim().TrimStart('@'), StringComparison.OrdinalIgnoreCase))
            body = host.ReplyText ?? "";
        if (body.Length > 0)
            menu.Items.Add(MenuItem("Copy message", () => CopyIrcText(body)));
        if (IsInside(element, ChatList) || IsInside(element, UserList))
        {
            menu.Items.Add(MenuItem("Remove", () =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
                    RemoveMessagesThrough(message);
                else
                    RemoveMessageButton(message);
            }));
        }
        if (inScratch)
        {
            menu.Items.Add(MenuItem("Copy text", () => CopyLineToClipboard(message)));
            menu.Items.Add(MenuItem("Delete", () => DeleteScratch(message)));
        }

        menu.PlacementTarget = element;
        menu.Placement = PlacementMode.MousePoint;
        // A menu built in code has no parent. On a popped-out panel, attach it to the
        // clicked element so the popup stays on that window instead of the desktop.
        var home = Window.GetWindow(element) ?? this;
        if (!ReferenceEquals(home, this))
        {
            element.ContextMenu = menu;
            menu.Closed += (_, _) =>
            {
                if (ReferenceEquals(element.ContextMenu, menu))
                    element.ContextMenu = null;
            };
        }
        menu.IsOpen = true;
    }

    private static string NickTip(ChatMessage msg)
    {
        const string help = "Right-click for Chat, common words, Highlight, Copy, Note, or Remove. Hold Shift and choose Remove to clear from the top message through this one.";
        var note = (msg.Note ?? "").Trim();
        return note.Length == 0 ? help : note + "\n\n" + help;
    }

    private static string IrcMarkTip(string marks)
    {
        var lines = new List<string>();
        if (marks.Contains('~'))
            lines.Add("~ founder, the channel");
        if (marks.Contains('&'))
            lines.Add("& staff");
        if (marks.Contains('*'))
            lines.Add("* global mod");
        if (marks.Contains('@'))
            lines.Add("@ mod");
        if (marks.Contains('!'))
            lines.Add("! VIP");
        if (marks.Contains('%'))
            lines.Add("% subscriber");
        if (marks.Contains('+'))
            lines.Add("+ Prime or Turbo");
        if (marks.Contains('$'))
            lines.Add("$ bits");
        return string.Join("\n", lines);
    }


    private Window WindowOf(DependencyObject? source)
    {
        if (source == null)
            return this;
        return Window.GetWindow(source) ?? this;
    }

    private static List<ClockZone> ClockZoneChoices(string? current)
    {
        var list = new List<ClockZone> { new() { Id = "", Label = "No Clock" } };
        var id = (current ?? "").Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "" };
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones().OrderBy(item => item.BaseUtcOffset).ThenBy(item => item.DisplayName, StringComparer.CurrentCulture))
        {
            if (!seen.Add(zone.Id))
                continue;
            list.Add(new ClockZone { Id = zone.Id, Label = zone.DisplayName });
        }

        if (id.Length > 0 && seen.Add(id))
            list.Insert(1, new ClockZone { Id = id, Label = id });
        return list;
    }

    private void EditChatterNote(string nick, DependencyObject? source = null)
    {
        nick = nick.Trim().TrimStart('@');
        if (nick.Length == 0)
            return;
        EditChatterNote(ChatterNotes.For(nick), nick, source);
    }

    private void EditChatterNote(string nick, string platform, DependencyObject? source)
    {
        nick = nick.Trim().TrimStart('@');
        if (nick.Length == 0)
            return;
        EditChatterNote(ChatterNotes.For(nick, platform), nick, source);
    }

    private void EditChatterNote(ChatterNote note, DependencyObject? source = null)
    {
        var nick = note.Nick.Trim().TrimStart('@');
        if (nick.Length == 0)
            return;
        EditChatterNote(note, nick, source);
    }

    private static string NoteFacts(ChatterNote note)
    {
        var bits = new List<string> { note.BerryLabel };
        if (note.Platform.Length > 0)
            bits.Add(note.Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? "YouTube" : "Twitch");
        bits.Add(note.WordCount.ToString("N0", CultureInfo.InvariantCulture) + (note.WordCount == 1 ? " word" : " words"));
        if (note.Roles.Length > 0)
            bits.Add(note.Roles);
        if (note.SubYears.Length > 0)
            bits.Add(note.SubYears);
        if (note.Login.Length > 0)
            bits.Add("Login " + note.Login);
        if (note.NameColor.Length > 0)
            bits.Add(note.NameColor);
        if (note.FirstSeen != default)
            bits.Add("First seen " + note.FirstSeen.ToString("yyyy-MM-dd HH:mm"));
        if (note.LastSeen != default)
            bits.Add("Last seen " + note.LastSeen.ToString("yyyy-MM-dd HH:mm"));
        if (note.FormerNicks.Count > 0)
            bits.Add("Was " + string.Join(", ", note.FormerNicks));
        return string.Join("\n", bits);
    }

    private static TextBlock BadgeName(string alt)
    {
        var text = new TextBlock
        {
            Text = alt,
            Margin = new Thickness(0, 0, 8, 0),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        return text;
    }

    private static ImageSource? BadgePicture(string src)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(src, UriKind.RelativeOrAbsolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void EditChatterNote(ChatterNote note, string nick, DependencyObject? source = null)
    {
        var dialog = new Window
        {
            Title = "@" + nick,
            Width = 440,
            Height = 640,
            Owner = WindowOf(source),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "ThemeWindow");
        dialog.SetResourceReference(Window.ForegroundProperty, "ThemeText");
        dialog.Resources = FloatTheme();
        dialog.SourceInitialized += (_, _) => PaintTitleBar(dialog);
        var heading = new TextBlock
        {
            Text = "@" + nick,
            FontWeight = FontWeights.SemiBold,
            FontSize = 16,
            Margin = new Thickness(12, 12, 12, 4)
        };
        if (note.NameBrush != null)
            heading.Foreground = note.NameBrush;
        else
            heading.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        PaintNoteBerry(note);
        var facts = new TextBlock
        {
            Text = NoteFacts(note),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 0, 12, 4),
            FontSize = 12
        };
        facts.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        var badges = new WrapPanel { Margin = new Thickness(12, 0, 12, 4) };
        var berry = new System.Windows.Shapes.Rectangle
        {
            Width = 18,
            Height = 18,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Fill = note.BerryBrush,
            ToolTip = note.BerryLabel
        };
        berry.OpacityMask = new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/Graphics/bluberry_icon.png"))) { Stretch = Stretch.Uniform };
        badges.Children.Add(berry);
        foreach (var badge in note.Badges)
        {
            if (!string.IsNullOrWhiteSpace(badge.Src))
            {
                var image = new Image
                {
                    Width = 18,
                    Height = 18,
                    Margin = new Thickness(0, 0, 4, 0),
                    ToolTip = badge.Alt,
                    Source = BadgePicture(badge.Src)
                };
                if (image.Source != null)
                    badges.Children.Add(image);
                else if (!string.IsNullOrWhiteSpace(badge.Alt))
                    badges.Children.Add(BadgeName(badge.Alt));
            }
            else if (!string.IsNullOrWhiteSpace(badge.Alt))
            {
                badges.Children.Add(BadgeName(badge.Alt));
            }
        }
        var friend = new CheckBox { Content = "Friend", IsChecked = note.Friend, Margin = new Thickness(12, 8, 8, 4) };
        var nice = new CheckBox { Content = "Nice", IsChecked = note.Nice, Margin = new Thickness(8, 8, 8, 4) };
        var naughty = new CheckBox { Content = "Naughty", IsChecked = note.Naughty, Margin = new Thickness(8, 8, 12, 4) };
        friend.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        nice.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        naughty.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        var toggles = new StackPanel { Orientation = Orientation.Horizontal };
        toggles.Children.Add(friend);
        toggles.Children.Add(nice);
        toggles.Children.Add(naughty);
        var zoneLabel = new TextBlock { Text = "World clock", Margin = new Thickness(12, 4, 12, 0) };
        zoneLabel.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        var zones = ClockZoneChoices(note.TimeZoneId);
        var zoneBox = new ComboBox
        {
            ItemsSource = zones,
            DisplayMemberPath = "Label",
            SelectedValuePath = "Id",
            Margin = new Thickness(12, 2, 12, 4),
            ToolTip = "Their timezone. No Clock leaves the time off the note card."
        };
        zoneBox.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
        zoneBox.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        zoneBox.SetResourceReference(Control.BorderBrushProperty, "ThemeBorder");
        var zoneIndex = zones.FindIndex(zone => zone.Id == (note.TimeZoneId ?? ""));
        zoneBox.SelectedIndex = zoneIndex >= 0 ? zoneIndex : 0;
        var alsoLabel = new TextBlock { Text = "Also known as", Margin = new Thickness(12, 4, 12, 0) };
        alsoLabel.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        var also = new TextBox
        {
            Text = string.Join(" ", ChatterNotes.ListedAlso(nick).Select(name => "@" + name)),
            Margin = new Thickness(12, 2, 12, 4),
            ToolTip = "Other nicks, written like a Twitch message: @nick @nick. A space separates each one. The @ can stay. When one of them is already here, a new nick takes that button: blue if you said hello, magenta if they parted."
        };
        also.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
        also.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        also.SetResourceReference(TextBox.CaretBrushProperty, "ThemeText");
        also.SetResourceReference(Control.BorderBrushProperty, "ThemeBorder");
        _bareNick.Add(also);
        dialog.Closed += (_, _) => _bareNick.Remove(also);
        var box = new TextBox
        {
            Text = note.Text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 96,
            Margin = new Thickness(12, 4, 12, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ToolTip = "A note about this person. Saved with the nick. Esc closes."
        };
        box.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
        box.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        box.SetResourceReference(TextBox.CaretBrushProperty, "ThemeText");
        box.SetResourceReference(Control.BorderBrushProperty, "ThemeBorder");
        var save = new Button { Content = "Save", Width = 80, Margin = new Thickness(0, 0, 8, 12), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, Margin = new Thickness(0, 0, 12, 12), IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        var top = new StackPanel();
        top.Children.Add(heading);
        top.Children.Add(facts);
        top.Children.Add(badges);
        top.Children.Add(toggles);
        top.Children.Add(zoneLabel);
        top.Children.Add(zoneBox);
        top.Children.Add(alsoLabel);
        top.Children.Add(also);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420, Content = top };
        var root = new DockPanel();
        DockPanel.SetDock(scroll, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(scroll);
        root.Children.Add(buttons);
        root.Children.Add(box);
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            dialog.Close();
            e.Handled = true;
        };
        dialog.Content = root;
        save.Click += (_, _) =>
        {
            var zoneId = zoneBox.SelectedItem is ClockZone choice ? choice.Id : "";
            var kept = ChatterNotes.Write(note, nick, box.Text.Trim(), friend.IsChecked == true, nice.IsChecked == true, naughty.IsChecked == true, also.Text, zoneId);
            if (kept != null)
                PaintNoteBerry(kept);
            if (kept == null)
                _people.Remove(note);
            else if (NotesOpen() && !_people.Contains(kept))
                _people.Insert(0, kept);
            if (_scratchView == "notes")
                NotesStatus.Text = PeopleStatus();
            StatusText.Text = kept == null ? "Cleared the note on @" + nick + "." : "Noted @" + nick + ".";
            dialog.Close();
        };
        dialog.ShowDialog();
    }

    private void EditNote(ChatMessage message)
    {
        var next = AskNote(message);
        if (next == null)
            return;
        var note = next.Trim().Replace('\r', ' ').Replace('\n', ' ');
        while (note.Contains("  ", StringComparison.Ordinal))
            note = note.Replace("  ", " ", StringComparison.Ordinal);
        if (note.Length > 400)
            note = note[..400].TrimEnd();
        if (string.Equals(note, (message.Note ?? "").Trim(), StringComparison.Ordinal))
            return;

        var copied = false;
        foreach (var msg in SameMessages(message))
        {
            msg.Note = note;
            ApplyLook(msg);
            if (Copied.Contains(msg))
                copied = true;
        }
        if (copied)
            ScratchPad.Save(Copied);

        if (_saveDailyLogs)
            ChatLog.SetNote(NoteDay(message), message, note);
        RefreshNotes();
        StatusText.Text = note.Length == 0
            ? $"Cleared the note on {message.User}."
            : $"Noted {message.User}.";
    }

    private string? AskNote(ChatMessage message)
    {
        string? result = null;
        var dialog = new Window
        {
            Title = $"Note for {message.User}",
            Width = 460,
            Height = 190,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "ThemeWindow");
        dialog.SetResourceReference(Window.ForegroundProperty, "ThemeText");
        dialog.Resources = FloatTheme();
        dialog.SourceInitialized += (_, _) => PaintTitleBar(dialog);
        var box = new TextBox
        {
            Text = message.Note ?? "",
            MaxLength = 400,
            Height = 28,
            Margin = new Thickness(12, 12, 12, 8),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "This is saved on this message. The text log adds it after //. Enter stays in this box. Save stores the note."
        };
        box.SetResourceReference(Control.BackgroundProperty, "ThemeBar");
        box.SetResourceReference(Control.ForegroundProperty, "ThemeText");
        box.SetResourceReference(TextBox.CaretBrushProperty, "ThemeText");
        box.SetResourceReference(Control.BorderBrushProperty, "ThemeBorder");
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
        };
        var save = new Button { Content = "Save", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var clear = new Button { Content = "Clear", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        save.Click += (_, _) =>
        {
            result = box.Text;
            dialog.DialogResult = true;
        };
        clear.Click += (_, _) =>
        {
            box.Text = "";
            box.Focus();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 12, 12) };
        buttons.Children.Add(save);
        buttons.Children.Add(clear);
        buttons.Children.Add(cancel);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(box);
        dialog.Content = root;
        dialog.ShowDialog();
        return result;
    }

    private IEnumerable<ChatMessage> SameMessages(ChatMessage message)
    {
        var seen = new HashSet<ChatMessage>();
        foreach (var list in new IEnumerable<ChatMessage>[] { Messages, SavedLog, Copied, UserLines, NotesFeed }.Concat(_unseenHighlights.Values))
        {
            foreach (var msg in list)
            {
                if (!SameLine(msg, message) || !seen.Add(msg))
                    continue;
                yield return msg;
            }
        }
    }

    private static bool SameLine(ChatMessage left, ChatMessage right)
    {
        return string.Equals(left.Platform, right.Platform, StringComparison.OrdinalIgnoreCase)
            && string.Equals(left.User, right.User, StringComparison.Ordinal)
            && string.Equals(left.Time, right.Time, StringComparison.Ordinal)
            && string.Equals(left.Text ?? "", right.Text ?? "", StringComparison.Ordinal);
    }

    private string NoteDay(ChatMessage message)
    {
        var time = message.Time ?? "";
        if (time.Length >= 10 && DateTime.TryParseExact(time[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return time[..10];
        if (SavedLog.Contains(message) && _savedLogDay.Length >= 10)
            return _savedLogDay;
        return DateTime.Now.ToString("yyyy-MM-dd");
    }

    private static MenuItem MenuItem(string label, Action action)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => action();
        return item;
    }

    private bool NicknameHighlighted(string user)
    {
        var name = user.Trim();
        return name.Length > 0 && _highlights.Any(item => item.Word.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private void ToggleNicknameHighlight(string user)
    {
        var name = user.Trim();
        if (name.Length == 0)
            return;
        if (NicknameHighlighted(name))
        {
            _highlights.RemoveAll(item => item.Word.Equals(name, StringComparison.OrdinalIgnoreCase));
            StatusText.Text = $"Removed {name}.";
        }
        else
        {
            _highlights.Add(new HighlightEntry
            {
                Word = name,
                Color = "Green",
                Note = Highlights.NoteForColor("Green")
            });
            StatusText.Text = $"{name} is Green, Mi.";
        }

        TouchHighlightRules();

        ShowHighlightRows();
        SaveFavoriteLists();
        RefreshHighlightedViews();
    }

    private static ChatMessage? FindMessage(DependencyObject start)
    {
        for (var node = start; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement element && element.DataContext is ChatMessage message)
                return message;
        }

        return null;
    }

    private static bool IsInside(DependencyObject start, DependencyObject container)
    {
        for (var node = start; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, container))
                return true;
        }

        return false;
    }

    private void EnsureLogVisible()
    {
        if (_currentTab != "all")
            ShowTab(HomeRoom());
    }

    private void OpenUserPanel(string user)
    {
        EnsureLogVisible();
        _userPanelName = user;
        ClearSharedSource();
        UserPanelTitle.Text = user;
        UserPanel.Visibility = Visibility.Visible;
        UserSearchBox.Text = "";
        RefillUserPanel();
        UserList.UpdateLayout();
        ScrollListToEnd(UserList);
        StatusText.Text = $"{UserLines.Count} lines from {user} today.";
    }

    private void RefillUserPanel()
    {
        if (UserPanel.Visibility != Visibility.Visible || string.IsNullOrEmpty(_userPanelName))
            return;

        UserLines.Clear();
        foreach (var msg in Messages)
        {
            if (msg.User.Equals(_userPanelName, StringComparison.OrdinalIgnoreCase) && InSetTime(msg))
                UserLines.Add(msg);
        }
    }

    private void OpenCommonalities(ChatMessage selected)
    {
        var seeds = UsefulWords(selected);
        if (seeds.Count == 0)
        {
            StatusText.Text = "No useful words in that line.";
            return;
        }

        EnsureLogVisible();
        _userPanelName = "";
        UserLines.Clear();
        var used = new List<string>();
        foreach (var msg in Messages)
        {
            if (!ReferenceEquals(msg, selected) && !InSetTime(msg))
                continue;

            var words = UsefulWords(msg);
            var shared = seeds.Where(seed => words.Any(word => WordsMatch(seed, word))).ToList();
            if (shared.Count == 0 && !ReferenceEquals(msg, selected))
                continue;
            UserLines.Add(msg);
            foreach (var seed in shared)
            {
                if (!ReferenceEquals(msg, selected) && !used.Contains(seed, StringComparer.OrdinalIgnoreCase))
                    used.Add(seed);
            }
        }

        var sharedWords = used.Count == 0 ? "No other matches" : string.Join(" · ", used);
        MarkSharedSource(selected);
        UserPanelTitle.Text = "Shared/Paired · " + sharedWords;
        UserPanel.Visibility = Visibility.Visible;
        UserSearchBox.Text = "";
        UserList.UpdateLayout();
        ScrollListToItem(UserList, UserLines.IndexOf(selected));
        StatusText.Text = $"{UserLines.Count} lines share {sharedWords}.";
    }

    private static bool WordsMatch(string left, string right)
    {
        return left.Contains(right, StringComparison.OrdinalIgnoreCase)
            || right.Contains(left, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> UsefulWords(ChatMessage msg)
    {
        var found = new List<string>();
        void Take(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return;
            var word = new System.Text.StringBuilder();
            void Keep()
            {
                var text = word.ToString().Trim('\'');
                word.Clear();
                if (text.Length < 4 || StopWords.Contains(text))
                    return;
                if (found.Contains(text, StringComparer.OrdinalIgnoreCase))
                    return;
                found.Add(text);
            }

            foreach (var ch in value)
            {
                var letter = ch == '\u2019' ? '\'' : ch;
                if (char.IsLetterOrDigit(letter) || letter == '\'')
                    word.Append(letter);
                else
                    Keep();
            }
            Keep();
        }

        Take(msg.Text);
        if (msg.Parts != null)
        {
            foreach (var part in msg.Parts)
                Take(part.Type == "emote" ? part.Alt : part.Content);
        }

        return found;
    }

    private static readonly HashSet<string> StopWords = LoadStopWords();

    private static HashSet<string> LoadStopWords()
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "CommonWords.json");
            if (!File.Exists(path))
                return words;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("words", out var list))
                return words;

            foreach (var item in list.EnumerateArray())
            {
                var word = item.GetString()?.Trim().Trim('\'');
                if (!string.IsNullOrWhiteSpace(word))
                    words.Add(word);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        return words;
    }

    private void CopyToScratch(ChatMessage message)
    {
        if (Copied.Any(item => MessageKey(item) == MessageKey(message)))
        {
            StatusText.Text = "That line is already in Copied.";
            return;
        }

        Copied.Add(message);
        ScratchPad.Save(Copied);
        StatusText.Text = $"Copied {message.User}.";
    }

    private void DeleteScratch(ChatMessage message)
    {
        Copied.Remove(message);
        ScratchPad.Save(Copied);
        StatusText.Text = $"Removed {message.User} from Copied.";
    }

    private void RemoveMessageButton(ChatMessage message)
    {
        var removed = DropMessageButtons(new[] { message });
        if (removed == 0)
        {
            StatusText.Text = "That message is not in this list.";
            return;
        }

        StatusText.Text = "Removed that message.";
    }

    private void RemoveMessagesThrough(ChatMessage message)
    {
        var visible = new List<ChatMessage>();
        if (ChatList.ItemsSource is System.Collections.IEnumerable source)
        {
            foreach (var item in source)
            {
                if (item is ChatMessage msg)
                    visible.Add(msg);
            }
        }
        else
            visible = _shown.ToList();

        var index = -1;
        for (var i = 0; i < visible.Count; i++)
        {
            if (ReferenceEquals(visible[i], message))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            StatusText.Text = "That message is not in this list.";
            return;
        }

        var removing = new List<ChatMessage>(index + 1);
        for (var i = 0; i <= index; i++)
            removing.Add(visible[i]);

        var removed = DropMessageButtons(removing);
        if (visible.Count - removed > 0)
        {
            ScrollListToItem(ChatList, 0);
            StatusText.Text = $"Removed {removed} messages. The next one is now first.";
        }
        else
        {
            StatusText.Text = $"Removed {removed} messages. Reset loads the log again.";
        }
    }

    private async void ResetMessages_Click(object sender, RoutedEventArgs e)
    {
        await ReloadMessagesAsync();
    }

    private async Task ReloadMessagesAsync()
    {
        ReleasePick(scroll: false);
        var epoch = ++_logLoad;
        List<ChatMessage> today;
        try
        {
            _historyReady = false;
            today = await Task.Run(() => ChatLog.Load(DateTime.Now.ToString("yyyy-MM-dd")));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            if (epoch == _logLoad)
                _historyReady = true;
            StatusText.Text = "The log could not be read.";
            return;
        }

        if (epoch != _logLoad)
            return;

        Messages.Clear();
        UserLines.Clear();
        _loggedKeys.Clear();
        _stampCursor = null;
        _highlighted = null;
        _highlightQuery = "";
        UserPanel.Visibility = Visibility.Collapsed;

        var added = 0;
        _poolQuiet = true;
        _speechHold++;
        try
        {
            foreach (var msg in today)
            {
                try
                {
                    LogStamp.Apply(msg, ref _stampCursor);
                    ApplyLook(msg);
                    if (_loggedKeys.Add(MessageKey(msg)))
                        Messages.Add(msg);
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                }

                if (++added % 250 == 0)
                {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if (epoch != _logLoad)
                        break;
                }
            }
        }
        finally
        {
            _speechHold--;
            _poolQuiet = false;
            if (epoch == _logLoad)
            {
                RebuildPools();
            }
        }

        if (epoch != _logLoad)
            return;

        _historyReady = true;
        var pending = _pendingLive.ToList();
        _pendingLive.Clear();
        foreach (var msg in pending)
            AcceptLive(msg);
        FlushBooks();
        SweepReplyStyles();

        _messagesRemoved = false;
        RebuildFromTimer();
        RepoolHighlights();
        RefreshNotes();
        var shown = _shown.Count;
        if (_currentTab == "all")
            ScrollListToEnd(ChatList);
        _openLogDay = DateTime.Today;
        StatusText.Text = _buttonsWaiting
            ? "Buttons were cleared. Set a time to start again."
            : ShownCountText(shown);
    }

    private string ShownCountText(int shown)
    {
        if (_windowStart.Date < DateTime.Today)
            return $"{shown} messages from today.";
        return $"{shown} messages from this start.";
    }

    private void UpdateResetButton()
    {
        var show = _messagesRemoved
            && _currentTab == "all"
            && AllPoolSource().Count == 0;
        ResetButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
            UserPanel.Visibility = Visibility.Collapsed;
    }

    private int DropMessageButtons(IReadOnlyList<ChatMessage> removing)
    {
        var gone = new HashSet<ChatMessage>(removing);
        var removed = 0;
        _holdNumbers = true;
        try
        {
            for (var i = Messages.Count - 1; i >= 0; i--)
            {
                if (!gone.Contains(Messages[i]))
                    continue;
                Messages.RemoveAt(i);
                removed++;
            }
        }
        finally
        {
            _holdNumbers = false;
        }

        if (removed > 0)
            RenumberMessages();

        if (removed == 0)
            return 0;

        _messagesRemoved = true;
        for (var i = UserLines.Count - 1; i >= 0; i--)
        {
            if (gone.Contains(UserLines[i]))
                UserLines.RemoveAt(i);
        }

        if (_highlighted != null && gone.Contains(_highlighted))
        {
            _highlighted = null;
            _highlightQuery = "";
        }

        NoteMessageListChanged();
        UpdateResetButton();
        return removed;
    }

    private void NoteMessageListChanged()
    {
        if (_forgetMeNot && _historyReady)
            RescanForget();
        RefreshNotes();
    }

    private void CopyLineToClipboard(ChatMessage message)
    {
        CopyText(ChatLog.FormatLine(message), "Copied one line.");
    }

    private void CopyAll_Click(object sender, RoutedEventArgs e)
    {
        if (Copied.Count == 0)
        {
            StatusText.Text = "Nothing to copy.";
            return;
        }

        var text = string.Join(Environment.NewLine, Copied.Select(ChatLog.FormatLine));
        CopyText(text, $"Copied {Copied.Count} lines.");
    }

    private void CopyText(string text, string status)
    {
        StatusText.Text = CopyToClipboard(text) ? status : "Could not copy to the clipboard.";
    }

    private bool CopyToClipboard(string text)
    {
        const int cantOpen = unchecked((int)0x800401D0);
        var data = new DataObject();
        data.SetText(text);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException ex) when (ex.HResult == cantOpen)
            {
                System.Threading.Thread.Sleep(25);
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                return false;
            }
        }

        Logger.Log("Clipboard was busy.");
        return false;
    }

    private void CloseUserPanel_Click(object sender, RoutedEventArgs e)
    {
        UserPanel.Visibility = Visibility.Collapsed;
        _userPanelName = "";
        ClearSharedSource();
        UserLines.Clear();
        _userMatches.Clear();
        _userMatchIndex = -1;
        if (!string.IsNullOrWhiteSpace(SearchBox.Text) && _logMatches.Count > 0)
            ShowLogMatch(Math.Clamp(_logMatchIndex, 0, _logMatches.Count - 1));
        else
            ClearHighlights();
    }


    private void DuoSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Typing alone does nothing.
    }

    private void DuoSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        CommitSearch(0);
        e.Handled = true;
    }
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Typing alone does nothing. Search commits on Enter, ▲, or ▼.
    }

    private string ActiveSearchQuery()
    {
        if (_currentTab == "twitch-irc" && TwitchIrcFind != null)
            return TwitchIrcFind.Text.Trim();
        if (_currentTab == "twitch-chat" && _duoTwitchChat && DuoTwitchSearch != null)
            return DuoTwitchSearch.Text.Trim();
        if (_currentTab == "youtube-chat" && _duoYouTubeChat && DuoYouTubeSearch != null)
            return DuoYouTubeSearch.Text.Trim();
        return SearchBox.Text.Trim();
    }

    private void CommitSearch(int delta)
    {
        var query = ActiveSearchQuery();
        if (query.Length == 0)
        {
            _logMatches.Clear();
            _logMatchIndex = -1;
            ClearHighlights();
            ClearSearchChecks();
            StatusText.Text = "";
            return;
        }

        FindLogMatches();
        if (_logMatches.Count == 0)
            return;
        if (delta == 0)
            ShowLogMatch(0);
        else
            MoveLogMatch(delta);
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        CommitSearch(0);
        e.Handled = true;
    }

    private void SearchNext_Click(object sender, RoutedEventArgs e) => CommitSearch(1);

    private void SearchPrevious_Click(object sender, RoutedEventArgs e) => CommitSearch(-1);

    private void UserSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FindUserMatches();
    }

    private void UserSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        MoveUserMatch(e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
        e.Handled = true;
    }

    private void UserSearchNext_Click(object sender, RoutedEventArgs e) => MoveUserMatch(1);

    private void UserSearchPrevious_Click(object sender, RoutedEventArgs e) => MoveUserMatch(-1);


    private IEnumerable<ChatMessage> ActiveSearchSource()
    {
        var list = ActiveChatList();
        if (list?.ItemsSource is System.Collections.IEnumerable items)
        {
            foreach (var item in items)
            {
                if (item is ChatMessage msg && (msg.TimerHome.Length == 0 || msg.TimerHome == list.Name))
                    yield return msg;
            }
            yield break;
        }
        foreach (var msg in _shown)
            yield return msg;
    }

    private void FindLogMatches()
    {
        var query = ActiveSearchQuery();
        _logMatches.Clear();
        _logMatchIndex = -1;
        if (query.Length == 0)
        {
            ClearHighlights();
            ClearSearchChecks();
            StatusText.Text = "";
            return;
        }

        var source = ActiveSearchSource();
        foreach (var msg in source)
        {
            if (MessageMatches(msg, query))
                _logMatches.Add(msg);
        }

        if (_logMatches.Count == 0)
        {
            if (UserPanel.Visibility != Visibility.Visible)
                ClearHighlights();
            StatusText.Text = "No matches in the last 1,000 messages.";
            return;
        }

        ShowLogMatch(0);
    }

    private void MoveLogMatch(int delta)
    {
        if (_logMatches.Count == 0)
        {
            FindLogMatches();
            return;
        }

        var index = _logMatchIndex < 0 ? 0 : (_logMatchIndex + delta + _logMatches.Count) % _logMatches.Count;
        ShowLogMatch(index);
    }


    private void ClearSearchChecks()
    {
        foreach (var m in Messages)
            if (m.SearchCheck)
                m.SearchCheck = false;
    }
    private void ShowLogMatch(int index)
    {
        _logMatchIndex = index;
        var msg = _logMatches[index];
        HighlightMessage(msg, SearchBox.Text.Trim());
        var list = ActiveChatList() ?? ChatList;
        ScrollToMessage(list, msg);
        StatusText.Text = $"Match {index + 1} of {_logMatches.Count}";
        ClearSearchChecks();
        msg.SearchCheck = true;
    }

    private void FindUserMatches()
    {
        var query = UserSearchBox.Text.Trim();
        _userMatches.Clear();
        _userMatchIndex = -1;
        if (query.Length == 0)
        {
            if (!string.IsNullOrWhiteSpace(SearchBox.Text) && _logMatches.Count > 0)
                ShowLogMatch(Math.Clamp(_logMatchIndex, 0, _logMatches.Count - 1));
            else
                ClearHighlights();
            return;
        }

        foreach (var msg in UserLines)
        {
            if (MessageMatches(msg, query))
                _userMatches.Add(msg);
        }

        if (_userMatches.Count == 0)
        {
            ClearHighlights();
            StatusText.Text = "No matches.";
            return;
        }

        ShowUserMatch(0);
    }

    private void MoveUserMatch(int delta)
    {
        if (_userMatches.Count == 0)
        {
            FindUserMatches();
            return;
        }

        var index = _userMatchIndex < 0 ? 0 : (_userMatchIndex + delta + _userMatches.Count) % _userMatches.Count;
        ShowUserMatch(index);
    }

    private void ShowUserMatch(int index)
    {
        _userMatchIndex = index;
        HighlightMessage(_userMatches[index], UserSearchBox.Text.Trim());
        ScrollToMessage(UserList, _userMatches[index]);
        StatusText.Text = $"Match {index + 1} of {_userMatches.Count}";
    }

    private static bool MessageMatches(ChatMessage msg, string query)
    {
        var nickSearch = query.StartsWith("@");
        var term = nickSearch ? query.TrimStart('@') : query;
        if (term.Length == 0)
            return false;

        if (nickSearch)
        {
            if ((msg.User ?? "").Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
            if ((msg.ReplyUser ?? "").Contains(term, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        if (Highlights.WholeWord(msg.Text, term))
            return true;
        if (Highlights.WholeWord(msg.User, term))
            return true;
        if (Highlights.WholeWord(msg.ReplyUser, term))
            return true;
        if (Highlights.WholeWord(msg.ReplyText, term))
            return true;
        if (msg.Parts == null)
            return false;
        foreach (var part in msg.Parts)
        {
            if (part.Type == "emote" && Highlights.WholeWord(part.Alt, term))
                return true;
        }
        return false;
    }

    private void HighlightMessage(ChatMessage msg, string query)
    {
        ClearHighlights();
        _highlighted = msg;
        _highlightQuery = query;
        foreach (var piece in msg.Pieces)
        {
            if (piece.IsName)
                piece.MarkName();
            else if (piece.ShowImage == Visibility.Visible
                     && piece.Alt.Contains(query, StringComparison.OrdinalIgnoreCase))
                piece.MarkEmote();
            else if (!string.IsNullOrEmpty(piece.Text))
                piece.MarkText(query);
        }
    }

    private void ClearHighlights()
    {
        _highlighted = null;
        _highlightQuery = "";
        foreach (var msg in Messages)
        {
            foreach (var piece in msg.Pieces)
                piece.ClearMark();
        }
    }

    private void ScrollToMessage(ItemsControl list, ChatMessage msg)
    {
        void Bring()
        {
            var scroll = ListScroll(list);
            var index = list.Items.IndexOf(msg);
            if (scroll != null && index >= 0)
                scroll.ScrollToVerticalOffset(index);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromItem(msg) is FrameworkElement element)
                element.BringIntoView();
        }

        Bring();
        Dispatcher.BeginInvoke(Bring, DispatcherPriority.Loaded);
    }

    private void TabStrip_StylusDown(object sender, StylusDownEventArgs e)
    {
        if (_swipeAnim || TabStripBlocked(e.OriginalSource as DependencyObject))
            return;
        _fingerDown = true;
        _swipeTracking = true;
        _swipeMoved = false;
        _swipeDown = e.GetPosition(TabStrip);
    }

    private void TabStrip_StylusMove(object sender, StylusEventArgs e)
    {
        if (!_fingerDown)
            return;
        TrackSwipe(e.GetPosition(TabStrip), () => Stylus.Capture(TabStrip));
        if (_swipeMoved)
            e.Handled = true;
    }

    private void TabStrip_StylusUp(object sender, StylusEventArgs e)
    {
        if (!_fingerDown)
            return;
        _fingerDown = false;
        _swipeTracking = false;
        if (_swipeMoved)
        {
            FinishSwipe();
            e.Handled = true;
        }
        if (Stylus.Captured == TabStrip)
            Stylus.Capture(null);
    }

    private void TabStrip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_fingerDown || _swipeAnim || e.ChangedButton != MouseButton.Left)
            return;
        if (TabStripBlocked(e.OriginalSource as DependencyObject))
            return;
        _swipeTracking = true;
        _swipeMoved = false;
        _swipeDown = e.GetPosition(TabStrip);
    }

    private void TabStrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (_fingerDown || !_swipeTracking || _swipeAnim || e.LeftButton != MouseButtonState.Pressed)
            return;
        TrackSwipe(e.GetPosition(TabStrip), () => Mouse.Capture(TabStrip));
        if (_swipeMoved)
            e.Handled = true;
    }

    private void TrackSwipe(Point point, Action capture)
    {
        if (!_swipeTracking || _swipeAnim)
            return;
        var dx = point.X - _swipeDown.X;
        var dy = point.Y - _swipeDown.Y;
        if (!_swipeMoved)
        {
            if (Math.Abs(dx) < 14 && Math.Abs(dy) < 14)
                return;
            if (Math.Abs(dx) < Math.Abs(dy) * 1.15)
            {
                _swipeTracking = false;
                return;
            }

            _swipeMoved = true;
            BeginSwipe();
            _swipeX = dx;
            _swipeLastX = point.X;
            capture();
        }
        else
        {
            _swipeX += point.X - _swipeLastX;
            _swipeLastX = point.X;
        }

        if (_swipeDetached)
            return;
        NormalizeSwipe();
        LayoutSwipe();
    }

    private void TabStrip_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_swipeTracking || e.ChangedButton != MouseButton.Left)
            return;
        _swipeTracking = false;
        if (_swipeMoved)
        {
            FinishSwipe();
            e.Handled = true;
        }
        if (Mouse.Captured == TabStrip)
            Mouse.Capture(null);
    }

    private static bool TabStripBlocked(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is ScrollBar or RepeatButton or Thumb)
                return true;
            source = source is Visual
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private List<string> Screens()
    {
        var list = new List<string>();
        if (!_floats.ContainsKey("browser"))
        {
            foreach (var id in BrowserScreenIds())
                list.Add(id);
        }
        if (TabTwitchChat.Visibility == Visibility.Visible && !_floats.ContainsKey("twitch-chat"))
            list.Add("twitch-chat");
        if (TabTwitchIrc.Visibility == Visibility.Visible && !_floats.ContainsKey("twitch-irc"))
            list.Add("twitch-irc");
        if (TabYouTubeChat.Visibility == Visibility.Visible && !_floats.ContainsKey("youtube-chat"))
            list.Add("youtube-chat");
        if (TabAll.Visibility == Visibility.Visible)
            list.Add("all");
        if (!string.IsNullOrEmpty(_savedLogDay))
            list.Add("log-viewer");
        if (!_floats.ContainsKey("highlights"))
            list.Add("highlights");
        list.Add("scratch");
        if (_forgetMeNot && !_floats.ContainsKey("forget-me-not"))
            list.Add("forget-me-not");
        return list;
    }

    private string CurrentScreen() => _currentTab;

    private FrameworkElement ScreenElement(string id)
    {
        if (id == "scratch")
            return ScratchPage;
        if (id == "log-viewer")
            return LogViewerPage;
        if (id == "twitch-chat")
            return TwitchPage;
        if (id == "twitch-irc")
            return TwitchIrcPage;
        if (id == "youtube-chat")
            return YouTubePage;
        if (id == "highlights")
            return HighlightsPage;
        if (id == "forget-me-not")
            return ForgetPage;
        if (IsBrowserTab(id))
            return BrowserPage;
        return LogHost;
    }

    private void BeginSwipe()
    {
        var screens = Screens();
        var index = screens.IndexOf(CurrentScreen());
        _swipeDetached = index < 0;
        _swipeIndex = Math.Max(0, index);
        _swipeX = 0;
        _pairKey = "";
        _ghostId = "";
        _liveId = "";
        _swipeMoved = true;
    }

    private void NormalizeSwipe()
    {
        var width = Math.Max(1, ScreenHost.ActualWidth);
        var last = Screens().Count - 1;
        var guard = 0;
        while (_swipeX <= -width && _swipeIndex < last && guard++ < 12)
        {
            _swipeX += width;
            _swipeIndex++;
            _pairKey = "";
            _ghostId = "";
            _liveId = "";
        }

        while (_swipeX >= width && _swipeIndex > 0 && guard++ < 24)
        {
            _swipeX -= width;
            _swipeIndex--;
            _pairKey = "";
            _ghostId = "";
            _liveId = "";
        }

        if (_swipeIndex <= 0 && _swipeX > 0)
            _swipeX = 0;
        if (_swipeIndex >= last && _swipeX < 0)
            _swipeX = 0;
    }

    private void LayoutSwipe()
    {
        var screens = Screens();
        if (screens.Count == 0 || ScreenHost.ActualWidth < 1)
            return;
        _swipeIndex = Math.Clamp(_swipeIndex, 0, screens.Count - 1);
        var width = ScreenHost.ActualWidth;
        var anchor = screens[_swipeIndex];
        string? neighbor = null;
        var neighborLeft = 0d;
        if (_swipeX < 0 && _swipeIndex < screens.Count - 1)
        {
            neighbor = screens[_swipeIndex + 1];
            neighborLeft = _swipeX + width;
        }
        else if (_swipeX > 0 && _swipeIndex > 0)
        {
            neighbor = screens[_swipeIndex - 1];
            neighborLeft = _swipeX - width;
        }

        var key = anchor + ">" + (neighbor ?? "");
        if (key != _pairKey)
        {
            _pairKey = key;
            PrepareSwipePair(anchor, neighbor);
            HoldWebSwipe(anchor);
            if (neighbor != null)
                HoldWebSwipe(neighbor);
        }

        var anchorElement = ScreenElement(anchor);
        var shared = neighbor != null && ReferenceEquals(anchorElement, ScreenElement(neighbor));
        if (shared && _swipeGhost != null)
        {
            HideSwipeCover(0);
            HideSwipeCover(1);
            Slide(_swipeGhost, _swipeX);
            Slide(anchorElement, neighborLeft);
        }
        else if (neighbor != null)
        {
            ShowSwipeSide(anchorElement, _swipeX, 0);
            ShowSwipeSide(ScreenElement(neighbor), neighborLeft, 1);
        }
        else
        {
            ShowSwipeSide(anchorElement, 0, 0);
            HideSwipeCover(1);
        }

        ParkSwipePages(anchor, neighbor, shared);
        HighlightScreen(Math.Abs(_swipeX) > width * 0.5 && neighbor != null ? neighbor : anchor);
    }

    private void PrepareSwipePair(string anchor, string? neighbor)
    {
        if (neighbor == null)
        {
            DropSwipeGhost();
            PrepareScreen(anchor);
            return;
        }

        var anchorElement = ScreenElement(anchor);
        var shared = ReferenceEquals(anchorElement, ScreenElement(neighbor));
        if (!shared)
        {
            DropSwipeGhost();
            PrepareScreen(anchor);
            PrepareScreen(neighbor);
            return;
        }

        if (_ghostId != anchor)
        {
            PrepareScreen(anchor);
            ScreenHost.UpdateLayout();
            CaptureSwipe(anchorElement);
            _ghostId = anchor;
            _liveId = "";
        }

        if (_liveId != neighbor)
        {
            PrepareScreen(neighbor);
            _liveId = neighbor;
        }
    }

    private void PrepareScreen(string id)
    {
        if (id is "all" or "twitch" or "youtube")
            return;

        if (id == "twitch-chat")
            _ = EnsureViewAsync(TwitchView);
        else if (id == "youtube-chat")
            _ = EnsureViewAsync(YouTubeView);
        else if (IsBrowserTab(id))
            _ = OpenBrowserTabAsync(id);
    }

    private void CaptureSwipe(FrameworkElement page)
    {
        page.Visibility = Visibility.Visible;
        page.UpdateLayout();
        var width = Math.Max(1, (int)page.ActualWidth);
        var height = Math.Max(1, (int)page.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(page);
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)(width * dpi.DpiScaleX)),
            Math.Max(1, (int)(height * dpi.DpiScaleY)),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(page);
        _swipeGhost ??= new Image { IsHitTestVisible = false, Stretch = Stretch.Fill };
        _swipeGhost.Source = bitmap;
        if (!ScreenHost.Children.Contains(_swipeGhost))
            ScreenHost.Children.Add(_swipeGhost);
    }

    private void ShowSwipeSide(FrameworkElement element, double left, int slot)
    {
        if (element == TwitchPage || element == YouTubePage || element == BrowserPage)
        {
            var title = element == YouTubePage ? "YouTube Chat" : element == BrowserPage ? "Browser" : "Twitch Chat";
            Slide(SwipeCover(slot, title), left);
            return;
        }

        HideSwipeCover(slot);
        Slide(element, left);
    }

    private void HoldWebSwipe(string id)
    {
        var page = ScreenElement(id);
        if (!ReferenceEquals(page.Parent, ScreenHost))
            return;
        if (page == TwitchPage)
            PlaceChatPage(TwitchPage, TwitchView, false);
        else if (page == YouTubePage)
            PlaceChatPage(YouTubePage, YouTubeView, false);
        else if (page == BrowserPage)
        {
            BrowserPage.Visibility = Visibility.Visible;
            BrowserPage.Width = 1100;
            BrowserPage.Height = 760;
            BrowserPage.HorizontalAlignment = HorizontalAlignment.Left;
            BrowserPage.VerticalAlignment = VerticalAlignment.Top;
            BrowserPage.Margin = new Thickness(-12000, 0, 0, 0);
            BrowserPage.IsHitTestVisible = false;
            Panel.SetZIndex(BrowserPage, 0);
        }
    }

    private Border SwipeCover(int slot, string title)
    {
        var cover = _swipeCovers[slot];
        if (cover == null)
        {
            var label = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 18,
                Text = title
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            cover = new Border { IsHitTestVisible = false, Child = label };
            cover.SetResourceReference(Border.BackgroundProperty, "ThemeWindow");
            _swipeCovers[slot] = cover;
        }
        else if (cover.Child is TextBlock block)
            block.Text = title;

        if (!ScreenHost.Children.Contains(cover))
            ScreenHost.Children.Add(cover);
        return cover;
    }

    private void HideSwipeCover(int slot)
    {
        var cover = _swipeCovers[slot];
        if (cover == null)
            return;
        ScreenHost.Children.Remove(cover);
    }

    private void Slide(FrameworkElement element, double left)
    {
        element.Visibility = Visibility.Visible;
        element.IsHitTestVisible = false;
        element.HorizontalAlignment = HorizontalAlignment.Left;
        element.VerticalAlignment = VerticalAlignment.Stretch;
        element.Width = ScreenHost.ActualWidth;
        element.Height = double.NaN;
        element.Margin = new Thickness(left, 0, 0, 0);
        Panel.SetZIndex(element, 3);
    }

    private void ParkSwipePages(string anchor, string? neighbor, bool shared)
    {
        var live = new HashSet<FrameworkElement>();
        if (_swipeGhost != null && shared)
            live.Add(_swipeGhost);
        live.Add(ScreenElement(anchor));
        if (neighbor != null)
            live.Add(ScreenElement(neighbor));

        void Park(FrameworkElement page)
        {
            if (live.Contains(page) || !ReferenceEquals(page.Parent, ScreenHost))
                return;
            if (page == TwitchPage)
            {
                PlaceChatPage(TwitchPage, TwitchView, false);
                return;
            }

            if (page == YouTubePage)
            {
                PlaceChatPage(YouTubePage, YouTubeView, false);
                return;
            }

            ResetSlide(page);
            page.Visibility = Visibility.Collapsed;
        }

        Park(LogHost);
        Park(ScratchPage);
        Park(LogViewerPage);
        Park(HighlightsPage);
        Park(ForgetPage);
        Park(BrowserPage);
        Park(TwitchPage);
        Park(YouTubePage);
        Park(TwitchIrcPage);
    }

    private void HighlightScreen(string id)
    {
        var tab = id;
        HighlightTab(TabAll, tab == "all");
        HighlightTab(TabScratch, tab == "scratch");
        HighlightTab(TabTwitchChat, tab == "twitch-chat");
        HighlightTab(TabTwitchIrc, tab == "twitch-irc" || _floats.ContainsKey("twitch-irc"));
        HighlightTab(TabYouTubeChat, tab == "youtube-chat");
        PaintHighlightTab(tab == "highlights");
        PaintForgetTab(tab == "forget-me-not");
        HighlightTab(TabBrowser, id == "browser" || _floats.ContainsKey("browser"));
        HighlightSideBrowsers(id);
        HighlightTab(SetupButton, false);
    }

    private void FinishSwipe()
    {
        if (_swipeAnim || !_swipeMoved)
            return;
        if (_swipeDetached)
        {
            _swipeDetached = false;
            _swipeMoved = false;
            var row = Screens();
            if (row.Count > 0 && Math.Abs(_swipeX) >= 48)
                ShowScreen(_swipeX < 0 ? row[0] : row[^1]);
            _swipeX = 0;
            return;
        }
        var width = Math.Max(1, ScreenHost.ActualWidth);
        var screens = Screens();
        var forward = _swipeX <= -width * 0.22 && _swipeIndex < screens.Count - 1;
        var back = _swipeX >= width * 0.22 && _swipeIndex > 0;
        var target = forward ? -width : back ? width : 0;
        _swipeAnim = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            _swipeX += (target - _swipeX) * 0.38;
            if (Math.Abs(target - _swipeX) < 1)
            {
                timer.Stop();
                if (target < 0)
                    _swipeIndex++;
                else if (target > 0)
                    _swipeIndex--;
                _swipeIndex = Math.Clamp(_swipeIndex, 0, Screens().Count - 1);
                EndSwipeVisual();
                ShowScreen(Screens()[_swipeIndex]);
                return;
            }

            LayoutSwipe();
        };
        timer.Start();
    }

    private void EndSwipeVisual()
    {
        _swipeAnim = false;
        _swipeMoved = false;
        _swipeTracking = false;
        _swipeX = 0;
        _pairKey = "";
        _ghostId = "";
        _liveId = "";
        DropSwipeGhost();
        HideSwipeCover(0);
        HideSwipeCover(1);
        ResetSlide(LogHost);
        ResetSlide(ScratchPage);
        ResetSlide(LogViewerPage);
        ResetSlide(HighlightsPage);
        ResetSlide(ForgetPage);
        ResetSlide(BrowserPage);
        ResetSlide(TwitchPage);
        ResetSlide(YouTubePage);
        ResetSlide(TwitchIrcPage);
        if (Mouse.Captured == TabStrip || Mouse.Captured == ScreenHost)
            Mouse.Capture(null);
    }

    private void DropSwipeGhost()
    {
        if (_swipeGhost == null)
            return;
        ScreenHost.Children.Remove(_swipeGhost);
        _swipeGhost.Source = null;
        _swipeGhost = null;
    }

    private static void ResetSlide(FrameworkElement page)
    {
        page.ClearValue(FrameworkElement.WidthProperty);
        page.ClearValue(FrameworkElement.HeightProperty);
        page.Margin = new Thickness(0);
        page.HorizontalAlignment = HorizontalAlignment.Stretch;
        page.VerticalAlignment = VerticalAlignment.Stretch;
        page.IsHitTestVisible = true;
        Panel.SetZIndex(page, 1);
    }

    private void ShowScreen(string id)
    {
        ShowTab(id);
        if (id == "twitch-chat")
            _ = EnsureViewAsync(TwitchView);
        else if (id == "youtube-chat" && !_duoYouTubeChat)
            _ = OpenYouTubePopoutAsync(CurrentYouTubeVideoId());
        else if (IsBrowserTab(id))
            _ = OpenBrowserTabAsync(id);
    }

    private void PlaceChatPage(FrameworkElement page, WebView2 view, bool show)
    {
        if (!show
            && !page.IsHitTestVisible
            && page.Visibility == Visibility.Visible
            && page.Margin.Left <= -12000)
            return;

        page.Visibility = Visibility.Visible;
        if (show)
        {
            page.Width = double.NaN;
            page.Height = double.NaN;
            page.HorizontalAlignment = HorizontalAlignment.Stretch;
            page.VerticalAlignment = VerticalAlignment.Stretch;
            page.Margin = new Thickness(0);
            page.IsHitTestVisible = true;
            Panel.SetZIndex(page, 4);
            return;
        }

        page.Width = 960;
        page.Height = 720;
        page.HorizontalAlignment = HorizontalAlignment.Left;
        page.VerticalAlignment = VerticalAlignment.Top;
        page.Margin = new Thickness(-12000, 0, 0, 0);
        page.IsHitTestVisible = false;
        Panel.SetZIndex(page, 0);
        KeepControllerAwake(view);
    }

    private static PropertyInfo? _controllerVisible;
    private static bool _controllerVisibleReady;

    private static void KeepControllerAwake(WebView2 view)
    {
        try
        {
            if (view.CoreWebView2 == null)
                return;

            var controller = FindController(view);
            if (controller == null)
                return;
            if (!_controllerVisibleReady)
            {
                _controllerVisible = controller.GetType().GetProperty("IsVisible");
                _controllerVisibleReady = true;
            }

            if (_controllerVisible != null && _controllerVisible.CanWrite)
                _controllerVisible.SetValue(controller, true);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static object? FindController(WebView2 view)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        for (var type = view.GetType(); type != null; type = type.BaseType)
        {
            foreach (var property in type.GetProperties(flags))
            {
                if (property.GetIndexParameters().Length != 0 || property.PropertyType.GetProperty("IsVisible") == null)
                    continue;
                var value = property.GetValue(view);
                if (value != null)
                    return value;
            }

            foreach (var field in type.GetFields(flags))
            {
                if (field.FieldType.GetProperty("IsVisible") == null)
                    continue;
                var value = field.GetValue(view);
                if (value != null)
                    return value;
            }
        }

        return null;
    }
}

public sealed class ClockZone
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
}

public class SupportAlert
{
    public string Kind { get; set; } = "";
    public string Platform { get; set; } = "";
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
}

public class SystemNotice
{
    public string Kind { get; set; } = "";
    public string Platform { get; set; } = "";
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
    public string Time { get; set; } = "";
    public bool Support { get; set; }
}

public class ChatPiece : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private Brush _nameBrush = Brushes.Transparent;
    private Brush _imageBorder = Brushes.Transparent;
    private Thickness _imageThickness;
    private string _before = "";
    private string _match = "";
    private string _after = "";
    private Visibility _showText = Visibility.Visible;
    private Visibility _showHighlight = Visibility.Collapsed;

    private string _text = "";
    private double _fontSize = 14;
    private Brush _foreground = Brushes.White;

    public string Text
    {
        get => _text;
        set => Set(ref _text, value, nameof(Text));
    }

    public string ImageUrl { get; set; } = "";
    private ImageSource? _picture;
    public object? PictureSource => _picture != null ? _picture : (string.IsNullOrEmpty(ImageUrl) ? null : ImageUrl);

    public void UsePicture(ImageSource picture)
    {
        _picture = picture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PictureSource)));
    }

    public void UseRemote(string url)
    {
        ImageUrl = url;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PictureSource)));
    }
    public string Alt { get; set; } = "";
    public string User { get; set; } = "";
    public bool IsBerry { get; set; }
    public bool IsName { get; set; }
    public bool IsMention { get; set; }
    public double ImageHeight { get; set; } = 18;

    public double FontSize
    {
        get => _fontSize;
        set => Set(ref _fontSize, value, nameof(FontSize));
    }

    public FontWeight Weight { get; set; } = FontWeights.Normal;
    private FontStyle _fontStyle = FontStyles.Normal;
    public FontStyle FontStyle
    {
        get => _fontStyle;
        set => Set(ref _fontStyle, value, nameof(FontStyle));
    }

    private bool _underline;
    public bool Underline
    {
        get => _underline;
        set
        {
            if (_underline == value)
                return;
            _underline = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Underline)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Decorations)));
        }
    }

    public TextDecorationCollection? Decorations => _underline ? TextDecorations.Underline : null;
    public bool Shadow { get; set; }
    public Brush ShadowBrush { get; set; } = Brushes.Black;

    public Brush Foreground
    {
        get => _foreground;
        set => Set(ref _foreground, value, nameof(Foreground));
    }
    public Brush HighlightBrush { get; set; } = Brushes.Transparent;
    public bool SavedHighlight { get; set; }
    public Visibility ShowImage { get; set; } = Visibility.Collapsed;
    public Visibility ShowName { get; set; } = Visibility.Collapsed;
    public Visibility ShowLink { get; set; } = Visibility.Collapsed;
    public string Tip { get; set; } = "";

    public static readonly SolidColorBrush SystemEdgeBrush = Frozen(System.Windows.Media.Color.FromRgb(0xFF, 0xEB, 0x3B));
    public bool SystemEdge { get; set; }

    public Brush NameBrush
    {
        get => _nameBrush;
        set => Set(ref _nameBrush, value, nameof(NameBrush));
    }

    public Brush ImageBorder
    {
        get => _imageBorder;
        set => Set(ref _imageBorder, value, nameof(ImageBorder));
    }

    public Thickness ImageThickness
    {
        get => _imageThickness;
        set => Set(ref _imageThickness, value, nameof(ImageThickness));
    }

    public string Before
    {
        get => _before;
        set => Set(ref _before, value, nameof(Before));
    }

    public string Match
    {
        get => _match;
        set => Set(ref _match, value, nameof(Match));
    }

    public string After
    {
        get => _after;
        set => Set(ref _after, value, nameof(After));
    }

    public Visibility ShowText
    {
        get => _showText;
        set => Set(ref _showText, value, nameof(ShowText));
    }

    public Visibility ShowHighlight
    {
        get => _showHighlight;
        set => Set(ref _showHighlight, value, nameof(ShowHighlight));
    }

    public static ChatPiece Words(string text, double size, FontWeight weight, Brush brush)
    {
        return new ChatPiece
        {
            Text = text,
            FontSize = size,
            Weight = weight,
            Foreground = brush,
            ShowText = Visibility.Visible,
            ShowImage = Visibility.Collapsed,
            ShowName = Visibility.Collapsed
        };
    }

    public static ChatPiece Link(string url, double size, Brush brush)
    {
        return new ChatPiece
        {
            Text = url,
            FontSize = size,
            Weight = FontWeights.Normal,
            Foreground = brush,
            ShowText = Visibility.Collapsed,
            ShowImage = Visibility.Collapsed,
            ShowName = Visibility.Collapsed,
            ShowLink = Visibility.Visible,
            Tip = "Open this link."
        };
    }

    public static ChatPiece Name(string user, Brush brush, double size)
    {
        return new ChatPiece
        {
            IsName = true,
            User = user,
            Text = user + ":",
            FontSize = size,
            Weight = FontWeights.SemiBold,
            Foreground = brush,
            ShowText = Visibility.Collapsed,
            ShowImage = Visibility.Collapsed,
            ShowName = Visibility.Visible,
            Tip = "Right-click for Chat, common words, Copy, Note, or Remove."
        };
    }

    public static ChatPiece Mention(string user, Brush brush, double size)
    {
        var clean = user.Trim().TrimStart('@');
        return new ChatPiece
        {
            IsMention = true,
            User = clean,
            Text = "@" + clean,
            FontSize = size,
            Weight = FontWeights.SemiBold,
            Foreground = brush,
            ShowText = Visibility.Collapsed,
            ShowImage = Visibility.Collapsed,
            ShowName = Visibility.Visible,
            Tip = "Right-click for Chat, Shared/Paired, Highlight, Note, Copy, Reply, or Ignore."
        };
    }

    public static ChatPiece Image(string url, double height, string alt = "")
    {
        return new ChatPiece
        {
            ImageUrl = url,
            ImageHeight = height,
            Alt = alt,
            ShowImage = Visibility.Visible,
            ShowText = Visibility.Collapsed,
            ShowName = Visibility.Collapsed
        };
    }

    public void MarkName()
    {
        NameBrush = Brushes.Orange;
    }

    public void MarkText(string query)
    {
        if (SavedHighlight || query.Length == 0)
            return;
        var index = Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return;

        Before = Text[..index];
        Match = Text.Substring(index, query.Length);
        After = Text[(index + query.Length)..];
        ShowText = Visibility.Collapsed;
        ShowHighlight = Visibility.Visible;
    }

    public void MarkEmote()
    {
        ImageBorder = Brushes.Orange;
        ImageThickness = new Thickness(2);
    }

    public void ClearMark()
    {
        NameBrush = SystemEdge ? SystemEdgeBrush : Brushes.Transparent;
        ImageBorder = Brushes.Transparent;
        ImageThickness = new Thickness(0);
        ShowHighlight = Visibility.Collapsed;
        if (!IsName && ShowImage != Visibility.Visible)
            ShowText = Visibility.Visible;
    }

    private static SolidColorBrush Frozen(System.Windows.Media.Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void Set<T>(ref T field, T value, string name)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
