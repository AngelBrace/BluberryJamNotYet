using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BluberryJam;

public sealed class ForgetSessionData
{
    public DateTime Started { get; set; }
    public DateTime LastChat { get; set; }
    public DateTime LastTwitch { get; set; }
    public DateTime SessionEnded { get; set; }
    public DateTime SessionEndHandled { get; set; }
    public DateTime ClearedAt { get; set; }
    public string TwitchTitle { get; set; } = "";
    public ForgetSessionSide Twitch { get; set; } = new();
    public ForgetSessionSide YouTube { get; set; } = new();
}

public sealed class ForgetSessionSide
{
    public List<string> Hello { get; set; } = new();
    public List<string> Goodbye { get; set; } = new();
    public List<string> Greeted { get; set; } = new();
    public List<string> Unknown { get; set; } = new();
    public List<string> Arrivals { get; set; } = new();
    public Dictionary<string, DateTime> GoodbyeAt { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Tickets { get; set; } = new();
    public Dictionary<string, int> TicketNumbers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int PeakHellos { get; set; }
    public int PeakGoodbyes { get; set; }
    public string Owner { get; set; } = "";
    public bool OwnerInRoom { get; set; }
}

public static class ForgetSession
{
    public static readonly TimeSpan QuietGap = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string FilePath { get; } = Path.Combine(AppPaths.Root, "ForgetMeNot", "session.json");

    public static bool Exists => File.Exists(FilePath);

    public static ForgetSessionData Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return new ForgetSessionData();
            var data = JsonSerializer.Deserialize<ForgetSessionData>(File.ReadAllText(FilePath), JsonOptions)
                       ?? new ForgetSessionData();
            data.Twitch ??= new ForgetSessionSide();
            data.YouTube ??= new ForgetSessionSide();
            return data;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return new ForgetSessionData();
        }
    }

    private static readonly object Gate = new();
    private static string? _next;
    private static int _writing;

    public static void Save(ForgetSessionData data, bool wait = false)
    {
        string json;
        try
        {
            json = JsonSerializer.Serialize(data, JsonOptions);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return;
        }

        var start = false;
        lock (Gate)
        {
            _next = json;
            if (_writing == 0)
            {
                _writing = 1;
                start = true;
            }
        }

        if (start)
        {
            if (wait)
                Drain();
            else
                Task.Run(Drain);
            return;
        }

        if (!wait)
            return;

        while (true)
        {
            lock (Gate)
            {
                if (_writing == 0 && _next == null)
                    return;
            }

            Thread.Sleep(1);
        }
    }

    private static void Drain()
    {
        try
        {
            while (true)
            {
                string? json;
                lock (Gate)
                {
                    json = _next;
                    _next = null;
                    if (json == null)
                    {
                        _writing = 0;
                        return;
                    }
                }

                WriteFile(json);
            }
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            lock (Gate)
                _writing = 0;
        }
    }

    private static void WriteFile(string json)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            SafeFile.WriteAllText(FilePath, json);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }
}
