using System.ComponentModel;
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
    public string Text { get; set; } = "";
    public bool Friend { get; set; }
    public bool Nice { get; set; }
    public bool Naughty { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }

    [JsonIgnore]
    public bool HasColor => NameBrush != null;

    [JsonIgnore]
    public Brush? NameBrush { get; private set; }

    [JsonIgnore]
    public string Detail
    {
        get
        {
            var bits = new List<string>();
            if (Platform.Length > 0)
                bits.Add(Platform.Equals("youtube", StringComparison.OrdinalIgnoreCase) ? "YouTube" : "Twitch");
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
            if (LastSeen != default)
                bits.Add(LastSeen.ToString("yyyy-MM-dd HH:mm"));
            return string.Join("  ·  ", bits);
        }
    }

    public void Publish()
    {
        NameBrush = BrushFor(NameColor);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Nick)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Badges)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasColor)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NameBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail)));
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
                note.FormerNicks ??= new List<string>();
                note.Badges ??= new List<ChatterBadge>();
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

    public static ChatterNote For(string nick)
    {
        var found = FindNick(Clean(nick), "");
        if (found != null)
            return found;
        return new ChatterNote { Nick = Clean(nick) };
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

        if (changed)
        {
            note.Publish();
            _dirty = true;
        }

        return new Noted { Note = note, Dropped = dropped, Created = created, Changed = changed };
    }

    public static ChatterNote? Write(string nick, string text, bool friend, bool nice, bool naughty)
    {
        nick = Clean(nick);
        return Apply(FindNick(nick, ""), nick, text, friend, nice, naughty);
    }

    public static ChatterNote? Write(ChatterNote? person, string nick, string text, bool friend, bool nice, bool naughty)
    {
        nick = Clean(nick);
        ChatterNote? note = null;
        if (person != null && person.Key.Length > 0
            && ByKey.TryGetValue(person.Key, out var stored)
            && ReferenceEquals(stored, person))
            note = person;
        note ??= FindNick(nick, "");
        return Apply(note, nick, text, friend, nice, naughty);
    }

    private static ChatterNote? Apply(ChatterNote? note, string nick, string text, bool friend, bool nice, bool naughty)
    {
        if (nick.Length == 0)
            return null;
        text = (text ?? "").Trim();
        var blank = text.Length == 0 && !friend && !nice && !naughty;
        if (note == null || note.Nick.Length == 0)
        {
            if (blank)
                return null;
            note = new ChatterNote
            {
                Key = nick,
                Nick = nick,
                Text = text,
                Friend = friend,
                Nice = nice,
                Naughty = naughty,
                FirstSeen = DateTime.Now,
                LastSeen = DateTime.Now
            };
            ByKey[note.Key] = note;
            Index(note);
            note.Publish();
            _dirty = true;
            Snapshot(false);
            return note;
        }

        note.Text = text;
        note.Friend = friend;
        note.Nice = nice;
        note.Naughty = naughty;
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
    }

    private static bool HasIdentity(ChatterNote note)
    {
        return note.UserId.Length > 0
            || note.Platform.Length > 0
            || note.NameColor.Length > 0
            || note.Badges.Count > 0
            || note.Roles.Length > 0
            || note.SubYears.Length > 0
            || note.Login.Length > 0
            || note.FormerNicks.Count > 0;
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
    }

    private static void Unindex(ChatterNote note)
    {
        RemoveNick(note.Nick, note);
        foreach (var old in note.FormerNicks)
            RemoveNick(old, note);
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
