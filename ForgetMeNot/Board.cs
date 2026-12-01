using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace BluberryJam;

public sealed class ForgetPerson
{
    public const string Green = "green";
    public const string Grey = "grey";
    public const string Blue = "blue";
    public const string Pink = "pink";

    public ForgetPerson(string name)
    {
        Name = name;
    }

    public string Name { get; }
    public int Index { get; set; }
    public string Icon { get; set; } = "";
    public string State { get; set; } = Green;
    public ForgetChip? Chip { get; set; }
}

public sealed class ForgetChip : INotifyPropertyChanged
{
    private static readonly SolidColorBrush GreenFace = Freeze(Color.FromRgb(51, 204, 51));
    private static readonly SolidColorBrush GreyFace = Freeze(Color.FromRgb(140, 140, 148));
    private static readonly SolidColorBrush BlueFace = Freeze(Color.FromRgb(51, 102, 255));
    private static readonly SolidColorBrush PinkFace = Freeze(Color.FromRgb(255, 32, 255));
    private static readonly SolidColorBrush GreenNumber = Freeze(Color.FromRgb(0x3A, 0x3A, 0x3A));
    private static readonly SolidColorBrush LightNumber = Freeze(Color.FromRgb(0xE4, 0xE4, 0xE4));

    public ForgetChip(ForgetPerson person)
    {
        Person = person;
    }

    public ForgetPerson Person { get; }
    public string Name => Person.Name;
    public string IndexText => Person.Index > 0 ? Person.Index.ToString() : "";
    public string Icon => Person.Icon;

    public Brush Face => Person.State switch
    {
        ForgetPerson.Blue => BlueFace,
        ForgetPerson.Grey => GreyFace,
        ForgetPerson.Pink => PinkFace,
        _ => GreenFace
    };

    public Brush Ink => Person.State == ForgetPerson.Green ? Brushes.Black : Brushes.White;
    public Brush NumberInk => Person.State == ForgetPerson.Green ? GreenNumber : LightNumber;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Face)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Ink)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NumberInk)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IndexText)));
    }

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed class ForgetMeNotBoard
{
    private readonly Dictionary<string, ForgetPerson> _people = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _hellos = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _goodbyes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _greeted = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unknown = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _goodbyeAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _arrivals = new();
    private readonly List<string> _ticketOrder = new();
    private readonly Dictionary<string, int> _ticketIndex = new(StringComparer.OrdinalIgnoreCase);
    private bool _quiet;
    private int _batchDepth;
    private HashSet<string> _helloWords = ParseWords(DefaultHelloWords, DefaultHelloWords);
    private HashSet<string> _goodbyeWords = ParseWords(DefaultGoodbyeWords, DefaultGoodbyeWords);

    public const string DefaultHelloWords = "blu9Hii, blu9Hihi, hello, hi, sup";
    public const string DefaultGoodbyeWords = "blu9Byee, byes, bye, goodbye";

    public ObservableCollection<ForgetChip> GreenNames { get; } = new();
    public ObservableCollection<ForgetChip> BlueNames { get; } = new();
    public ObservableCollection<ForgetChip> GreyNames { get; } = new();
    public ObservableCollection<ForgetChip> PinkNames { get; } = new();
    public string Icon { get; set; } = "";
    public string Me { get; set; } = "";
    public int Hellos { get; private set; }
    public int PeakHellos { get; private set; }
    public int Goodbyes { get; private set; }
    public int PeakGoodbyes { get; private set; }
    public int PeakGreen { get; private set; }
    public int PeakBlue { get; private set; }
    public int PeakGrey { get; private set; }
    public int PeakPink { get; private set; }
    public int PeakAll { get; private set; }
    public int ChatterCount => _people.Count;
    public bool Quiet => _quiet;
    public event Action? Changed;

    public void Reset()
    {
        _people.Clear();
        GreenNames.Clear();
        BlueNames.Clear();
        GreyNames.Clear();
        PinkNames.Clear();
        PeakGreen = PeakBlue = PeakGrey = PeakPink = PeakAll = 0;
        foreach (var name in _ticketOrder.ToList())
        {
            if (!_ticketIndex.TryGetValue(name, out var index))
                continue;
            var person = new ForgetPerson(name) { Icon = Icon, Index = index };
            _people[name] = person;
            if (_unknown.Contains(name))
                Place(person, ForgetPerson.Grey);
            else if (!_greeted.Contains(name))
                Place(person, ForgetPerson.Green);
            else
                Place(person, _goodbyeAt.ContainsKey(name) ? ForgetPerson.Pink : ForgetPerson.Blue);
        }

        foreach (var name in _unknown)
        {
            if (_people.ContainsKey(name))
                continue;
            var person = new ForgetPerson(name) { Icon = Icon };
            _people[name] = person;
            Place(person, ForgetPerson.Grey);
        }

        Recount();
        TouchPeaks();
    }

    public void StartSession() => EndQuiet();

    public void EndQuiet()
    {
        _hellos.Clear();
        _goodbyes.Clear();
        _greeted.Clear();
        _goodbyeAt.Clear();
        _unknown.Clear();
        _arrivals.Clear();
        _ticketOrder.Clear();
        _ticketIndex.Clear();
        PeakHellos = 0;
        PeakGoodbyes = 0;
        Reset();
    }

    public void ClearArrivals()
    {
        var names = new List<string>();
        foreach (var chip in GreenNames)
            names.Add(chip.Name);
        foreach (var name in names)
        {
            _people.Remove(name);
            _arrivals.Remove(name);
            if (_ticketIndex.Remove(name))
                _ticketOrder.Remove(name);
        }

        GreenNames.Clear();
        if (!_quiet)
            Changed?.Invoke();
    }

    public void ClearGreetings()
    {
        _hellos.Clear();
        _goodbyes.Clear();
        _greeted.Clear();
        _goodbyeAt.Clear();
    }

    public void LoadSession(ForgetSessionSide side)
    {
        _hellos.Clear();
        _goodbyes.Clear();
        _greeted.Clear();
        _goodbyeAt.Clear();
        _unknown.Clear();
        _ticketOrder.Clear();
        _ticketIndex.Clear();
        if (side.TicketNumbers != null && side.TicketNumbers.Count > 0)
        {
            foreach (var pair in side.TicketNumbers.OrderBy(pair => pair.Value))
            {
                var nick = CleanNick(pair.Key);
                if (nick.Length == 0 || IsBot(nick) || pair.Value < 1 || !_ticketIndex.TryAdd(nick, pair.Value))
                    continue;
                _ticketOrder.Add(nick);
            }
        }
        else if (side.Tickets != null)
        {
            foreach (var name in side.Tickets)
            {
                var nick = CleanNick(name);
                if (nick.Length == 0 || IsBot(nick) || !_ticketIndex.TryAdd(nick, _ticketOrder.Count + 1))
                    continue;
                _ticketOrder.Add(nick);
            }
        }
        AddNames(_hellos, side.Hello);
        AddNames(_goodbyes, side.Goodbye);
        AddNames(_greeted, side.Greeted);
        AddNames(_unknown, side.Unknown);
        var arrivals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddNames(arrivals, side.Arrivals);
        foreach (var name in arrivals)
        {
            _greeted.Remove(name);
            _hellos.Remove(name);
            _goodbyes.Remove(name);
            _goodbyeAt.Remove(name);
            if (_unknown.Contains(name) || _ticketIndex.ContainsKey(name))
                continue;
            TakeTicket(name);
        }

        _greeted.UnionWith(_hellos);
        _greeted.UnionWith(_goodbyes);
        _greeted.ExceptWith(_unknown);
        foreach (var name in _unknown.ToList())
        {
            if (!_ticketIndex.Remove(name))
                continue;
            _ticketOrder.Remove(name);
        }

        if (side.GoodbyeAt != null)
        {
            foreach (var pair in side.GoodbyeAt)
            {
                var nick = CleanNick(pair.Key);
                if (nick.Length > 0 && !IsBot(nick))
                    _goodbyeAt[nick] = pair.Value;
            }
        }

        PeakHellos = side.PeakHellos;
        PeakGoodbyes = side.PeakGoodbyes;
        Reset();
    }

    public ForgetSessionSide SaveSession()
    {
        return new ForgetSessionSide
        {
            Hello = _hellos.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList(),
            Goodbye = _goodbyes.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList(),
            Greeted = _greeted.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList(),
            Unknown = _unknown.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList(),
            Arrivals = GreenNames.Select(chip => chip.Name).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList(),
            GoodbyeAt = new Dictionary<string, DateTime>(_goodbyeAt, StringComparer.OrdinalIgnoreCase),
            Tickets = _ticketOrder.Where(name => !_unknown.Contains(name)).ToList(),
            TicketNumbers = _ticketIndex
                .Where(pair => !_unknown.Contains(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            PeakHellos = PeakHellos,
            PeakGoodbyes = PeakGoodbyes
        };
    }

    public bool Knows(string name)
    {
        return _people.ContainsKey(name) || _greeted.Contains(name);
    }

    public string StateOf(string name)
    {
        return _people.TryGetValue(name, out var person) ? person.State : "";
    }

    private static void AddNames(HashSet<string> set, IEnumerable<string>? names)
    {
        if (names == null)
            return;
        foreach (var name in names)
        {
            var nick = CleanNick(name);
            if (nick.Length > 0 && !IsBot(nick))
                set.Add(nick);
        }
    }

    private static string CleanNick(string? name)
    {
        return TrimEdges((name ?? "").Trim().TrimStart('@'));
    }

    private void Recount()
    {
        Hellos = _hellos.Count;
        if (Hellos > PeakHellos)
            PeakHellos = Hellos;
        Goodbyes = _goodbyes.Count;
        if (Goodbyes > PeakGoodbyes)
            PeakGoodbyes = Goodbyes;
    }

    public int Count(string state)
    {
        return NamesFor(state).Count;
    }

    public bool NotePresence(ChatMessage msg, out bool recolored)
    {
        recolored = false;
        var user = (msg.User ?? "").Trim();
        if (user.Length == 0)
            return false;

        DateTime? at = LogStamp.TryRead(msg.Time, out var stamp) ? stamp : null;
        var listed = false;
        var added = false;
        if (AnnouncesArrivals(msg))
        {
            foreach (var nick in MentionedNicks(msg.Text ?? ""))
                NoteArrival(nick, at, ref recolored, ref added);
        }
        else if (IsBot(user))
        {
            foreach (var nick in EventNicks(msg.Text ?? ""))
                NoteArrival(nick, at, ref recolored, ref added);
        }
        else if (!IsJoinOrPart(msg) && IsMe(user))
        {
            listed = NoteOwnLine(msg.Text ?? "", at ?? DateTime.Now);
        }
        else if (!IsJoinOrPart(msg) && SaidAnything(msg))
        {
            NoteArrival(user, at, ref recolored, ref added);
        }

        if ((recolored || added) && !_quiet)
            Changed?.Invoke();
        return listed;
    }

    public void NoteHello(IEnumerable<string> names, DateTime at)
    {
        var any = false;
        foreach (var raw in names)
        {
            var nick = CleanNick(raw);
            if (nick.Length == 0 || IsMe(nick) || IsBot(nick) || _unknown.Contains(nick))
                continue;
            _hellos.Add(nick);
            _greeted.Add(nick);
            _goodbyes.Remove(nick);
            _goodbyeAt.Remove(nick);
            Place(Person(nick), ForgetPerson.Blue);
            any = true;
        }

        if (!any)
            return;
        Recount();
        TouchPeaks();
        if (!_quiet)
            Changed?.Invoke();
    }

    public void NoteGoodbye(IEnumerable<string> names, DateTime at)
    {
        var any = false;
        foreach (var raw in names)
        {
            var nick = CleanNick(raw);
            if (nick.Length == 0 || IsMe(nick) || IsBot(nick) || _unknown.Contains(nick))
                continue;
            _goodbyes.Add(nick);
            _greeted.Add(nick);
            if (!_goodbyeAt.TryGetValue(nick, out var said) || at > said)
                _goodbyeAt[nick] = at;
            Place(Person(nick), ForgetPerson.Pink);
            any = true;
        }

        if (!any)
            return;
        Recount();
        TouchPeaks();
        if (!_quiet)
            Changed?.Invoke();
    }

    public void SetGreetingWords(string hello, string goodbye)
    {
        _helloWords = ParseWords(hello, DefaultHelloWords);
        _goodbyeWords = ParseWords(goodbye, DefaultGoodbyeWords);
    }

    private bool NoteOwnLine(string text, DateTime at)
    {
        var kind = GreetingKind(text);
        if (kind.Length == 0)
            return false;

        var mentioned = ParseNicks(text).Where(name => !IsMe(name) && !IsBot(name)).ToList();
        if (kind == "goodbye")
            return NoteRoomGoodbye(mentioned, at);
        return NoteRoomHello(mentioned, at);
    }

    private bool NoteRoomHello(List<string> mentioned, DateTime at)
    {
        if (mentioned.Count == 0)
            return false;
        NoteHello(mentioned, at);
        return true;
    }

    private bool NoteRoomGoodbye(List<string> mentioned, DateTime at)
    {
        if (mentioned.Count == 0)
            return false;
        var helloToo = mentioned.Where(nick => !_hellos.Contains(nick)).ToList();
        if (helloToo.Count > 0)
            NoteHello(helloToo, at);
        NoteGoodbye(mentioned, at);
        return true;
    }

    private string GreetingKind(string text)
    {
        var words = Regex.Split(text ?? "", "[^A-Za-z0-9_]+")
            .Where(word => word.Length > 0)
            .ToList();
        if (words.Any(_goodbyeWords.Contains))
            return "goodbye";
        if (words.Any(_helloWords.Contains))
            return "hello";
        return "";
    }

    private static HashSet<string> ParseWords(string raw, string fallback)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var source = string.IsNullOrWhiteSpace(raw) ? fallback : raw;
        foreach (var part in source.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length > 0)
                set.Add(part);
        }

        if (set.Count == 0)
        {
            foreach (var part in fallback.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                set.Add(part);
        }

        return set;
    }

    private ForgetPerson Create(string name)
    {
        var person = new ForgetPerson(name) { Icon = Icon, Index = TakeTicket(name) };
        _people[name] = person;
        return person;
    }

    private int TakeTicket(string name)
    {
        if (_ticketIndex.TryGetValue(name, out var existing))
            return existing;
        var used = new HashSet<int>(_ticketIndex.Values);
        var index = 1;
        while (used.Contains(index))
            index++;
        _ticketOrder.Add(name);
        _ticketIndex[name] = index;
        return index;
    }

    private void ReleaseTicket(ForgetPerson person)
    {
        if (_ticketIndex.Remove(person.Name))
            _ticketOrder.Remove(person.Name);
        if (person.Index == 0)
            return;
        person.Index = 0;
        person.Chip?.Refresh();
    }

    public void RestoreMissingGreeted()
    {
        foreach (var name in _greeted)
        {
            if (_people.ContainsKey(name))
                continue;
            var person = Create(name);
            Place(person, _goodbyeAt.ContainsKey(name) ? ForgetPerson.Pink : ForgetPerson.Blue);
        }
    }

    private ForgetPerson Person(string nick)
    {
        if (_people.TryGetValue(nick, out var found))
            return found;
        return Create(nick);
    }

    public void Move(ForgetPerson person, string state)
    {
        if (!_people.TryGetValue(person.Name, out var found) || !ReferenceEquals(found, person))
            return;
        if (found.State == state)
            return;
        if (state != ForgetPerson.Green && state != ForgetPerson.Blue && state != ForgetPerson.Grey && state != ForgetPerson.Pink)
            return;

        ApplyManual(found, state);
    }

    public void Nudge(ForgetChip chip, int direction)
    {
        var person = chip.Person;
        if (!_people.TryGetValue(person.Name, out var found) || !ReferenceEquals(found, person))
            return;

        var next = "";
        if (direction < 0)
        {
            next = found.State switch
            {
                ForgetPerson.Grey => ForgetPerson.Pink,
                ForgetPerson.Pink => ForgetPerson.Blue,
                ForgetPerson.Blue => ForgetPerson.Green,
                _ => ""
            };
        }
        else if (found.State is ForgetPerson.Blue or ForgetPerson.Pink)
        {
            next = ForgetPerson.Grey;
        }

        if (next.Length == 0)
            return;

        ApplyManual(found, next);
    }

    private void ApplyManual(ForgetPerson person, string state)
    {
        if (person.State == state)
            return;
        var nick = person.Name;
        if (state == ForgetPerson.Green)
        {
            _unknown.Remove(nick);
            _hellos.Remove(nick);
            _goodbyes.Remove(nick);
            _greeted.Remove(nick);
            _goodbyeAt.Remove(nick);
        }
        else if (state == ForgetPerson.Blue)
        {
            _unknown.Remove(nick);
            _hellos.Add(nick);
            _greeted.Add(nick);
            _goodbyes.Remove(nick);
            _goodbyeAt.Remove(nick);
        }
        else if (state == ForgetPerson.Pink)
        {
            _unknown.Remove(nick);
            _greeted.Add(nick);
            _goodbyes.Add(nick);
            _goodbyeAt[nick] = DateTime.Now;
        }

        Place(person, state);
        Recount();
        TouchPeaks();
        Changed?.Invoke();
    }

    public void SetQuiet(bool quiet)
    {
        _quiet = quiet;
        if (quiet)
            _arrivals.Clear();
        else
            Changed?.Invoke();
    }

    public void BeginBatch()
    {
        _batchDepth++;
        _quiet = true;
    }

    public void EndBatch()
    {
        if (_batchDepth <= 0)
            return;
        _batchDepth--;
        if (_batchDepth > 0)
            return;
        _quiet = false;
        Changed?.Invoke();
    }

    public bool HasArrivals => _arrivals.Count > 0;

    public List<string> WaitingNames()
    {
        return GreenNames.Select(chip => chip.Name).ToList();
    }

    public void KeepWaiting(IEnumerable<string> names)
    {
        foreach (var raw in names)
        {
            var nick = CleanNick(raw);
            if (nick.Length == 0 || IsMe(nick) || IsBot(nick) || _unknown.Contains(nick) || _greeted.Contains(nick))
                continue;
            var person = GetOrAdd(nick, null, out _, out _);
            if (person != null && person.State != ForgetPerson.Green)
                Place(person, ForgetPerson.Green);
        }
    }

    public List<string> TakeArrivals()
    {
        var names = _arrivals.ToList();
        _arrivals.Clear();
        return names;
    }

    public string BuildHello(string prefix)
    {
        return JoinLimited(prefix, Waiting(), "blu9Hii", 500);
    }

    public string BuildGoodbye(string prefix)
    {
        var greeted = new List<ForgetPerson>();
        foreach (var chip in BlueNames)
            greeted.Add(chip.Person);
        return JoinLimited(prefix, greeted, "blu9Byee", 500);
    }

    private IEnumerable<ForgetPerson> Waiting()
    {
        foreach (var chip in GreenNames)
            yield return chip.Person;
    }

    private void Place(ForgetPerson person, string state)
    {
        if (person.State == state && person.Chip != null && NamesFor(state).Contains(person.Chip))
            return;

        var enteringGrey = state == ForgetPerson.Grey && person.State != ForgetPerson.Grey;
        var leavingGrey = person.State == ForgetPerson.Grey && state != ForgetPerson.Grey;
        if (person.Chip != null)
        {
            GreenNames.Remove(person.Chip);
            BlueNames.Remove(person.Chip);
            GreyNames.Remove(person.Chip);
            PinkNames.Remove(person.Chip);
        }

        if (enteringGrey && person.State == ForgetPerson.Green)
            ReleaseTicket(person);
        else if (leavingGrey)
        {
            _unknown.Remove(person.Name);
            person.Index = TakeTicket(person.Name);
        }

        person.State = state;
        person.Chip ??= new ForgetChip(person);
        NamesFor(state).Add(person.Chip);
        person.Chip.Refresh();
        if (enteringGrey)
            DropFromGreetings(person.Name);
    }

    private void DropFromGreetings(string name)
    {
        _unknown.Add(name);
        _hellos.Remove(name);
        _goodbyes.Remove(name);
        _greeted.Remove(name);
        _goodbyeAt.Remove(name);
        Recount();
    }

    private ObservableCollection<ForgetChip> NamesFor(string state)
    {
        if (state == ForgetPerson.Blue)
            return BlueNames;
        if (state == ForgetPerson.Grey)
            return GreyNames;
        if (state == ForgetPerson.Pink)
            return PinkNames;
        return GreenNames;
    }

    private void TouchPeaks()
    {
        if (GreenNames.Count > PeakGreen)
            PeakGreen = GreenNames.Count;
        if (BlueNames.Count > PeakBlue)
            PeakBlue = BlueNames.Count;
        if (GreyNames.Count > PeakGrey)
            PeakGrey = GreyNames.Count;
        if (PinkNames.Count > PeakPink)
            PeakPink = PinkNames.Count;
        if (_people.Count > PeakAll)
            PeakAll = _people.Count;
    }

    private void NoteArrival(string name, DateTime? at, ref bool recolored, ref bool added)
    {
        if (GetOrAdd(name, at, out var moved, out var created) == null)
            return;
        recolored |= moved;
        added |= created;
    }

    private ForgetPerson? GetOrAdd(string name, DateTime? at, out bool recolored, out bool added)
    {
        recolored = false;
        added = false;
        if (name.Length == 0 || IsMe(name) || IsBot(name))
            return null;
        if (_people.TryGetValue(name, out var found))
        {
            if (_unknown.Contains(name) && found.State != ForgetPerson.Grey)
            {
                Place(found, ForgetPerson.Grey);
                recolored = true;
            }

            TouchPeaks();
            return found;
        }

        var person = Create(name);
        added = true;
        if (_unknown.Contains(name))
        {
            Place(person, ForgetPerson.Grey);
        }
        else if (_greeted.Contains(name))
        {
            Place(person, _goodbyeAt.ContainsKey(name) ? ForgetPerson.Pink : ForgetPerson.Blue);
        }
        else
        {
            Place(person, ForgetPerson.Green);
            if (!_quiet)
                _arrivals.Add(person.Name);
        }
        TouchPeaks();
        return person;
    }

    private bool IsMe(string name)
    {
        var me = (Me ?? "").Trim();
        return me.Length > 0 && name.Equals(me, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Mentions(string me, string text, string reply)
    {
        me = (me ?? "").Trim().TrimStart('@');
        text ??= "";
        if (me.Length == 0)
            return false;
        if ((reply ?? "").Trim().TrimStart('@').Equals(me, StringComparison.OrdinalIgnoreCase))
            return true;
        if (text.Length == 0)
            return false;

        var index = 0;
        while ((index = text.IndexOf(me, index, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var before = index == 0 || !IsUserNameChar(text[index - 1]);
            var end = index + me.Length;
            var after = end >= text.Length || !IsUserNameChar(text[end]);
            if (before && after)
                return true;
            index = end;
        }

        return false;
    }

    public static List<string> ParseNicks(string text)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = part.Trim();
            if (!token.StartsWith('@'))
                continue;
            var nick = TrimEdges(token.TrimStart('@'));
            if (nick.Length == 0 || !seen.Add(nick))
                continue;
            names.Add(nick);
        }

        return names;
    }

    private static string TrimEdges(string token)
    {
        var start = 0;
        var end = token.Length - 1;
        while (start <= end && !IsUserNameChar(token[start]))
            start++;
        while (end >= start && !IsUserNameChar(token[end]))
            end--;
        return start > end ? "" : token.Substring(start, end - start + 1);
    }

    private static bool IsJoinOrPart(ChatMessage msg)
    {
        return msg.ChannelRole is "irc-join" or "irc-part";
    }

    private static bool SaidAnything(ChatMessage msg)
    {
        if (!string.IsNullOrWhiteSpace(msg.Text))
            return true;
        if (msg.Parts == null)
            return false;
        foreach (var part in msg.Parts)
        {
            if (part.Type.Equals("emote", StringComparison.OrdinalIgnoreCase)
                && (!string.IsNullOrEmpty(part.Src) || !string.IsNullOrEmpty(part.Alt)))
                return true;
            if (!string.IsNullOrWhiteSpace(part.Content))
                return true;
        }

        return false;
    }

    private static bool IsUserNameChar(char c)
    {
        return c == '_' || char.IsLetter(c) || char.IsDigit(c);
    }

    private static string JoinLimited(string prefix, IEnumerable<ForgetPerson> people, string tail, int limit)
    {
        var head = string.IsNullOrWhiteSpace(prefix) ? "Hello" : prefix.Trim();
        var line = head;
        foreach (var person in people)
        {
            var next = line + " @" + person.Name;
            var withTail = next + " " + tail;
            if (withTail.Length > limit)
                break;
            line = next;
        }

        return line + " " + tail;
    }

    public static bool IsBot(string name)
    {
        return name.Equals("StreamElements", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Kappa", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Streamlabs", StringComparison.OrdinalIgnoreCase)
            || name.Equals("SoundAlerts", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Nightbot", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Fossabot", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Moobot", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AnnouncesArrivals(ChatMessage msg)
    {
        var user = (msg.User ?? "").Trim();
        return msg.IsSystemNotice
            || msg.IsStreamElements
            || IsSavedAppNotice(msg)
            || user.Equals("System", StringComparison.OrdinalIgnoreCase)
            || user.Equals("StreamElements", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSavedAppNotice(ChatMessage msg)
    {
        var user = (msg.User ?? "").Trim();
        if (!user.Equals("BluberryJam", StringComparison.OrdinalIgnoreCase) && !user.Equals("DuoChat", StringComparison.OrdinalIgnoreCase))
            return false;
        var text = (msg.Text ?? "").TrimStart();
        return text.StartsWith("Title is now", StringComparison.Ordinal)
            || text.StartsWith("Category is now", StringComparison.Ordinal)
            || text.StartsWith("Stream is live", StringComparison.Ordinal)
            || text.StartsWith("Stream is offline", StringComparison.Ordinal)
            || text.StartsWith("Chat was cleared", StringComparison.Ordinal)
            || text.StartsWith("Chat settings", StringComparison.Ordinal);
    }

    private static IEnumerable<string> MentionedNicks(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            yield break;
        foreach (var nick in SupportNicks(text, bareWords: IsSupportLine(text)))
            yield return nick;
    }

    private static bool IsSupportLine(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("subscrib") || lower.Contains("gift") || lower.Contains("donat")
            || lower.Contains("cheer") || lower.Contains("tipped") || lower.Contains("bits")
            || lower.Contains("raid");
    }

    private static bool IsGiftSubLine(string text)
    {
        var lower = text.ToLowerInvariant();
        return lower.Contains("gift") && lower.Contains("sub");
    }

    private static string LeadNick(string text)
    {
        var lead = Regex.Match(text, @"^(?:thank you\s+)?@?([A-Za-z0-9_]{1,25})\b", RegexOptions.IgnoreCase);
        if (!lead.Success)
            return "";
        var nick = lead.Groups[1].Value;
        return AcceptMention(nick) ? nick : "";
    }

    private static IEnumerable<string> SupportNicks(string text, bool bareWords)
    {
        if (IsGiftSubLine(text))
        {
            var giver = LeadNick(text);
            if (giver.Length > 0)
                yield return giver;
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nick in ParseNicks(text))
        {
            if (AcceptMention(nick) && seen.Add(nick))
                yield return nick;
        }

        if (!bareWords)
            yield break;

        var lead = LeadNick(text);
        if (lead.Length > 0 && seen.Add(lead))
            yield return lead;

        foreach (Match match in Regex.Matches(text, @"\bto\s+@?([A-Za-z0-9_]{1,25})\b", RegexOptions.IgnoreCase))
        {
            var nick = match.Groups[1].Value;
            if (AcceptMention(nick) && seen.Add(nick))
                yield return nick;
        }
    }

    private static bool AcceptMention(string nick)
    {
        return nick.Length >= 2 && !IsBot(nick) && !NoticeWords.Contains(nick);
    }

    private static readonly HashSet<string> NoticeWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "and", "or", "to", "for", "with", "from", "has", "have", "just", "new",
        "your", "you", "our", "this", "that", "thank", "thanks", "welcome", "congratulations", "congrats",
        "subscribed", "subscriber", "subscription", "gifted", "gifting", "gift", "tipped", "tip",
        "cheered", "cheer", "bits", "raided", "raid", "donated", "donation", "prime", "tier",
        "community", "anonymous", "user", "someone", "viewers", "viewer", "months", "month",
        "watch", "streak", "stream", "channel", "chat", "is", "on", "of", "in", "at", "now",
        "slow", "followers", "emote", "subs", "only", "mode", "seconds",
        "hey", "hi", "hello", "sup", "yo", "title", "category"
    };

    private static IEnumerable<string> EventNicks(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsSupportLine(text))
            yield break;
        foreach (var nick in SupportNicks(text, bareWords: true))
            yield return nick;
    }

    private static string Join(string prefix, IReadOnlyList<string> names, string tail)
    {
        var head = string.IsNullOrWhiteSpace(prefix) ? "Hello" : prefix.Trim();
        var body = string.Join(" ", names.Select(name => "@" + name));
        return body.Length == 0 ? head + " " + tail : head + " " + body + " " + tail;
    }
}
