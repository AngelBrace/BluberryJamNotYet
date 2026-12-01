using System.IO;

namespace BluberryJam;

public static class Logger
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        "BluberryJam-error.log");

    public static void Reset()
    {
        try
        {
            File.WriteAllText(LogPath, "");
        }
        catch { /* the log can be missing or locked */ }
    }

    public static void Log(string message)
    {
        try
        {
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
            File.AppendAllText(LogPath, line);
        }
        catch { /* ignore logging failures */ }
    }

    public static void Log(Exception ex)
    {
        Log("EXCEPTION: " + ex);
    }
}