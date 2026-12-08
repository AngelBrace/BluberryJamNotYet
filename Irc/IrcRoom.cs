using System.Linq;

namespace BluberryJam;

public sealed class IrcNickPicture
{
    public string Url { get; init; } = "";
    public string Title { get; init; } = "";
}

public sealed class IrcNickLine
{
    public string Text { get; init; } = "";
    public string Prefix { get; init; } = "";
    public bool Header { get; init; }
    public List<IrcNickPicture> Pictures { get; init; } = new();
    public string Label => Prefix + Text;
}

public sealed class IrcRoom
{
    private static readonly string[] Sections =
    {
        "Founder",
        "Mods",
        "VIPs",
        "Subscribers",
        "Prime and Turbo",
        "Bits",
        "Viewers",
        "Newbies"
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, IrcUser> _users = new(StringComparer.OrdinalIgnoreCase);

    public void Clear()
    {
        lock (_gate)
            _users.Clear();
    }

    public bool Arrive(string login, string display, IEnumerable<string> badges, bool late, bool namesList = false)
    {
        lock (_gate)
        {
            if (_users.TryGetValue(login, out var user))
            {
                var changed = false;
                if (!namesList)
                {
                    var shown = Shown(display, login);
                    if (!user.Name.Equals(shown, StringComparison.Ordinal))
                    {
                        user.Name = shown;
                        changed = true;
                    }
                }

                if (AddBadges(user, badges))
                    changed = true;
                return changed;
            }

            _users[login] = new IrcUser
            {
                Login = login,
                Name = Shown(display, login),
                Spoken = !late,
                ArrivedLate = late
            };
            AddBadges(_users[login], badges);
            return true;
        }
    }

    public string Leave(string login, string fallback)
    {
        lock (_gate)
        {
            if (_users.Remove(login, out var user))
                return user.Name.Length > 0 ? user.Name : fallback;
            return fallback.Length > 0 ? fallback : login;
        }
    }

    public bool Spoke(string login, string display, IEnumerable<string> badges)
    {
        lock (_gate)
        {
            var created = !_users.TryGetValue(login, out var user);
            if (created)
            {
                user = new IrcUser { Login = login, ArrivedLate = false };
                _users[login] = user!;
            }

            var name = Shown(display, login);
            var renamed = !user!.Name.Equals(name, StringComparison.Ordinal);
            var firstWords = !user.Spoken && user.ArrivedLate;
            user.Name = name;
            user.Spoken = true;
            var badgesChanged = ReplaceBadges(user, badges);
            return created || renamed || firstWords || badgesChanged;
        }
    }

    public void Restore(IEnumerable<(string Login, string Name, IReadOnlyList<string> Badges)> people)
    {
        lock (_gate)
        {
            foreach (var person in people)
            {
                var login = (person.Login ?? "").Trim();
                if (login.Length == 0)
                    continue;
                var user = new IrcUser
                {
                    Login = login,
                    Name = Shown(person.Name, login),
                    Spoken = true
                };
                AddBadges(user, person.Badges ?? Array.Empty<string>());
                _users[login] = user;
            }
        }
    }

    public List<(string Login, string Name, List<string> Badges)> Snapshot()
    {
        lock (_gate)
        {
            return _users.Values
                .Where(user => user.Login.Length > 0)
                .Select(user => (user.Login, user.Name, user.Badges.ToList()))
                .ToList();
        }
    }

    public bool KeepListed(IReadOnlyCollection<string> logins)
    {
        lock (_gate)
        {
            var removed = false;
            foreach (var login in _users.Keys.ToList())
            {
                if (logins.Contains(login))
                    continue;
                _users.Remove(login);
                removed = true;
            }

            return removed;
        }
    }

    public string Decorated(string login)
    {
        lock (_gate)
        {
            if (!_users.TryGetValue(login, out var user))
                return login;
            return Marks(user) + user.Name;
        }
    }

    public List<string> MentionNames()
    {
        lock (_gate)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var user in _users.Values)
            {
                if (user.Name.Length > 0)
                    set.Add(user.Name);
                if (user.Login.Length > 0 && !user.Login.Equals(user.Name, StringComparison.OrdinalIgnoreCase))
                    set.Add(user.Login);
            }

            return set.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    // Badge pictures for one nick. Does not group or sort the room.
    public bool TryNickPictures(string name, string roomId, out List<IrcNickPicture> pictures)
    {
        pictures = new List<IrcNickPicture>();
        var nick = (name ?? "").Trim();
        if (nick.Length == 0)
            return false;
        lock (_gate)
        {
            if (!_users.TryGetValue(nick, out var user))
            {
                foreach (var candidate in _users.Values)
                {
                    if (candidate.Name.Equals(nick, StringComparison.OrdinalIgnoreCase)
                        || candidate.Login.Equals(nick, StringComparison.OrdinalIgnoreCase))
                    {
                        user = candidate;
                        break;
                    }
                }
            }

            if (user == null)
                return false;
            pictures = NickRow(user, roomId, pictures: true).Pictures;
            return true;
        }
    }

    public List<IrcNickLine> Lines(string channel, string roomId, bool pictures)
    {
        lock (_gate)
        {
            var rows = new List<IrcNickLine>();
            var grouped = _users.Values
                .GroupBy(user => Section(user, channel))
                .OrderBy(group => group.Key);
            foreach (var group in grouped)
            {
                rows.Add(new IrcNickLine { Text = Sections[group.Key], Header = true });
                foreach (var user in group.OrderBy(user => user.Name, StringComparer.OrdinalIgnoreCase))
                    rows.Add(NickRow(user, roomId, pictures));
            }

            return rows;
        }
    }

    private static IrcNickLine NickRow(IrcUser user, string roomId, bool pictures)
    {
        if (!pictures)
            return new IrcNickLine { Text = user.Name, Prefix = Marks(user) };

        var shown = new List<IrcNickPicture>();
        var prefix = "";
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in RankedSets)
        {
            var token = TokenFor(user, set);
            if (token == null)
                continue;
            used.Add(set);
            if (TryPicture(token, roomId, out var url, out var title))
                shown.Add(new IrcNickPicture { Url = url, Title = title });
            else
                prefix += MarksFor(new[] { set });
        }

        foreach (var token in user.Badges)
        {
            var set = BadgeSet(token);
            if (set.Length == 0 || !used.Add(set))
                continue;
            if (TryPicture(token, roomId, out var url, out var title))
                shown.Add(new IrcNickPicture { Url = url, Title = title });
        }

        return new IrcNickLine { Text = user.Name, Prefix = prefix, Pictures = shown };
    }

    private static bool TryPicture(string token, string roomId, out string url, out string title)
    {
        var slash = token.IndexOf('/');
        var set = slash < 0 ? token : token[..slash];
        var version = slash < 0 || slash == token.Length - 1 ? "1" : token[(slash + 1)..];
        if (IrcBadges.TryGet(set, version, roomId, out url, out title) && url.Length > 0)
            return true;
        url = "";
        title = "";
        return false;
    }

    private static string? TokenFor(IrcUser user, string set)
    {
        foreach (var token in user.Badges)
        {
            if (BadgeSet(token).Equals(set, StringComparison.OrdinalIgnoreCase))
                return token;
        }

        return null;
    }

    private static int Section(IrcUser user, string channel)
    {
        if (user.ArrivedLate && !user.Spoken)
            return 7;
        if (user.Login.Equals(channel, StringComparison.OrdinalIgnoreCase) || HasBadge(user.Badges, "broadcaster"))
            return 0;
        if (HasBadge(user.Badges, "staff") || HasBadge(user.Badges, "admin") || HasBadge(user.Badges, "global_mod") || HasBadge(user.Badges, "moderator"))
            return 1;
        if (HasBadge(user.Badges, "vip"))
            return 2;
        if (HasBadge(user.Badges, "subscriber") || HasBadge(user.Badges, "founder"))
            return 3;
        if (HasBadge(user.Badges, "premium") || HasBadge(user.Badges, "turbo"))
            return 4;
        if (HasBadge(user.Badges, "bits"))
            return 5;
        return 6;
    }

    private static string Marks(IrcUser user) => MarksFor(user.Badges);

    public static string MarksForTag(string badgeTag)
    {
        var sets = new List<string>();
        foreach (var piece in (badgeTag ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var slash = piece.IndexOf('/');
            var id = (slash < 0 ? piece : piece[..slash]).Trim();
            if (id.Length > 0)
                sets.Add(id);
        }

        return MarksFor(sets);
    }

    public static string MarksForTitles(IEnumerable<string> titles)
    {
        var sets = new List<string>();
        foreach (var raw in titles)
        {
            var name = (raw ?? "").Trim();
            if (name.Length == 0)
                continue;
            if (name.Contains("broadcaster", StringComparison.OrdinalIgnoreCase))
                sets.Add("broadcaster");
            else if (name.Contains("staff", StringComparison.OrdinalIgnoreCase))
                sets.Add("staff");
            else if (name.Contains("admin", StringComparison.OrdinalIgnoreCase))
                sets.Add("admin");
            else if (name.Contains("global", StringComparison.OrdinalIgnoreCase))
                sets.Add("global_mod");
            else if (name.Contains("moderator", StringComparison.OrdinalIgnoreCase))
                sets.Add("moderator");
            else if (name.Contains("vip", StringComparison.OrdinalIgnoreCase))
                sets.Add("vip");
            else if (name.Contains("founder", StringComparison.OrdinalIgnoreCase))
                sets.Add("founder");
            else if (name.Contains("subscriber", StringComparison.OrdinalIgnoreCase))
                sets.Add("subscriber");
            else if (name.Contains("turbo", StringComparison.OrdinalIgnoreCase)
                || name.Contains("prime", StringComparison.OrdinalIgnoreCase)
                || name.Contains("premium", StringComparison.OrdinalIgnoreCase))
                sets.Add("premium");
            else if (name.Contains("bit", StringComparison.OrdinalIgnoreCase)
                || name.Contains("cheer", StringComparison.OrdinalIgnoreCase))
                sets.Add("bits");
        }

        return MarksFor(sets);
    }

    public static bool HasBadge(IEnumerable<string> badges, string set)
    {
        foreach (var token in badges)
        {
            if (BadgeSet(token).Equals(set, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string BadgeSet(string token)
    {
        var slash = token.IndexOf('/');
        return (slash < 0 ? token : token[..slash]).Trim();
    }

    private static readonly string[] RankedSets =
    {
        "broadcaster",
        "staff",
        "admin",
        "global_mod",
        "moderator",
        "vip",
        "subscriber",
        "founder",
        "premium",
        "turbo",
        "bits"
    };

    private static string MarksFor(IEnumerable<string> badges)
    {
        var marks = "";
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in badges)
        {
            var id = BadgeSet(token);
            if (id.Length > 0)
                set.Add(id);
        }
        if (set.Contains("broadcaster"))
            marks += "~";
        if (set.Contains("staff") || set.Contains("admin"))
            marks += "&";
        if (set.Contains("global_mod"))
            marks += "*";
        if (set.Contains("moderator"))
            marks += "@";
        if (set.Contains("vip"))
            marks += "!";
        if (set.Contains("subscriber") || set.Contains("founder"))
            marks += "%";
        if (set.Contains("premium") || set.Contains("turbo"))
            marks += "+";
        if (set.Contains("bits"))
            marks += "$";
        return marks;
    }

    private static bool AddBadges(IrcUser user, IEnumerable<string> badges)
    {
        var added = false;
        foreach (var badge in badges)
        {
            if (badge.Length > 0 && user.Badges.Add(badge))
                added = true;
        }

        return added;
    }

    private static bool ReplaceBadges(IrcUser user, IEnumerable<string> badges)
    {
        var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var badge in badges)
        {
            if (badge.Length > 0)
                next.Add(badge);
        }

        if (next.SetEquals(user.Badges))
            return false;
        user.Badges.Clear();
        foreach (var badge in next)
            user.Badges.Add(badge);
        return true;
    }

    private static string Shown(string display, string login)
    {
        var name = display.Replace("\r", "").Replace("\n", "").Trim();
        return name.Length > 0 ? name : login;
    }

    private sealed class IrcUser
    {
        public string Login { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Spoken { get; set; }
        public bool ArrivedLate { get; set; }
        public HashSet<string> Badges { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
