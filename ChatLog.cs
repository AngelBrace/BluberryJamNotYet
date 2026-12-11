using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BluberryJam;

public static class ChatLog
{
    private static readonly object Gate = new();
    private static readonly object State = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private static readonly BlockingCollection<PendingLine> Pending = new();
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static Thread? _writer;
    private static bool _closed;
    private static long _seq;
    private static readonly List<NoteJob> Notes = new();
    private static StreamWriter? _log;
    private static StreamWriter? _plain;
    private static string? _openDay;
    private static DateTime _lastFlushUtc = DateTime.MinValue;

    private sealed class PendingLine
    {
        public long Seq { get; init; }
        public string Day { get; init; } = "";
        public string Json { get; init; } = "";
        public string Plain { get; init; } = "";
    }

    private sealed class NoteJob
    {
        public string Day { get; init; } = "";
        public string Platform { get; init; } = "";
        public string User { get; init; } = "";
        public string Time { get; init; } = "";
        public string Text { get; init; } = "";
        public string Note { get; init; } = "";
    }

    public static string Folder { get; } = Path.Combine(AppPaths.Root, "Logs");

    public static string TodayPath => PathFor(DateTime.Now.ToString("yyyy-MM-dd"));

    public static string TodayTextPath => Path.Combine(Folder, $"BluberryJam-{DateTime.Now:yyyy-MM-dd}.txt");

    public static string PathFor(string day) => Path.Combine(Folder, $"BluberryJam-{day}.log");

    public static IReadOnlyList<string> Days()
    {
        try
        {
            if (!Directory.Exists(Folder))
                return Array.Empty<string>();

            const string prefix = "BluberryJam-";
            return Directory.EnumerateFiles(Folder, "BluberryJam-*.log")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
                .Select(name => name[prefix.Length..])
                .Where(day => DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                .OrderByDescending(day => day, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return Array.Empty<string>();
        }
    }

    public static List<ChatMessage> LoadToday() => Load(DateTime.Now.ToString("yyyy-MM-dd"));

    public static List<ChatMessage> LoadBeforeToday(DateTime start)
    {
        var messages = new List<ChatMessage>();
        var end = DateTime.Today;
        if (start.Date >= end)
            return messages;
        for (var day = start.Date; day < end; day = day.AddDays(1))
        {
            foreach (var msg in Load(day.ToString("yyyy-MM-dd")))
            {
                if (LogStamp.TryRead(msg.Time, out var at) && at >= start && at < end)
                    messages.Add(msg);
            }
        }

        return messages;
    }

    public static List<ChatMessage> LoadSince(DateTime start)
    {
        var messages = new List<ChatMessage>();
        var end = DateTime.Today;
        for (var day = start.Date; day <= end; day = day.AddDays(1))
        {
            foreach (var msg in Load(day.ToString("yyyy-MM-dd")))
            {
                if (LogStamp.TryRead(msg.Time, out var at) && at >= start)
                    messages.Add(msg);
            }
        }

        return messages;
    }

    public static int RewritePlainFiles()
    {
        lock (Gate)
        {
            if (!Directory.Exists(Folder))
                return 0;
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(Folder, "BluberryJam-*.log"))
            {
                var stem = Path.GetFileNameWithoutExtension(path)["BluberryJam-".Length..];
                if (new FileInfo(path).Length > 0)
                {
                    var messages = ReadDay(stem);
                    if (messages.Count == 0)
                        continue;
                    File.WriteAllText(Path.Combine(Folder, $"BluberryJam-{stem}.txt"), string.Concat(messages.Select(PlainLine)), Utf8);
                }
                count++;
            }
            return count;
        }
    }

    public static void WriteNamed(string stem, IReadOnlyList<ChatMessage> messages)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Folder);
            var logPath = Path.Combine(Folder, $"BluberryJam-{stem}.log");
            var textPath = Path.Combine(Folder, $"BluberryJam-{stem}.txt");
            using var log = new StreamWriter(logPath, append: false, Utf8);
            using var plain = new StreamWriter(textPath, append: false, Utf8);
            foreach (var msg in messages)
            {
                log.Write(JsonSerializer.Serialize(ChatLogEntry.From(msg), JsonOptions));
                log.Write(Environment.NewLine);
                plain.Write(PlainLine(msg));
            }
        }
    }

    public static void Start()
    {
        lock (State)
        {
            if (_writer != null)
                return;
            _writer = new Thread(Run)
            {
                IsBackground = true,
                Name = "BluberryJam log"
            };
            _writer.Start();
        }
    }

    public static void Enqueue(ChatMessage msg)
    {
        var line = new PendingLine
        {
            Seq = Interlocked.Increment(ref _seq),
            Day = DateTime.Now.ToString("yyyy-MM-dd"),
            Json = JsonSerializer.Serialize(ChatLogEntry.From(msg), JsonOptions) + Environment.NewLine,
            Plain = PlainLine(msg)
        };
        lock (State)
        {
            if (_closed)
                return;
            Pending.Add(line);
        }
    }

    public static void FlushAndClose()
    {
        Thread? writer;
        lock (State)
        {
            writer = _writer;
            if (_closed)
                return;
            _closed = true;
            Pending.CompleteAdding();
        }
        writer?.Join(TimeSpan.FromSeconds(4));
    }

    private static List<ChatMessage> WithoutCheerShadows(List<ChatMessage> messages)
    {
        if (messages.Count < 2)
            return messages;
        var shadows = new List<ChatMessage>();
        foreach (var msg in messages)
        {
            if (msg.NoticeType != "cheer" || msg.Bits <= 0)
                continue;
            if (!LogStamp.TryRead(msg.Time ?? "", out var at))
                continue;
            foreach (var other in messages)
            {
                if (ReferenceEquals(other, msg) || other.NoticeType == "cheer" || other.Bits != msg.Bits)
                    continue;
                if (!string.Equals(other.User, msg.User, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!LogStamp.TryRead(other.Time ?? "", out var otherAt))
                    continue;
                if (Math.Abs((at - otherAt).TotalSeconds) > 20)
                    continue;
                shadows.Add(msg);
                break;
            }
        }

        if (shadows.Count == 0)
            return messages;
        foreach (var shadow in shadows)
            messages.Remove(shadow);
        return messages;
    }

    public static bool Skip(ChatMessage msg)
    {
        return (msg.User ?? "").Trim().Equals("Kappa", StringComparison.OrdinalIgnoreCase);
    }

    public static List<ChatMessage> Load(string day, IProgress<(long Read, long Total)>? progress = null)
    {
        lock (Gate)
            return ReadDay(day, progress);
    }

    public static string SizeText(string day)
    {
        try
        {
            var path = PathFor(day);
            if (!File.Exists(path))
                return "0k";
            var bytes = new FileInfo(path).Length;
            var kb = (long)Math.Round(bytes / 1024.0);
            return kb.ToString(CultureInfo.InvariantCulture) + "k";
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return "0k";
        }
    }

    public static void SetNote(string day, ChatMessage msg, string note)
    {
        if (string.IsNullOrWhiteSpace(day) || string.IsNullOrWhiteSpace(msg.User))
            return;
        var job = new NoteJob
        {
            Day = day,
            Platform = msg.Platform ?? "",
            User = msg.User,
            Time = msg.Time ?? "",
            Text = msg.Text ?? "",
            Note = note ?? ""
        };
        lock (State)
        {
            if (_closed)
                return;
            Notes.Add(job);
            Pending.Add(new PendingLine { Seq = 0, Day = day });
        }
    }

    private static List<ChatMessage> ReadDay(string day, IProgress<(long Read, long Total)>? progress = null)
    {
        var messages = new List<ChatMessage>();
        var path = PathFor(day);
        if (!File.Exists(path))
            return messages;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var total = stream.Length;
        var lastPercent = -1;
        void Report()
        {
            if (progress == null)
                return;
            var percent = total <= 0 ? 100 : (int)(stream.Position * 100 / total);
            if (percent == lastPercent)
                return;
            lastPercent = percent;
            progress.Report((stream.Position, total));
        }

        Report();
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                var entry = JsonSerializer.Deserialize<ChatLogEntry>(line, JsonOptions);
                if (entry == null || string.IsNullOrWhiteSpace(entry.User))
                    continue;
                var msg = entry.ToMessage();
                if (Skip(msg))
                    continue;
                messages.Add(msg);
            }
            catch (JsonException)
            {
                // A cut-off or invalid line stays out of the day. Keep reading.
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }

            Report();
        }

        if (progress != null && lastPercent < 100)
            progress.Report((total, total));
        return WithoutCheerShadows(messages);
    }

    private static void Run()
    {
        try
        {
            while (true)
            {
                bool closed;
                lock (State)
                    closed = _closed;

                if (!Pending.TryTake(out var first, closed ? TimeSpan.Zero : TimeSpan.FromSeconds(2)))
                {
                    if (closed)
                        break;
                    Commit(null, flushNow: true);
                    continue;
                }

                var batch = new List<PendingLine> { first };
                while (Pending.TryTake(out var more))
                    batch.Add(more);
                Commit(batch, flushNow: false);
            }

            var rest = new List<PendingLine>();
            while (Pending.TryTake(out var last))
                rest.Add(last);
            Commit(rest, flushNow: true);
            lock (Gate)
                CloseFiles();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            try
            {
                lock (Gate)
                    CloseFiles();
            }
            catch (Exception closeEx)
            {
                Logger.Log(closeEx);
            }
        }
    }

    private static void Commit(List<PendingLine>? batch, bool flushNow)
    {
        lock (Gate)
        {
            if (batch != null)
            {
                foreach (var line in batch)
                    WriteLine(line);
            }

            ApplyNotes(TakeNotes());
            if (flushNow || DateTime.UtcNow - _lastFlushUtc >= TimeSpan.FromSeconds(2))
                FlushFiles();
        }
    }

    private static List<NoteJob> TakeNotes()
    {
        lock (State)
        {
            var jobs = Notes.ToList();
            Notes.Clear();
            return jobs;
        }
    }

    private static void ApplyNotes(List<NoteJob> jobs)
    {
        if (jobs.Count == 0)
            return;
        foreach (var group in jobs.GroupBy(job => job.Day))
        {
            try
            {
                CloseFiles();
                var messages = ReadDay(group.Key);
                var changed = false;
                foreach (var job in group)
                {
                    foreach (var msg in messages)
                    {
                        if (!SameLoggedLine(msg, job))
                            continue;
                        if (string.Equals(msg.Note ?? "", job.Note, StringComparison.Ordinal))
                            continue;
                        msg.Note = job.Note;
                        changed = true;
                    }
                }

                if (!changed)
                    continue;
                Directory.CreateDirectory(Folder);
                var text = string.Join("", messages.Select(msg =>
                    JsonSerializer.Serialize(ChatLogEntry.From(msg), JsonOptions) + Environment.NewLine));
                SafeFile.WriteAllText(PathFor(group.Key), text);
                SafeFile.WriteAllText(Path.Combine(Folder, $"BluberryJam-{group.Key}.txt"), string.Concat(messages.Select(PlainLine)));
                _lastFlushUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                CloseFiles();
            }
        }
    }

    private static bool SameLoggedLine(ChatMessage msg, NoteJob job)
    {
        return string.Equals(msg.Platform, job.Platform, StringComparison.OrdinalIgnoreCase)
            && string.Equals(msg.User, job.User, StringComparison.Ordinal)
            && string.Equals(msg.Time, job.Time, StringComparison.Ordinal)
            && string.Equals(msg.Text ?? "", job.Text, StringComparison.Ordinal);
    }

    private static void WriteLine(PendingLine line)
    {
        try
        {
            if (line.Json.Length == 0 && line.Plain.Length == 0)
                return;
            EnsureOpen(line.Day);
            _log!.Write(line.Json);
            _plain!.Write(line.Plain);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            CloseFiles();
        }
    }

    private static void EnsureOpen(string day)
    {
        if (_openDay == day && _log != null && _plain != null)
            return;
        CloseFiles();
        Directory.CreateDirectory(Folder);
        _log = OpenAppend(PathFor(day));
        _plain = OpenAppend(Path.Combine(Folder, $"BluberryJam-{day}.txt"));
        _openDay = day;
    }

    private static StreamWriter OpenAppend(string path)
    {
        var stream = new FileStream(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            16 * 1024,
            FileOptions.SequentialScan);
        return new StreamWriter(stream, Utf8);
    }

    private static void FlushFiles()
    {
        try
        {
            _log?.Flush();
            _plain?.Flush();
            _lastFlushUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static void CloseFiles()
    {
        try
        {
            _log?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
        try
        {
            _plain?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
        _log = null;
        _plain = null;
        _openDay = null;
    }

    public static string FormatLine(ChatMessage msg)
    {
        return PlainLine(msg).TrimEnd('\r', '\n');
    }

    private static string PlainLine(ChatMessage msg)
    {
        var line = $"[{msg.Time}] {msg.Platform} {msg.User}: {PlainBody(msg)}";
        var note = (msg.Note ?? "").Trim();
        if (note.Length > 0)
            line += " // " + note;
        return line + Environment.NewLine;
    }

    private static string PlainBody(ChatMessage msg)
    {
        var body = ChatMessage.ReadWords(msg);
        if (string.IsNullOrWhiteSpace(msg.ReplyUser) && string.IsNullOrWhiteSpace(msg.ReplyText))
            return body;
        var reply = ChatMessage.ShortReply(msg.ReplyUser, msg.ReplyText);
        return string.IsNullOrEmpty(body) ? reply : ChatMessage.OneSpace(new[] { reply, body });
    }
}

public static class ScratchPad
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "copied.json");

    public static List<ChatMessage> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new List<ChatMessage>();
            var entries = JsonSerializer.Deserialize<List<ChatLogEntry>>(File.ReadAllText(FilePath), JsonOptions);
            return entries?.Select(entry => entry.ToMessage()).ToList() ?? new List<ChatMessage>();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return new List<ChatMessage>();
        }
    }

    public static void Save(IEnumerable<ChatMessage> messages)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var entries = messages.Select(ChatLogEntry.From).ToList();
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(entries, JsonOptions));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }
}

public sealed class SavedLogDay
{
    public SavedLogDay(string day, string size)
    {
        Day = day;
        Size = string.IsNullOrWhiteSpace(size) ? "0k" : size;
    }

    public string Day { get; }
    public string Size { get; }
}

public class ChatLogEntry
{
    public string Platform { get; set; } = "";
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
    public string Time { get; set; } = "";
    public string ReplyUser { get; set; } = "";
    public string ReplyText { get; set; } = "";
    public string ReplyParentId { get; set; } = "";
    public string IrcId { get; set; } = "";
    public string SubYears { get; set; } = "";
    public string Note { get; set; } = "";
    public string ChannelRole { get; set; } = "";
    public string NameColor { get; set; } = "";
    public string NoticeType { get; set; } = "";
    public int Bits { get; set; }
    public List<ChatBadge> Badges { get; set; } = new();
    public List<ChatPart> Parts { get; set; } = new();

    public static ChatLogEntry From(ChatMessage msg)
    {
        return new ChatLogEntry
        {
            Platform = msg.Platform,
            User = msg.User,
            Text = msg.Text,
            Time = msg.Time,
            ReplyUser = msg.ReplyUser,
            ReplyText = msg.ReplyText,
            ReplyParentId = msg.ReplyParentId ?? "",
            IrcId = msg.IrcId ?? "",
            SubYears = msg.SubYears,
            Note = msg.Note ?? "",
            ChannelRole = msg.ChannelRole ?? "",
            NameColor = msg.NameColor ?? "",
            NoticeType = msg.NoticeType ?? "",
            Bits = msg.Bits,
            Badges = msg.Badges ?? new List<ChatBadge>(),
            Parts = msg.Parts ?? new List<ChatPart>()
        };
    }

    public ChatMessage ToMessage()
    {
        return new ChatMessage
        {
            Platform = Platform,
            User = User,
            Text = Text,
            Time = Time,
            ReplyUser = ReplyUser,
            ReplyText = ReplyText,
            ReplyParentId = ReplyParentId ?? "",
            IrcId = IrcId ?? "",
            SubYears = SubYears,
            Note = Note ?? "",
            ChannelRole = ChannelRole ?? "",
            NameColor = NameColor ?? "",
            NoticeType = NoticeType ?? "",
            Bits = Bits,
            Badges = Badges ?? new List<ChatBadge>(),
            Parts = Parts ?? new List<ChatPart>()
        };
    }
}

public static class LogStamp
{
    private static readonly string[] FullFormats =
    {
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd H:mm:ss",
        "yyyy-MM-dd HH:mm",
        "yyyy-MM-dd H:mm"
    };

    private static readonly string[] ClockFormats =
    {
        "h:mm tt", "hh:mm tt", "h:mm:ss tt", "hh:mm:ss tt",
        "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"
    };

    public static void Apply(ChatMessage msg, ref DateTime? previous)
    {
        if (TryResolve(msg.Time, DateTime.Today, ref previous, out var at))
            msg.Time = at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public static bool TwelveHour { get; set; }

    public static string RowClock(string text)
    {
        DateTime? previous = null;
        if (TryFull(Normalize(text), out var at) || TryResolve(text, DateTime.Today, ref previous, out at))
            return at.ToString(TwelveHour ? "h:mm:ss tt" : "HH:mm:ss", CultureInfo.InvariantCulture);
        return text;
    }

    public static string RowWhen(string text)
    {
        DateTime? previous = null;
        if (TryFull(Normalize(text), out var at) || TryResolve(text, DateTime.Today, ref previous, out at))
            return at.ToString(TwelveHour ? "yyyy-MM-dd h:mm:ss tt" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        return text;
    }


    public static bool TryRead(string text, out DateTime at)
    {
        at = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return TryFull(Normalize(text), out at);
    }

    public static string MinuteKey(string text)
    {
        if (TryFull(Normalize(text), out var at))
            return at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return Normalize(text);
    }

    public static bool InWindow(string text, DateTime fileDay, DateTime start, ref DateTime? previous)
    {
        if (!TryResolve(text, fileDay, ref previous, out var at))
            return false;
        return at >= start && at <= DateTime.Now.AddMinutes(2);
    }

    public static bool TryResolve(string text, DateTime fileDay, ref DateTime? previous, out DateTime at)
    {
        at = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        text = Normalize(text);
        if (TryFull(text, out at))
        {
            previous = at;
            return true;
        }

        if (!TryClock(text, out var clock, out var meridiem))
            return false;

        if (meridiem || previous == null)
        {
            at = previous == null && !meridiem && fileDay.Date == DateTime.Today
                ? NearestPast(fileDay, clock)
                : fileDay.Date.Add(clock);
            if (previous != null && at < previous.Value.AddHours(-3))
                at = at.AddDays(1);
            if (previous == null && at > DateTime.Now.AddMinutes(2))
                at = at.AddDays(-1);
            previous = at;
            return true;
        }

        at = Choose(fileDay.Date, clock, previous.Value);
        previous = at;
        return true;
    }

    private static string Normalize(string text)
    {
        text = text.Trim().Replace('\u202f', ' ').Replace('\u00a0', ' ');
        return Regex.Replace(text, @"\b([AaPp])\.?\s*[Mm]\.?", match => match.Groups[1].Value.ToUpperInvariant() + "M");
    }

    private static bool TryFull(string text, out DateTime at)
    {
        return DateTime.TryParseExact(text, FullFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
    }

    private static bool TryClock(string text, out TimeSpan clock, out bool meridiem)
    {
        clock = default;
        meridiem = Regex.IsMatch(text, @"\b[AP]M\b", RegexOptions.CultureInvariant);
        if (DateTime.TryParseExact(text, ClockFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed)
            || DateTime.TryParseExact(text, ClockFormats, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsed))
        {
            clock = parsed.TimeOfDay;
            return true;
        }

        return false;
    }

    private static DateTime NearestPast(DateTime fileDay, TimeSpan clock)
    {
        DateTime? best = null;
        var bestScore = double.MaxValue;
        var now = DateTime.Now.AddMinutes(2);
        foreach (var candidate in Candidates(fileDay.Date, clock))
        {
            if (candidate > now)
                continue;
            var score = (now - candidate).TotalMinutes;
            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best ?? fileDay.Date.Add(clock);
    }

    private static DateTime Choose(DateTime fileDay, TimeSpan clock, DateTime previous)
    {
        var best = fileDay.Date.Add(clock);
        var bestScore = double.MaxValue;
        var now = DateTime.Now.AddMinutes(2);
        foreach (var day in new[] { previous.Date, previous.Date.AddDays(1), fileDay.Date })
        {
            foreach (var candidate in Candidates(day, clock))
            {
                if (candidate > now)
                    continue;
                var delta = (candidate - previous).TotalMinutes;
                var score = delta >= -90 ? Math.Abs(delta) : Math.Abs(delta) + 1440;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
        }

        return best;
    }

    private static IEnumerable<DateTime> Candidates(DateTime day, TimeSpan clock)
    {
        var rest = new TimeSpan(0, clock.Minutes, clock.Seconds);
        if (clock.Hours >= 13)
        {
            yield return day.AddHours(clock.Hours).Add(rest);
            yield break;
        }

        if (clock.Hours == 12)
        {
            yield return day.Add(rest);
            yield return day.AddHours(12).Add(rest);
            yield break;
        }

        yield return day.AddHours(clock.Hours).Add(rest);
        yield return day.AddHours(clock.Hours + 12).Add(rest);
    }
}
