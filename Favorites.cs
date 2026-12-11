using System.ComponentModel;
using System.IO;
using System.Text.Json;

namespace BluberryJam;

public static class Favorites
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string FilePath => Path.Combine(AppPaths.Root, "favorites.json");

    public static FavoriteLists Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new FavoriteLists();
            return JsonSerializer.Deserialize<FavoriteLists>(File.ReadAllText(FilePath), JsonOptions)
                   ?? new FavoriteLists();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return new FavoriteLists();
        }
    }

    public static void Save(FavoriteLists lists)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(lists, JsonOptions));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }
}

public class FavoriteLists
{
    public List<string> Twitch { get; set; } = new();
    public List<string> YouTube { get; set; } = new();
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public string LastTwitch { get; set; } = "";
    public string LastYouTube { get; set; } = "";
    public string DefaultTwitch { get; set; } = "";
    public string DefaultYouTube { get; set; } = "";
    public string Theme { get; set; } = "Dark";
    public bool? SaveDailyLogs { get; set; }
    public bool? SaveGreyLog { get; set; }
    public int DisplayAngle { get; set; }
    public int DisplayWidth { get; set; }
    public int DisplayHeight { get; set; }
    public int PanelGapX { get; set; }
    public int PanelGapY { get; set; }
    public int? TabStep { get; set; }
    public int? MessageFont { get; set; }
    public int? MessageHeight { get; set; }
    public int Readability { get; set; } = 100;
    public List<string>? IrcIgnored { get; set; }
    public List<HighlightEntry> Highlights { get; set; } = new();
    public bool HighlightChannel { get; set; } = true;
    public bool WordBubblesInside { get; set; }
    public bool HighlightSounds { get; set; } = true;
    public int SoundVolume { get; set; } = 100;
    public bool TimerSounds { get; set; } = true;
    public bool IrcMentionSounds { get; set; } = true;
    public bool StreamTitleSounds { get; set; } = true;
    public bool Clock12Hour { get; set; }
    public bool ForgetMeNot { get; set; }
    public bool ForgetArrivalBell { get; set; } = true;
    public bool? ForgetCopyToChats { get; set; }
    public bool? ForgetEnterMode { get; set; }
    public List<string>? LinkHidden { get; set; }
    public Dictionary<string, PanelLook>? PanelLooks { get; set; }
    public BluberryMessageLists? BluberryMessages { get; set; }
    public bool? BluberryAutoSend { get; set; }
    public List<string>? GiftQuickReplies { get; set; }
    public bool? GiftAutoSend { get; set; }
    public bool GiftNoticesSingle { get; set; }
    public bool NickTint { get; set; }
    public bool TextShadow { get; set; }
    public string SupportReply { get; set; } = "@nick W";
    public string? TipReply { get; set; }
    public string ForgetMeNotMe { get; set; } = "";
    public string AlsoKnownAs { get; set; } = "";
    public bool ShowWordCount { get; set; }
    // Statistics word totals skip emote tokens. Off keeps today's counts, including emote names.
    public bool StatsSpokenWords { get; set; }
    public string ForgetHelloWords { get; set; } = "";
    public string TwitchClientId { get; set; } = "";
    public string ForgetGoodbyeWords { get; set; } = "";
    public int ForgetMeNotStart { get; set; } = 7;
    public DateTime ForgetWindowStart { get; set; }
    public string LogStart { get; set; } = "";
    public string ForgetHelloDay { get; set; } = "";
    public List<string>? ForgetHelloTwitch { get; set; }
    public List<string>? ForgetHelloYouTube { get; set; }
    public List<string>? ForgetGoodbyeTwitch { get; set; }
    public List<string>? ForgetGoodbyeYouTube { get; set; }
    public List<string>? ForgetCustomButtons { get; set; }
    public List<string>? ForgetRecent { get; set; }
    public bool DuoTwitchChat { get; set; }
    public bool DuoYouTubeChat { get; set; }
    public bool? ShowTwitch { get; set; }
    public bool? ShowYouTube { get; set; }
    public string? AllPlatform { get; set; }
    public bool? ShowIrc { get; set; }
    public bool IrcShowJoins { get; set; }
    public bool IrcShowParts { get; set; }
    public bool? IrcShowNicks { get; set; }
    public bool? IrcNickBadges { get; set; }
    public bool? IrcShowMe { get; set; }
    public bool CapsFilter { get; set; }
    public int IrcFont { get; set; }
    public int IrcEditSize { get; set; }
    public int? IrcLineSpace { get; set; }
    public bool? IrcClassicMarks { get; set; }
    public bool? IrcReadableColors { get; set; }
    public bool? IrcShowTime { get; set; }
    public bool? ShowChatGifs { get; set; }
    public bool? IrcRepliesExpanded { get; set; }
    public int? IrcReplyStyle { get; set; }
    public List<string>? IrcFaveEmotes { get; set; }
    public List<string>? IrcQuickEmotes { get; set; }
    public List<NoticeChoice>? Notices { get; set; }
    public List<BrowserBookmark>? Bookmarks { get; set; }
    public List<FloatSpot> Floats { get; set; } = new();
    // Current Messages card. Zero keeps the built-in size.
    public double CurrentMessagesWidth { get; set; }
    public double CurrentMessagesHeight { get; set; }
}

public class FloatSpot
{
    public string Tab { get; set; } = "";
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
    public bool Open { get; set; }
}

public class FavoriteItem : INotifyPropertyChanged
{
    private bool _isDefault;

    public FavoriteItem()
    {
    }

    public FavoriteItem(string name, bool isDefault)
    {
        Name = name;
        _isDefault = isDefault;
    }

    public string Name { get; set; } = "";

    public bool IsDefault
    {
        get => _isDefault;
        set
        {
            if (_isDefault == value)
                return;
            _isDefault = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDefault)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => Name;
}
