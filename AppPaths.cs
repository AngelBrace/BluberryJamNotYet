using System.Diagnostics;
using System.IO;

namespace BluberryJam;

// Every saved file lives under Root or LocalRoot. The demo points both at a throwaway folder,
// so it must be chosen before any other class reads a path.
public static class AppPaths
{
    public static bool Demo { get; private set; }

    // Set by --capture: the demo saves guide pictures here, then closes.
    public static string? CaptureFolder { get; set; }

    public static string Root { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "BluberryJam");

    public static string LocalRoot { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BluberryJam");

    public static string DemoFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Demo");

    public static void UseDemo()
    {
        Demo = true;
        var folder = Path.Combine(Path.GetTempPath(), "BluberryJamDemo");
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            folder += "-" + Environment.ProcessId;
        }

        Root = Path.Combine(folder, "Documents");
        LocalRoot = Path.Combine(folder, "Local");
        var emotes = Path.Combine(Root, "Emotes");
        Directory.CreateDirectory(emotes);
        var bundled = Path.Combine(DemoFolder, "Emotes");
        if (Directory.Exists(bundled))
        {
            foreach (var file in Directory.EnumerateFiles(bundled))
                File.Copy(file, Path.Combine(emotes, Path.GetFileName(file)), overwrite: true);
        }

        Favorites.Save(new FavoriteLists
        {
            ShowTwitch = true,
            ShowYouTube = true,
            ShowIrc = false,
            DuoTwitchChat = true,
            DuoYouTubeChat = true,
            ForgetMeNot = true,
            ForgetMeNotMe = "Greenleaf_Legolas007",
            HighlightSounds = false,
            Highlights = new List<HighlightEntry>
            {
                new() { Word = "taters", Color = "Orange" },
                new() { Word = "pineapple", Color = "Yellow" },
                new() { Word = "pizza", Color = "Red" },
                new() { Word = "potatoes", Color = "Green" },
                new() { Word = "yam", Color = "Purple" },
                new() { Word = "yams", Color = "Purple" }
            }
        });
    }

    public static bool Launch(bool demo)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
            return false;
        try
        {
            Process.Start(new ProcessStartInfo(exe)
            {
                Arguments = demo ? "--demo" : "",
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory
            });
            return true;
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return false;
        }
    }
}
