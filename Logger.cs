using System.IO;

namespace BluberryJam;

public static class Logger
{
    public const string ShownPath = "Documents\\BluberryJam\\BluberryJam-error.log";

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Personal),
        "BluberryJam",
        "BluberryJam-error.log");

    public static void Reset()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, "");
        }
        catch { /* the log can be missing or locked */ }
    }

    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
            File.AppendAllText(FilePath, line);
        }
        catch { /* ignore logging failures */ }
    }

    public static void Log(Exception ex)
    {
        Log("EXCEPTION: " + ex);
    }
}