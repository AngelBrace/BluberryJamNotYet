using System.IO;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Wpf;

namespace BluberryJam;

public partial class MainWindow
{
    private bool _playingRecording;
    private bool _recordingRefresh;
    private bool _pictureBusy;
    private CancellationTokenSource? _recordCts;
    private Task? _recordTask;
    private string? _recordingPath;
    private string _recordingChannel = "";
    private WebView2? _recordingView;
    private DispatcherTimer? _pictureTimer;
    private Channel<byte[]>? _pictureFrames;

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_recordCts != null || _recordTask != null)
            {
                await StopRecordingAsync();
                return;
            }

            await StartRecordingAsync();
        }
        catch (Exception ex)
        {
            Logger.Log(ex.GetType().Name);
            ShowRecording(false, false);
            StatusText.Text = "Recording did not start.";
        }
    }

    private async Task StartRecordingAsync()
    {
        if (BrowserView.CoreWebView2 == null && ActiveBrowserView().CoreWebView2 == null)
        {
            StatusText.Text = "The Browser is not ready yet.";
            return;
        }

        var channel = RecordingChannel(out var view);
        var path = RecordingFolder.NewFile(channel);
        var cts = new CancellationTokenSource();
        _recordCts = cts;
        _recordingPath = path;
        _recordingChannel = channel;
        _recordingView = view;
        ShowRecording(true, false);
        StatusText.Text = "Recording " + channel + ".";
        ShowLive();
        var (width, height) = await PlayerSizeAsync();
        if (_appClosing || cts.IsCancellationRequested || !ReferenceEquals(_recordCts, cts))
            return;

        var task = Task.Run(() => ChannelRecorder.RecordAsync(channel, path, width, height, cts.Token, frames =>
            Dispatcher.BeginInvoke(() => StartPictureCapture(frames))));
        if (!ReferenceEquals(_recordCts, cts))
        {
            cts.Cancel();
            try
            {
                await task;
            }
            catch
            {
                /* stop already finished the file */
            }

            return;
        }

        _recordTask = task;
        _ = WatchRecording(task, path);
    }

    private async Task StopRecordingAsync()
    {
        var cts = _recordCts;
        var task = _recordTask;
        var path = _recordingPath;
        if (cts == null && task == null)
            return;
        _recordCts = null;
        _recordTask = null;
        StopPictureTimer();
        if (!_appClosing)
            StatusText.Text = "Saving the recording.";
        try
        {
            cts?.Cancel();
        }
        catch
        {
            /* already cancelled */
        }

        if (task != null)
        {
            try
            {
                await task;
            }
            catch
            {
                /* the recorder already logged the failure */
            }
        }

        try
        {
            cts?.Dispose();
        }
        catch
        {
            /* already disposed */
        }

        FinishRecordingUi(path);
    }

    private async Task WatchRecording(Task task, string path)
    {
        try
        {
            await task;
        }
        catch
        {
            /* StopRecordingAsync owns the failure */
        }

        if (!ReferenceEquals(_recordTask, task))
            return;
        _recordTask = null;
        var cts = _recordCts;
        _recordCts = null;
        StopPictureTimer();
        try
        {
            cts?.Dispose();
        }
        catch
        {
            /* already disposed */
        }

        FinishRecordingUi(path);
    }

    private void FinishRecordingUi(string? path)
    {
        StopPictureTimer();
        _recordingChannel = "";
        _recordingView = null;
        _recordingPath = null;
        ShowRecording(false, false);
        var keep = path;
        try
        {
            if (string.IsNullOrEmpty(keep) || !File.Exists(keep) || new FileInfo(keep).Length < 512 || !FfmpegRemux.HasMoov(keep))
            {
                ChannelRecorder.TryDelete(keep);
                keep = null;
            }
        }
        catch
        {
            keep = null;
        }

        if (_appClosing)
            return;
        RefreshRecordingList(keep);
        StatusText.Text = keep == null
            ? "Recording stopped."
            : "Saved " + Path.GetFileName(keep) + ".";
    }

    private void StopRecordingForExit()
    {
        try
        {
            var cts = _recordCts;
            var task = _recordTask;
            _recordCts = null;
            _recordTask = null;
            StopPictureTimer();
            cts?.Cancel();
            if (task != null && !task.IsCompleted)
                task.Wait(TimeSpan.FromSeconds(8));
            cts?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Log(ex.GetType().Name);
        }
    }

    private void StartPictureCapture(Channel<byte[]> frames)
    {
        if (_appClosing || _recordCts == null || _recordCts.IsCancellationRequested)
        {
            frames.Writer.TryComplete();
            return;
        }

        _pictureFrames = frames;
        _pictureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _pictureTimer.Tick += PictureTick;
        _pictureTimer.Start();
        ShowRecording(true, true);
        StatusText.Text = "Recording the panel picture.";
    }

    private async void PictureTick(object? sender, EventArgs e)
    {
        if (_pictureBusy || _pictureFrames == null || _appClosing)
            return;
        var view = ActiveBrowserView();
        if (view.Visibility != Visibility.Visible)
            return;
        var core = view.CoreWebView2;
        if (core == null)
            return;
        _pictureBusy = true;
        try
        {
            using var buffer = new MemoryStream();
            await core.CapturePreviewAsync(
                Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,
                buffer);
            if (buffer.Length > 0 && _pictureFrames != null)
                _pictureFrames.Writer.TryWrite(buffer.ToArray());
        }
        catch (Exception ex)
        {
            Logger.Log("Panel capture: " + ex.GetType().Name);
        }
        finally
        {
            _pictureBusy = false;
        }
    }

    private void StopPictureTimer()
    {
        if (_pictureTimer != null)
        {
            _pictureTimer.Stop();
            _pictureTimer.Tick -= PictureTick;
            _pictureTimer = null;
        }

        _pictureFrames?.Writer.TryComplete();
        _pictureFrames = null;
    }

    private void ShowRecording(bool on, bool picture)
    {
        if (on)
        {
            RecordButton.Content = "Recording";
            RecordButton.Background = new SolidColorBrush(Color.FromRgb(0xB4, 0x23, 0x18));
            RecordButton.Foreground = Brushes.White;
            RecordButton.ToolTip = picture
                ? "Recording the panel picture."
                : "Recording the stream. Click to stop.";
        }
        else
        {
            RecordButton.Content = "Record";
            RecordButton.ClearValue(Control.BackgroundProperty);
            RecordButton.ClearValue(Control.ForegroundProperty);
            RecordButton.ToolTip = "Record this channel to Documents\\BluberryJam\\Recordings.";
        }
    }

    private void NoteRecordingNavigation(WebView2 view)
    {
        if (_recordCts == null || _recordingChannel.Length == 0)
            return;
        if (!ReferenceEquals(view, BrowserView) && !ReferenceEquals(view, _recordingView))
            return;
        var source = view.CoreWebView2?.Source ?? "";
        if (TwitchChannelHome(source, out var channel)
            && channel.Equals(_recordingChannel, StringComparison.OrdinalIgnoreCase))
            return;
        _ = StopRecordingAsync();
    }

    private string RecordingChannel(out WebView2 view)
    {
        var source = BrowserView.CoreWebView2?.Source ?? "";
        if (TwitchChannelHome(source, out var channel))
        {
            view = BrowserView;
            return channel;
        }

        var active = ActiveBrowserView();
        source = active.CoreWebView2?.Source ?? "";
        if (TwitchChannelHome(source, out channel))
        {
            view = active;
            return channel;
        }

        view = BrowserView;
        var named = DefaultName(TwitchChannels).Trim();
        return named.Length == 0 ? "channel" : named;
    }

    private async Task<(int Width, int Height)> PlayerSizeAsync()
    {
        var size = await FrameSizeAsync(BrowserView);
        if (size.Width > 0)
            return size;
        var active = ActiveBrowserView();
        if (!ReferenceEquals(active, BrowserView))
            return await FrameSizeAsync(active);
        return (0, 0);
    }

    private static async Task<(int Width, int Height)> FrameSizeAsync(WebView2 view)
    {
        try
        {
            var core = view.CoreWebView2;
            if (core == null)
                return (0, 0);
            var json = await core.ExecuteScriptAsync(
                "(()=>{const v=document.querySelector('video');return (v&&v.videoWidth)?(v.videoWidth+'x'+v.videoHeight):'0x0';})()");
            var text = JsonSerializer.Deserialize<string>(json) ?? "0x0";
            var parts = text.Split('x');
            if (parts.Length == 2
                && int.TryParse(parts[0], out var width)
                && int.TryParse(parts[1], out var height))
                return (width, height);
        }
        catch
        {
            /* the page has no player yet; the highest rendition is used */
        }

        return (0, 0);
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_recordCts != null || _recordTask != null)
            {
                await StopRecordingAsync();
                return;
            }

            if (_playingRecording)
                ReturnToLive();
        }
        catch (Exception ex)
        {
            Logger.Log(ex.GetType().Name);
        }
    }

    private void ReturnToLive()
    {
        for (var i = 0; i < RecordingList.Items.Count; i++)
        {
            if (RecordingList.Items[i] is not RecordingChoice { Path: null } live)
                continue;
            if (ReferenceEquals(RecordingList.SelectedItem, live))
                ShowLive();
            else
                RecordingList.SelectedItem = live;
            return;
        }

        ShowLive();
    }

    private async void PlayRecording_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_recordCts != null || _recordTask != null)
                await StopRecordingAsync();
            if (RecordingList.SelectedItem is not RecordingChoice { Path: { } path })
            {
                StatusText.Text = "Choose a recording.";
                return;
            }

            if (!File.Exists(path))
            {
                RefreshRecordingList(null);
                StatusText.Text = "That recording is missing.";
                return;
            }

            ShowPlayback(path);
        }
        catch (Exception ex)
        {
            Logger.Log(ex.GetType().Name);
            StatusText.Text = "That recording could not be played.";
        }
    }

    private void ShowPlayback(string path)
    {
        _playingRecording = true;
        BrowserView.Visibility = Visibility.Collapsed;
        foreach (var side in _sideBrowsers)
            side.View.Visibility = Visibility.Collapsed;
        RecordingPlayer.Visibility = Visibility.Visible;
        RecordingPlayer.Stop();
        RecordingPlayer.Source = new Uri(path);
        RecordingPlayer.Play();
        StatusText.Text = "Playing " + Path.GetFileName(path) + ".";
    }

    private void ShowLive()
    {
        _playingRecording = false;
        try
        {
            RecordingPlayer.Stop();
            RecordingPlayer.Source = null;
        }
        catch
        {
            /* nothing is loaded */
        }

        ShowBrowserSurface(CurrentBrowserId());
    }

    private void RecordingBack_Click(object sender, RoutedEventArgs e) => SeekRecording(-10);

    private void RecordingForward_Click(object sender, RoutedEventArgs e) => SeekRecording(10);

    private void SeekRecording(int seconds)
    {
        if (!_playingRecording)
            return;
        try
        {
            var next = RecordingPlayer.Position + TimeSpan.FromSeconds(seconds);
            if (next < TimeSpan.Zero)
                next = TimeSpan.Zero;
            if (RecordingPlayer.NaturalDuration.HasTimeSpan && next > RecordingPlayer.NaturalDuration.TimeSpan)
                next = RecordingPlayer.NaturalDuration.TimeSpan;
            RecordingPlayer.Position = next;
        }
        catch
        {
            /* the file is still opening */
        }
    }

    private void RecordingList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_recordingRefresh)
            return;
        if (RecordingList.SelectedItem is RecordingChoice { Path: null })
            ShowLive();
    }

    private void RecordingPlayer_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (_playingRecording)
            StatusText.Text = "Playback finished.";
    }

    private void RecordingPlayer_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        Logger.Log("Recording playback failed.");
        StatusText.Text = "That recording could not be played.";
        ShowLive();
    }

    private void RefreshRecordingList(string? selectPath)
    {
        if (_appClosing)
            return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => RefreshRecordingList(selectPath));
            return;
        }

        var keep = selectPath ?? (RecordingList.SelectedItem as RecordingChoice)?.Path;
        _recordingRefresh = true;
        try
        {
            RecordingList.Items.Clear();
            var live = new RecordingChoice("Live", null);
            RecordingList.Items.Add(live);
            var pick = live;
            foreach (var file in RecordingFolder.List())
            {
                if (_recordingPath != null
                    && string.Equals(file.FullName, _recordingPath, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(file.FullName, selectPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                var item = new RecordingChoice(file.Name, file.FullName);
                RecordingList.Items.Add(item);
                if (keep != null && string.Equals(keep, file.FullName, StringComparison.OrdinalIgnoreCase))
                    pick = item;
            }

            RecordingList.SelectedItem = pick;
        }
        catch (Exception ex)
        {
            Logger.Log(ex.GetType().Name);
        }
        finally
        {
            _recordingRefresh = false;
        }
    }

    private sealed class RecordingChoice
    {
        public RecordingChoice(string label, string? path)
        {
            Label = label;
            Path = path;
        }

        public string Label { get; }
        public string? Path { get; }
        public override string ToString() => Label;
    }
}
