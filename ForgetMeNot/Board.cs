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
    public const string Gold = "gold";

    public ForgetPerson(string name)
    {
        Name = name;
    }

    public string Name { get; }
    public int Index { get; set; }
    public string Icon { get; set; } = "";
    public string State { get; set; } = Green;
    public bool ShowGold { get; set; }
    public ForgetChip? Chip { get; set; }
}

public sealed class ForgetChip : INotifyPropertyChanged
{
    private static readonly SolidColorBrush GreenFace = Freeze(Color.FromRgb(51, 204, 51));
    private static readonly SolidColorBrush GreyFace = Freeze(Color.FromRgb(140, 140, 148));
    private static readonly SolidColorBrush BlueFace = Freeze(Color.FromRgb(51, 102, 255));
    private static readonly SolidColorBrush PinkFace = Freeze(Color.FromRgb(255, 32, 255));
    private static readonly SolidColorBrush GoldFace = Freeze(Color.FromRgb(0xE6, 0xB8, 0x00));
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

    public Brush Face => Person.ShowGold ? GoldFace : Person.State switch
    {
        ForgetPerson.Blue => BlueFace,
        ForgetPerson.Grey => GreyFace,
        ForgetPerson.Pink => PinkFace,
        _ => GreenFace
    };

    public Brush Ink => Person.ShowGold || Person.State == ForgetPerson.Green ? Brushes.Black : Brushes.White;
    public Brush NumberInk => Person.ShowGold || Person.State == ForgetPerson.Green ? GreenNumber : LightNumber;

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
    public const string DefaultGoodbyeWords = "blu9Byee, blu9Byebye, BLUByes, byes, bye, goodbye, goodnight, 2020ByeGuys, airaciBye, badgecolByee, element37ByeByeNow, peepoBye, shanaDeadpoolByeByeDance, tschezBye";

    public ObservableCollection<ForgetChip> GreenNames { get; } = new();
    public ObservableCollection<ForgetChip> BlueNames { get; } = new();
    public ObservableCollection<ForgetChip> GreyNames { get; } = new();
    public ObservableCollection<ForgetChip> PinkNames { get; } = new();
    public string Icon { get; set; } = "";
    public string Me { get; set; } = "";
    public string Owner { get; private set; } = "";
    public bool OwnerInRoom => _ownerInRoom;
    public bool SawOwnerRoom { get; private set; }

    // A goodbye that @names the owner is not a PART. Callers re-read NAMES when this is set.
    public bool OwnerMentionedGoodbye { get; private set; }
    public DateTime RoomClosedAt { get; set; }
    private bool _ownerInRoom;
    private readonly HashSet<string> _ownerNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);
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
            if (IsPinnedName(name) || !_ticketIndex.TryGetValue(name, out var index))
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
            if (IsPinnedName(name) || _people.ContainsKey(name))
                continue;
            var person = new ForgetPerson(name) { Icon = Icon };
            _people[name] = person;
            Place(person, ForgetPerson.Grey);
        }

        Recount();
        TouchPeaks();
        EnsureOwnerButton();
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
        _ownerInRoom = false;
        SawOwnerRoom = false;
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
        _ownerInRoom = false;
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
            PeakGoodbyes = PeakGoodbyes,
            Owner = Owner,
            OwnerInRoom = _ownerInRoom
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

    public bool PaintState(string name, string state)
    {
        var nick = CleanNick(name);
        if (IsPinnedName(nick))
            return false;
        if (nick.Length == 0 || IsBot(nick))
            return false;
        if (state != ForgetPerson.Green && state != ForgetPerson.Blue && state != ForgetPerson.Grey && state != ForgetPerson.Pink)
            return false;
        if (!_people.TryGetValue(nick, out var person))
            person = Create(nick);
        if (person.State == state)
        {
            if (person.Chip == null)
                Place(person, state);
            return true;
        }
        ApplyManual(person, state);
        return true;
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

    public bool NotePresence(ChatMessage msg, out bool recolored, bool liveRoom = true)
    {
        recolored = false;
        OwnerMentionedGoodbye = false;
        var user = (msg.User ?? "").Trim();
        var login = (msg.Login ?? "").Trim();
        DateTime? at = LogStamp.TryRead(msg.Time, out var stamp) ? stamp : null;
        if (IsJoinOrPart(msg))
        {
            if (liveRoom && (IsOwner(user) || IsOwner(login)))
            {
                if (msg.ChannelRole == "irc-join")
                    EnterOwner(at, ref recolored);
                else
                    LeaveOwner(ref recolored);
            }

            if (recolored && !_quiet)
                Changed?.Invoke();
            return false;
        }

        if (user.Length == 0 && login.Length == 0)
            return false;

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
        else if (IsOwner(user) || IsOwner(login))
        {
            if (liveRoom && SaidAnything(msg))
                EnterOwner(at, ref recolored);
            if (IsMe(user) || IsMe(login))
                listed = NoteOwnLine(msg.Text ?? "", at ?? DateTime.Now);
        }
        else if (IsMe(user))
        {
            listed = NoteOwnLine(msg.Text ?? "", at ?? DateTime.Now);
        }
        else if (SaidAnything(msg))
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
            if (IsOwner(nick))
            {
                _hellos.Add(nick);
                _greeted.Add(nick);
                EnsureOwnerButton();
                any = true;
                continue;
            }
            _hellos.Add(nick);
            _greeted.Add(nick);
            _goodbyes.Remove(nick);
            _goodbyeAt.Remove(nick);
            Place(Person(nick), ForgetPerson.Blue);
            FollowOthers(nick);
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
        OwnerMentionedGoodbye = false;
        var any = false;
        foreach (var raw in names)
        {
            var nick = CleanNick(raw);
            if (nick.Length == 0 || IsMe(nick) || IsBot(nick) || _unknown.Contains(nick))
                continue;
            if (IsOwner(nick))
            {
                // Naming the owner in a goodbye is not a PART and does not clear gold.
                OwnerMentionedGoodbye = true;
                continue;
            }
            _goodbyes.Add(nick);
            _greeted.Add(nick);
            if (!_goodbyeAt.TryGetValue(nick, out var said) || at > said)
                _goodbyeAt[nick] = at;
            Place(Person(nick), ForgetPerson.Pink);
            FollowOthers(nick);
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

    public void SetOwn(IEnumerable<string> names)
    {
        _own.Clear();
        foreach (var name in names)
        {
            var nick = (name ?? "").Trim().TrimStart('@');
            if (nick.Length > 0)
                _own.Add(nick);
        }

        var me = (Me ?? "").Trim().TrimStart('@');
        if (me.Length > 0)
            _own.Add(me);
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

    public bool SaysHello(string? text) => HasGreetingWord(text, _helloWords);

    public bool SaysGoodbye(string? text) => HasGreetingWord(text, _goodbyeWords);

    // Same whole-word split the board uses for hellos and goodbyes. The lists are case-insensitive.
    private static bool HasGreetingWord(string? text, HashSet<string> words)
    {
        if (words.Count == 0 || string.IsNullOrEmpty(text))
            return false;
        foreach (var word in Regex.Split(text, "[^A-Za-z0-9_]+"))
        {
            if (word.Length > 0 && words.Contains(word))
                return true;
        }

        return false;
    }

    private string GreetingKind(string text)
    {
        if (SaysGoodbye(text))
            return "goodbye";
        if (SaysHello(text))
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
        if (IsPinnedName(name))
        {
            ClaimTicket1(name);
            return 1;
        }
        if (_ticketIndex.TryGetValue(name, out var existing))
        {
            if (existing == 1 && Owner.Length > 0)
            {
                _ticketIndex.Remove(name);
                _ticketOrder.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
            }
            else
                return existing;
        }
        var used = new HashSet<int>(_ticketIndex.Values);
        var index = 1;
        while (used.Contains(index) || (index == 1 && Owner.Length > 0))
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
        if (IsPinnedName(person.Name))
            return;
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
        if (IsPinnedName(person.Name))
            return;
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
        if (IsPinnedName(person.Name) || person.State == state)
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
        else if (state == ForgetPerson.Grey)
        {
            _hellos.Remove(nick);
            _goodbyes.Remove(nick);
            _greeted.Remove(nick);
            _goodbyeAt.Remove(nick);
            _unknown.Add(nick);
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
            if (nick.Length == 0 || IsMe(nick) || IsOwner(nick) || IsBot(nick) || _unknown.Contains(nick) || _greeted.Contains(nick))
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
        return JoinLimited(prefix, ExceptOwner(Waiting()), "blu9Hii", 500);
    }

    public string BuildGoodbye(string prefix)
    {
        var greeted = new List<ForgetPerson>();
        foreach (var chip in BlueNames)
            greeted.Add(chip.Person);
        return JoinLimited(prefix, ExceptOwner(greeted), "blu9Byee", 500);
    }

    // Hellos and goodbyes skip the pinned channel owner. That nick stays on the Greeted board.
    private IEnumerable<ForgetPerson> ExceptOwner(IEnumerable<ForgetPerson> people)
    {
        foreach (var person in people)
        {
            if (IsPinnedName(person.Name))
                continue;
            yield return person;
        }
    }

    private IEnumerable<ForgetPerson> Waiting()
    {
        foreach (var chip in GreenNames)
            yield return chip.Person;
    }

    private void Place(ForgetPerson person, string state)
    {
        if (IsPinnedName(person.Name))
            state = ForgetPerson.Blue;
        if (person.State == state && person.Chip != null && NamesFor(state).Contains(person.Chip))
        {
            if (IsPinnedName(person.Name))
                KeepOwnerFirst(person);
            return;
        }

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
        if (IsPinnedName(person.Name))
            NamesFor(state).Insert(0, person.Chip);
        else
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
        if (name.Length == 0 || IsMe(name) || IsOwner(name) || IsBot(name))
            return null;
        if (_people.TryGetValue(name, out var found))
        {
            if (_unknown.Contains(name) && found.State != ForgetPerson.Grey)
            {
                Place(found, ForgetPerson.Grey);
                recolored = true;
            }
            else if (found.State == ForgetPerson.Green && FollowKnown(found))
            {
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
        else if (!FollowKnown(person))
        {
            Place(person, ForgetPerson.Green);
            if (!_quiet)
                _arrivals.Add(person.Name);
        }
        TouchPeaks();
        return person;
    }

    private bool FollowKnown(ForgetPerson person)
    {
        if (_unknown.Contains(person.Name) || _greeted.Contains(person.Name))
            return false;
        var state = "";
        var primary = ChatterNotes.Primary(person.Name);
        foreach (var other in ChatterNotes.Others(person.Name))
        {
            if (!_people.TryGetValue(other, out var known))
                continue;
            if (known.State is not (ForgetPerson.Blue or ForgetPerson.Pink))
                continue;
            state = known.State;
            if (other.Equals(primary, StringComparison.OrdinalIgnoreCase))
                break;
        }

        if (state.Length == 0 || person.State == state)
            return state.Length > 0;
        Place(person, state);
        _arrivals.Remove(person.Name);
        return true;
    }

    private void FollowOthers(string nick)
    {
        if (!_people.TryGetValue(nick, out var person))
            return;
        if (person.State is not (ForgetPerson.Blue or ForgetPerson.Pink))
            return;
        foreach (var other in ChatterNotes.Others(nick))
        {
            if (_greeted.Contains(other) || _unknown.Contains(other))
                continue;
            if (!_people.TryGetValue(other, out var alias) || alias.State == ForgetPerson.Grey || alias.State == person.State)
                continue;
            Place(alias, person.State);
            _arrivals.Remove(other);
        }
    }

    public void SetOwner(string nick, IEnumerable<string>? aliases)
    {
        nick = CleanNick(nick);
        if (nick.Length > 0 && IsBot(nick))
            nick = "";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (nick.Length > 0)
        {
            names.Add(nick);
            if (aliases != null)
            {
                foreach (var alias in aliases)
                {
                    var name = CleanNick(alias);
                    if (name.Length > 0 && !IsBot(name))
                        names.Add(name);
                }
            }
        }

        if (nick.Equals(Owner, StringComparison.OrdinalIgnoreCase) && names.SetEquals(_ownerNames))
            return;

        var changed = !nick.Equals(Owner, StringComparison.OrdinalIgnoreCase);
        if (changed && Owner.Length > 0)
            RemovePinnedPerson(Owner);
        Owner = nick;
        _ownerNames.Clear();
        foreach (var name in names)
            _ownerNames.Add(name);
        if (changed)
            _ownerInRoom = false;
        if (Owner.Length == 0)
        {
            if (!_quiet)
                Changed?.Invoke();
            return;
        }

        EnsureOwnerButton();
        if (!_quiet)
            Changed?.Invoke();
    }

    public void SetOwnerInRoom(bool inRoom)
    {
        _ownerInRoom = inRoom && Owner.Length > 0;
        if (Owner.Length == 0)
            return;
        EnsureOwnerButton();
        if (!_quiet)
            Changed?.Invoke();
    }

    public bool IsOwnerName(string? name) => IsOwner(name ?? "");

    public bool IsPinned(ForgetPerson person) => IsPinnedName(person.Name);

    public string MarkOf(string? name)
    {
        var nick = CleanNick(name);
        if (!IsOwner(nick))
            return StateOf(nick);
        return _ownerInRoom ? ForgetPerson.Gold : ForgetPerson.Blue;
    }

    private void EnterOwner(DateTime? at, ref bool recolored)
    {
        if (Owner.Length == 0 || BlocksEntry(at))
            return;
        SawOwnerRoom = true;
        if (_ownerInRoom)
        {
            EnsureOwnerButton();
            return;
        }

        _ownerInRoom = true;
        EnsureOwnerButton();
        recolored = true;
    }

    private void LeaveOwner(ref bool recolored)
    {
        if (Owner.Length == 0)
            return;
        SawOwnerRoom = true;
        if (!_ownerInRoom)
        {
            EnsureOwnerButton();
            return;
        }

        _ownerInRoom = false;
        EnsureOwnerButton();
        recolored = true;
    }

    private bool BlocksEntry(DateTime? at)
    {
        if (RoomClosedAt == default || at == null)
            return false;
        return at.Value <= RoomClosedAt;
    }

    private void EnsureOwnerButton()
    {
        if (Owner.Length == 0)
            return;
        ClaimTicket1(Owner);
        if (!_people.TryGetValue(Owner, out var person))
        {
            person = new ForgetPerson(Owner) { Icon = Icon, Index = 1 };
            _people[Owner] = person;
        }

        person.Index = 1;
        person.Icon = Icon;
        person.ShowGold = _ownerInRoom;
        _unknown.Remove(Owner);
        _goodbyes.Remove(Owner);
        _goodbyeAt.Remove(Owner);
        _greeted.Add(Owner);
        _arrivals.RemoveAll(name => name.Equals(Owner, StringComparison.OrdinalIgnoreCase));
        Place(person, ForgetPerson.Blue);
        person.Chip?.Refresh();
        TouchPeaks();
    }

    private void ClaimTicket1(string name)
    {
        foreach (var pair in _ticketIndex.ToList())
        {
            if (pair.Value != 1 || pair.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            var used = new HashSet<int>(_ticketIndex.Values);
            used.Remove(1);
            var next = 2;
            while (used.Contains(next))
                next++;
            _ticketIndex[pair.Key] = next;
            if (_people.TryGetValue(pair.Key, out var other))
            {
                other.Index = next;
                other.Chip?.Refresh();
            }
        }

        _ticketOrder.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        _ticketOrder.Insert(0, name);
        _ticketIndex[name] = 1;
    }

    private void KeepOwnerFirst(ForgetPerson person)
    {
        if (person.Chip == null)
            return;
        var at = BlueNames.IndexOf(person.Chip);
        if (at == 0)
            return;
        if (at > 0)
            BlueNames.Move(at, 0);
        else
            BlueNames.Insert(0, person.Chip);
    }

    private void RemovePinnedPerson(string name)
    {
        if (_people.TryGetValue(name, out var person) && person.Chip != null)
        {
            GreenNames.Remove(person.Chip);
            BlueNames.Remove(person.Chip);
            GreyNames.Remove(person.Chip);
            PinkNames.Remove(person.Chip);
        }

        _people.Remove(name);
        _greeted.Remove(name);
        _hellos.Remove(name);
        _goodbyes.Remove(name);
        _goodbyeAt.Remove(name);
        _unknown.Remove(name);
        _arrivals.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (_ticketIndex.Remove(name))
            _ticketOrder.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsPinnedName(string name) =>
        Owner.Length > 0 && CleanNick(name).Equals(Owner, StringComparison.OrdinalIgnoreCase);

    private bool IsOwner(string name)
    {
        var nick = CleanNick(name);
        return nick.Length > 0 && _ownerNames.Contains(nick);
    }

    private bool IsMe(string name)
    {
        if (name.Length == 0)
            return false;
        if (_own.Contains(name))
            return true;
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

    private static bool AcceptMention(string nick) => LooksLikeNick(nick);

    // A nick has a letter, is not a number, and is not a notice word.
    // "do", "give", "set", "277", and "101" are words and counts, not people.
    private static bool LooksLikeNick(string nick)
    {
        if (string.IsNullOrWhiteSpace(nick) || nick.Length < 3 || nick.Length > 25)
            return false;
        if (IsBot(nick) || NoticeWords.Contains(nick))
            return false;
        var letter = false;
        foreach (var c in nick)
        {
            if (char.IsLetter(c))
                letter = true;
            else if (c != '_' && !char.IsDigit(c))
                return false;
        }
        return letter;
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
        "hey", "hi", "hello", "sup", "yo", "title", "category",
        "do", "give", "set", "get", "got", "let", "make", "take", "want", "need", "see", "say", "said",
        "going", "gonna", "like", "one", "two", "three", "all", "any", "some", "more", "most",
        "than", "then", "when", "what", "who", "how", "why", "can", "will", "would", "could", "should",
        "not", "but", "so", "if", "as", "be", "been", "was", "were", "are", "am", "it", "its",
        "my", "me", "we", "they", "them", "their", "he", "she", "his", "her",
        "out", "up", "down", "off", "over", "under", "into", "about", "after", "before", "again",
        "here", "there", "where", "which", "while", "please", "ok", "okay", "yes", "no", "yeah",
        "lol", "lmao", "omg", "wow", "gg", "wp", "ty", "thx", "im", "dont", "cant",
        "days", "day", "hours", "hour", "minutes", "minute", "points", "point", "cheers"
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
