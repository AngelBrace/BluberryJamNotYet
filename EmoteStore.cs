using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace BluberryJam;

public static class EmoteStore
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, string> Index = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingCollection<Job> Queue = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static bool _started;

    private sealed class Job
    {
        public string Key { get; init; } = "";
        public string Name { get; init; } = "";
        public string Source { get; init; } = "";
        public string Fetch { get; init; } = "";
        public bool Notify { get; init; }
    }

    public static event Action<string>? Stored;

    public static string Folder { get; } = Path.Combine(AppPaths.Root, "Emotes");

    public static void Start()
    {
        lock (Gate)
        {
            if (_started)
                return;
            _started = true;
            Directory.CreateDirectory(Folder);
            foreach (var part in Directory.EnumerateFiles(Folder, "*.part"))
            {
                try { File.Delete(part); }
                catch (Exception ex) { Logger.Log(ex); }
            }

            foreach (var file in Directory.EnumerateFiles(Folder))
            {
                var key = KeyFromFile(file);
                if (key.Length > 0)
                    Index[key] = file;
            }
        }

        for (var worker = 1; worker <= 4; worker++)
        {
            var thread = new Thread(Pump)
            {
                IsBackground = true,
                Name = "BluberryJam emotes " + worker
            };
            thread.Start();
        }
    }

    public readonly record struct EmoteSave(int Saved, int Already, int Missed);

    public static EmoteSave Download(IReadOnlyList<(string Name, string Url)> items, Action<int, int>? progress)
    {
        var jobs = new List<Job>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var already = 0;
        foreach (var (name, url) in items)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!TryKey(url, out var key, out var fetch) || !seen.Add(key))
                continue;
            lock (Gate)
            {
                if (Index.TryGetValue(key, out var path) && File.Exists(path))
                {
                    already++;
                    continue;
                }
            }

            jobs.Add(new Job
            {
                Key = key,
                Name = string.IsNullOrWhiteSpace(name) ? "emote" : name.Trim(),
                Source = url,
                Fetch = fetch
            });
        }

        var saved = 0;
        var missed = 0;
        var done = 0;
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 6 }, job =>
        {
            var ok = false;
            try
            {
                ok = Save(job);
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }

            if (ok)
                Interlocked.Increment(ref saved);
            else
                Interlocked.Increment(ref missed);
            var finished = Interlocked.Increment(ref done);
            progress?.Invoke(finished, jobs.Count);
        });
        return new EmoteSave(saved, already, missed);
    }

    public static bool TryFile(string src, out string fileUri)
    {
        fileUri = "";
        if (!TryKey(src, out var key, out _))
            return false;
        lock (Gate)
        {
            if (!Index.TryGetValue(key, out var path) || !File.Exists(path))
                return false;
            fileUri = new Uri(path).AbsoluteUri;
            return true;
        }
    }

    public static void Ensure(string src, string name)
    {
        Start();
        if (!src.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return;
        if (!TryKey(src, out var key, out _))
            return;
        lock (Gate)
        {
            if (Index.TryGetValue(key, out var path) && File.Exists(path))
                return;
            if (!Pending.Add(key))
                return;
        }

        Queue.Add(new Job
        {
            Key = key,
            Name = string.IsNullOrWhiteSpace(name) ? "gif" : name.Trim(),
            Source = src,
            Fetch = src,
            Notify = true
        });
    }

    public static string Resolve(string src, string name)
    {
        if (string.IsNullOrWhiteSpace(src) || !src.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return src;
        if (src.Contains("fonts.gstatic.com", StringComparison.OrdinalIgnoreCase))
            return src;
        if (!TryKey(src, out var key, out var fetch))
            return src;

        lock (Gate)
        {
            if (Index.TryGetValue(key, out var path) && File.Exists(path))
                return new Uri(path).AbsoluteUri;
            if (!Pending.Add(key))
                return src;
        }

        Queue.Add(new Job
        {
            Key = key,
            Name = string.IsNullOrWhiteSpace(name) ? "emote" : name.Trim(),
            Source = src,
            Fetch = fetch
        });
        return src;
    }

    private static void Pump()
    {
        foreach (var job in Queue.GetConsumingEnumerable())
        {
            var saved = false;
            try
            {
                saved = Save(job);
            }
            catch (Exception ex)
            {
                Logger.Log(ex);
            }
            finally
            {
                lock (Gate)
                    Pending.Remove(job.Key);
            }

            if (saved && job.Notify)
                Stored?.Invoke(job.Source);
        }
    }

    private static bool Save(Job job)
    {
        lock (Gate)
        {
            if (Index.TryGetValue(job.Key, out var existing) && File.Exists(existing))
                return true;
        }

        if (!TryDownload(job.Fetch, out var bytes, out var ext) && !string.Equals(job.Fetch, job.Source, StringComparison.Ordinal))
            TryDownload(job.Source, out bytes, out ext);
        if (bytes == null || bytes.Length == 0 || bytes.Length > 8_000_000)
            return false;

        var path = Path.Combine(Folder, SafeName(job.Name) + "__" + job.Key + ext);
        var partial = path + ".part";
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(partial, bytes);
        File.Move(partial, path, overwrite: true);
        lock (Gate)
            Index[job.Key] = path;
        return true;
    }

    private static bool TryDownload(string url, out byte[]? bytes, out string ext)
    {
        bytes = null;
        ext = ".png";
        try
        {
            using var response = Http.GetAsync(url).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
                return false;
            ext = Extension(response.Content.Headers.ContentType?.MediaType, url);
            bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            return bytes.Length > 0;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return false;
        }
    }

    private static string Extension(string? mediaType, string url)
    {
        var type = mediaType ?? "";
        if (type.Contains("gif", StringComparison.OrdinalIgnoreCase)) return ".gif";
        if (type.Contains("webp", StringComparison.OrdinalIgnoreCase)) return ".webp";
        if (type.Contains("jpeg", StringComparison.OrdinalIgnoreCase) || type.Contains("jpg", StringComparison.OrdinalIgnoreCase)) return ".jpg";
        if (type.Contains("png", StringComparison.OrdinalIgnoreCase)) return ".png";
        var path = url;
        var query = path.IndexOf('?');
        if (query >= 0)
            path = path[..query];
        var dot = path.LastIndexOf('.');
        var slash = path.LastIndexOf('/');
        if (dot > slash && path.Length - dot <= 5)
            return path[dot..].ToLowerInvariant();
        return ".png";
    }

    private static string KeyFromFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var split = name.LastIndexOf("__", StringComparison.Ordinal);
        if (split < 0 || split + 2 >= name.Length)
            return "";
        return name[(split + 2)..];
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch == '_' || Array.IndexOf(invalid, ch) >= 0)
                continue;
            cleaned.Append(ch);
            if (cleaned.Length == 40)
                break;
        }

        var text = cleaned.ToString().Trim().Trim('.');
        return text.Length == 0 ? "emote" : text;
    }

    private static bool TryKey(string src, out string key, out string fetch)
    {
        key = "";
        fetch = src;
        if (TryId(src, "/emoticons/v2/", out var id))
        {
            key = "twitch-" + id;
            fetch = PreferScale(src, "2.0", "1.0", "3.0", "4.0");
            return true;
        }

        if (src.Contains("betterttv.net", StringComparison.OrdinalIgnoreCase) && TryId(src, "/emote/", out id))
        {
            key = "bttv-" + id;
            fetch = PreferScale(src, "2x", "1x", "3x");
            return true;
        }

        if (src.Contains("frankerfacez.com", StringComparison.OrdinalIgnoreCase)
            && (TryId(src, "/emote/", out id) || TryId(src, "/emoticon/", out id)))
        {
            key = "ffz-" + id;
            fetch = PreferScale(src, "2", "1", "4");
            return true;
        }

        if (src.Contains("7tv.app", StringComparison.OrdinalIgnoreCase) && TryId(src, "/emote/", out id))
        {
            key = "7tv-" + id;
            fetch = PreferScale(src, "2x.png", "1x.webp", "2x.webp", "1x.png", "3x.webp", "4x.webp");
            return true;
        }

        if (TryId(src, "/badges/v1/", out id))
        {
            key = "badge-" + id;
            fetch = PreferScale(src, "2", "1", "3", "4");
            return true;
        }

        if (src.Contains("badge", StringComparison.OrdinalIgnoreCase))
        {
            key = "badge-" + ShortHash(StripScale(src));
            fetch = src;
            return true;
        }

        key = "img-" + ShortHash(src);
        fetch = src;
        return true;
    }

    private static bool TryId(string src, string marker, out string id)
    {
        id = "";
        var index = src.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return false;
        var start = index + marker.Length;
        if (start >= src.Length)
            return false;
        var end = start;
        while (end < src.Length && src[end] != '/' && src[end] != '?' && src[end] != '#')
            end++;
        if (end == start)
            return false;
        id = src[start..end];
        return true;
    }

    private static string PreferScale(string src, string preferred, params string[] sizes)
    {
        var last = LastSegment(src);
        foreach (var size in sizes)
        {
            if (last.Equals(size, StringComparison.OrdinalIgnoreCase))
                return WithLastSegment(src, preferred);
        }

        return src;
    }

    private static string StripScale(string src)
    {
        var last = LastSegment(src);
        if (last is "1" or "2" or "3" or "4" or "1.0" or "2.0" or "3.0" or "1x" or "2x" or "3x")
            return src[..src.LastIndexOf('/')];
        return src;
    }

    private static string LastSegment(string src)
    {
        var path = src;
        var query = path.IndexOf('?');
        if (query >= 0)
            path = path[..query];
        var slash = path.LastIndexOf('/');
        return slash < 0 ? path : path[(slash + 1)..];
    }

    private static string WithLastSegment(string src, string segment)
    {
        var query = src.IndexOf('?');
        var path = query >= 0 ? src[..query] : src;
        var tail = query >= 0 ? src[query..] : "";
        var slash = path.LastIndexOf('/');
        if (slash < 0)
            return src;
        return path[..(slash + 1)] + segment + tail;
    }

    private static string ShortHash(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }
}
