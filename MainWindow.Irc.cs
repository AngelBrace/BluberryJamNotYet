using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private IrcMonitor? _irc;
    private CancellationTokenSource? _ircLogin;
    private int _ircEpoch;
    private bool _ircAnnounced;
    private bool _ircComposerWired;
    private DispatcherTimer? _ircRoomTimer;
    private DispatcherTimer? _ircSaveTimer;
    private readonly ObservableCollection<IrcNickLine> _ircNicks = new();
    private readonly List<ChatMessage> _ircIgnoredRows = new();
    private bool _ircMonitor;

    private Task<string?> SayIrc(string text)
    {
        if (_irc == null)
            return Task.FromResult<string?>("IRC is not connected. Click Connect above.");
        return _irc.SayAsync(text, IrcComposer.ReplyId, IrcComposer.ReplyName);
    }

    private void NoteIrcEmote(string token)
    {
        _emoteRecent.RemoveAll(item => item.Equals(token, StringComparison.Ordinal));
        _emoteRecent.Insert(0, token);
        if (_emoteRecent.Count > 30)
            _emoteRecent.RemoveAt(30);
        if (_saveReady)
            SaveFavoriteLists();
    }

    private void WireIrcComposer()
    {
        if (_ircComposerWired)
            return;
        _ircComposerWired = true;
        IrcBadges.Updated += () => Dispatcher.BeginInvoke(ApplyIrcBadgeCatalog);
        IrcComposer.BoxFocused += () => _replyHome = "irc";
        IrcComposer.SendHandler = async text =>
        {
            var problem = await SayIrc(text);
            if (problem == null)
            {
                DuoTwitchBox.Clear();
                FollowAfterSend();
            }
            return problem;
        };
        IrcComposer.ButtonsProvider = () => ForgetCustomButtons.ToList();
        IrcComposer.ButtonRemoved += RemoveCustomButton;
        IrcComposer.ButtonPicked += LoadCreateFrom;
        IrcComposer.RecentProvider = () => _emoteRecent.ToList();
        IrcComposer.MentionProvider = () => _irc?.MentionNames() ?? Array.Empty<string>();
        IrcComposer.UsedEmote = NoteIrcEmote;
        if (_ircRoomTimer == null)
        {
            _ircRoomTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _ircRoomTimer.Tick += (_, _) =>
            {
                if (_irc == null)
                    return;
                var room = _irc.SendRoom();
                IrcComposer.ShowSendRoom(room.Left, room.Allowed);
                PracticeComposer.ShowSendRoom(room.Left, room.Allowed);
            };
            _ircRoomTimer.Start();
        }
        IrcComposer.ListsChanged += () => SyncEmoteLists(IrcComposer);
        IrcComposer.ChromeChanged += () => PinList(TwitchIrcList);
        PracticeComposer.ChromeChanged += () => PinList(PracticeList);
        IrcComposer.SettingsChanged += () => SyncGear(IrcComposer, defer: false);
        IrcComposer.AppearanceChanged += defer => SyncGear(IrcComposer, defer);
        IrcComposer.ClearRequested += () =>
        {
            RemoveTimerLines(msg => msg.TimerHome == TimerIrc);
            _ircRows.Clear();
            ClearIrcLocalEcho();
            _ircNumber = 0;
            _ircWaiting = 0;
            ShowIrcLatest();
            if (_showIrc)
                ParkTwitchTimerLines();
        };
        TwitchIrcList.ItemsSource = _ircRows;
    }

    private void ScheduleIrcSave()
    {
        if (!_saveReady)
            return;
        if (_ircSaveTimer == null)
        {
            _ircSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _ircSaveTimer.Tick += (_, _) =>
            {
                _ircSaveTimer.Stop();
                if (_saveReady)
                    SaveFavoriteLists();
            };
        }

        _ircSaveTimer.Stop();
        _ircSaveTimer.Start();
    }

    private void PrepareIrc()
    {
        ShowEventSubStatus();
        StartEventSub();
        if (!IrcExtension.Installed || !_showIrc)
            return;
        WireIrcComposer();
        if (IrcNickList.ItemsSource == null)
            IrcNickList.ItemsSource = _ircNicks;
        ShowIrcView(false);
        ApplyNickColumn();
        var channel = IrcName(DefaultName(TwitchChannels));
        ShowIrcChannel(channel, reload: true);
        var clientId = TwitchClientIdBox.Text.Trim();
        if (channel.Length == 0)
        {
            ShowIrcStatus(IrcLink.Login, "Check a Twitch channel in Setup.");
            return;
        }

        if (IrcAuth.Ready() == null)
        {
            ShowIrcStatus(IrcLink.Login, clientId.Length == 0
                ? "Add a Twitch client id in Setup, then click Connect."
                : "Click Connect to fetch a token.");
            return;
        }

        BeginIrc(channel, clientId);
    }

    private void FollowIrcChannel()
    {
        if (!IrcExtension.Installed || _irc == null)
            return;
        var channel = IrcName(DefaultName(TwitchChannels));
        if (channel.Length == 0 || channel.Equals(_irc.Channel, StringComparison.OrdinalIgnoreCase))
            return;
        var clientId = TwitchClientIdBox.Text.Trim();
        if (IrcAuth.Ready() == null)
        {
            ShowIrcChannel(channel, reload: true);
            ShowIrcStatus(IrcLink.Login, clientId.Length == 0
                ? "Add a Twitch client id in Setup, then click Connect."
                : "Click Connect to fetch a token.");
            return;
        }

        BeginIrc(channel, clientId);
    }

    private void BeginIrc(string channel, string clientId)
    {
        EnsureIrc();
        var previous = _irc!.Channel;
        _irc.Stop();
        _ircEpoch++;
        var reset = !channel.Equals(previous, StringComparison.OrdinalIgnoreCase);
        if (reset && previous.Length > 0)
            _ircFillFloor = DateTime.Now;
        StartIrcFill();
        ShowIrcChannel(channel, reload: true);
        HideIrcCode();
        SetIrcConnectLabel("Connect");
        TwitchIrcRoom.Text = "";
        LoadIrcChatHistory(channel, reset);
        _irc.Start(channel, clientId);
    }

    private void EnsureIrc()
    {
        if (_irc != null)
            return;
        _irc = new IrcMonitor();
        _irc.Line += line =>
        {
            var epoch = _ircEpoch;
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (epoch != _ircEpoch || _appClosing)
                        return;
                    AppendIrc(line);
                });
            }
            catch { /* the window is closing */ }
        };
        _irc.Chat += line =>
        {
            var epoch = _ircEpoch;
            void Show()
            {
                if (epoch != _ircEpoch || _appClosing)
                    return;
                AddIrcChat(line, live: true);
                if (line.Kind == IrcChatKind.Notice)
                    NoteGiftNotice(line);
            }

            try
            {
                // A send is already on the UI thread. Show that row before the write returns.
                if (line.Self && Dispatcher.CheckAccess())
                    Show();
                else
                    Dispatcher.BeginInvoke(Show);
            }
            catch { /* the window is closing */ }
        };
        _irc.ChatRetract += line =>
        {
            void Drop()
            {
                if (_appClosing)
                    return;
                RetractOwnSend(line);
            }

            try
            {
                if (Dispatcher.CheckAccess())
                    Drop();
                else
                    Dispatcher.BeginInvoke(Drop);
            }
            catch { /* the window is closing */ }
        };
        _irc.Nicks += () =>
        {
            var epoch = _ircEpoch;
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (epoch != _ircEpoch || _appClosing)
                        return;
                    RefreshIrcNicks();
                });
            }
            catch { /* the window is closing */ }
        };
        _irc.NamesList += () =>
        {
            var epoch = _ircEpoch;
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (epoch != _ircEpoch || _appClosing)
                        return;
                    ApplyOwnerFromNames();
                });
            }
            catch { /* the window is closing */ }
        };
        _irc.Notice += text =>
        {
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_appClosing)
                        return;
                    IrcComposer.ShowNote(text);
                });
            }
            catch { /* the window is closing */ }
        };
        _irc.RoomState += text =>
        {
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_appClosing)
                        return;
                    TwitchIrcRoom.Text = text;
                });
            }
            catch { /* the window is closing */ }
        };
        _irc.Status += (link, text) =>
        {
            var epoch = _ircEpoch;
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (epoch != _ircEpoch || _appClosing)
                        return;
                    ShowIrcStatus(link, text);
                });
            }
            catch { /* the window is closing */ }
        };
    }

    private void ShowIrcChannel(string channel, bool reload)
    {
        if (channel.Length == 0)
        {
            TwitchIrcHead.Text = "";
            IrcChannelStatus.Text = "";
            IrcFileStatus.Text = "";
            if (reload)
                IrcLogBox.Clear();
            return;
        }

        TwitchIrcHead.Text = "#" + channel;
        IrcChannelStatus.Text = "#" + channel;
        IrcFileStatus.Text = IrcLog.FileNameFor(channel, DateTime.Now);
        if (reload || IrcLogBox.Text.Length == 0)
        {
            IrcLogBox.Text = IrcLog.ReadExisting(channel);
            ScrollIrcLogToEnd();
        }
    }

    private void ShowIrcStatus(IrcLink link, string text)
    {
        IrcLinkStatus.Text = text;
        TwitchIrcLink.Text = text;
        if (link == IrcLink.On)
        {
            FillIrcSoon(35000);
            HideIrcCode();
            if (_ircLogin == null)
                SetIrcConnectLabel("Connect");
            if (!_ircAnnounced && _irc != null && _irc.Channel.Length > 0)
            {
                _ircAnnounced = true;
                StatusText.Text = "IRC connected to #" + _irc.Channel + ".";
            }

            return;
        }

        if (link == IrcLink.Login && _ircLogin == null)
            SetIrcConnectLabel("Connect");
    }

    private void SetIrcConnectLabel(string label)
    {
        TwitchIrcConnect.Content = label;
        IrcSetupConnect.Content = label;
    }

    private void ShowIrcCode(string code, string hint)
    {
        TwitchIrcCode.Text = code;
        TwitchIrcCodeHint.Text = hint;
        TwitchIrcCodePanel.Visibility = Visibility.Visible;
    }

    private void HideIrcCode()
    {
        TwitchIrcCodePanel.Visibility = Visibility.Collapsed;
    }

    private void AppendIrc(string line)
    {
        if (line.StartsWith('[') && line.Length >= 21 && LogStamp.TryRead(line[1..20], out var at))
        {
            var text = IrcLogBox.Text ?? "";
            var index = 0;
            var placed = false;
            for (var i = 0; i < text.Length;)
            {
                var nl = text.IndexOf('\n', i);
                var end = nl < 0 ? text.Length : nl + 1;
                var row = text[i..Math.Min(end, i + 21)];
                if (row.StartsWith('[') && row.Length >= 20 && LogStamp.TryRead(row[1..20], out var rowAt) && rowAt > at)
                {
                    index = i;
                    placed = true;
                    break;
                }

                if (nl < 0)
                    break;
                i = end;
            }

            if (placed)
            {
                IrcLogBox.Text = text.Insert(index, line);
                return;
            }
        }

        var follow = IrcLogBox.VerticalOffset + IrcLogBox.ViewportHeight >= IrcLogBox.ExtentHeight - 32;
        IrcLogBox.AppendText(line);
        if (line.Contains("Log started", StringComparison.Ordinal) && _irc != null && _irc.Channel.Length > 0)
            IrcFileStatus.Text = IrcLog.FileNameFor(_irc.Channel, DateTime.Now);
        if (follow)
            IrcLogBox.ScrollToEnd();
    }

    private void ScrollIrcLogToEnd()
    {
        Dispatcher.BeginInvoke(() =>
        {
            IrcLogBox.CaretIndex = IrcLogBox.Text.Length;
            IrcLogBox.ScrollToEnd();
        }, DispatcherPriority.ContextIdle);
    }

    private void RefreshIrcNicks()
    {
        if (_irc == null)
            return;
        var lines = _irc.NickLines(IrcComposer.NickBadges);
        var same = lines.Count == _ircNicks.Count;
        for (var i = 0; same && i < lines.Count; i++)
            same = SameNick(_ircNicks[i], lines[i]);
        if (!same)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (i < _ircNicks.Count)
                {
                    if (!SameNick(_ircNicks[i], lines[i]))
                        _ircNicks[i] = lines[i];
                }
                else
                {
                    _ircNicks.Add(lines[i]);
                }
            }

            while (_ircNicks.Count > lines.Count)
                _ircNicks.RemoveAt(_ircNicks.Count - 1);
        }

        IrcComposer.ShowChatters(lines.Count(line => !line.Header));
        if (_ircFreshPending && lines.Count > 0)
        {
            _ircFreshPending = false;
            RefreshIrcRowsSoon(2000);
        }
    }

    private static bool SameNick(IrcNickLine left, IrcNickLine right)
    {
        if (left.Header != right.Header || left.Label != right.Label || left.Pictures.Count != right.Pictures.Count)
            return false;
        for (var i = 0; i < left.Pictures.Count; i++)
        {
            if (!left.Pictures[i].Url.Equals(right.Pictures[i].Url, StringComparison.Ordinal))
                return false;
        }

        return true;
    }



    private EventSubClient? _eventSub;

    private async void StartEventSub()
    {
        var cred = EventSubAuth.Ready();
        if (cred == null)
            return;
        var channel = IrcName(DefaultName(TwitchChannels));
        if (channel.Length == 0)
            return;
        try
        {
            _eventSub ??= new EventSubClient();
            _eventSub.Status -= OnEventSubStatus;
            _eventSub.Message -= OnEventSubMessage;
            _eventSub.Status += OnEventSubStatus;
            _eventSub.Message += OnEventSubMessage;
            await _eventSub.StartAsync(cred, channel, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            StatusText.Text = "EventSub could not start.";
        }
    }

    private void OnEventSubStatus(string text)
    {
        Dispatcher.BeginInvoke(() =>
        {
            EventSubStatus.Text = text;
            StatusText.Text = text;
        });
    }

    private void OnEventSubMessage(ChatMessage msg)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (msg.NoticeType == "cheer")
            {
                HoldCheer(msg);
                return;
            }
            if (msg.IsSystemNotice && msg.Text.StartsWith("Title is now", StringComparison.Ordinal) && _highlightSounds)
                Highlights.PlayStreamElementsChime();
            if (msg.GiftEventTotal > 0)
                RememberCommunityTotal(msg.CommunityGiftId, msg.NoticeNick, msg.GiftEventTotal);
            QueueLive(msg);
        });
    }
    private DateTime _connectGate = DateTime.MinValue;

    private bool ConnectAllowed()
    {
        var now = DateTime.UtcNow;
        if (now - _connectGate < TimeSpan.FromSeconds(60))
        {
            var left = 60 - (int)(now - _connectGate).TotalSeconds;
            StatusText.Text = $"Connect is cooling down. {left}s.";
            return false;
        }
        _connectGate = now;
        return true;
    }

    private async void EventSubConnect_Click(object sender, RoutedEventArgs e)
    {
        if (!ConnectAllowed())
            return;
        var clientId = TwitchClientIdBox.Text.Trim();
        if (clientId.Length == 0)
        {
            TwitchClientIdBox.Focus();
            StatusText.Text = "Add the Twitch client id, then click EventSub.";
            return;
        }

        try
        {
            StatusText.Text = "Starting EventSub login…";
            var cred = await EventSubAuth.FetchDeviceAsync(clientId, (code, url) =>
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = "EventSub: go to " + url + " and enter " + code;
                    EventSubStatus.Text = "EventSub: waiting for " + code;
                });
            }, CancellationToken.None);
            ShowEventSubStatus();
            StatusText.Text = EventSubAuth.NeedsGrant(cred)
                ? "EventSub connected as " + cred.Login + ". Click EventSub again so Twitch can grant the new permissions."
                : "EventSub connected as " + cred.Login + ".";
            StartEventSub();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            EventSubStatus.Text = "EventSub: not connected.";
            StatusText.Text = ex.Message;
        }
    }

    private void ShowEventSubStatus()
    {
        var cred = EventSubAuth.Ready();
        EventSubStatus.Text = cred == null
            ? "EventSub: not connected."
            : EventSubAuth.NeedsGrant(cred)
                ? "EventSub: connected as " + cred.Login + ". Click EventSub again so Twitch can grant the new permissions."
                : "EventSub: connected as " + cred.Login;
    }
    private async void IrcConnect_Click(object sender, RoutedEventArgs e)
    {
        if (!ConnectAllowed())
            return;
        if (_ircLogin != null)
        {
            _ircLogin.Cancel();
            return;
        }

        var clientId = TwitchClientIdBox.Text.Trim();
        if (clientId.Length == 0)
        {
            ShowTab("setup");
            TwitchClientIdBox.Focus();
            StatusText.Text = "Add the Twitch client id, then click Connect.";
            return;
        }

        var channel = IrcName(DefaultName(TwitchChannels));
        if (channel.Length == 0)
        {
            ShowIrcStatus(IrcLink.Login, "Check a Twitch channel in Setup.");
            return;
        }

        SaveFavoriteLists();
        _ircLogin = new CancellationTokenSource();
        var token = _ircLogin.Token;
        SetIrcConnectLabel("Cancel");
        if (_currentTab != "twitch-irc" && !_floats.ContainsKey("twitch-irc"))
            ShowTab("twitch-irc");
        try
        {
            await IrcAuth.FetchDeviceAsync(clientId, (code, url) =>
            {
                ShowIrcCode(code, "Enter this code at " + url);
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    Logger.Log(ex);
                }
            }, token);
            HideIrcCode();
            BeginIrc(channel, clientId);
        }
        catch (OperationCanceledException)
        {
            HideIrcCode();
            ShowIrcStatus(IrcLink.Login, "Click Connect to fetch a token.");
        }
        catch (IrcNeedLoginException ex)
        {
            HideIrcCode();
            ShowIrcStatus(IrcLink.Login, ex.Message);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            HideIrcCode();
            ShowIrcStatus(IrcLink.Login, "Twitch did not return a token. Click Connect to try again.");
        }
        finally
        {
            _ircLogin?.Dispose();
            _ircLogin = null;
            SetIrcConnectLabel("Connect");
        }
    }

    private void IrcView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode })
            return;
        ShowIrcView(mode == "monitor");
    }

    private void ShowIrcView(bool monitor)
    {
        _ircMonitor = monitor;
        TwitchIrcList.Visibility = monitor ? Visibility.Collapsed : Visibility.Visible;
        IrcMonitorView.Visibility = monitor ? Visibility.Visible : Visibility.Collapsed;
        ShowIrcLatest();
        HighlightTab(IrcViewChat, !monitor);
        HighlightTab(IrcViewMonitor, monitor);
        if (monitor)
            ScrollIrcLogToEnd();
        else
            ShowHeldTimerLines();
    }

    private void ApplyNickColumn()
    {
        var show = IrcComposer.ShowNickList;
        IrcNickColumn.Width = new GridLength(show ? 168 : 0);
        IrcNickHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RefreshIrcNicks();
    }

    private bool ConfirmIgnore(string nick, DependencyObject? source)
    {
        nick = nick.Trim().TrimStart('@');
        if (nick.Length == 0)
            return false;
        var dialog = new Window
        {
            Title = "Ignore",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            Owner = WindowOf(source),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "ThemeWindow");
        dialog.SetResourceReference(Window.ForegroundProperty, "ThemeText");
        dialog.Resources = FloatTheme();
        dialog.SourceInitialized += (_, _) => PaintTitleBar(dialog);
        var text = new TextBlock
        {
            Text = "Do you want to ignore @" + nick + "?",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 16, 16, 12),
            FontSize = 14
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
        var yes = new Button
        {
            Content = "Yes",
            IsDefault = true,
            MinWidth = 72,
            Padding = new Thickness(16, 4, 16, 4),
            Margin = new Thickness(0, 0, 8, 0)
        };
        var no = new Button
        {
            Content = "No",
            IsCancel = true,
            MinWidth = 72,
            Padding = new Thickness(16, 4, 16, 4)
        };
        yes.Click += (_, _) => dialog.DialogResult = true;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 0, 16, 16)
        };
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(text);
        dialog.Content = root;
        return dialog.ShowDialog() == true;
    }

    private void IgnoreIrc(ChatMessage msg)
    {
        var name = msg.Login.Length > 0 ? msg.Login.Trim() : (msg.User ?? "").Trim();
        if (name.Length == 0)
            return;
        RememberIrcIgnore(name);
        StatusText.Text = name + ": IRC lines are hidden.";
    }

    // A local /ignore or /unignore. True means the line was consumed and must not be sent.
    private bool TryHandleSlashIgnore(string? line)
    {
        if (!IsIgnoreCommand(line, out var unignore, out var nick))
            return false;
        if (nick.Length == 0)
        {
            StatusText.Text = (unignore ? "/unignore" : "/ignore") + " needs a nickname.";
            return true;
        }

        if (unignore)
            UnignoreIrc(nick);
        else
        {
            var stored = _ircIgnored.FirstOrDefault(item => item.Equals(nick, StringComparison.OrdinalIgnoreCase));
            RememberIrcIgnore(nick);
            StatusText.Text = (stored ?? nick) + ": IRC lines are hidden.";
        }

        return true;
    }

    private static bool IsIgnoreCommand(string? line, out bool unignore, out string nick)
    {
        unignore = false;
        nick = "";
        var text = (line ?? "").Trim();
        if (text.Length == 0 || text[0] != '/')
            return false;
        var cut = 0;
        while (cut < text.Length && !char.IsWhiteSpace(text[cut]))
            cut++;
        var cmd = text[..cut];
        if (cmd.Equals("/unignore", StringComparison.OrdinalIgnoreCase))
            unignore = true;
        else if (!cmd.Equals("/ignore", StringComparison.OrdinalIgnoreCase))
            return false;
        nick = IgnoreToken(text[cut..]);
        return true;
    }

    // The first word after the command, without a leading @. That is how the list stores a nick.
    private static string IgnoreToken(string raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0)
            return "";
        var cut = 0;
        while (cut < text.Length && !char.IsWhiteSpace(text[cut]))
            cut++;
        return text[..cut].Trim().TrimStart('@').Trim();
    }

    private static string IgnoreStored(string? raw) => (raw ?? "").Trim().TrimStart('@').Trim();

    // Adds the nick, hides lines already on screen, and saves. False when there is no nick or they are already listed.
    private bool RememberIrcIgnore(string name)
    {
        name = IgnoreStored(name);
        if (name.Length == 0)
            return false;
        if (_ircIgnored.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            HideIgnoredIrcRows();
            return false;
        }
        _ircIgnored.Add(name);
        HideIgnoredIrcRows();
        if (_saveReady)
            SaveFavoriteLists();
        ShowIgnoreSetup();
        return true;
    }

    private void UnignoreIrc(string name)
    {
        var shown = IgnoreStored(name);
        if (shown.Length == 0)
        {
            StatusText.Text = "/unignore needs a nickname.";
            return;
        }

        var stored = _ircIgnored.FirstOrDefault(item => item.Equals(shown, StringComparison.OrdinalIgnoreCase));
        var removed = _ircIgnored.RemoveAll(item => item.Equals(shown, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            StatusText.Text = shown + " is not ignored.";
            return;
        }

        if (_saveReady)
            SaveFavoriteLists();
        ShowIgnoreSetup();
        ShowIgnoredIrcRows();
        RevealIrcFromLog(stored ?? shown);
        StatusText.Text = (stored ?? shown) + ": IRC lines are showing again.";
    }

    private void IgnoreSetupClear_Click(object sender, RoutedEventArgs e)
    {
        if (_ircIgnored.Count == 0)
        {
            ShowIgnoreSetup();
            return;
        }

        _ircIgnored.Clear();
        if (_saveReady)
            SaveFavoriteLists();
        ShowIgnoreSetup();
        ShowIgnoredIrcRows();
        RevealIrcFromLog(null);
        StatusText.Text = "The ignore list is clear. IRC lines are showing again.";
    }

    private void HideIgnoredIrcRows()
    {
        var hid = false;
        for (var i = _ircRows.Count - 1; i >= 0; i--)
        {
            var row = _ircRows[i];
            if (row.TimerHome.Length > 0 || !IsIrcIgnored(row.Login, row.User))
                continue;
            _ircRows.RemoveAt(i);
            _ircIgnoredRows.Add(row);
            hid = true;
        }

        if (hid)
            RenumberIrcRows();
    }

    private void ShowIgnoredIrcRows()
    {
        var shown = false;
        for (var i = _ircIgnoredRows.Count - 1; i >= 0; i--)
        {
            var row = _ircIgnoredRows[i];
            if (IsIrcIgnored(row.Login, row.User))
                continue;
            _ircIgnoredRows.RemoveAt(i);
            if (_ircRows.Contains(row))
                continue;
            _ircRows.Insert(IrcRowIndex(row), row);
            shown = true;
        }

        if (shown)
            RenumberIrcRows();
    }

    // Lines that arrived while ignored were never put on screen. Read them back without reconnecting.
    private void RevealIrcFromLog(string? onlyNick)
    {
        var channel = _irc?.Channel ?? "";
        if (channel.Length == 0)
            return;
        var added = false;
        foreach (var line in IrcLog.ReadChatHistory(channel, DateTime.Now))
        {
            if (onlyNick != null
                && !onlyNick.Equals(line.Login, StringComparison.OrdinalIgnoreCase)
                && !onlyNick.Equals(line.Display, StringComparison.OrdinalIgnoreCase))
                continue;
            if (IsIrcIgnored(line.Login, line.Display))
                continue;
            var before = _ircRows.Count;
            AddIrcChat(line, live: false);
            if (_ircRows.Count != before)
                added = true;
        }

        if (added)
            RenumberIrcRows();
    }

    private void ShowIgnoreSetup()
    {
        if (IgnoreSetup == null || IgnoreSetupList == null)
            return;
        IgnoreSetupList.Children.Clear();
        if (_ircIgnored.Count == 0)
        {
            IgnoreSetup.Visibility = Visibility.Collapsed;
            return;
        }

        IgnoreSetup.Visibility = Visibility.Visible;
        foreach (var name in _ircIgnored)
        {
            var who = name;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
            var button = new Button
            {
                Content = "Unignore",
                Padding = new Thickness(12, 4, 12, 4),
                MinWidth = 88,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Show this person in the chat again. Lines already hidden stay hidden until you connect again."
            };
            DockPanel.SetDock(button, Dock.Right);
            button.Click += (_, _) => UnignoreIrc(who);
            var label = new TextBlock
            {
                Text = who,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeText");
            row.Children.Add(button);
            row.Children.Add(label);
            IgnoreSetupList.Children.Add(row);
        }
    }

    private void TwitchClientId_LostFocus(object sender, RoutedEventArgs e) => SaveFavoriteLists();

    private static string IrcName(string raw)
    {
        var name = (raw ?? "").Trim();
        var site = name.IndexOf("twitch.tv/", StringComparison.OrdinalIgnoreCase);
        if (site >= 0)
        {
            name = name[(site + "twitch.tv/".Length)..];
            var cut = name.IndexOfAny(new[] { '/', '?', '#' });
            if (cut >= 0)
                name = name[..cut];
        }

        name = name.Trim().TrimStart('@', '#').ToLowerInvariant();
        if (name.Length is < 1 or > 25)
            return "";
        foreach (var c in name)
        {
            if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
                return "";
        }

        return name;
    }

    private void IrcNick_RightClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            var pos = e.GetPosition(IrcNickHost);
            var hit = VisualTreeHelper.HitTest(IrcNickHost, pos)?.VisualHit as DependencyObject;
            FrameworkElement? target = null;
            var current = hit;
            while (current != null)
            {
                if (current is FrameworkElement fe && fe.DataContext is IrcNickLine)
                {
                    target = fe;
                    break;
                }
                current = VisualTreeHelper.GetParent(current);
            }

            if (target?.DataContext is not IrcNickLine line || line.Header || string.IsNullOrWhiteSpace(line.Text))
            {
                Logger.Log($"Nicklist RMB: no nick under mouse (hit={hit?.GetType().Name})");
                return;
            }

            Logger.Log($"Nicklist RMB: opening menu for {line.Text}");
            target.ToolTip = "Right-click for Chat, Shared/Paired, Highlight, Note, Copy, Reply, or Ignore.";

            var message = new ChatMessage
            {
                User = line.Text,
                FromIrc = true,
                Platform = "twitch"
            };
            OpenUserMenu(line.Text, message, target, false);
            e.Handled = true;
        }
        catch (Exception ex)
        {
            Logger.Log("Nicklist RMB failed: " + ex);
        }
    }

}
