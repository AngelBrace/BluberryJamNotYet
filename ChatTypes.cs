using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace BluberryJam;

public class ChatMessage : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Platform { get; set; } = "";
    public string User { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Text { get; set; } = "";
    public string Time { get; set; } = "";
    public string ReplyUser { get; set; } = "";
    public string ReplyText { get; set; } = "";
    public string ReplyParentId { get; set; } = "";
    public List<string> LiveNotes { get; } = new();

    public static string ShortReply(string user, string preview)
    {
        var name = (user ?? "").Trim().TrimStart('@');
        var words = (preview ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shown = words.Length > 2 ? words[0] + " " + words[1] + "..." : string.Join(" ", words);
        if (string.IsNullOrEmpty(name))
            return string.IsNullOrEmpty(shown) ? "Replying to" : "Replying to: " + shown;
        return string.IsNullOrEmpty(shown) ? "Replying to @" + name : "Replying to @" + name + ": " + shown;
    }

    public static string ReadWords(ChatMessage msg)
    {
        if (msg.Parts is { Count: > 0 })
        {
            return OneSpace(msg.Parts.Select(part =>
                string.Equals(part.Type, "emote", StringComparison.OrdinalIgnoreCase)
                    ? (string.IsNullOrEmpty(part.Alt) ? part.Content : part.Alt)
                    : part.Content));
        }

        return OneSpace(new[] { msg.Text });
    }

    public static string OneSpace(IEnumerable<string?> pieces)
    {
        var joined = string.Join(' ', pieces.Select(piece => (piece ?? "").Trim()).Where(piece => piece.Length > 0));
        var compact = new StringBuilder(joined.Length);
        var skipped = false;
        foreach (var ch in joined)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (skipped)
                    continue;
                compact.Append(' ');
                skipped = true;
                continue;
            }

            compact.Append(ch);
            skipped = false;
        }

        return compact.ToString().Trim();
    }
    public string SubYears { get; set; } = "";
    public string Note { get; set; } = "";
    public string Login { get; set; } = "";
    public string IrcId { get; set; } = "";
    public bool IrcMine { get; set; }
    public bool IrcMention { get; set; }
    public string BadgeTag { get; set; } = "";
    public string BadgeRoom { get; set; } = "";
    public string IrcMarks { get; set; } = "";
    public string ChannelRole { get; set; } = "";
    // A finished /timer line. The value is the chat list that shows it. A person's message leaves this empty.
    public string TimerHome { get; set; } = "";
    public string NoticeType { get; set; } = "";
    public string NoticeNick { get; set; } = "";
    public int Bits { get; set; }
    public int GiftEventTotal { get; set; }
    public string CommunityGiftId { get; set; } = "";
    private string _icon = "";
    public string Icon
    {
        get => _icon;
        set
        {
            if (_icon == value)
                return;
            _icon = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }
    public string NameColor { get; set; } = "";
    public bool IsAction { get; set; }
    public bool FromIrc { get; set; }

    public bool IsSystemNotice => string.Equals(ChannelRole, "system", StringComparison.OrdinalIgnoreCase);

    public bool IsStreamElements =>
        string.Equals(ChannelRole, "streamelements", StringComparison.OrdinalIgnoreCase)
        || (Platform.Equals("twitch", StringComparison.OrdinalIgnoreCase)
            && User.Equals("StreamElements", StringComparison.OrdinalIgnoreCase));

    public bool IsChannelButton => IsSystemNotice || IsStreamElements;
    public List<ChatBadge> Badges { get; set; } = new();
    public List<ChatPart> Parts { get; set; } = new();
    public Brush TimeBrush { get; set; } = Brushes.Gray;
    public double TimeSize { get; set; } = 12;
    private Thickness _rowGap = new(6);
    public Thickness RowGap
    {
        get => _rowGap;
        set
        {
            if (_rowGap.Equals(value))
                return;
            _rowGap = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowGap)));
        }
    }
    private readonly List<ChatPiece> _pieces = new();
    private List<ChatPiece>? _numbered;
    private int _listNumber;

    public List<ChatPiece> Pieces
    {
        get => _pieces;
        set
        {
            _pieces.Clear();
            if (value != null)
                _pieces.AddRange(value);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Pieces)));
            PublishNumbered();
        }
    }

    public IReadOnlyList<ChatPiece> NumberedPieces => _numbered ?? _pieces;
    public string ListNumberText => _listNumber > 0 ? _listNumber.ToString() : "";
    public Visibility ShowListNumber => _listNumber > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string WordCountText => _wordCount > 0 ? _wordCount + "w" : "";
    public Visibility ShowWordCount => _wordCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    private int _wordCount;
    public int WordCount
    {
        get => _wordCount;
        set
        {
            if (_wordCount == value)
                return;
            _wordCount = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WordCountText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowWordCount)));
        }
    }

    private bool _searchCheck;
    public bool SearchCheck
    {
        get => _searchCheck;
        set
        {
            if (_searchCheck == value) return;
            _searchCheck = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SearchCheck)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowSearchCheck)));
        }
    }
    public Visibility ShowSearchCheck => _searchCheck ? Visibility.Visible : Visibility.Collapsed;
    public double ListNumberSize => TimeSize > 0 ? TimeSize : 12;
    public Brush ListNumberBrush => TimeBrush ?? Brushes.Gray;

    public void SetListNumber(int number)
    {
        number = Math.Max(0, number);
        if (number == _listNumber)
            return;
        var shown = (_listNumber > 0) != (number > 0);
        _listNumber = number;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListNumberText)));
        if (shown)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowListNumber)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListNumberSize)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListNumberBrush)));
        }
    }

    private void PublishNumbered()
    {
        _numbered = new List<ChatPiece>(_pieces);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NumberedPieces)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListNumberSize)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListNumberBrush)));
    }

    public Brush Background { get; set; } = Brushes.Transparent;
    public Brush Accent { get; set; } = Brushes.Transparent;

    private string _forgetCue = "";
    public string ForgetCue
    {
        get => _forgetCue;
        set
        {
            if (_forgetCue == value)
                return;
            _forgetCue = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ForgetCue)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowEdge)));
        }
    }

    public void NotifyRowChrome()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Background)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Accent)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorder)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowEdge)));
    }

    private bool _sharedSource;
    public bool SharedSource
    {
        get => _sharedSource;
        set
        {
            if (_sharedSource == value)
                return;
            _sharedSource = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SharedSource)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowEdge)));
        }
    }

    private bool _picked;
    public bool Picked
    {
        get => _picked;
        set
        {
            if (_picked == value)
                return;
            _picked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Picked)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowEdge)));
        }
    }

    private bool _jumped;
    public bool Jumped
    {
        get => _jumped;
        set
        {
            if (_jumped == value)
                return;
            _jumped = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Jumped)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowEdge)));
        }
    }

    public bool CueDismissed { get; set; }
    public bool ReplyCue { get; set; }

    public Brush NickEdge { get; set; } = Brushes.Transparent;
    public bool NickOutline { get; set; }

    public Brush RowBorder => _sharedSource || _picked || _jumped
        ? Brushes.Orange
        : NickOutline
            ? NickEdge
            : Accent;
    public Thickness RowEdge => ChannelRole == "plain"
        ? new Thickness(0)
        : _sharedSource || _picked || _jumped || IsChannelButton || NickOutline ? new Thickness(2) : new Thickness(3, 0, 0, 0);
}

internal static class ForgetCueBrush
{
    public static readonly SolidColorBrush GreenEdge = Freeze(Color.FromRgb(51, 204, 51));
    public static readonly SolidColorBrush PinkEdge = Freeze(Color.FromRgb(255, 32, 255));
    public static readonly SolidColorBrush BlueEdge = Freeze(Color.FromRgb(51, 102, 255));
    public static readonly SolidColorBrush PinkRow = Freeze(Color.FromArgb(0x66, 255, 32, 255));
    public static readonly SolidColorBrush GreenRow = Freeze(Color.FromArgb(0x44, 51, 204, 51));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public class ChatBadge
{
    public string Src { get; set; } = "";
    public string Alt { get; set; } = "";
}

public class ChatPart
{
    public string Type { get; set; } = "text";
    public string Content { get; set; } = "";
    public string Src { get; set; } = "";
    public string Alt { get; set; } = "";
}

public static class ChatGifs
{
    public static bool Allowed(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        var host = uri.IdnHost;
        return host.Equals("giphy.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".giphy.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".jtvnw.net", StringComparison.OrdinalIgnoreCase);
    }
}

