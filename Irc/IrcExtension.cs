using System.IO;

namespace BluberryJam;

public static class IrcExtension
{
    public static bool Installed { get; } = File.Exists(Path.Combine(
        AppContext.BaseDirectory,
        "Extensions",
        "Irc",
        "irc.json"));
}
