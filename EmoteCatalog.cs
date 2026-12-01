using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace BluberryJam;

public sealed class ForgetTail : System.ComponentModel.INotifyPropertyChanged
{
    public ForgetTail(string source)
    {
        Source = (source ?? "").Trim();
        EmoteCatalog.TrySplitButton(Source, out var label, out var insert, out _);
        Label = label;
        Insert = insert;
        RefreshPicture();
    }

    public string Source { get; }
    public string Label { get; }
    public string Insert { get; }
    public string Tip => Insert.Equals(Label, StringComparison.Ordinal)
        ? "Left-click adds this to the edit line. Shift+right-click removes this button."
        : Insert;
    public string? Picture { get; private set; }
    public ImageSource? Face { get; private set; }
    public Visibility ShowPicture => string.IsNullOrEmpty(Picture) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ShowFace => Face == null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility ShowLabel => Face == null || !string.IsNullOrEmpty(Picture) ? Visibility.Visible : Visibility.Collapsed;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public void RefreshPicture()
    {
        var path = EmoteCatalog.FileFor(Label);
        var next = path == null ? null : new Uri(path).AbsoluteUri;
        var face = path == null ? EmoteCatalog.FaceFor(Label) : null;
        if (next == Picture && face == Face)
            return;
        Picture = next;
        Face = face;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Picture)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowPicture)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Face)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowFace)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowLabel)));
    }
}

public sealed record EmoteTile(string Group, string Category, string Name, string Token, string? Picture, ImageSource? Face = null);

public sealed record EmoteSection(string Title, IReadOnlyList<EmoteTile> Tiles);

public static class EmoteCatalog
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object FrameGate = new();
    private static readonly Dictionary<string, ImageSource> Frames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, BitmapImage> Movies = new(StringComparer.OrdinalIgnoreCase);
    public static event Action? Warmed;
    private static List<EmoteTile>? _ascii;
    private static DateTime _asciiStamp;
    private static List<EmoteTile>? _emoji;
    private static readonly Dictionary<string, ImageSource> _faces = new(StringComparer.Ordinal);
    private static BitmapSource? _sheet;

    public static void Reload()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var folder = EmoteStore.Folder;
        if (Directory.Exists(folder))
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var stem = Path.GetFileNameWithoutExtension(file);
                var split = stem.IndexOf("__", StringComparison.Ordinal);
                if (split <= 0)
                    continue;
                var name = stem[..split];
                if (!map.TryGetValue(name, out var existing) || Prefer(file, existing))
                    map[name] = file;
            }
        }

        Files.Clear();
        foreach (var pair in map)
            Files[pair.Key] = pair.Value;
    }

    public static bool TrySplitButton(string raw, out string label, out string insert, out bool phrase) =>
        SplitButton(raw, out label, out insert, out phrase);

    public static bool IsEmoteName(string name)
    {
        var key = (name ?? "").Trim();
        if (key.Length == 0)
            return false;
        if (FileFor(key) != null)
            return true;
        foreach (var tier in Tiers())
        {
            if (tier.Names.Any(item => item.Equals(key, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        if (Ascii().Any(tile => tile.Token.Equals(key, StringComparison.OrdinalIgnoreCase)))
            return true;
        return Emoji().Any(tile => tile.Token.Equals(key, StringComparison.Ordinal));
    }

    private static bool SplitButton(string raw, out string label, out string insert, out bool phrase)
    {
        label = "";
        insert = "";
        phrase = false;
        var text = (raw ?? "").Trim();
        if (text.Length == 0)
            return false;
        var space = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                space = i;
                break;
            }
        }

        if (space < 0)
        {
            label = text;
            insert = text;
            return true;
        }

        label = text[..space];
        insert = text[(space + 1)..].Trim();
        phrase = insert.Length > 0;
        if (!phrase)
            insert = label;
        return label.Length > 0;
    }

    public static string? FileFor(string name)
    {
        var key = (name ?? "").Trim();
        return key.Length > 0 && Files.TryGetValue(key, out var path) ? path : null;
    }

    public static ImageSource? Frame(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        lock (FrameGate)
        {
            if (Frames.TryGetValue(path, out var cached))
                return cached;
        }

        var still = DecodeStill(path);
        if (still == null)
            return null;
        lock (FrameGate)
        {
            if (Frames.TryGetValue(path, out var cached))
                return cached;
            Frames[path] = still;
            return still;
        }
    }

    private static string? LocalGif(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(path, UriKind.Absolute, out var uri)
            && uri.IsFile)
            path = uri.LocalPath;
        return path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    public static (ImageSource[] Frames, int[] Delays)? GifClip(string? path)
    {
        path = LocalGif(path);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return null;
        try
        {
            using var codec = SKCodec.Create(path);
            if (codec == null || codec.FrameCount <= 1 || codec.Info.Width <= 0 || codec.Info.Height <= 0)
                return null;
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(info);
            var frames = new ImageSource[codec.FrameCount];
            var delays = new int[codec.FrameCount];
            for (var i = 0; i < codec.FrameCount; i++)
            {
                var result = PaintGifFrame(codec, bitmap, info, i);
                if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                    return null;
                var stride = bitmap.RowBytes;
                var pixels = new byte[stride * info.Height];
                Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);
                var source = BitmapSource.Create(info.Width, info.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
                source.Freeze();
                frames[i] = source;
                var delay = codec.FrameInfo[i].Duration;
                delays[i] = delay < 20 ? 100 : delay;
            }

            return (frames, delays);
        }
        catch
        {
            return null;
        }
    }

    private static SKCodecResult PaintGifFrame(SKCodec codec, SKBitmap bitmap, SKImageInfo info, int index)
    {
        var required = codec.FrameInfo[index].RequiredFrame;
        if (required < 0)
            bitmap.Erase(SKColors.Transparent);
        else if (required != index - 1 && required < index)
            PaintGifFrame(codec, bitmap, info, required);
        return codec.GetPixels(info, bitmap.GetPixels(), new SKCodecOptions(index));
    }

    public static BitmapImage? Movie(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        lock (FrameGate)
        {
            if (Movies.TryGetValue(path, out var cached))
                return cached;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            lock (FrameGate)
            {
                if (Movies.TryGetValue(path, out var cached))
                    return cached;
                Movies[path] = image;
                return image;
            }
        }
        catch
        {
            return null;
        }
    }

    public static void Warm()
    {
        var thread = new Thread(() =>
        {
            WarmFiles();
            try { Warmed?.Invoke(); }
            catch { }
        })
        {
            IsBackground = true,
            Name = "BluberryJam emote pictures"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public static void WarmFiles()
    {
        try { Emoji(); }
        catch { }

        string[] files;
        try
        {
            files = Directory.GetFiles(EmoteStore.Folder);
        }
        catch
        {
            return;
        }

        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, path =>
        {
            try { Frame(path); }
            catch { }
        });
    }

    private static ImageSource? DecodeStill(string path)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
                return null;
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(info);
            var result = codec.GetPixels(info, bitmap.GetPixels());
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                return null;
            var stride = bitmap.RowBytes;
            var pixels = new byte[stride * info.Height];
            Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);
            var source = BitmapSource.Create(info.Width, info.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<EmoteTile> Channel()
    {
        return Files
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new EmoteTile("Channel", "Channel", pair.Key, pair.Key, pair.Value))
            .ToList();
    }

    public static IReadOnlyList<EmoteSection> ChannelSections()
    {
        List<(string Title, List<string> Names)> tiers;
        lock (TierGate)
            tiers = Tiers().Select(tier => (tier.Title, tier.Names.ToList())).ToList();

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sections = new List<EmoteSection>();
        foreach (var tier in tiers)
        {
            var tiles = new List<EmoteTile>();
            foreach (var name in tier.Names)
            {
                if (!Files.TryGetValue(name, out var path) || !used.Add(name))
                    continue;
                tiles.Add(new EmoteTile("Channel", tier.Title, name, name, path));
            }

            if (tiles.Count > 0)
                sections.Add(new EmoteSection(tier.Title, tiles));
        }

        var more = Files
            .Where(pair => !used.Contains(pair.Key))
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new EmoteTile("Channel", "More", pair.Key, pair.Key, pair.Value))
            .ToList();
        if (more.Count > 0)
            sections.Add(new EmoteSection("More", more));
        return sections;
    }

    public static Task<bool> RefreshTiersAsync() => Task.Run(TryRefresh);

    public static IReadOnlyList<EmoteTile> Emoji()
    {
        if (_emoji != null)
            return _emoji;
        _emoji = LoadEmoji();
        return _emoji;
    }

    public static ImageSource? FaceFor(string token)
    {
        if (token.All(ch => ch < 128))
            return null;
        _ = Emoji();
        return _faces.TryGetValue(token, out var face) ? face : null;
    }

    public static IReadOnlyList<string> EmojiCategories() =>
        Emoji().Select(tile => tile.Category).Distinct().ToList();

    public static IReadOnlyList<EmoteTile> Ascii()
    {
        var path = AsciiFile();
        var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_ascii != null && stamp == _asciiStamp)
            return _ascii;
        _asciiStamp = stamp;
        _ascii = ReadAscii(path);
        return _ascii;
    }

    public static bool AsciiNewer()
    {
        var path = AsciiFile();
        var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        return _ascii == null || stamp != _asciiStamp;
    }

    public static string AsciiFile()
    {
        var folder = Path.GetDirectoryName(ChatLog.Folder) ?? ChatLog.Folder;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "ascii_emotes.txt");
        if (File.Exists(path))
            return path;
        var bundled = Path.Combine(AppContext.BaseDirectory, "ascii_emotes.txt");
        if (!File.Exists(bundled))
            bundled = Path.Combine(AppContext.BaseDirectory, "DevHelper", "ascii_emotes.txt");
        if (File.Exists(bundled))
            File.Copy(bundled, path);
        else
            File.WriteAllText(path, "### Mine ###" + Environment.NewLine + "| wave | (づ￣ ³￣)づ |" + Environment.NewLine, new UTF8Encoding(false));
        return path;
    }

    public static IReadOnlyList<string> AsciiCategories() =>
        Ascii().Select(tile => tile.Category).Distinct().ToList();

    public static EmoteTile Describe(string token)
    {
        var file = FileFor(token);
        if (file != null)
            return new EmoteTile("Channel", "Channel", token, token, file);
        var ascii = Ascii().FirstOrDefault(tile => tile.Token == token);
        if (ascii != null)
            return ascii;
        var emoji = Emoji().FirstOrDefault(tile => tile.Token == token);
        return emoji ?? new EmoteTile("Emoji", "Emoji", token, token, null);
    }

    private static bool Prefer(string file, string existing) =>
        file.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
        && !existing.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

    private static List<EmoteTile> ReadAscii(string path)
    {
        var tiles = new List<EmoteTile>();
        if (!File.Exists(path))
            return tiles;

        var category = "ASCII";
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("###", StringComparison.Ordinal) && line.EndsWith("###", StringComparison.Ordinal))
            {
                category = line.Trim('#').Trim();
                if (category.Length == 0)
                    category = "ASCII";
                continue;
            }

            if (!line.StartsWith('|'))
                continue;
            var parts = line.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;
            var glyph = parts[1].Replace(@"\\", @"\", StringComparison.Ordinal);
            if (glyph.Length == 0)
                continue;
            tiles.Add(new EmoteTile("ASCII", category, parts[0], glyph, null));
        }

        return tiles;
    }

    private static List<EmoteTile> LoadEmoji()
    {
        var tiles = new List<EmoteTile>();
        var path = Path.Combine(AppContext.BaseDirectory, "emoji.json");
        if (!File.Exists(path))
            return tiles;

        var rows = new List<(int Order, string Category, string Name, string Token, int X, int Y)>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.TryGetProperty("obsoleted_by", out var retired)
                && retired.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(retired.GetString()))
                continue;
            if (item.TryGetProperty("has_img_google", out var google) && google.ValueKind == JsonValueKind.False)
                continue;
            if (!item.TryGetProperty("unified", out var unified) || unified.GetString() is not { Length: > 0 } code)
                continue;
            if (!item.TryGetProperty("sheet_x", out var sheetX) || !item.TryGetProperty("sheet_y", out var sheetY))
                continue;
            var token = Character(code);
            if (token.Length == 0)
                continue;
            var category = item.TryGetProperty("category", out var found) ? found.GetString() : null;
            if (string.IsNullOrWhiteSpace(category))
                category = "Emoji";
            var name = item.TryGetProperty("short_name", out var shortName) ? shortName.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
                name = token;
            var order = item.TryGetProperty("sort_order", out var sort) && sort.TryGetInt32(out var number) ? number : int.MaxValue;
            rows.Add((order, category, name.Replace('_', ' '), token, sheetX.GetInt32(), sheetY.GetInt32()));
        }

        foreach (var row in rows.OrderBy(row => row.Order))
        {
            if (_faces.ContainsKey(row.Token))
                continue;
            var face = Crop(row.X, row.Y);
            if (face != null)
                _faces[row.Token] = face;
            tiles.Add(new EmoteTile("Emoji", row.Category, row.Name, row.Token, null, face));
        }

        return tiles;
    }

    private static string Character(string unified)
    {
        var text = new StringBuilder();
        foreach (var part in unified.Split('-', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                text.Append(char.ConvertFromUtf32(code));
        }

        return text.ToString();
    }

    private static ImageSource? Crop(int sheetX, int sheetY)
    {
        var sheet = Sheet();
        if (sheet == null)
            return null;
        var rect = new Int32Rect(sheetX * 66 + 1, sheetY * 66 + 1, 64, 64);
        if (rect.X < 0 || rect.Y < 0 || rect.X + rect.Width > sheet.PixelWidth || rect.Y + rect.Height > sheet.PixelHeight)
            return null;
        var crop = new CroppedBitmap(sheet, rect);
        crop.Freeze();
        return crop;
    }

    private static BitmapSource? Sheet()
    {
        if (_sheet != null)
            return _sheet;
        var path = Path.Combine(AppContext.BaseDirectory, "sheet_google_64.png");
        if (!File.Exists(path))
            return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(path);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        _sheet = image;
        return _sheet;
    }

    private static readonly object TierGate = new();
    private static string _tierChannel = "";
    private static List<(string Title, List<string> Names)>? _tiers;

    public static void SetChannel(string? login)
    {
        login = (login ?? "").Trim().TrimStart('#');
        _tierChannel = IsChannelLogin(login) ? login : "";
    }

    private static bool IsChannelLogin(string login)
    {
        if (login.Length == 0)
            return false;
        foreach (var ch in login)
        {
            if (!char.IsLetterOrDigit(ch) && ch != '_')
                return false;
        }

        return true;
    }

    private static readonly string[] TierTitles =
    [
        "Followers",
        "Subscribers (Tier 1)",
        "Subscribers (Tier 2)",
        "Subscribers (Tier 3)"
    ];

    private static List<(string Title, List<string> Names)> Tiers()
    {
        if (_tiers == null)
            _tiers = LoadTiers();
        return _tiers;
    }

    private static List<(string Title, List<string> Names)> LoadTiers()
    {
        var tiers = TierTitles.Select(title => (title, new List<string>())).ToList();
        var path = Path.Combine(AppContext.BaseDirectory, "channel_tiers.json");
        if (!File.Exists(path))
            path = Path.Combine(AppContext.BaseDirectory, "DevHelper", "channel_tiers.json");
        if (!File.Exists(path))
            return tiers;

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var tier in tiers)
        {
            if (!doc.RootElement.TryGetProperty(tier.title, out var names) || names.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var name in names.EnumerateArray())
            {
                var token = name.GetString();
                if (!string.IsNullOrWhiteSpace(token))
                    tier.Item2.Add(token);
            }
        }

        return tiers;
    }

    private static bool TryRefresh()
    {
        var login = _tierChannel;
        if (!IsChannelLogin(login))
            return false;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            if (!ReadTwitchTiers(client, login, out var tier1, out var tier2, out var tier3, out var local))
                return false;
            var listed = ReadListedEmotes(client, login);
            var home = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var arrivals = new List<(string Name, int Home)>();
            void Note(string name, int section)
            {
                if (home.ContainsKey(name))
                    return;
                home[name] = section;
                arrivals.Add((name, section));
            }

            foreach (var name in tier1)
                Note(name, 1);
            foreach (var name in tier2)
                Note(name, 2);
            foreach (var name in tier3)
                Note(name, 3);
            foreach (var name in local)
                Note(name, 0);
            if (listed != null)
            {
                foreach (var name in listed)
                    Note(name, 0);
            }

            List<(string Title, List<string> Names)> shipped;
            lock (TierGate)
                shipped = Tiers().Select(tier => (tier.Title, tier.Names.ToList())).ToList();

            var buckets = new[] { new List<string>(), new List<string>(), new List<string>(), new List<string>() };
            var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var section = 0; section < shipped.Count && section < buckets.Length; section++)
            {
                foreach (var name in shipped[section].Names)
                {
                    var stay = home.TryGetValue(name, out var found) ? found : section;
                    if (stay == section && placed.Add(name))
                        buckets[section].Add(name);
                }
            }

            foreach (var arrival in arrivals)
            {
                if (placed.Add(arrival.Name))
                    buckets[arrival.Home].Add(arrival.Name);
            }

            var next = new List<(string Title, List<string> Names)>
            {
                ("Followers", buckets[0]),
                ("Subscribers (Tier 1)", buckets[1]),
                ("Subscribers (Tier 2)", buckets[2]),
                ("Subscribers (Tier 3)", buckets[3])
            };
            lock (TierGate)
            {
                if (SameTiers(Tiers(), next))
                    return false;
                _tiers = next;
                return true;
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return false;
        }
    }

    private static bool ReadTwitchTiers(HttpClient client, string login, out List<string> tier1, out List<string> tier2, out List<string> tier3, out List<string> local)
    {
        tier1 = [];
        tier2 = [];
        tier3 = [];
        local = [];
        var body = "{\"query\":\"query { user(login: \\\"" + login + "\\\") { subscriptionProducts { tier emotes { token } } channel { localEmoteSets { emotes { token } } } } }\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql");
        request.Headers.TryAddWithoutValidation("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko");
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = client.Send(request);
        if (!response.IsSuccessStatusCode)
        {
            Logger.Log("Emote tiers failed: " + (int)response.StatusCode);
            return false;
        }
        using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("user", out var user)
            || user.ValueKind != JsonValueKind.Object)
            return false;

        if (user.TryGetProperty("subscriptionProducts", out var products) && products.ValueKind == JsonValueKind.Array)
        {
            foreach (var product in products.EnumerateArray())
            {
                var tier = product.TryGetProperty("tier", out var found) ? found.GetString() : "";
                var list = tier switch
                {
                    "1000" => tier1,
                    "2000" => tier2,
                    "3000" => tier3,
                    _ => null
                };
                if (list == null || !product.TryGetProperty("emotes", out var emotes) || emotes.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var emote in emotes.EnumerateArray())
                {
                    if (emote.TryGetProperty("token", out var token) && token.GetString() is { Length: > 0 } name)
                        list.Add(name);
                }
            }
        }

        if (user.TryGetProperty("channel", out var channel)
            && channel.TryGetProperty("localEmoteSets", out var sets)
            && sets.ValueKind == JsonValueKind.Array)
        {
            foreach (var set in sets.EnumerateArray())
            {
                if (!set.TryGetProperty("emotes", out var emotes) || emotes.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var emote in emotes.EnumerateArray())
                {
                    if (emote.TryGetProperty("token", out var token) && token.GetString() is { Length: > 0 } name)
                        local.Add(name);
                }
            }
        }

        return tier1.Count + tier2.Count + tier3.Count > 0;
    }

    private static List<string>? ReadListedEmotes(HttpClient client, string login)
    {
        var address = "https://emotes.adamcy.pl/v1/channel/" + Uri.EscapeDataString(login) + "/emotes/twitch";
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var json = client.GetStringAsync(address).GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    return null;
                var names = new List<string>();
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.TryGetProperty("code", out var code) && code.GetString() is { Length: > 0 } name)
                        names.Add(name);
                }

                return names.Count == 0 ? null : names;
            }
            catch (OperationCanceledException)
            {
                Logger.Log("Emote list timed out for " + login);
                return null;
            }
            catch (HttpRequestException ex) when (attempt == 0 && ex.StatusCode == System.Net.HttpStatusCode.BadGateway)
            {
            }
            catch (HttpRequestException ex)
            {
                Logger.Log("Emote list failed for " + login + ": " + ex.Message);
                return null;
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
                return null;
            }
        }

        Logger.Log("Emote list failed for " + login + ": 502 (Bad Gateway).");
        return null;
    }

    private static bool SameTiers(List<(string Title, List<string> Names)> left, List<(string Title, List<string> Names)> right)
    {
        if (left.Count != right.Count)
            return false;
        for (var i = 0; i < left.Count; i++)
        {
            if (!left[i].Title.Equals(right[i].Title, StringComparison.Ordinal))
                return false;
            if (!left[i].Names.SequenceEqual(right[i].Names, StringComparer.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public static List<(string Name, string Url)> Pictures(string login)
    {
        var found = new List<(string Name, string Url)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, string? url)
        {
            name = (name ?? "").Trim();
            url = (url ?? "").Trim();
            if (name.Length == 0 || url.Length == 0)
                return;
            if (url.StartsWith("//", StringComparison.Ordinal))
                url = "https:" + url;
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || !seen.Add(url))
                return;
            found.Add((name, url));
        }

        login = (login ?? "").Trim();
        if (login.Length == 0 || login.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_'))
            return found;

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var id = ReadTwitchPictures(client, login, Add);
            if (id.Length > 0 && id.All(char.IsDigit))
            {
                ReadBttvPictures(client, id, Add);
                ReadFfzPictures(client, id, Add);
                ReadSevenPictures(client, id, Add);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }

        return found;
    }

    private static string ReadTwitchPictures(HttpClient client, string login, Action<string?, string?> add)
    {
        var body = "{\"query\":\"query { user(login: \\\"" + login + "\\\") { id subscriptionProducts { emotes { id token } } channel { localEmoteSets { emotes { id token } } } } }\"}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql");
        request.Headers.TryAddWithoutValidation("Client-ID", "kimne78kx3ncx6brgo4mv6wki5h1ko");
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = client.Send(request);
        if (!response.IsSuccessStatusCode)
            return "";
        using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("user", out var user)
            || user.ValueKind != JsonValueKind.Object)
            return "";

        void Take(JsonElement emotes)
        {
            if (emotes.ValueKind != JsonValueKind.Array)
                return;
            foreach (var emote in emotes.EnumerateArray())
            {
                var name = emote.TryGetProperty("token", out var token) ? token.GetString() : null;
                var id = emote.TryGetProperty("id", out var found) ? found.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                    continue;
                add(name, "https://static-cdn.jtvnw.net/emoticons/v2/" + id + "/default/dark/2.0");
            }
        }

        if (user.TryGetProperty("subscriptionProducts", out var products) && products.ValueKind == JsonValueKind.Array)
        {
            foreach (var product in products.EnumerateArray())
            {
                if (product.TryGetProperty("emotes", out var emotes))
                    Take(emotes);
            }
        }

        if (user.TryGetProperty("channel", out var channel)
            && channel.TryGetProperty("localEmoteSets", out var sets)
            && sets.ValueKind == JsonValueKind.Array)
        {
            foreach (var set in sets.EnumerateArray())
            {
                if (set.TryGetProperty("emotes", out var emotes))
                    Take(emotes);
            }
        }

        return user.TryGetProperty("id", out var userId) ? userId.GetString() ?? "" : "";
    }

    private static void ReadBttvPictures(HttpClient client, string id, Action<string?, string?> add)
    {
        try
        {
            using var response = client.GetAsync("https://api.betterttv.net/3/cached/users/twitch/" + id).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                return;
            using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            void Take(string property)
            {
                if (!doc.RootElement.TryGetProperty(property, out var emotes) || emotes.ValueKind != JsonValueKind.Array)
                    return;
                foreach (var emote in emotes.EnumerateArray())
                {
                    var name = emote.TryGetProperty("code", out var code) ? code.GetString() : null;
                    var emoteId = emote.TryGetProperty("id", out var found) ? found.GetString() : null;
                    if (string.IsNullOrWhiteSpace(emoteId))
                        continue;
                    add(name, "https://cdn.betterttv.net/emote/" + emoteId + "/2x");
                }
            }

            Take("channelEmotes");
            Take("sharedEmotes");
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static void ReadFfzPictures(HttpClient client, string id, Action<string?, string?> add)
    {
        try
        {
            using var response = client.GetAsync("https://api.frankerfacez.com/v1/room/id/" + id).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                return;
            using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            if (!doc.RootElement.TryGetProperty("sets", out var sets) || sets.ValueKind != JsonValueKind.Object)
                return;
            foreach (var set in sets.EnumerateObject())
            {
                if (!set.Value.TryGetProperty("emoticons", out var emotes) || emotes.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var emote in emotes.EnumerateArray())
                {
                    var name = emote.TryGetProperty("name", out var found) ? found.GetString() : null;
                    string? url = null;
                    if (emote.TryGetProperty("urls", out var urls) && urls.ValueKind == JsonValueKind.Object)
                    {
                        if (urls.TryGetProperty("2", out var two))
                            url = two.GetString();
                        else if (urls.TryGetProperty("1", out var one))
                            url = one.GetString();
                    }

                    add(name, url);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static void ReadSevenPictures(HttpClient client, string id, Action<string?, string?> add)
    {
        try
        {
            using var response = client.GetAsync("https://7tv.io/v3/users/twitch/" + id).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                return;
            using var doc = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            if (!doc.RootElement.TryGetProperty("emote_set", out var set)
                || !set.TryGetProperty("emotes", out var emotes)
                || emotes.ValueKind != JsonValueKind.Array)
                return;
            foreach (var emote in emotes.EnumerateArray())
            {
                var name = emote.TryGetProperty("name", out var found) ? found.GetString() : null;
                if (!emote.TryGetProperty("data", out var data)
                    || !data.TryGetProperty("host", out var host)
                    || !host.TryGetProperty("url", out var hostUrl))
                    continue;
                var file = SevenFile(host);
                var root = hostUrl.GetString();
                if (string.IsNullOrWhiteSpace(file) || string.IsNullOrWhiteSpace(root))
                    continue;
                add(name, root.TrimEnd('/') + "/" + file);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static string? SevenFile(JsonElement host)
    {
        if (!host.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            return null;
        string? gif = null;
        string? png = null;
        string? webp = null;
        foreach (var file in files.EnumerateArray())
        {
            var name = file.TryGetProperty("name", out var found) ? found.GetString() : null;
            if (name == null)
                continue;
            if (name.Equals("2x.gif", StringComparison.OrdinalIgnoreCase))
                gif = name;
            else if (name.Equals("2x.png", StringComparison.OrdinalIgnoreCase))
                png = name;
            else if (name.Equals("2x.webp", StringComparison.OrdinalIgnoreCase))
                webp = name;
        }

        return gif ?? png ?? webp;
    }
}
