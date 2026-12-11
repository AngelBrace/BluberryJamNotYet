using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace BluberryJam;

public partial class MainWindow
{
    public ObservableCollection<ChatMessage> PracticeRows { get; } = new();
    private string _scratchView = "room";
    private bool _gearSync;
    private bool _listSync;

    private void ScratchView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string view })
            return;
        ShowScratchView(view);
    }

    private void ShowScratchView(string view)
    {
        _scratchView = view;
        NoRoomPage.Visibility = view == "room" ? Visibility.Visible : Visibility.Collapsed;
        PaintPad.Visibility = view == "paint" ? Visibility.Visible : Visibility.Collapsed;
        CopiedPage.Visibility = view == "copied" ? Visibility.Visible : Visibility.Collapsed;
        StatsPage.Visibility = view == "stats" ? Visibility.Visible : Visibility.Collapsed;
        NotesPage.Visibility = view == "notes" ? Visibility.Visible : Visibility.Collapsed;
        HighlightTab(ScratchNoRoom, view == "room");
        HighlightTab(ScratchPaint, view == "paint");
        HighlightTab(ScratchCopied, view == "copied");
        HighlightTab(ScratchStats, view == "stats");
        HighlightTab(ScratchNotes, view == "notes");
        if (view == "notes")
            RefreshNotes();
        if (view == "stats")
            RefreshScratchStats();
        if (_currentTab != "scratch")
            return;
        if (view == "paint")
            PaintPad.Focus();
        else if (view == "room")
            PracticeComposer.FocusBox();
        else if (view == "notes")
            ListScroll(NotesList)?.ScrollToHome();
        if (view == "room")
            ShowHeldTimerLines();
    }

    private void WirePracticeComposer()
    {
        PracticeList.ItemsSource = PracticeRows;
        PracticeComposer.Practice = true;
        PracticeComposer.CopyGearFrom(IrcComposer);
        PracticeComposer.SetLists(IrcComposer.Fave, IrcComposer.Quick);
        PracticeComposer.SendHandler = PostPractice;
        PracticeComposer.ButtonsProvider = () => ForgetCustomButtons.ToList();
        PracticeComposer.ButtonRemoved += RemoveCustomButton;
        PracticeComposer.ButtonPicked += LoadCreateFrom;
        PracticeComposer.RecentProvider = () => _emoteRecent.ToList();
        PracticeComposer.MentionProvider = () => _irc?.MentionNames() ?? Array.Empty<string>();
        PracticeComposer.UsedEmote = NoteIrcEmote;
        PracticeComposer.ListsChanged += () => SyncEmoteLists(PracticeComposer);
        PracticeComposer.SettingsChanged += () => SyncGear(PracticeComposer, defer: false);
        PracticeComposer.AppearanceChanged += defer => SyncGear(PracticeComposer, defer);
        PracticeComposer.ClearRequested += () =>
        {
            RemoveTimerLines(msg => msg.TimerHome == TimerNoRoom);
            PracticeRows.Clear();
        };
        PracticeComposer.PlainChanged += ShowPracticeEditor;
        PracticeComposer.CatalogRequested += OpenNoRoomCatalog;
    }

    // The No Room ☺ opens the floating Emotes panel (with Create) aimed at the box you are editing:
    // the composer line in # mode, or PracticePad in plain (abc) mode.
    private TextBox NoRoomEditBox => PracticeComposer.PlainText ? PracticePad : PracticeComposer.Box;

    private bool IsNoRoomBox(TextBox? box) => box != null && (box == PracticeComposer.Box || box == PracticePad);

    private void OpenNoRoomCatalog()
    {
        CloseReplyMinorPopups();
        if (EmotePickerPopup.IsOpen && IsNoRoomBox(_replyEmoteBox))
        {
            EmotePickerPopup.IsOpen = false;
            return;
        }

        _replyEmoteBox = NoRoomEditBox;
        if (!EmotePickerPopup.IsOpen)
            OpenEmoteCatalogCore();
        StatusText.Text = "Pick emotes for No Room. The panel stays open until you close it.";
    }

    private void ShowPracticeEditor()
    {
        var plain = PracticeComposer.PlainText;
        PracticeList.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        PracticePad.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;
        NoRoomClear.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        if (EmotePickerPopup.IsOpen && IsNoRoomBox(_replyEmoteBox))
            _replyEmoteBox = NoRoomEditBox;
        if (plain)
            PracticePad.Focus();
        else
            ShowHeldTimerLines();
    }

    private void NoRoomClear_Click(object sender, RoutedEventArgs e) => PracticeComposer.RequestClear();

    private void SyncEmoteLists(IrcCompose from)
    {
        if (_listSync)
            return;
        _listSync = true;
        var to = ReferenceEquals(from, IrcComposer) ? PracticeComposer : IrcComposer;
        to.SetLists(from.Fave, from.Quick);
        _listSync = false;
        if (_saveReady)
            SaveFavoriteLists();
    }

    private void SyncGear(IrcCompose from, bool defer)
    {
        if (_gearSync)
            return;
        _gearSync = true;
        var to = ReferenceEquals(from, IrcComposer) ? PracticeComposer : IrcComposer;
        to.CopyGearFrom(from);
        _gearSync = false;
        if (defer)
            RestyleIrcSoon();
        else
        {
            ApplyNickColumn();
            RestyleIrcNow();
        }
        if (!_saveReady)
            return;
        if (defer)
            ScheduleIrcSave();
        else
            SaveFavoriteLists();
    }

    private (int Font, bool Time, bool Readable, int Reply, bool Marks) _ircPieceLook;
    private int _ircRowSpace = -1;
    private System.Windows.Threading.DispatcherTimer? _ircRestyleTimer;

    private (int, bool, bool, int, bool) IrcPieceLook() =>
        (IrcComposer.ChatFont, IrcComposer.ShowTimestamps, IrcComposer.ReadableColors, IrcComposer.ReplyStyle, IrcComposer.ClassicMarks);

    private void RestyleIrcNow()
    {
        _ircRestyleTimer?.Stop();
        _ircPieceLook = IrcPieceLook();
        _ircRowSpace = IrcComposer.LineSpace;
        RestyleIrcEverywhere();
    }

    // A slider step changes the gap at once. Words are rebuilt once the slider rests.
    private void RestyleIrcSoon()
    {
        var space = IrcComposer.LineSpace;
        if (space != _ircRowSpace)
        {
            _ircRowSpace = space;
            SpaceIrcRows(space);
        }
        if (IrcPieceLook().Equals(_ircPieceLook))
            return;
        if (_ircRestyleTimer == null)
        {
            _ircRestyleTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _ircRestyleTimer.Tick += (_, _) => RestyleIrcNow();
        }
        _ircRestyleTimer.Stop();
        _ircRestyleTimer.Start();
    }

    private void RestylePractice()
    {
        foreach (var msg in PracticeRows)
            ApplyLook(msg);
    }

    private Task<string?> PostPractice(string text)
    {
        var raw = (text ?? "").Trim();
        if (raw.Length == 0)
            return Task.FromResult<string?>("Type a message first.");
        if (PracticeComposer.PlainText)
        {
            var plain = new ChatMessage
            {
                Platform = "twitch",
                ChannelRole = "plain",
                Text = raw,
                Parts = { new ChatPart { Type = "text", Content = raw } }
            };
            ApplyLook(plain);
            var followPlain = IsNearBottom(PracticeList);
            PracticeRows.Add(plain);
            if (followPlain)
                ScrollListToEnd(PracticeList);
            return Task.FromResult<string?>(null);
        }

        var action = raw.StartsWith("/me ", StringComparison.OrdinalIgnoreCase);
        var body = action ? raw[4..].Trim() : raw;
        if (body.Length == 0 && action)
            return Task.FromResult<string?>("Type a message first.");
        if (!action && raw.StartsWith('/'))
            return Task.FromResult<string?>("Practice posts a message. Slash commands are not sent.");

        var login = "";
        var display = "";
        var color = "";
        var badges = "";
        var room = "";
        var known = _irc != null && _irc.TrySelf(out login, out display, out color, out badges, out room);
        if (!known)
        {
            display = ForgetMeBox == null ? "" : ForgetMeBox.Text.Trim().TrimStart('@');
            login = display;
            if (display.Length == 0)
                display = "You";
        }

        var msg = new ChatMessage
        {
            Platform = "twitch",
            FromIrc = true,
            IrcMine = true,
            Login = login,
            User = display,
            NameColor = color.Length > 0 ? color : DefaultIrcColor(login.Length > 0 ? login : display),
            IsAction = action,
            Text = action ? body : raw,
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            BadgeTag = badges,
            BadgeRoom = room,
            Badges = IrcBadgeList(badges, room),
            Parts = IrcParts(action ? body : raw, "")
        };
        msg.IrcMarks = IrcRoom.MarksForTag(badges);
        ApplyLook(msg);
        var follow = IsNearBottom(PracticeList);
        PracticeRows.Add(msg);
        if (follow)
            ScrollListToEnd(PracticeList);
        return Task.FromResult<string?>(null);
    }

    private void OpenPracticeCopy(ChatMessage message, FrameworkElement element)
    {
        var text = message.IsAction ? "/me " + (message.Text ?? "") : message.Text ?? "";
        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Copy", () => CopyPractice(text, "Copied.")));
        menu.Items.Add(MenuItem("Copy+Paste to BluberryJam", () => PastePracticeToTwitch(text)));
        menu.Items.Add(MenuItem("Copy+Paste to Twitch IRC Chat", () => PastePracticeToIrc(text)));
        menu.PlacementTarget = element;
        menu.IsOpen = true;
    }

    private void CopyPractice(string text, string status)
    {
        StatusText.Text = CopyToClipboard(text) ? status : "That text did not copy.";
    }

    private void PastePracticeToTwitch(string text)
    {
        CopyPractice(text, "Copied.");
        var line = text.Length > IrcMonitor.MessageLimit ? text[..IrcMonitor.MessageLimit] : text;
        DuoTwitchBox.Text = line;
        DuoTwitchBox.CaretIndex = DuoTwitchBox.Text.Length;
        StatusText.Text = "The line is in the BluberryJam box.";
    }

    private void PastePracticeToIrc(string text)
    {
        CopyPractice(text, "The message is in the IRC line.");
        IrcComposer.SetLine(text);
    }
}
