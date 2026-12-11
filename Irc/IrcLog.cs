using System.Globalization;
using System.IO;
using System.Text;

namespace BluberryJam;

public sealed class IrcLog
{
    private readonly object _gate = new();
    private readonly List<string> _joins = new();
    private readonly List<string> _parts = new();
    private StreamWriter? _writer;
    private string _channel = "";
    private DateTime _day;
    private DateTime _batchSecond;

    public event Action<string>? Line;

    public static string Folder { get; } = Path.Combine(ChatLog.Folder, "IRC");

    public static string FileNameFor(string channel, DateTime day) => $"{day:yyyy-MM-dd}_#{channel}.log";

    public static string ReadExisting(string channel)
    {
        try
        {
            var path = Path.Combine(Folder, FileNameFor(channel, DateTime.Now));
            if (!File.Exists(path))
                return "";
            return ReadTextShared(path);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return "";
        }
    }

    public void Open(string channel)
    {
        lock (_gate)
        {
            _channel = channel;
            OpenDay(DateTime.Now);
        }
    }

    public void CloseSession()
    {
        lock (_gate)
        {
            if (_writer == null)
                return;
            FlushBatches();
            Raw(Stamp("Log closed"));
            _writer.Dispose();
            _writer = null;
        }
    }

    public void Join(string name)
    {
        lock (_gate)
            Batch(_joins, name);
    }

    public void Part(string name)
    {
        lock (_gate)
            Batch(_parts, name);
    }

    public void Message(string text)
    {
        lock (_gate)
        {
            if (_writer == null)
                return;
            FlushBatches();
            WriteAt(DateTime.Now, text);
        }
    }

    public void FlushIdle()
    {
        lock (_gate)
        {
            if (_writer == null)
                return;
            if (DateTime.Now.Date != _day)
            {
                FlushBatches();
                Raw(Stamp("Log closed"));
                _writer.Dispose();
                _writer = null;
                OpenDay(DateTime.Now);
                return;
            }

            if (_batchSecond != default && (DateTime.Now - _batchSecond).TotalSeconds >= 1)
                FlushBatches();
        }
    }

    private void Batch(List<string> list, string name)
    {
        if (_writer == null || name.Length == 0)
            return;
        var now = DateTime.Now;
        var sec = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
        if (_batchSecond != default && sec != _batchSecond)
            FlushBatches();
        _batchSecond = sec;
        if (!list.Contains(name, StringComparer.OrdinalIgnoreCase))
            list.Add(name);
    }

    private void FlushBatches()
    {
        if (_batchSecond == default)
            return;
        if (_joins.Count > 0)
            WriteAt(_batchSecond, "JOIN: " + string.Join(", ", _joins));
        if (_parts.Count > 0)
            WriteAt(_batchSecond, "PART: " + string.Join(", ", _parts));
        _joins.Clear();
        _parts.Clear();
        _batchSecond = default;
    }

    private void OpenDay(DateTime when)
    {
        Directory.CreateDirectory(Folder);
        _day = when.Date;
        var path = Path.Combine(Folder, FileNameFor(_channel, _day));
        var existed = File.Exists(path) && new FileInfo(path).Length > 0;
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        if (existed)
            Raw("-");
        Raw(Stamp("Log started"));
    }

    private void WriteAt(DateTime when, string body)
    {
        if (when.Date != _day)
        {
            FlushBatches();
            Raw(Stamp("Log closed"));
            _writer?.Dispose();
            _writer = null;
            OpenDay(when);
        }

        Raw($"[{when:yyyy-MM-dd HH:mm:ss}] {body}");
    }

    private static string Stamp(string word)
    {
        var t = DateTimeOffset.Now;
        return $"# {word}: {t:yyyy-MM-dd HH:mm:ss} {t.ToString("zzz").Replace(":", "")}";
    }

    private void Raw(string text)
    {
        var line = text + Environment.NewLine;
        _writer?.Write(line);
        Line?.Invoke(line);
    }

    public static List<IrcChatLine> ReadChatHistory(string channel, DateTime day)
    {
        var found = new List<IrcChatLine>();
        try
        {
            var path = Path.Combine(Folder, FileNameFor(channel, day));
            if (!File.Exists(path))
                return found;

            foreach (var line in ReadLines(path))
            {
                if (!TryParseHistory(line, out var rows))
                    continue;
                found.AddRange(rows);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        return found;
    }

    private static IEnumerable<string> ReadLines(string path)
    {
        var text = ReadTextShared(path);
        if (text.Length == 0)
            return Array.Empty<string>();
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    // The logger keeps this file open to append, and OneDrive may lock it too.
    private static string ReadTextShared(string path)
    {
        var sb = new StringBuilder();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new char[8192];
            int n;
            while ((n = reader.Read(buffer, 0, buffer.Length)) > 0)
                sb.Append(buffer, 0, n);
        }
        catch (IOException)
        {
            // Still locked. Keep whatever was already read.
        }
        catch (UnauthorizedAccessException)
        {
            // Still locked. Keep whatever was already read.
        }

        return sb.ToString();
    }

    private static bool TryParseHistory(string line, out List<IrcChatLine> rows)
    {
        rows = new List<IrcChatLine>();
        if (line.Length < 22 || line[0] != '[')
            return false;
        if (line.StartsWith("#", StringComparison.Ordinal) || line == "-")
            return false;
        var end = line.IndexOf(']');
        if (end < 20)
            return false;
        var stamp = line[1..end];
        if (!DateTime.TryParseExact(stamp, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            return false;
        at = DateTime.SpecifyKind(at, DateTimeKind.Local);

        var body = line[(end + 1)..].TrimStart();
        if (body.Length == 0)
            return false;

        if (body.StartsWith("JOIN: ", StringComparison.Ordinal))
        {
            foreach (var name in body[6..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                rows.Add(new IrcChatLine
                {
                    Kind = IrcChatKind.Join,
                    Display = name,
                    At = new DateTimeOffset(at)
                });
            }

            return rows.Count > 0;
        }

        if (body.StartsWith("PART: ", StringComparison.Ordinal))
        {
            foreach (var name in body[6..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                rows.Add(new IrcChatLine
                {
                    Kind = IrcChatKind.Part,
                    Display = name,
                    At = new DateTimeOffset(at)
                });
            }

            return rows.Count > 0;
        }

        if (TryParseSpeak(body, out var who, out var marks, out var text, out var action))
        {
            rows.Add(new IrcChatLine
            {
                Kind = action ? IrcChatKind.Action : IrcChatKind.Message,
                Login = who,
                Display = who,
                Marks = marks,
                Text = text,
                At = new DateTimeOffset(at)
            });
            return true;
        }

        return false;
    }

    private static bool TryParseSpeak(string body, out string who, out string marks, out string text, out bool action)
    {
        who = "";
        marks = "";
        text = "";
        action = body.StartsWith("* ", StringComparison.Ordinal);
        var work = action ? body[2..] : body;
        if (!work.StartsWith('<'))
            return false;
        var close = work.IndexOf('>');
        if (close < 2)
            return false;
        var raw = work[1..close];
        var i = 0;
        while (i < raw.Length && raw[i] is '~' or '&' or '*' or '@' or '!' or '%' or '+' or '$')
            i++;
        marks = raw[..i];
        who = raw[i..].Trim();
        text = work[(close + 1)..].TrimStart();
        if (who.Length == 0)
            return false;
        if (!action && text.Length == 0)
            return false;
        return true;
    }
}
