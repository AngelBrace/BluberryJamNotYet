using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace BluberryJam;

public sealed class ChatterBadge
{
    public string Alt { get; set; } = "";
    public string Src { get; set; } = "";
}

public sealed class ChatterNote : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; set; } = "";
    public string Platform { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Nick { get; set; } = "";
    public string Login { get; set; } = "";
    public List<string> FormerNicks { get; set; } = new();
    public string NameColor { get; set; } = "";
    public List<ChatterBadge> Badges { get; set; } = new();
    public string SubYears { get; set; } = "";
    public string Roles { get; set; } = "";
    public List<string> AlsoKnown { get; set; } = new();
    public string Text { get; set; } = "";
    public string TimeZoneId { get; set; } = "";
    public bool Friend { get; set; }
    public bool Nice { get; set; }
    public bool Naughty { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public int WordCount { get; set; }
    public string CountedAt { get; set; } = "";
    public List<string> CountedKeys { get; set; } = new();

    private static readonly SolidColorBrush InkGreen = Freeze(Color.FromRgb(51, 204, 51));
    private static readonly SolidColorBrush InkBlue = Freeze(Color.FromRgb(51, 102, 255));
    private static readonly SolidColorBrush InkMagenta = Freeze(Color.FromRgb(255, 32, 255));
    private static readonly SolidColorBrush InkGrey = Freeze(Color.FromRgb(140, 140, 148));
    private static readonly SolidColorBrush InkGold = Freeze(Color.FromRgb(0xE6, 0xB8, 0x00));

    [JsonIgnore]
    public bool HasColor => NameBrush != null;

    [JsonIgnore]
    public Brush? NameBrush { get; private set; }

    [JsonIgnore]
    public Brush BerryBrush { get; private set; } = InkGrey;

    [JsonIgnore]
    public string BerryLabel { get; private set; } = "Grey - not tracked";

    private string _localClock = "";

    [JsonIgnore]
    public string LocalClock => _localClock;

    [JsonIgnore]
    public string Detail
    {
        get
        {
            var bits = new List<string>();
            if (Platform.Length > 0)
                bits.Add(Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? "YouTube" : "Twitch");
            bits.Add(WordCount.ToString("N0", CultureInfo.InvariantCulture) + (WordCount == 1 ? " word" : " words"));
            if (Roles.Length > 0)
                bits.Add(Roles);
            if (SubYears.Length > 0)
                bits.Add(SubYears);
            if (Friend)
                bits.Add("Friend");
            if (Nice)
                bits.Add("Nice");
            if (Naughty)
                bits.Add("Naughty");
            if (AlsoKnown.Count > 0)
                bits.Add("Also " + string.Join(" ", AlsoKnown.Select(name => "@" + name)));
            if (FormerNicks.Count > 0)
                bits.Add("Was " + string.Join(", ", FormerNicks));
            if (Login.Length > 0 && !Login.Equals(Nick, StringComparison.OrdinalIgnoreCase))
                bits.Add(Login);
            if (FirstSeen != default)
                bits.Add("First " + FirstSeen.ToString("yyyy-MM-dd HH:mm"));
            if (LastSeen != default)
                bits.Add(LastSeen.ToString("yyyy-MM-dd HH:mm"));
            return string.Join("  ·  ", bits);
        }
    }

    public void PaintBerry(string? state)
    {
        Brush brush;
        string label;
        switch ((state ?? "").Trim().ToLowerInvariant())
        {
            case "gold":
                brush = InkGold;
                label = "Gold - in the room";
                break;
            case "blue":
                brush = InkBlue;
                label = "Blue - greeted";
                break;
            case "pink":
            case "magenta":
                brush = InkMagenta;
                label = "Magenta - parted";
                break;
            case "green":
                brush = InkGreen;
                label = "Green - here";
                break;
            default:
                brush = InkGrey;
                label = "Grey - not tracked";
                break;
        }

        if (ReferenceEquals(BerryBrush, brush) && BerryLabel == label)
            return;
        BerryBrush = brush;
        BerryLabel = label;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BerryBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BerryLabel)));
    }

    public void RefreshClock()
    {
        var next = ClockText(TimeZoneId);
        if (next == _localClock)
            return;
        _localClock = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LocalClock)));
    }

    public static string ClockText(string? timeZoneId)
    {
        var id = (timeZoneId ?? "").Trim();
        if (id.Length == 0)
            return "";
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            var local = TimeZoneInfo.ConvertTime(DateTime.Now, zone);
            var clock = local.ToString(LogStamp.TwelveHour ? "h:mm tt" : "HH:mm", CultureInfo.InvariantCulture);
            var name = zone.DisplayName ?? "";
            var end = name.IndexOf(')');
            if (end >= 0 && end + 1 < name.Length)
                name = name[(end + 1)..].Trim();
            if (name.Length == 0)
                name = zone.Id;
            return clock + "  ·  " + name;
        }
        catch (TimeZoneNotFoundException)
        {
            return "";
        }
        catch (InvalidTimeZoneException)
        {
            return "";
        }
    }

    public void Publish()
    {
        NameBrush = BrushFor(NameColor);
        RefreshClock();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Nick)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Badges)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WordCount)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasColor)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NameBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail)));
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush? BrushFor(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0)
            return null;
        try
        {
            if (ColorConverter.ConvertFromString(text) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch (FormatException)
        {
        }
        catch (NotSupportedException)
        {
        }

        return null;
    }
}

public readonly struct Noted
{
    public ChatterNote? Note { get; init; }
    public ChatterNote? Dropped { get; init; }
    public bool Created { get; init; }
    public bool Changed { get; init; }
}

public static class ChatterNotes
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "notes.json");

    private static readonly Dictionary<string, ChatterNote> ByKey = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<ChatterNote>> ByNick = new(StringComparer.OrdinalIgnoreCase);
    private static readonly QuietWrite Store = new(FilePath);
    private static bool _dirty;
    private static bool _seen;

    public static void Load()
    {
        ByKey.Clear();
        ByNick.Clear();
        try
        {
            if (!System.IO.File.Exists(FilePath))
                return;
            var list = JsonSerializer.Deserialize<List<ChatterNote>>(System.IO.File.ReadAllText(FilePath), Json);
            foreach (var note in list ?? new List<ChatterNote>())
            {
                note.Nick = Clean(note.Nick);
                if (note.Nick.Length == 0)
                    continue;
                note.Platform = (note.Platform ?? "").Trim().ToLowerInvariant();
                note.UserId = (note.UserId ?? "").Trim();
                note.Login = note.Login ?? "";
                note.NameColor = note.NameColor ?? "";
                note.SubYears = note.SubYears ?? "";
                note.Roles = note.Roles ?? "";
                note.Text = note.Text ?? "";
                note.TimeZoneId = note.TimeZoneId ?? "";
                note.FormerNicks ??= new List<string>();
                note.AlsoKnown = CleanNames(note.AlsoKnown, note.Nick);
                note.Badges ??= new List<ChatterBadge>();
                note.CountedAt ??= "";
                note.CountedKeys ??= new List<string>();
                if (note.WordCount < 0)
                    note.WordCount = 0;
                note.Key = note.Key.Length > 0 ? note.Key : KeyFor(note.Platform, note.UserId, note.Nick);
                note.Publish();
                ByKey[note.Key] = note;
                Index(note);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    public static int Count => ByKey.Count;

    public static IEnumerable<ChatterNote> Listed()
    {
        return ByKey.Values
            .OrderByDescending(note => note.LastSeen)
            .ThenBy(note => note.Nick, StringComparer.OrdinalIgnoreCase);
    }

    // Twitch's own text colors. A scraped name in either one had no color of its own.
    public static bool PageInk(string? color)
    {
        var text = (color ?? "").Trim();
        return text.Equals("#0E0E10", StringComparison.OrdinalIgnoreCase)
            || text.Equals("#EFEFF1", StringComparison.OrdinalIgnoreCase);
    }

    public static string KnownColor(string? nick)
    {
        var found = FindNick(Clean(nick ?? ""), "");
        var color = found?.NameColor ?? "";
        return PageInk(color) ? "" : color;
    }

    public static ChatterNote For(string nick) => For(nick, "");

    public static ChatterNote For(string nick, string platform)
    {
        nick = Clean(nick);
        platform = (platform ?? "").Trim().ToLowerInvariant();
        var found = FindNick(nick, platform);
        if (found != null)
            return found;
        return new ChatterNote { Nick = nick, Platform = platform };
    }

    public static Noted Remember(ChatMessage msg)
    {
        if (msg.IsSystemNotice)
            return default;
        var nick = Clean(msg.User);
        if (nick.Length == 0)
            return default;

        var platform = (msg.Platform ?? "").Trim().ToLowerInvariant();
        var userId = (msg.UserId ?? "").Trim();
        var idKey = userId.Length > 0 ? platform + "\u001f" + userId : "";
        var nickKey = platform.Length > 0 ? platform + "\u001f" + nick : nick;
        var created = false;
        var changed = false;
        ChatterNote? dropped = null;

        ChatterNote? note = null;
        if (idKey.Length > 0)
            ByKey.TryGetValue(idKey, out note);
        if (note == null)
            ByKey.TryGetValue(nickKey, out note);
        var named = FindNick(nick, platform);
        if (note == null)
            note = named;
        else if (named != null && !ReferenceEquals(note, named))
        {
            Fold(note, named);
            Drop(named);
            Index(note);
            dropped = named;
            changed = true;
        }

        if (note == null)
        {
            note = new ChatterNote
            {
                Nick = nick,
                Platform = platform,
                UserId = userId,
                FirstSeen = DateTime.Now
            };
            note.Key = idKey.Length > 0 ? idKey : nickKey;
            ByKey[note.Key] = note;
            Index(note);
            created = true;
            changed = true;
        }
        else if (idKey.Length > 0 && !note.Key.Equals(idKey, StringComparison.OrdinalIgnoreCase))
        {
            ByKey.Remove(note.Key);
            note.Key = idKey;
            ByKey[idKey] = note;
            changed = true;
        }

        note.LastSeen = DateTime.Now;
        _seen = true;
        if (note.FirstSeen == default)
            note.FirstSeen = note.LastSeen;
        if (platform.Length > 0 && !note.Platform.Equals(platform, StringComparison.OrdinalIgnoreCase))
        {
            note.Platform = platform;
            changed = true;
        }
        if (userId.Length > 0 && !note.UserId.Equals(userId, StringComparison.Ordinal))
        {
            note.UserId = userId;
            changed = true;
        }
        if (!note.Nick.Equals(nick, StringComparison.OrdinalIgnoreCase))
        {
            Unindex(note);
            if (note.Nick.Length > 0 && note.FormerNicks.FindIndex(old => old.Equals(note.Nick, StringComparison.OrdinalIgnoreCase)) < 0)
            {
                note.FormerNicks.Insert(0, note.Nick);
                if (note.FormerNicks.Count > 8)
                    note.FormerNicks.RemoveAt(note.FormerNicks.Count - 1);
            }
            note.Nick = nick;
            Index(note);
            changed = true;
        }

        var login = (msg.Login ?? "").Trim();
        if (login.Length > 0 && !note.Login.Equals(login, StringComparison.OrdinalIgnoreCase))
        {
            note.Login = login;
            changed = true;
        }
        var color = (msg.NameColor ?? "").Trim();
        if (color.Length > 0 && !PageInk(color) && !note.NameColor.Equals(color, StringComparison.OrdinalIgnoreCase))
        {
            note.NameColor = color;
            changed = true;
        }
        var years = (msg.SubYears ?? "").Trim();
        if (years.Length > 0 && !note.SubYears.Equals(years, StringComparison.Ordinal))
        {
            note.SubYears = years;
            changed = true;
        }
        var roles = RolesFrom(msg.IrcMarks);
        if (roles.Length > 0 && !note.Roles.Equals(roles, StringComparison.Ordinal))
        {
            note.Roles = roles;
            changed = true;
        }
        if (msg.Badges is { Count: > 0 } && !SameBadges(note.Badges, msg.Badges))
        {
            note.Badges = msg.Badges
                .Where(badge => !string.IsNullOrWhiteSpace(badge.Src) || !string.IsNullOrWhiteSpace(badge.Alt))
                .Select(badge => new ChatterBadge { Alt = badge.Alt ?? "", Src = badge.Src ?? "" })
                .ToList();
            changed = true;
        }

        if (CountWords(note, msg))
            changed = true;
        note.Publish();
        _dirty = true;

        return new Noted { Note = note, Dropped = dropped, Created = created, Changed = changed };
    }

    public static List<string> Others(string nick)
    {
        var names = ListedAlso(nick);
        var seen = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase) { Clean(nick) };
        if (!ByNick.TryGetValue(Clean(nick), out var list))
            return names;
        foreach (var item in list)
        {
            foreach (var old in item.FormerNicks)
                AddOther(names, seen, old);
        }

        return names;
    }

    public static List<string> ListedAlso(string nick)
    {
        nick = Clean(nick);
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { nick };
        if (nick.Length == 0 || !ByNick.TryGetValue(nick, out var list))
            return names;
        foreach (var note in list)
        {
            AddOther(names, seen, note.Nick);
            foreach (var aka in note.AlsoKnown)
                AddOther(names, seen, aka);
        }

        return names;
    }

    public static string Primary(string nick)
    {
        nick = Clean(nick);
        if (nick.Length == 0 || !ByNick.TryGetValue(nick, out var list))
            return nick;
        foreach (var note in list)
        {
            if (!note.Nick.Equals(nick, StringComparison.OrdinalIgnoreCase)
                && note.AlsoKnown.FindIndex(name => name.Equals(nick, StringComparison.OrdinalIgnoreCase)) >= 0)
                return note.Nick;
        }

        var found = FindNick(nick, "");
        return found != null && found.Nick.Length > 0 ? found.Nick : nick;
    }

    public static ChatterNote? Write(string nick, string text, bool friend, bool nice, bool naughty)
    {
        nick = Clean(nick);
        return Apply(FindNick(nick, ""), nick, text, friend, nice, naughty, null, null);
    }

    public static ChatterNote? Write(ChatterNote? person, string nick, string text, bool friend, bool nice, bool naughty, string? alsoText = null, string? timeZoneId = null)
    {
        nick = Clean(nick);
        ChatterNote? note = null;
        if (person != null && person.Key.Length > 0
            && ByKey.TryGetValue(person.Key, out var stored)
            && ReferenceEquals(stored, person))
            note = person;
        note ??= FindNick(nick, "");
        return Apply(note, nick, text, friend, nice, naughty, alsoText, timeZoneId);
    }

    private static ChatterNote? Apply(ChatterNote? note, string nick, string text, bool friend, bool nice, bool naughty, string? alsoText, string? timeZoneId)
    {
        if (nick.Length == 0)
            return null;
        text = (text ?? "").Trim();
        var names = alsoText != null ? NamesFor(note, nick, alsoText) : note?.AlsoKnown ?? new List<string>();
        var zone = timeZoneId == null ? (note?.TimeZoneId ?? "") : timeZoneId.Trim();
        var blank = text.Length == 0 && !friend && !nice && !naughty && names.Count == 0 && zone.Length == 0;
        if (note == null || note.Nick.Length == 0)
        {
            if (blank)
                return null;
            note = new ChatterNote
            {
                Key = nick,
                Nick = nick,
                Text = text,
                TimeZoneId = zone,
                Friend = friend,
                Nice = nice,
                Naughty = naughty,
                AlsoKnown = names,
                FirstSeen = DateTime.Now,
                LastSeen = DateTime.Now
            };
            ByKey[note.Key] = note;
            Index(note);
            if (alsoText != null)
                SetAlso(note, names);
            note.Publish();
            _dirty = true;
            Snapshot(false);
            return note;
        }

        note.Text = text;
        note.TimeZoneId = zone;
        note.Friend = friend;
        note.Nice = nice;
        note.Naughty = naughty;
        if (alsoText != null)
            SetAlso(note, names);
        if (blank && !HasIdentity(note))
        {
            Drop(note);
            _dirty = true;
            Snapshot(false);
            return null;
        }

        note.Publish();
        _dirty = true;
        Snapshot(false);
        return note;
    }

    public static void Flush(bool wait)
    {
        if (!_dirty && !(wait && _seen))
            return;
        Snapshot(wait);
    }

    private static void Snapshot(bool wait)
    {
        string json;
        try
        {
            json = JsonSerializer.Serialize(ByKey.Values.ToList(), Json);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return;
        }

        _dirty = false;
        _seen = false;
        Store.Save(json, wait);
    }

    private static void Fold(ChatterNote into, ChatterNote from)
    {
        if (into.Text.Length == 0)
            into.Text = from.Text ?? "";
        if (into.TimeZoneId.Length == 0)
            into.TimeZoneId = from.TimeZoneId ?? "";
        into.Friend |= from.Friend;
        into.Nice |= from.Nice;
        into.Naughty |= from.Naughty;
        if (into.NameColor.Length == 0)
            into.NameColor = from.NameColor ?? "";
        if (into.Roles.Length == 0)
            into.Roles = from.Roles ?? "";
        if (into.SubYears.Length == 0)
            into.SubYears = from.SubYears ?? "";
        if (into.Login.Length == 0)
            into.Login = from.Login ?? "";
        if (into.Badges.Count == 0 && from.Badges is { Count: > 0 })
            into.Badges = from.Badges;
        if (from.WordCount > into.WordCount)
        {
            into.WordCount = from.WordCount;
            into.CountedAt = from.CountedAt ?? "";
            into.CountedKeys = from.CountedKeys ?? new List<string>();
        }
        if (from.FirstSeen != default && (into.FirstSeen == default || from.FirstSeen < into.FirstSeen))
            into.FirstSeen = from.FirstSeen;
        if (from.LastSeen > into.LastSeen)
            into.LastSeen = from.LastSeen;
        foreach (var old in from.FormerNicks ?? new List<string>())
        {
            if (old.Length == 0 || old.Equals(into.Nick, StringComparison.OrdinalIgnoreCase))
                continue;
            if (into.FormerNicks.FindIndex(name => name.Equals(old, StringComparison.OrdinalIgnoreCase)) < 0)
                into.FormerNicks.Add(old);
        }
        if (from.Nick.Length > 0
            && !from.Nick.Equals(into.Nick, StringComparison.OrdinalIgnoreCase)
            && into.FormerNicks.FindIndex(name => name.Equals(from.Nick, StringComparison.OrdinalIgnoreCase)) < 0)
            into.FormerNicks.Add(from.Nick);
        while (into.FormerNicks.Count > 8)
            into.FormerNicks.RemoveAt(into.FormerNicks.Count - 1);
        foreach (var aka in from.AlsoKnown ?? new List<string>())
        {
            if (aka.Length == 0 || aka.Equals(into.Nick, StringComparison.OrdinalIgnoreCase))
                continue;
            if (into.AlsoKnown.FindIndex(name => name.Equals(aka, StringComparison.OrdinalIgnoreCase)) < 0)
                into.AlsoKnown.Add(aka);
        }

        into.AlsoKnown = CleanNames(into.AlsoKnown, into.Nick);
    }

    private static bool HasIdentity(ChatterNote note)
    {
        if (note.UserId.Length > 0
            || note.Platform.Length > 0
            || note.NameColor.Length > 0
            || note.Badges.Count > 0
            || note.Roles.Length > 0
            || note.SubYears.Length > 0
            || note.Login.Length > 0
            || note.FormerNicks.Count > 0
            || note.AlsoKnown.Count > 0
            || note.WordCount > 0
            || (note.TimeZoneId ?? "").Length > 0)
            return true;
        return (note.CountedAt ?? "").Length > 0;
    }

    private static bool CountWords(ChatterNote note, ChatMessage msg)
    {
        if (msg.IsChannelButton)
            return false;
        var spoken = ChatMessage.ReadWords(msg);
        var words = spoken.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words == 0)
            return false;
        var at = Canonical(msg.Time);
        var body = string.IsNullOrWhiteSpace(msg.Text) ? spoken : msg.Text;
        var key = CountKey(msg.Platform, msg.User, at.Length > 0 ? at : (msg.Time ?? "").Trim(), body);
        note.CountedKeys ??= new List<string>();
        note.CountedAt ??= "";
        if (at.Length > 0 && note.CountedAt.Length > 0)
        {
            var order = string.CompareOrdinal(at, note.CountedAt);
            if (order < 0)
                return false;
            if (order == 0)
            {
                if (note.CountedKeys.Exists(saved => saved.Equals(key, StringComparison.Ordinal)) || note.CountedKeys.Count >= 48)
                    return false;
                note.CountedKeys.Add(key);
                note.WordCount += words;
                return true;
            }
        }
        else if (at.Length == 0 && note.CountedKeys.Exists(saved => saved.Equals(key, StringComparison.Ordinal)))
        {
            return false;
        }

        note.WordCount += words;
        if (at.Length > 0)
            note.CountedAt = at;
        note.CountedKeys.Clear();
        note.CountedKeys.Add(key);
        return true;
    }

    private static string Canonical(string? time)
    {
        if (LogStamp.TryRead(time ?? "", out var at))
            return at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        return (time ?? "").Trim();
    }

    private static string CountKey(string? platform, string? nick, string time, string? text)
    {
        var compact = string.Concat((text ?? "").Where(ch => !char.IsWhiteSpace(ch)));
        if (compact.Length > 200)
            compact = compact[..200];
        return (platform ?? "").Trim().ToLowerInvariant() + "\u001f" + Clean(nick).ToLowerInvariant() + "\u001f" + (time ?? "").Trim() + "\u001f" + compact;
    }

    private static ChatterNote? FindNick(string nick, string platform)
    {
        if (nick.Length == 0 || !ByNick.TryGetValue(nick, out var list))
            return null;
        ChatterNote? best = null;
        foreach (var note in list)
        {
            if (platform.Length > 0 && note.Platform.Length > 0 && !note.Platform.Equals(platform, StringComparison.OrdinalIgnoreCase))
                continue;
            if (best == null || note.LastSeen > best.LastSeen)
                best = note;
        }
        return best;
    }

    private static void Drop(ChatterNote note)
    {
        ByKey.Remove(note.Key);
        Unindex(note);
    }

    private static void Index(ChatterNote note)
    {
        AddNick(note.Nick, note);
        foreach (var old in note.FormerNicks)
            AddNick(old, note);
        foreach (var aka in note.AlsoKnown)
            AddNick(aka, note);
    }

    private static void Unindex(ChatterNote note)
    {
        RemoveNick(note.Nick, note);
        foreach (var old in note.FormerNicks)
            RemoveNick(old, note);
        foreach (var aka in note.AlsoKnown)
            RemoveNick(aka, note);
    }

    private static void SetAlso(ChatterNote note, List<string> names)
    {
        var opened = note.Nick;
        foreach (var other in ByKey.Values)
        {
            if (other == note)
                continue;
            if (other.AlsoKnown.RemoveAll(name => name.Equals(opened, StringComparison.OrdinalIgnoreCase)) == 0)
                continue;
            Unindex(other);
            Index(other);
        }

        Unindex(note);
        note.AlsoKnown = names;
        Index(note);
    }

    private static void AddOther(List<string> names, HashSet<string> seen, string? raw)
    {
        var name = Clean(raw);
        if (name.Length != 0 && seen.Add(name))
            names.Add(name);
    }

    private static List<string> NamesFor(ChatterNote? note, string opened, string alsoText)
    {
        var primary = note == null || note.Nick.Length == 0 ? opened : note.Nick;
        if (alsoText.Trim().Length == 0)
            return new List<string>();
        var names = CleanNames(new[] { alsoText }, primary);
        if (!opened.Equals(primary, StringComparison.OrdinalIgnoreCase)
            && names.FindIndex(name => name.Equals(opened, StringComparison.OrdinalIgnoreCase)) < 0
            && names.Count < 12)
            names.Add(opened);
        return names;
    }

    private static List<string> CleanNames(IEnumerable<string>? raw, string self)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (self.Length > 0)
            seen.Add(self);
        if (raw == null)
            return names;
        foreach (var item in raw)
        {
            foreach (var part in item.Split(new[] { ',', ';', '\n', '\r', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = Clean(part.Trim().TrimStart('@'));
                if (name.Length == 0 || !seen.Add(name))
                    continue;
                names.Add(name);
                if (names.Count == 12)
                    return names;
            }
        }

        return names;
    }

    private static void AddNick(string nick, ChatterNote note)
    {
        if (nick.Length == 0)
            return;
        if (!ByNick.TryGetValue(nick, out var list))
        {
            list = new List<ChatterNote>();
            ByNick[nick] = list;
        }
        if (!list.Contains(note))
            list.Add(note);
    }

    private static void RemoveNick(string nick, ChatterNote note)
    {
        if (nick.Length == 0 || !ByNick.TryGetValue(nick, out var list))
            return;
        list.Remove(note);
        if (list.Count == 0)
            ByNick.Remove(nick);
    }

    private static bool SameBadges(List<ChatterBadge> saved, List<ChatBadge> live)
    {
        var count = 0;
        foreach (var badge in live)
        {
            if (string.IsNullOrWhiteSpace(badge.Src) && string.IsNullOrWhiteSpace(badge.Alt))
                continue;
            count++;
        }
        if (saved.Count != count)
            return false;
        var index = 0;
        foreach (var badge in live)
        {
            if (string.IsNullOrWhiteSpace(badge.Src) && string.IsNullOrWhiteSpace(badge.Alt))
                continue;
            var have = saved[index++];
            if (!have.Src.Equals(badge.Src ?? "", StringComparison.Ordinal)
                || !have.Alt.Equals(badge.Alt ?? "", StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    public static string RolesFrom(string? marks)
    {
        if (string.IsNullOrEmpty(marks))
            return "";
        var parts = new List<string>();
        if (marks.Contains('~'))
            parts.Add("founder");
        if (marks.Contains('&'))
            parts.Add("staff");
        if (marks.Contains('*'))
            parts.Add("global mod");
        if (marks.Contains('@'))
            parts.Add("mod");
        if (marks.Contains('!'))
            parts.Add("VIP");
        if (marks.Contains('%'))
            parts.Add("subscriber");
        if (marks.Contains('+'))
            parts.Add("Prime or Turbo");
        if (marks.Contains('$'))
            parts.Add("bits");
        return string.Join(", ", parts);
    }

    private static string KeyFor(string platform, string userId, string nick)
    {
        if (userId.Length > 0)
            return platform + "\u001f" + userId;
        if (platform.Length > 0)
            return platform + "\u001f" + nick;
        return nick;
    }

    private static string Clean(string? nick) => (nick ?? "").Trim().TrimStart('@');
}
