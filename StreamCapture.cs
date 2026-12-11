using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using SkiaSharp;

namespace BluberryJam;

// Records the Twitch rendition the page is allowed to play, remuxed to a seekable MP4.
// The playback request is the same public GQL query the Android helper already makes.
// No cookies are sent and the playback token is never written to the log.
static class RecordingFolder
{
    public static string Folder => Path.Combine(
        Path.GetDirectoryName(Logger.FilePath) ?? AppPaths.Root,
        "Recordings");

    public static string NewFile(string channel)
    {
        Directory.CreateDirectory(Folder);
        var safe = Safe(channel);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture);
        var path = Path.Combine(Folder, safe + "-" + stamp + ".mp4");
        if (!File.Exists(path))
            return path;
        for (var i = 2; i < 100; i++)
        {
            path = Path.Combine(Folder, safe + "-" + stamp + "-" + i + ".mp4");
            if (!File.Exists(path))
                return path;
        }

        return Path.Combine(Folder, safe + "-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture) + ".mp4");
    }

    public static IEnumerable<FileInfo> List()
    {
        var dir = new DirectoryInfo(Folder);
        if (!dir.Exists)
            return Array.Empty<FileInfo>();
        return dir.EnumerateFiles("*.mp4")
            .Where(file => file.Length > 0)
            .OrderByDescending(file => file.LastWriteTimeUtc);
    }

    static string Safe(string channel)
    {
        var chars = channel.Trim().Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').ToArray();
        return chars.Length == 0 ? "channel" : new string(chars);
    }
}

static class ChannelRecorder
{
    public static async Task RecordAsync(
        string channel,
        string path,
        int width,
        int height,
        CancellationToken ct,
        Action<Channel<byte[]>> onPicture)
    {
        string? media = null;
        try
        {
            media = await TwitchHls.MediaUrl(channel, width, height, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (media != null)
        {
            Logger.Log("Recording the stream rendition.");
            var ffmpeg = FfmpegRemux.Find();
            if (ffmpeg != null)
            {
                if (await FfmpegRemux.Copy(ffmpeg, media, path, ct))
                    return;
                if (ct.IsCancellationRequested)
                    return;
            }

            if (await HlsRemux.Copy(media, path, width, height, ct))
                return;
            if (ct.IsCancellationRequested)
                return;
            TryDelete(path);
        }

        if (ct.IsCancellationRequested)
            return;

        Logger.Log("Recording the panel picture.");
        var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(2)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
        onPicture(frames);
        await H264Panel.Encode(frames.Reader, path, 10, ct);
    }

    public static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            /* the player may still have the file */
        }
    }
}

static class TwitchHls
{
    const string ClientId = "kimne78kx3ncx6brgo4mv6wki5h1ko";
    const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    static readonly HttpClient Http = Create();

    static HttpClient Create()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Agent);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
        return http;
    }

    public static async Task<string?> MediaUrl(string channel, int width, int height, CancellationToken ct)
    {
        var login = channel.Trim().TrimStart('#').ToLowerInvariant();
        if (login.Length == 0)
            return null;
        try
        {
            var master = await Master(login, ct);
            if (master == null)
                return null;
            var text = await GetText(master, 2_000_000, ct);
            if (string.IsNullOrEmpty(text))
                return null;
            return Pick(text, master, width, height);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    static async Task<string?> Master(string login, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["query"] = "query($login:String!){streamPlaybackAccessToken(channelName:$login,params:{platform:\"web\",playerBackend:\"mediaplayer\",playerType:\"site\"}){value signature}}",
            ["variables"] = new Dictionary<string, string> { ["login"] = login }
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://gql.twitch.tv/gql");
        request.Headers.TryAddWithoutValidation("Client-ID", ClientId);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            return null;
        var text = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(text);
        if (!doc.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("streamPlaybackAccessToken", out var token)
            || token.ValueKind != JsonValueKind.Object
            || !token.TryGetProperty("value", out var valueNode)
            || !token.TryGetProperty("signature", out var sigNode))
            return null;
        var value = valueNode.GetString();
        var sig = sigNode.GetString();
        if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(sig))
            return null;
        return "https://usher.ttvnw.net/api/channel/hls/" + Uri.EscapeDataString(login)
            + ".m3u8?allow_source=true&allow_audio_only=true&sig=" + Uri.EscapeDataString(sig)
            + "&token=" + Uri.EscapeDataString(value);
    }

    public static async Task<string?> GetText(string url, CancellationToken ct) =>
        await GetText(url, 2_000_000, ct);

    static async Task<string?> GetText(string url, int cap, CancellationToken ct)
    {
        var bytes = await GetBytes(url, cap, ct);
        return bytes == null ? null : Encoding.UTF8.GetString(bytes);
    }

    public static Task<byte[]?> GetBytes(string url, CancellationToken ct) => GetBytes(url, 30_000_000, ct);

    static async Task<byte[]?> GetBytes(string url, int cap, CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return null;
            var stream = await response.Content.ReadAsStreamAsync(ct);
            var ms = new MemoryStream();
            var buffer = new byte[81920];
            var total = 0;
            while (true)
            {
                var n = await stream.ReadAsync(buffer, ct);
                if (n == 0)
                    break;
                total += n;
                if (total > cap)
                    return null;
                ms.Write(buffer, 0, n);
            }

            return ms.ToArray();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    static string? Pick(string text, string master, int width, int height)
    {
        var variants = new List<Variant>();
        Variant? pending = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXT-X-STREAM-INF", StringComparison.Ordinal))
            {
                var codecs = Attr(line, "CODECS");
                var resolution = Attr(line, "RESOLUTION");
                var video = Attr(line, "VIDEO");
                pending = new Variant
                {
                    Codecs = codecs,
                    AudioOnly = video.Contains("audio_only", StringComparison.OrdinalIgnoreCase),
                    Bandwidth = AttrInt(line, "BANDWIDTH")
                };
                var x = resolution.IndexOf('x');
                if (x > 0
                    && int.TryParse(resolution[..x], out var w)
                    && int.TryParse(resolution[(x + 1)..], out var h))
                {
                    pending.Width = w;
                    pending.Height = h;
                }
            }
            else if (pending != null && line.Length > 0 && !line.StartsWith('#'))
            {
                pending.Url = Resolve(master, line);
                variants.Add(pending);
                pending = null;
            }
        }

        var usable = variants.Where(item =>
            !item.AudioOnly
            && item.Width > 0
            && item.Codecs.Contains("avc1", StringComparison.OrdinalIgnoreCase)
            && item.Codecs.Contains("mp4a", StringComparison.OrdinalIgnoreCase)).ToList();
        if (usable.Count == 0)
            return null;
        if (width > 0 && height > 0)
        {
            return usable
                .OrderBy(item => Math.Abs(item.Width - width) + Math.Abs(item.Height - height))
                .ThenByDescending(item => item.Bandwidth)
                .First().Url;
        }

        return usable
            .OrderByDescending(item => (long)item.Width * item.Height)
            .ThenByDescending(item => item.Bandwidth)
            .First().Url;
    }

    public static string Resolve(string playlist, string reference)
    {
        if (reference.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || reference.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return reference;
        return new Uri(new Uri(playlist), reference).AbsoluteUri;
    }

    static string Attr(string line, string name)
    {
        var key = name + "=";
        var at = line.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return "";
        at += key.Length;
        if (at < line.Length && line[at] == '"')
        {
            var end = line.IndexOf('"', at + 1);
            return end < 0 ? "" : line[(at + 1)..end];
        }

        var stop = line.IndexOf(',', at);
        return (stop < 0 ? line[at..] : line[at..stop]).Trim();
    }

    static int AttrInt(string line, string name)
    {
        var text = Attr(line, name);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    sealed class Variant
    {
        public int Width;
        public int Height;
        public int Bandwidth;
        public string Codecs = "";
        public string Url = "";
        public bool AudioOnly;
    }
}

static class HlsRemux
{
    public static async Task<bool> Copy(string mediaUrl, string path, int hintW, int hintH, CancellationToken ct)
    {
        var mux = new Mp4Mux(path, hintW, hintH);
        var demux = new TsDemux();
        var failed = false;
        demux.OnVideo = (annex, pts, dts) => mux.AddVideo(annex, pts, dts);
        demux.OnAudio = (raw, asc, rate, channels) => mux.AddAudio(raw, asc, rate, channels);
        try
        {
            long last = -1;
            var misses = 0;
            while (!ct.IsCancellationRequested)
            {
                var text = await TwitchHls.GetText(mediaUrl, ct);
                if (text == null)
                {
                    if (++misses >= 4)
                        break;
                    await Task.Delay(1000, ct);
                    continue;
                }

                misses = 0;
                if (text.Contains("#EXT-X-MAP:", StringComparison.Ordinal))
                {
                    failed = true;
                    break;
                }

                var list = Parse(text, mediaUrl);
                foreach (var seg in list.Segments)
                {
                    if (seg.Sequence <= last)
                        continue;
                    ct.ThrowIfCancellationRequested();
                    var bytes = await TwitchHls.GetBytes(seg.Url, ct);
                    if (bytes == null)
                        continue;
                    demux.Push(bytes);
                    last = seg.Sequence;
                }

                if (list.Ended)
                    break;
                var wait = Math.Clamp(list.TargetSeconds / 2.0, 0.8, 4);
                await Task.Delay(TimeSpan.FromSeconds(wait), ct);
            }
        }
        catch (OperationCanceledException)
        {
            /* finish the samples already written */
        }
        catch (InvalidDataException)
        {
            failed = true;
        }
        catch (Exception ex)
        {
            Logger.Log("Recording: " + ex.GetType().Name);
            if (mux.VideoCount == 0)
                failed = true;
        }

        var ok = false;
        if (!failed)
        {
            demux.Flush();
            ok = mux.Finish();
        }

        mux.Dispose();
        if (!ok)
            ChannelRecorder.TryDelete(path);
        return ok;
    }

    sealed class MediaList
    {
        public double TargetSeconds = 4;
        public bool Ended;
        public List<Seg> Segments = new();
    }

    sealed class Seg
    {
        public long Sequence;
        public string Url = "";
    }

    static MediaList Parse(string text, string playlistUrl)
    {
        var list = new MediaList();
        long seq = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE", StringComparison.Ordinal))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && long.TryParse(line[(colon + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                    seq = n;
                continue;
            }

            if (line.StartsWith("#EXT-X-TARGETDURATION", StringComparison.Ordinal))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && double.TryParse(line[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
                    list.TargetSeconds = seconds;
                continue;
            }

            if (line.StartsWith("#EXT-X-ENDLIST", StringComparison.Ordinal))
            {
                list.Ended = true;
                continue;
            }

            if (line.StartsWith('#'))
                continue;
            list.Segments.Add(new Seg { Sequence = seq, Url = TwitchHls.Resolve(playlistUrl, line) });
            seq++;
        }

        return list;
    }
}

sealed class TsDemux
{
    public Action<byte[], long, long>? OnVideo;
    public Action<byte[], byte[], int, int>? OnAudio;
    readonly Dictionary<int, OpenPes> _open = new();
    readonly Dictionary<int, Clock> _clock = new();
    int _pmtPid = -1;
    int _videoPid = -1;
    int _audioPid = -1;
    bool _hevc;

    sealed class OpenPes
    {
        public MemoryStream Data = new();
        public long Pts = -1;
        public long Dts = -1;
    }

    sealed class Clock
    {
        public long Last = -1;
        public long Add;
    }

    public void Push(byte[] segment)
    {
        if (segment.Length >= 8
            && segment[4] == (byte)'f' && segment[5] == (byte)'t' && segment[6] == (byte)'y' && segment[7] == (byte)'p')
            throw new InvalidDataException("fmp4");
        var i = 0;
        while (i + 188 <= segment.Length)
        {
            if (segment[i] != 0x47)
            {
                i++;
                continue;
            }

            Handle(segment.AsSpan(i, 188));
            i += 188;
        }
    }

    public void Flush()
    {
        foreach (var pair in _open)
            Emit(pair.Key, pair.Value);
        _open.Clear();
    }

    void Handle(ReadOnlySpan<byte> packet)
    {
        if ((packet[1] & 0x80) != 0)
            return;
        if (((packet[3] >> 6) & 3) != 0)
            throw new InvalidDataException("scrambled");
        int pid = ((packet[1] & 0x1F) << 8) | packet[2];
        bool start = (packet[1] & 0x40) != 0;
        int adapt = (packet[3] >> 4) & 3;
        var off = 4;
        if (adapt is 2 or 3)
        {
            if (packet.Length < 5)
                return;
            off = 5 + packet[4];
        }

        if (adapt is not (1 or 3) || off >= 188)
            return;
        var payload = packet[off..];
        if (pid == 0)
        {
            if (start)
                ParsePat(payload);
            return;
        }

        if (pid == _pmtPid)
        {
            if (start)
                ParsePmt(payload);
            return;
        }

        if (pid != _videoPid && pid != _audioPid)
            return;
        if (start)
        {
            if (_open.TryGetValue(pid, out var previous))
                Emit(pid, previous);
            var next = new OpenPes();
            next.Data.Write(payload);
            ParsePesHeader(next);
            _open[pid] = next;
        }
        else if (_open.TryGetValue(pid, out var current))
        {
            current.Data.Write(payload);
        }
    }

    void ParsePat(ReadOnlySpan<byte> payload)
    {
        if (!Section(payload, out var table, out var start, out var end))
            return;
        if (table != 0 || end < start + 8)
            return;
        var pos = start + 8;
        while (pos + 4 <= end)
        {
            int program = (payload[pos] << 8) | payload[pos + 1];
            int pid = ((payload[pos + 2] & 0x1F) << 8) | payload[pos + 3];
            pos += 4;
            if (program != 0)
                _pmtPid = pid;
        }
    }

    void ParsePmt(ReadOnlySpan<byte> payload)
    {
        if (!Section(payload, out var table, out var start, out var end))
            return;
        if (table != 2 || end < start + 12)
            return;
        int info = ((payload[start + 10] & 0x0F) << 8) | payload[start + 11];
        var pos = start + 12 + info;
        while (pos + 5 <= end)
        {
            int streamType = payload[pos];
            int pid = ((payload[pos + 1] & 0x1F) << 8) | payload[pos + 2];
            int es = ((payload[pos + 3] & 0x0F) << 8) | payload[pos + 4];
            pos += 5 + es;
            if (streamType == 0x1B)
                _videoPid = pid;
            else if (streamType == 0x24)
                _hevc = true;
            else if (streamType == 0x0F)
                _audioPid = pid;
        }

        if (_hevc && _videoPid < 0)
            throw new InvalidDataException("hevc");
    }

    static bool Section(ReadOnlySpan<byte> payload, out int table, out int start, out int end)
    {
        table = 0;
        start = 0;
        end = 0;
        if (payload.Length < 4)
            return false;
        int pointer = payload[0];
        int i = 1 + pointer;
        if (i + 3 > payload.Length)
            return false;
        table = payload[i];
        int section = ((payload[i + 1] & 0x0F) << 8) | payload[i + 2];
        int sectionEnd = i + 3 + section;
        if (sectionEnd - 4 <= i + 3 || sectionEnd > payload.Length + 4)
            return false;
        if (sectionEnd > payload.Length)
            sectionEnd = payload.Length;
        start = i;
        end = sectionEnd - 4;
        return end > start;
    }

    void ParsePesHeader(OpenPes pes)
    {
        var data = pes.Data.GetBuffer();
        var length = (int)pes.Data.Length;
        if (length < 9 || data[0] != 0 || data[1] != 0 || data[2] != 1)
            return;
        int header = data[8];
        if (9 + header > length)
            return;
        int flags = (data[7] >> 6) & 3;
        if (flags >= 2 && header >= 5)
        {
            pes.Pts = ReadPts(data, 9);
            pes.Dts = flags == 3 && header >= 10 ? ReadPts(data, 14) : pes.Pts;
        }
    }

    static long ReadPts(byte[] data, int o)
    {
        return ((long)(data[o] & 0x0E) << 29)
            | ((long)data[o + 1] << 22)
            | ((long)(data[o + 2] & 0xFE) << 14)
            | ((long)data[o + 3] << 7)
            | ((uint)data[o + 4] >> 1);
    }

    void Emit(int pid, OpenPes pes)
    {
        var raw = pes.Data.ToArray();
        if (raw.Length < 9)
            return;
        int header = raw[8];
        int body = 9 + header;
        if (body >= raw.Length)
            return;
        ParsePesHeader(pes);
        var pts = Unwrap(pid, pes.Pts);
        var dts = pes.Dts < 0 ? pts : pes.Dts + (_clock.TryGetValue(pid, out var clock) ? clock.Add : 0);
        if (dts < 0)
            dts = pts;
        if (pts < 0)
            pts = dts < 0 ? 0 : dts;
        if (dts < 0)
            dts = pts;
        var payload = raw[body..];
        if (pid == _videoPid)
            OnVideo?.Invoke(payload, pts, dts);
        else if (pid == _audioPid)
            Adts.Split(payload, (frame, asc, rate, channels) => OnAudio?.Invoke(frame, asc, rate, channels));
    }

    long Unwrap(int pid, long value)
    {
        if (value < 0)
            return -1;
        if (!_clock.TryGetValue(pid, out var clock))
        {
            clock = new Clock();
            _clock[pid] = clock;
        }

        if (clock.Last >= 0 && value < clock.Last && clock.Last - value > (1L << 32))
            clock.Add += 1L << 33;
        clock.Last = value;
        return value + clock.Add;
    }
}

static class Adts
{
    static readonly int[] Rates =
    {
        96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350
    };

    public static void Split(byte[] data, Action<byte[], byte[], int, int> onFrame)
    {
        var i = 0;
        while (i + 7 < data.Length)
        {
            if (data[i] != 0xFF || (data[i + 1] & 0xF0) != 0xF0)
            {
                i++;
                continue;
            }

            int frame = ((data[i + 3] & 0x03) << 11) | (data[i + 4] << 3) | ((data[i + 5] >> 5) & 0x07);
            if (frame < 7 || i + frame > data.Length)
                break;
            int header = (data[i + 1] & 0x01) == 1 ? 7 : 9;
            if (frame <= header)
            {
                i += frame;
                continue;
            }

            int profile = (data[i + 2] >> 6) & 0x03;
            int freq = (data[i + 2] >> 2) & 0x0F;
            int channels = ((data[i + 2] & 0x01) << 2) | ((data[i + 3] >> 6) & 0x03);
            if (freq >= Rates.Length || channels == 0)
            {
                i += frame;
                continue;
            }

            int obj = profile + 1;
            var asc = new byte[]
            {
                (byte)((obj << 3) | ((freq >> 1) & 0x07)),
                (byte)(((freq & 1) << 7) | (channels << 3))
            };
            var raw = new byte[frame - header];
            Buffer.BlockCopy(data, i + header, raw, 0, raw.Length);
            onFrame(raw, asc, Rates[freq], channels);
            i += frame;
        }
    }
}

sealed class Mp4Mux : IDisposable
{
    readonly FileStream _file;
    readonly long _mdatSizeAt;
    readonly List<Sample> _video = new();
    readonly List<Sample> _audio = new();
    readonly int _hintW;
    readonly int _hintH;
    byte[]? _sps;
    byte[]? _pps;
    byte[]? _asc;
    int _rate = 48000;
    int _channels = 2;
    bool _closed;

    public int VideoCount => _video.Count;

    public Mp4Mux(string path, int hintW, int hintH)
    {
        _hintW = hintW;
        _hintH = hintH;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
        WriteFtyp();
        Be.U32(_file, 1);
        Be.Four(_file, "mdat");
        _mdatSizeAt = _file.Position;
        Be.U64(_file, 0);
    }

    public void AddVideo(byte[] annexB, long pts, long dts)
    {
        var nals = SplitNals(annexB);
        if (nals.Count == 0)
            return;
        var sync = false;
        foreach (var nal in nals)
        {
            int kind = nal[0] & 0x1F;
            if (kind == 7 && _sps == null)
                _sps = nal;
            else if (kind == 8 && _pps == null)
                _pps = nal;
            else if (kind == 5)
                sync = true;
        }

        if (_sps == null || _pps == null)
            return;
        if (_video.Count == 0 && !sync)
        {
            if (!nals.Exists(nal =>
                {
                    int kind = nal[0] & 0x1F;
                    return kind is 1 or 5;
                }))
                return;
            sync = true;
        }
        var sample = ToAvcc(nals);
        _video.Add(new Sample(_file.Position, sample.Length, pts, dts < 0 ? pts : dts, sync));
        _file.Write(sample);
    }

    public void AddAudio(byte[] raw, byte[] asc, int rate, int channels)
    {
        if (raw.Length == 0)
            return;
        if (_asc == null)
        {
            _asc = asc;
            _rate = rate > 0 ? rate : 48000;
            _channels = channels > 0 ? channels : 2;
        }

        if (_video.Count == 0)
            return;
        _audio.Add(new Sample(_file.Position, raw.Length, 0, 0, false));
        _file.Write(raw);
    }

    public bool Finish()
    {
        if (_closed || _video.Count == 0 || _sps == null || _pps == null)
            return false;
        var dataEnd = _file.Position;
        var box = new Box();
        WriteMoov(box);
        _file.Write(box.ToArray());
        _file.Position = _mdatSizeAt;
        Be.U64(_file, (ulong)(dataEnd - (_mdatSizeAt - 8)));
        _file.Flush();
        return true;
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        try
        {
            _file.Dispose();
        }
        catch
        {
            /* already closed */
        }
    }

    void WriteFtyp()
    {
        var box = new Box();
        var at = box.Begin("ftyp");
        box.Four("isom");
        box.U32(0x200);
        box.Four("isom");
        box.Four("iso2");
        box.Four("avc1");
        box.Four("mp41");
        box.End(at);
        _file.Write(box.ToArray());
    }

    void WriteMoov(Box box)
    {
        var times = Times(_video, 90000, 3000);
        var width = _hintW;
        var height = _hintH;
        if (H264Sps.TrySize(_sps!, out var parsedW, out var parsedH))
        {
            width = parsedW;
            height = parsedH;
        }

        if (width <= 0 || height <= 0)
        {
            width = 1280;
            height = 720;
        }

        var hasAudio = _asc != null && _audio.Count > 0;
        long audioTicks = hasAudio ? _audio.Count * 1024L : 0;
        long videoPresent = times.Present;
        long audioPresent = hasAudio ? audioTicks * 1000 / _rate : 0;
        var movieDuration = Math.Max(videoPresent, audioPresent);
        var now = Mp4Time();
        var moov = box.Begin("moov");
        WriteMvhd(box, now, movieDuration, hasAudio ? 3u : 2u);
        WriteVideo(box, now, times, width, height);
        if (hasAudio)
            WriteAudio(box, now, audioTicks);
        box.End(moov);
    }

    static void WriteMvhd(Box box, ulong now, long duration, uint next)
    {
        var at = box.BeginFull("mvhd", 1, 0);
        box.U64(now);
        box.U64(now);
        box.U32(1000);
        box.U64((ulong)duration);
        box.U32(0x00010000);
        box.U16(0x0100);
        box.U16(0);
        box.U32(0);
        box.U32(0);
        Matrix(box);
        box.Zero(24);
        box.U32(next);
        box.End(at);
    }

    void WriteVideo(Box box, ulong now, TrackTimes times, int width, int height)
    {
        var trak = box.Begin("trak");
        var tkhd = box.BeginFull("tkhd", 1, 7);
        box.U64(now);
        box.U64(now);
        box.U32(1);
        box.U32(0);
        box.U64((ulong)times.Present);
        box.U32(0);
        box.U32(0);
        box.U16(0);
        box.U16(0);
        box.U16(0);
        box.U16(0);
        Matrix(box);
        box.U32((uint)width << 16);
        box.U32((uint)height << 16);
        box.End(tkhd);
        if (times.Start > 0)
            WriteElst(box, times.Present, times.Start);
        var mdia = box.Begin("mdia");
        WriteMdhd(box, now, 90000, times.Media);
        WriteHdlr(box, "vide", "VideoHandler");
        var minf = box.Begin("minf");
        var vmhd = box.BeginFull("vmhd", 0, 1);
        box.U16(0);
        box.U16(0);
        box.U16(0);
        box.U16(0);
        box.End(vmhd);
        WriteDinf(box);
        WriteStbl(box, _video, times.Durations, times.Offsets, true, () => WriteAvc1(box, width, height));
        box.End(minf);
        box.End(mdia);
        box.End(trak);
    }

    void WriteAudio(Box box, ulong now, long ticks)
    {
        var present = ticks * 1000 / _rate;
        var trak = box.Begin("trak");
        var tkhd = box.BeginFull("tkhd", 1, 7);
        box.U64(now);
        box.U64(now);
        box.U32(2);
        box.U32(0);
        box.U64((ulong)present);
        box.U32(0);
        box.U32(0);
        box.U16(0);
        box.U16(1);
        box.U16(0x0100);
        box.U16(0);
        Matrix(box);
        box.U32(0);
        box.U32(0);
        box.End(tkhd);
        var mdia = box.Begin("mdia");
        WriteMdhd(box, now, _rate, ticks);
        WriteHdlr(box, "soun", "SoundHandler");
        var minf = box.Begin("minf");
        var smhd = box.BeginFull("smhd");
        box.U16(0);
        box.U16(0);
        box.End(smhd);
        WriteDinf(box);
        var durations = new int[_audio.Count];
        for (var i = 0; i < durations.Length; i++)
            durations[i] = 1024;
        WriteStbl(box, _audio, durations, null, false, () => WriteMp4a(box));
        box.End(minf);
        box.End(mdia);
        box.End(trak);
    }

    static void WriteElst(Box box, long present, long mediaTime)
    {
        var edts = box.Begin("edts");
        var elst = box.BeginFull("elst", 1, 0);
        box.U32(1);
        box.U64((ulong)present);
        box.U64((ulong)mediaTime);
        box.U32(0x00010000);
        box.End(elst);
        box.End(edts);
    }

    static void WriteMdhd(Box box, ulong now, int scale, long duration)
    {
        var at = box.BeginFull("mdhd", 1, 0);
        box.U64(now);
        box.U64(now);
        box.U32((uint)scale);
        box.U64((ulong)duration);
        box.U16(0x55C4);
        box.U16(0);
        box.End(at);
    }

    static void WriteHdlr(Box box, string kind, string name)
    {
        var at = box.BeginFull("hdlr");
        box.U32(0);
        box.Four(kind);
        box.Zero(12);
        box.Bytes(Encoding.ASCII.GetBytes(name));
        box.U8(0);
        box.End(at);
    }

    static void WriteDinf(Box box)
    {
        var dinf = box.Begin("dinf");
        var dref = box.BeginFull("dref");
        box.U32(1);
        var url = box.BeginFull("url ", 0, 1);
        box.End(url);
        box.End(dref);
        box.End(dinf);
    }

    void WriteStbl(Box box, List<Sample> samples, int[] durations, int[]? cts, bool sync, Action entry)
    {
        var stbl = box.Begin("stbl");
        var stsd = box.BeginFull("stsd");
        box.U32(1);
        entry();
        box.End(stsd);
        WriteRuns(box, "stts", durations, durations.Length);
        if (cts != null && cts.Any(value => value != 0))
            WriteRuns(box, "ctts", cts, cts.Length);
        var stsc = box.BeginFull("stsc");
        box.U32(1);
        box.U32(1);
        box.U32(1);
        box.U32(1);
        box.End(stsc);
        var stsz = box.BeginFull("stsz");
        box.U32(0);
        box.U32((uint)samples.Count);
        foreach (var sample in samples)
            box.U32((uint)sample.Size);
        box.End(stsz);
        var big = samples.Exists(sample => sample.Offset > uint.MaxValue);
        var co = box.BeginFull(big ? "co64" : "stco");
        box.U32((uint)samples.Count);
        foreach (var sample in samples)
        {
            if (big)
                box.U64((ulong)sample.Offset);
            else
                box.U32((uint)sample.Offset);
        }

        box.End(co);
        if (sync)
        {
            var numbers = new List<int>();
            for (var i = 0; i < samples.Count; i++)
            {
                if (samples[i].Sync)
                    numbers.Add(i + 1);
            }

            if (numbers.Count == 0)
                numbers.Add(1);
            var stss = box.BeginFull("stss");
            box.U32((uint)numbers.Count);
            foreach (var number in numbers)
                box.U32((uint)number);
            box.End(stss);
        }

        box.End(stbl);
    }

    static void WriteRuns(Box box, string name, int[] values, int count)
    {
        var runs = new List<(int Count, int Value)>();
        for (var i = 0; i < count; i++)
        {
            if (runs.Count > 0 && runs[^1].Value == values[i])
                runs[^1] = (runs[^1].Count + 1, values[i]);
            else
                runs.Add((1, values[i]));
        }

        var at = box.BeginFull(name);
        box.U32((uint)runs.Count);
        foreach (var run in runs)
        {
            box.U32((uint)run.Count);
            box.U32((uint)run.Value);
        }

        box.End(at);
    }

    void WriteAvc1(Box box, int width, int height)
    {
        var at = box.Begin("avc1");
        box.Zero(6);
        box.U16(1);
        box.Zero(16);
        box.U16(width);
        box.U16(height);
        box.U32(0x00480000);
        box.U32(0x00480000);
        box.U32(0);
        box.U16(1);
        box.Zero(32);
        box.U16(0x0018);
        box.U16(0xFFFF);
        var avcC = box.Begin("avcC");
        box.U8(1);
        box.U8(_sps![1]);
        box.U8(_sps[2]);
        box.U8(_sps[3]);
        box.U8(0xFF);
        box.U8(0xE1);
        box.U16(_sps.Length);
        box.Bytes(_sps);
        box.U8(1);
        box.U16(_pps!.Length);
        box.Bytes(_pps);
        box.End(avcC);
        box.End(at);
    }

    void WriteMp4a(Box box)
    {
        var at = box.Begin("mp4a");
        box.Zero(6);
        box.U16(1);
        box.Zero(8);
        box.U16(_channels);
        box.U16(16);
        box.Zero(4);
        box.U32((uint)_rate << 16);
        var esds = box.BeginFull("esds");
        box.Bytes(Esds(_asc!, 128000));
        box.End(esds);
        box.End(at);
    }

    static byte[] Esds(byte[] asc, int bitrate)
    {
        var specific = Descriptor(0x05, asc);
        var configBody = new byte[13 + specific.Length];
        configBody[0] = 0x40;
        configBody[1] = 0x15;
        Be.PutU32(configBody, 5, (uint)bitrate);
        Be.PutU32(configBody, 9, (uint)bitrate);
        Buffer.BlockCopy(specific, 0, configBody, 13, specific.Length);
        var config = Descriptor(0x04, configBody);
        var esBody = new byte[3 + config.Length + 3];
        Buffer.BlockCopy(config, 0, esBody, 3, config.Length);
        esBody[^3] = 0x06;
        esBody[^2] = 0x01;
        esBody[^1] = 0x02;
        return Descriptor(0x03, esBody);
    }

    static byte[] Descriptor(byte tag, byte[] body)
    {
        var bytes = new byte[2 + body.Length];
        bytes[0] = tag;
        bytes[1] = (byte)body.Length;
        Buffer.BlockCopy(body, 0, bytes, 2, body.Length);
        return bytes;
    }

    static TrackTimes Times(List<Sample> samples, int scale, int fallback)
    {
        var count = samples.Count;
        var dts = new long[count];
        var cts = new int[count];
        long origin = samples[0].Dts;
        for (var i = 0; i < count; i++)
        {
            dts[i] = samples[i].Dts - origin;
            if (dts[i] < 0)
                dts[i] = 0;
        }

        var durations = new int[count];
        var media = 0L;
        for (var i = 0; i < count; i++)
        {
            long delta = i + 1 < count ? dts[i + 1] - dts[i] : fallback;
            if (delta <= 0 || delta > scale * 2)
                delta = i > 0 ? durations[i - 1] : fallback;
            if (delta <= 0)
                delta = fallback;
            durations[i] = (int)delta;
            media += delta;
        }

        var minCts = 0L;
        for (var i = 0; i < count; i++)
        {
            var value = samples[i].Pts - origin - dts[i];
            if (value < minCts)
                minCts = value;
        }

        var shift = minCts < 0 ? -minCts : 0;
        long start = long.MaxValue;
        for (var i = 0; i < count; i++)
        {
            var value = samples[i].Pts - origin - dts[i] + shift;
            if (value < 0)
                value = 0;
            if (value > int.MaxValue)
                value = int.MaxValue;
            cts[i] = (int)value;
            var shown = dts[i] + value;
            if (shown < start)
                start = shown;
        }

        if (start < 0 || start == long.MaxValue)
            start = 0;
        var presentTicks = media - start;
        if (presentTicks < 1)
            presentTicks = media;
        return new TrackTimes(durations, cts, media, start, presentTicks * 1000 / scale);
    }

    static void Matrix(Box box)
    {
        box.U32(0x00010000);
        box.U32(0);
        box.U32(0);
        box.U32(0);
        box.U32(0x00010000);
        box.U32(0);
        box.U32(0);
        box.U32(0);
        box.U32(0x40000000);
    }

    static ulong Mp4Time()
    {
        var seconds = (DateTime.UtcNow - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        return seconds < 0 ? 0 : (ulong)seconds;
    }

    static List<byte[]> SplitNals(byte[] data)
    {
        var marks = new List<int>();
        for (var i = 0; i + 2 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1)
            {
                marks.Add(i);
                i += 2;
            }
        }

        var list = new List<byte[]>();
        for (var m = 0; m < marks.Count; m++)
        {
            int from = marks[m] + 3;
            int to = m + 1 < marks.Count ? marks[m + 1] : data.Length;
            if (m + 1 < marks.Count && to > from && data[to - 1] == 0)
                to--;
            if (to <= from)
                continue;
            var nal = new byte[to - from];
            Buffer.BlockCopy(data, from, nal, 0, nal.Length);
            list.Add(nal);
        }

        return list;
    }

    static byte[] ToAvcc(List<byte[]> nals)
    {
        var size = 0;
        foreach (var nal in nals)
            size += 4 + nal.Length;
        var buffer = new byte[size];
        var o = 0;
        foreach (var nal in nals)
        {
            buffer[o] = (byte)(nal.Length >> 24);
            buffer[o + 1] = (byte)(nal.Length >> 16);
            buffer[o + 2] = (byte)(nal.Length >> 8);
            buffer[o + 3] = (byte)nal.Length;
            Buffer.BlockCopy(nal, 0, buffer, o + 4, nal.Length);
            o += 4 + nal.Length;
        }

        return buffer;
    }

    readonly record struct Sample(long Offset, int Size, long Pts, long Dts, bool Sync);

    readonly record struct TrackTimes(int[] Durations, int[] Offsets, long Media, long Start, long Present);
}

static class H264Sps
{
    public static bool TrySize(byte[] nal, out int width, out int height)
    {
        width = 0;
        height = 0;
        try
        {
            var rbsp = Rbsp(nal);
            var bits = new Bits(rbsp);
            int profile = bits.U(8);
            bits.U(8);
            bits.U(8);
            bits.Ue();
            int chroma = 1;
            if (profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
            {
                chroma = bits.Ue();
                if (chroma == 3)
                    bits.U(1);
                bits.Ue();
                bits.Ue();
                bits.U(1);
                if (bits.U(1) == 1)
                {
                    int count = chroma != 3 ? 8 : 12;
                    for (var i = 0; i < count; i++)
                    {
                        if (bits.U(1) == 1)
                            SkipScaling(bits, i < 6 ? 16 : 64);
                    }
                }
            }

            bits.Ue();
            int poc = bits.Ue();
            if (poc == 0)
                bits.Ue();
            else if (poc == 1)
            {
                bits.U(1);
                bits.Se();
                bits.Se();
                int cycles = bits.Ue();
                for (var i = 0; i < cycles; i++)
                    bits.Se();
            }

            bits.Ue();
            bits.U(1);
            int mbW = bits.Ue() + 1;
            int mbH = bits.Ue() + 1;
            int frame = bits.U(1);
            if (frame == 0)
                bits.U(1);
            bits.U(1);
            int cropL = 0, cropR = 0, cropT = 0, cropB = 0;
            if (bits.U(1) == 1)
            {
                cropL = bits.Ue();
                cropR = bits.Ue();
                cropT = bits.Ue();
                cropB = bits.Ue();
            }

            int unitX = 1;
            int unitY = 2 - frame;
            if (chroma == 1)
            {
                unitX = 2;
                unitY = 2 * (2 - frame);
            }
            else if (chroma == 2)
            {
                unitX = 2;
                unitY = 2 - frame;
            }

            width = mbW * 16 - (cropL + cropR) * unitX;
            height = mbH * 16 * (2 - frame) - (cropT + cropB) * unitY;
            return width > 0 && height > 0;
        }
        catch
        {
            return false;
        }
    }

    static void SkipScaling(Bits bits, int size)
    {
        int last = 8, next = 8;
        for (var i = 0; i < size; i++)
        {
            if (next != 0)
            {
                int delta = bits.Se();
                next = (last + delta + 256) % 256;
            }

            last = next == 0 ? last : next;
        }
    }

    static byte[] Rbsp(byte[] nal)
    {
        var body = nal.AsSpan(1);
        var list = new List<byte>(body.Length);
        for (var i = 0; i < body.Length; i++)
        {
            if (i + 2 < body.Length && body[i] == 0 && body[i + 1] == 0 && body[i + 2] == 3)
            {
                list.Add(0);
                list.Add(0);
                i += 2;
                continue;
            }

            list.Add(body[i]);
        }

        return list.ToArray();
    }

    sealed class Bits
    {
        readonly byte[] _data;
        int _bit;

        public Bits(byte[] data) => _data = data;

        public int U(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++)
            {
                int index = _bit >> 3;
                if (index >= _data.Length)
                    throw new InvalidDataException("sps");
                int shift = 7 - (_bit & 7);
                value = (value << 1) | ((_data[index] >> shift) & 1);
                _bit++;
            }

            return value;
        }

        public int Ue()
        {
            var zeros = 0;
            while (U(1) == 0)
            {
                zeros++;
                if (zeros > 31)
                    throw new InvalidDataException("sps");
            }

            return zeros == 0 ? 0 : ((1 << zeros) - 1) + U(zeros);
        }

        public int Se()
        {
            int value = Ue();
            return (value & 1) == 0 ? -(value / 2) : (value + 1) / 2;
        }
    }
}

static class FfmpegRemux
{
    static string? _path;
    static bool _looked;

    public static string? Find()
    {
        if (_looked)
            return _path;
        _looked = true;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var file = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(file))
                {
                    _path = file;
                    break;
                }
            }
            catch
            {
                /* a PATH entry can be unreadable */
            }
        }

        return _path;
    }

    public static async Task<bool> Copy(string ffmpeg, string mediaUrl, string output, CancellationToken ct)
    {
        var temp = Path.Combine(Path.GetTempPath(), "bluberry-" + Guid.NewGuid().ToString("N") + ".ts");
        try
        {
            if (!await Run(ffmpeg, temp, ct, "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
                    "-user_agent", TwitchAgent(), "-i", mediaUrl, "-c", "copy", "-f", "mpegts", temp))
            {
                if (!ct.IsCancellationRequested && new FileInfo(temp).Length < 188 * 8)
                    return false;
            }

            if (!File.Exists(temp) || new FileInfo(temp).Length < 188 * 8)
                return false;
            var ok = await Run(ffmpeg, output, CancellationToken.None, "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
                "-i", temp, "-c", "copy", "-bsf:a", "aac_adtstoasc", "-movflags", "+faststart", output);
            if (!ok)
            {
                ok = await Run(ffmpeg, output, CancellationToken.None, "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
                    "-i", temp, "-c", "copy", "-movflags", "+faststart", output);
            }

            return ok && File.Exists(output) && new FileInfo(output).Length > 2048 && HasMoov(output);
        }
        catch (Exception ex)
        {
            Logger.Log("Recording: " + ex.GetType().Name);
            return false;
        }
        finally
        {
            ChannelRecorder.TryDelete(temp);
        }
    }

    static string TwitchAgent() =>
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    static async Task<bool> Run(string ffmpeg, string watched, CancellationToken ct, params string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(info);
        if (process == null)
            return false;
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        try
        {
            process.StandardInput.Close();
        }
        catch
        {
            /* stdin can already be closed */
        }

        while (!process.HasExited && !ct.IsCancellationRequested)
            await Task.Delay(200);
        if (!process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                /* already gone */
            }

            await process.WaitForExitAsync();
        }

        if (ct.IsCancellationRequested)
            return File.Exists(watched);
        return process.ExitCode == 0;
    }

    public static bool HasMoov(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 32)
                return false;
            var head = new byte[(int)Math.Min(stream.Length, 65536)];
            stream.Read(head, 0, head.Length);
            if (Found(head, "moov"))
                return true;
            if (stream.Length <= head.Length)
                return false;
            var tailLen = (int)Math.Min(stream.Length, 2_000_000);
            var tail = new byte[tailLen];
            stream.Seek(-tailLen, SeekOrigin.End);
            stream.Read(tail, 0, tailLen);
            return Found(tail, "moov");
        }
        catch
        {
            return false;
        }
    }

    static bool Found(byte[] data, string four)
    {
        var a = Encoding.ASCII.GetBytes(four);
        for (var i = 0; i + 4 <= data.Length; i++)
        {
            if (data[i] == a[0] && data[i + 1] == a[1] && data[i + 2] == a[2] && data[i + 3] == a[3])
                return true;
        }

        return false;
    }
}

static class H264Panel
{
    public static async Task Encode(ChannelReader<byte[]> frames, string path, int fps, CancellationToken ct)
    {
        Writer? writer = null;
        long index = 0;
        try
        {
            await foreach (var png in frames.ReadAllAsync(ct))
            {
                var decoded = PanelImage.FromPng(png, writer?.Width ?? 0, writer?.Height ?? 0);
                if (decoded is not PanelImage.Frame frame)
                    continue;
                if (writer == null)
                {
                    try
                    {
                        writer = Writer.Create(path, frame.Width, frame.Height, fps);
                    }
                    catch (Exception ex)
                    {
                        Logger.Log("Panel recording: " + ex.GetType().Name);
                        int w = Math.Max(2, (Math.Min(frame.Width, 1280) & ~1));
                        int h = Math.Max(2, (frame.Height * w / Math.Max(1, frame.Width)) & ~1);
                        var smaller = PanelImage.FromPng(png, w, h);
                        if (smaller is not PanelImage.Frame fitted)
                            return;
                        writer = Writer.Create(path, fitted.Width, fitted.Height, fps);
                        frame = fitted;
                    }
                }

                writer.Write(frame.Pixels, index++);
            }
        }
        catch (OperationCanceledException)
        {
            /* finish below */
        }
        finally
        {
            writer?.Finish();
        }
    }

    sealed class Writer : IDisposable
    {
        readonly int _width;
        readonly int _height;
        readonly int _fps;
        readonly bool _nv12;
        readonly IntPtr _sink;
        readonly IntPtr _outType;
        readonly IntPtr _inType;
        readonly int _stream;
        byte[]? _scratch;
        bool _closed;

        public int Width => _width;
        public int Height => _height;

        Writer(IntPtr sink, IntPtr outType, IntPtr inType, int stream, int width, int height, int fps, bool nv12)
        {
            _sink = sink;
            _outType = outType;
            _inType = inType;
            _stream = stream;
            _width = width;
            _height = height;
            _fps = fps;
            _nv12 = nv12;
        }

        public static Writer Create(string path, int width, int height, int fps)
        {
            width &= ~1;
            height &= ~1;
            if (width < 2 || height < 2)
                throw new InvalidOperationException("size");
            try
            {
                return Open(path, width, height, fps, false);
            }
            catch
            {
                ChannelRecorder.TryDelete(path);
                return Open(path, width, height, fps, true);
            }
        }

        static Writer Open(string path, int width, int height, int fps, bool nv12)
        {
            Mf.Startup();
            Hr(Mf.CreateSink(path, out var sink));
            Hr(Mf.CreateType(out var output));
            Set(output, Mf.Major, Mf.Video);
            Set(output, Mf.Sub, Mf.H264);
            Hr(Mf.SetU32(output, Mf.Bitrate, (uint)Math.Clamp(width * height, 500_000, 8_000_000)));
            Hr(Mf.SetU64(output, Mf.FrameSize, Mf.Pack((uint)width, (uint)height)));
            Hr(Mf.SetU64(output, Mf.FrameRate, Mf.Pack((uint)fps, 1)));
            Hr(Mf.SetU64(output, Mf.Aspect, Mf.Pack(1, 1)));
            Hr(Mf.SetU32(output, Mf.Interlace, 2));
            Hr(Mf.SetU32(output, Mf.Profile, 66));
            Hr(Mf.SetU32(output, Mf.Keyframe, 1000));
            Hr(Mf.AddStream(sink, output, out var stream));
            Hr(Mf.CreateType(out var input));
            Set(input, Mf.Major, Mf.Video);
            Set(input, Mf.Sub, nv12 ? Mf.Nv12 : Mf.Rgb32);
            Hr(Mf.SetU64(input, Mf.FrameSize, Mf.Pack((uint)width, (uint)height)));
            Hr(Mf.SetU64(input, Mf.FrameRate, Mf.Pack((uint)fps, 1)));
            Hr(Mf.SetU64(input, Mf.Aspect, Mf.Pack(1, 1)));
            Hr(Mf.SetU32(input, Mf.Interlace, 2));
            Hr(Mf.SetU32(input, Mf.Stride, (uint)(nv12 ? width : width * 4)));
            Hr(Mf.SetInput(sink, stream, input));
            Hr(Mf.Begin(sink));
            return new Writer(sink, output, input, stream, width, height, fps, nv12);
        }

        public void Write(byte[] topDown, long index)
        {
            if (_closed)
                return;
            var pixels = _nv12 ? ToNv12(topDown, _width, _height) : BottomUp(topDown);
            var sample = IntPtr.Zero;
            var buffer = IntPtr.Zero;
            try
            {
                Hr(Mf.CreateBuffer(pixels.Length, out buffer));
                Hr(Mf.Lock(buffer, out var dest, out _, out _));
                Marshal.Copy(pixels, 0, dest, pixels.Length);
                Hr(Mf.Unlock(buffer));
                Hr(Mf.SetLength(buffer, pixels.Length));
                Hr(Mf.CreateSample(out sample));
                Hr(Mf.AddBuffer(sample, buffer));
                long tick = index * 10_000_000L / _fps;
                Hr(Mf.SetTime(sample, tick));
                Hr(Mf.SetDuration(sample, 10_000_000L / _fps));
                Hr(Mf.Write(sink: _sink, _stream, sample));
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                    Mf.Release(buffer);
                if (sample != IntPtr.Zero)
                    Mf.Release(sample);
            }
        }

        byte[] BottomUp(byte[] top)
        {
            int stride = _width * 4;
            _scratch ??= new byte[stride * _height];
            for (var y = 0; y < _height; y++)
                Buffer.BlockCopy(top, y * stride, _scratch, (_height - 1 - y) * stride, stride);
            return _scratch;
        }

        public void Finish()
        {
            if (_closed)
                return;
            _closed = true;
            try
            {
                Hr(Mf.Final(_sink));
            }
            catch (Exception ex)
            {
                Logger.Log("Panel recording: " + ex.GetType().Name);
            }
            finally
            {
                Mf.Release(_inType);
                Mf.Release(_outType);
                Mf.Release(_sink);
            }
        }

        public void Dispose() => Finish();

        static byte[] ToNv12(byte[] bgra, int width, int height)
        {
            var nv = new byte[width * height * 3 / 2];
            var uv = width * height;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    int p = (y * width + x) * 4;
                    int b = bgra[p];
                    int g = bgra[p + 1];
                    int r = bgra[p + 2];
                    nv[y * width + x] = (byte)Math.Clamp(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16, 0, 255);
                }
            }

            for (var y = 0; y < height; y += 2)
            {
                for (var x = 0; x < width; x += 2)
                {
                    int u = 0, v = 0, n = 0;
                    for (var dy = 0; dy < 2; dy++)
                    {
                        for (var dx = 0; dx < 2; dx++)
                        {
                            int q = ((y + dy) * width + (x + dx)) * 4;
                            int b = bgra[q];
                            int g = bgra[q + 1];
                            int r = bgra[q + 2];
                            u += ((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128;
                            v += ((112 * r - 94 * g - 18 * b + 128) >> 8) + 128;
                            n++;
                        }
                    }

                    int o = uv + (y / 2) * width + x;
                    nv[o] = (byte)Math.Clamp(u / n, 0, 255);
                    nv[o + 1] = (byte)Math.Clamp(v / n, 0, 255);
                }
            }

            return nv;
        }

        static void Set(IntPtr type, Guid key, Guid value) => Hr(Mf.SetGuid(type, key, value));

        static void Hr(int hr)
        {
            if (hr < 0)
                Marshal.ThrowExceptionForHR(hr);
        }
    }
}

static class PanelImage
{
    public static Frame? FromPng(byte[] png, int width, int height)
    {
        try
        {
            using var bitmap = SKBitmap.Decode(png);
            if (bitmap == null)
                return null;
            int w = width > 0 ? width : bitmap.Width & ~1;
            int h = height > 0 ? height : bitmap.Height & ~1;
            if (w < 2 || h < 2)
                return null;
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var scaled = bitmap.Resize(info, SKFilterQuality.Medium);
            if (scaled == null)
                return null;
            var pixels = new byte[w * h * 4];
            var src = scaled.GetPixelSpan();
            int row = scaled.RowBytes;
            if (row < w * 4 || src.Length < row * h)
                return null;
            for (var y = 0; y < h; y++)
                src.Slice(y * row, w * 4).CopyTo(pixels.AsSpan(y * w * 4, w * 4));
            return new Frame(w, h, pixels);
        }
        catch
        {
            return null;
        }
    }

    public readonly record struct Frame(int Width, int Height, byte[] Pixels);
}

static class Mf
{
    const uint Version = 0x00020070;
    static int _started;

    public static readonly Guid Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid Sub = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
    public static readonly Guid H264 = new("34363248-0000-0010-8000-00aa00389b71");
    public static readonly Guid Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");
    public static readonly Guid Nv12 = new("3231564e-0000-0010-8000-00aa00389b71");
    public static readonly Guid Bitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    public static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    public static readonly Guid Aspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    public static readonly Guid Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    public static readonly Guid Stride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    public static readonly Guid Keyframe = new("c16eb52b-73a1-476f-8d62-839d6a020652");
    public static readonly Guid DurationKey = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

    public static void Startup()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            var hr = MFStartup(Version, 0);
            if (hr < 0)
            {
                Interlocked.Exchange(ref _started, 0);
                Marshal.ThrowExceptionForHR(hr);
            }
        }
    }

    public static ulong Pack(uint high, uint low) => ((ulong)high << 32) | low;

    public static int CreateSink(string path, out IntPtr sink) =>
        MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out sink);

    public static int CreateType(out IntPtr type) => MFCreateMediaType(out type);

    public static int CreateSample(out IntPtr sample) => MFCreateSample(out sample);

    public static int CreateBuffer(int size, out IntPtr buffer) => MFCreateMemoryBuffer(size, out buffer);

    public static int SetU32(IntPtr o, Guid key, uint value) => Fn<SetU32Fn>(o, 21)(o, ref key, value);

    public static int SetU64(IntPtr o, Guid key, ulong value) => Fn<SetU64Fn>(o, 22)(o, ref key, value);

    public static int SetGuid(IntPtr o, Guid key, Guid value) => Fn<SetGuidFn>(o, 24)(o, ref key, ref value);

    public static int AddStream(IntPtr sink, IntPtr type, out int index) => Fn<AddFn>(sink, 3)(sink, type, out index);

    public static int SetInput(IntPtr sink, int index, IntPtr type) => Fn<SetInFn>(sink, 4)(sink, index, type, IntPtr.Zero);

    public static int Begin(IntPtr sink) => Fn<SelfFn>(sink, 5)(sink);

    public static int Write(IntPtr sink, int index, IntPtr sample) => Fn<WriteFn>(sink, 6)(sink, index, sample);

    public static int Final(IntPtr sink) => Fn<SelfFn>(sink, 11)(sink);

    public static int Lock(IntPtr buffer, out IntPtr data, out int max, out int current) =>
        Fn<LockFn>(buffer, 3)(buffer, out data, out max, out current);

    public static int Unlock(IntPtr buffer) => Fn<SelfFn>(buffer, 4)(buffer);

    public static int SetLength(IntPtr buffer, int length) => Fn<LenFn>(buffer, 6)(buffer, length);

    public static int SetTime(IntPtr sample, long time) => Fn<TimeFn>(sample, 36)(sample, time);

    public static int SetDuration(IntPtr sample, long time) => Fn<TimeFn>(sample, 38)(sample, time);

    public static int AddBuffer(IntPtr sample, IntPtr buffer) => Fn<AddBufFn>(sample, 42)(sample, buffer);

    public static void Release(IntPtr com)
    {
        if (com != IntPtr.Zero)
            Fn<RelFn>(com, 2)(com);
    }

    static T Fn<T>(IntPtr com, int slot) where T : Delegate
    {
        var table = Marshal.ReadIntPtr(com);
        var method = Marshal.ReadIntPtr(table, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(method);
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateMediaType(out IntPtr type);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateSample(out IntPtr sample);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    static extern int MFCreateMemoryBuffer(int maxLength, out IntPtr buffer);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attributes, out IntPtr writer);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int SetU32Fn(IntPtr self, ref Guid key, uint value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int SetU64Fn(IntPtr self, ref Guid key, ulong value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int SetGuidFn(IntPtr self, ref Guid key, ref Guid value);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int AddFn(IntPtr self, IntPtr type, out int index);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int SetInFn(IntPtr self, int index, IntPtr type, IntPtr parameters);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int SelfFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int WriteFn(IntPtr self, int index, IntPtr sample);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int LockFn(IntPtr self, out IntPtr data, out int max, out int current);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int LenFn(IntPtr self, int length);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int TimeFn(IntPtr self, long time);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int AddBufFn(IntPtr self, IntPtr buffer);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate uint RelFn(IntPtr self);
}

static class Be
{
    public static void U16(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    public static void U32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    public static void U64(Stream stream, ulong value)
    {
        U32(stream, (uint)(value >> 32));
        U32(stream, (uint)value);
    }

    public static void Four(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));

    public static void PutU32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}

sealed class Box
{
    readonly MemoryStream _stream = new();

    public long Begin(string type)
    {
        var at = _stream.Position;
        U32(0);
        Four(type);
        return at;
    }

    public long BeginFull(string type, int version = 0, int flags = 0)
    {
        var at = Begin(type);
        U32((uint)((version << 24) | flags));
        return at;
    }

    public void End(long at)
    {
        var end = _stream.Position;
        _stream.Position = at;
        U32((uint)(end - at));
        _stream.Position = end;
    }

    public void U8(byte value) => _stream.WriteByte(value);
    public void U16(int value) => Be.U16(_stream, value);
    public void U32(uint value) => Be.U32(_stream, value);
    public void U64(ulong value) => Be.U64(_stream, value);
    public void Four(string text) => Be.Four(_stream, text);
    public void Bytes(byte[] value) => _stream.Write(value);
    public void Zero(int count)
    {
        for (var i = 0; i < count; i++)
            _stream.WriteByte(0);
    }

    public byte[] ToArray() => _stream.ToArray();
}
