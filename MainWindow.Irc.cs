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
        IrcComposer.IgnoredProvider = () => _ircIgnored.ToList();
        IrcComposer.UnignoreRequested += UnignoreIrc;
        IrcComposer.ShowIgnored(_ircIgnored);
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
            _ircRows.Clear();
            _ircNumber = 0;
            _ircWaiting = 0;
            ShowIrcLatest();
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
            try
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (epoch != _ircEpoch || _appClosing)
                        return;
                    AddIrcChat(line, live: true);
                    if (line.Kind == IrcChatKind.Notice)
                        NoteGiftNotice(line);
                });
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
        var raw = IrcLogBox.Text ?? "";
        if (raw.Length > 1_500_000)
        {
            var text = raw;
            var cut = text.Length - 400_000;
            var nl = text.IndexOf('\n', cut);
            IrcLogBox.Text = text[(nl < 0 ? cut : nl + 1)..];
        }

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
            if (msg.IsSystemNotice && msg.Text.StartsWith("Title is now", StringComparison.Ordinal) && _highlightSounds)
                Highlights.PlayStreamElementsChime();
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
            EventSubStatus.Text = "EventSub: connected as " + cred.Login;
            StatusText.Text = "EventSub connected as " + cred.Login + ".";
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
    }

    private void ApplyNickColumn()
    {
        var show = IrcComposer.ShowNickList;
        IrcNickColumn.Width = new GridLength(show ? 168 : 0);
        IrcNickHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RefreshIrcNicks();
    }

    private void IgnoreIrc(ChatMessage msg)
    {
        var name = msg.Login.Length > 0 ? msg.Login.Trim() : (msg.User ?? "").Trim();
        if (name.Length == 0)
            return;
        if (_ircIgnored.Any(item => item.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return;
        _ircIgnored.Add(name);
        for (var i = _ircRows.Count - 1; i >= 0; i--)
        {
            var row = _ircRows[i];
            if (!IsIrcIgnored(row.Login, row.User))
                continue;
            _ircRows.RemoveAt(i);
        }
        if (_saveReady)
            SaveFavoriteLists();
        IrcComposer.ShowIgnored(_ircIgnored);
        PracticeComposer.ShowIgnored(_ircIgnored);
        StatusText.Text = $"Hiding {name} in Twitch IRC Chat.";
    }

    private void UnignoreIrc(string name)
    {
        _ircIgnored.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (_saveReady)
            SaveFavoriteLists();
        IrcComposer.ShowIgnored(_ircIgnored);
        PracticeComposer.ShowIgnored(_ircIgnored);
        StatusText.Text = $"{name} can show in Twitch IRC Chat again.";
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
