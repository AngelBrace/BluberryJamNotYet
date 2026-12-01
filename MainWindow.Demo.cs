using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;

namespace BluberryJam;

public partial class MainWindow
{
    private sealed record DemoLine(double At, string Platform, string User, string Text, bool Mod, bool Notice);

    // **[22:17:38] Won_Won_99:** wait    or    **[22:17:35] 💰 DONATION: $50.00 from WeasleyTwins_TV**
    private static readonly Regex DemoRow = new(
        @"^\*\*\[(?<t>\d{1,2}:\d{2}:\d{2})\]\s*(?:(?<who>[^*]+?):\*\*\s*(?<say>.*?)|(?<note>[^*]+?)\*\*)\s*$",
        RegexOptions.Compiled);

    private static readonly string[] DemoColors =
    {
        "#FF4500", "#1E90FF", "#9ACD32", "#FF69B4", "#DAA520", "#00FF7F",
        "#8A2BE2", "#5F9EA0", "#D2691E", "#2E8B57", "#B22222", "#FF7F50"
    };

    private const string DemoModBadge = "https://static-cdn.jtvnw.net/badges/v1/3267646d-33f0-4b17-b3df-f923a41db1d0/2";
    private const double DemoPause = 8;

    private readonly List<DemoLine> _demoScript = new();
    private readonly Dictionary<string, string> _demoEmotes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _demoClock = new();
    private DispatcherTimer? _demoTimer;
    private int _demoNext;

    private void StartDemo()
    {
        DemoBanner.Visibility = Visibility.Visible;
        DemoSetupButton.Content = "Leave demo";
        DemoSetupText.Text = "This is the demo. The chat is fake and plays on a loop. Anything you send stays here. Changes are thrown away when you leave.";
        LoadDemoEmotes();
        LoadDemoScript();
        if (_demoScript.Count == 0)
        {
            StatusText.Text = "Demo chat file is missing.";
            return;
        }

        if (AppPaths.CaptureFolder != null)
        {
            _ = CaptureGuideAsync(AppPaths.CaptureFolder);
            return;
        }

        _demoTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _demoTimer.Tick += (_, _) => PlayDemo();
        _demoNext = 0;
        _demoClock.Restart();
        _demoTimer.Start();
        StatusText.Text = "Demo: fake Twitch and YouTube chat. Nothing is sent or saved.";
    }

    private void PlayDemo()
    {
        var now = _demoClock.Elapsed.TotalSeconds;
        while (_demoNext < _demoScript.Count && _demoScript[_demoNext].At <= now)
            QueueLive(DemoMessage(_demoScript[_demoNext++]));
        if (_demoNext >= _demoScript.Count && now >= _demoScript[^1].At + DemoPause)
        {
            _demoNext = 0;
            _demoClock.Restart();
        }
    }

    private void LoadDemoEmotes()
    {
        var folder = Path.Combine(AppPaths.DemoFolder, "Emotes");
        if (!Directory.Exists(folder))
            return;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            var split = stem.IndexOf("__twitch-", StringComparison.Ordinal);
            if (split <= 0)
                continue;
            var id = stem[(split + "__twitch-".Length)..];
            _demoEmotes[stem[..split]] = "https://static-cdn.jtvnw.net/emoticons/v2/" + id + "/default/dark/2.0";
        }
    }

    private void LoadDemoScript()
    {
        var path = Path.Combine(AppPaths.DemoFolder, "FakeChats.txt");
        if (!File.Exists(path))
            return;

        var platform = "twitch";
        TimeSpan? first = null;
        var lines = new List<DemoLine>();
        foreach (var raw in File.ReadLines(path, Encoding.UTF8))
        {
            var row = raw.Trim();
            if (row.EndsWith("Fake Chat:", StringComparison.OrdinalIgnoreCase))
            {
                platform = row.StartsWith("YouTube", StringComparison.OrdinalIgnoreCase) ? "youtube" : "twitch";
                first = null;
                continue;
            }

            var match = DemoRow.Match(row);
            if (!match.Success || !TimeSpan.TryParse(match.Groups["t"].Value, CultureInfo.InvariantCulture, out var at))
                continue;
            first ??= at;
            var offset = (at - first.Value).TotalSeconds;

            if (match.Groups["note"].Success)
            {
                lines.Add(new DemoLine(offset, platform, "", match.Groups["note"].Value.Trim(), false, true));
                continue;
            }

            var who = match.Groups["who"].Value.Trim();
            var say = match.Groups["say"].Value.Trim();
            if (who.Equals("[TTS]", StringComparison.OrdinalIgnoreCase))
            {
                lines.Add(new DemoLine(offset, platform, "", "TTS: " + say, false, true));
                continue;
            }

            var mod = who.StartsWith("[MOD]", StringComparison.OrdinalIgnoreCase);
            if (mod)
                who = who[5..].Trim();
            lines.Add(new DemoLine(offset, platform, who, say, mod, false));
        }

        _demoScript.Clear();
        _demoScript.AddRange(lines.OrderBy(line => line.At));
    }

    private ChatMessage DemoMessage(DemoLine line, DateTime? at = null)
    {
        var msg = new ChatMessage
        {
            Platform = line.Platform,
            Time = (at ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        };
        if (line.Notice)
        {
            msg.User = "System";
            msg.Text = line.Text;
            msg.ChannelRole = "system";
            return msg;
        }

        msg.User = line.User;
        msg.Text = line.Text;
        msg.NameColor = DemoColor(line.User);
        if (line.Platform == "twitch")
        {
            if (line.Mod)
                msg.Badges.Add(new ChatBadge { Src = DemoModBadge, Alt = "Moderator" });
            AddDemoParts(msg);
        }
        return msg;
    }

    private void AddDemoParts(ChatMessage msg)
    {
        var words = msg.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!words.Any(_demoEmotes.ContainsKey))
            return;
        var text = new StringBuilder();
        foreach (var word in words)
        {
            if (!_demoEmotes.TryGetValue(word, out var src))
            {
                if (text.Length == 0 && msg.Parts.Count > 0)
                    text.Append(' ');
                text.Append(word).Append(' ');
                continue;
            }

            if (text.Length > 0)
                msg.Parts.Add(new ChatPart { Type = "text", Content = text.ToString() });
            text.Clear();
            msg.Parts.Add(new ChatPart { Type = "emote", Content = word, Alt = word, Src = src });
        }

        if (text.Length > 0)
            msg.Parts.Add(new ChatPart { Type = "text", Content = text.ToString().TrimEnd() });
    }

    private static string DemoColor(string user)
    {
        var sum = 0;
        foreach (var ch in user)
            sum = (sum * 31 + ch) & 0x7FFFFFFF;
        return DemoColors[sum % DemoColors.Length];
    }

    // The demo has no rooms to send to, so a sent line joins the fake chat.
    private void SayDemo(string platform, string text)
    {
        var me = MeName();
        var msg = new ChatMessage
        {
            Platform = platform,
            User = string.IsNullOrWhiteSpace(me) ? "You" : me,
            Text = text,
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            NameColor = "#9146FF"
        };
        if (platform == "twitch")
            AddDemoParts(msg);
        QueueLive(msg);
    }

    private void DemoSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (!AppPaths.Launch(demo: !AppPaths.Demo))
        {
            StatusText.Text = "BluberryJam could not restart.";
            return;
        }

        _demoTimer?.Stop();
        Close();
        Application.Current.Shutdown();
    }
}
