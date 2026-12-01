using System.IO;
using System.Text.Json;

namespace BluberryJam;

public sealed class IrcNickRecord
{
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Badges { get; set; } = new();
}

public static class IrcNickStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string Folder { get; } = Path.Combine(AppPaths.Root, "IRC");

    public static List<IrcNickRecord> Load(string channel)
    {
        var path = PathFor(channel);
        if (path.Length == 0 || !File.Exists(path))
            return new();
        try
        {
            var saved = JsonSerializer.Deserialize<List<IrcNickRecord>>(File.ReadAllText(path), Json);
            return saved ?? new();
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
            return new();
        }
    }

    public static void Save(string channel, IReadOnlyList<(string Login, string Name, List<string> Badges)> people)
    {
        var path = PathFor(channel);
        if (path.Length == 0)
            return;
        try
        {
            Directory.CreateDirectory(Folder);
            var rows = people
                .Where(person => person.Login.Length > 0)
                .Select(person => new IrcNickRecord
                {
                    Login = person.Login,
                    Name = person.Name,
                    Badges = person.Badges
                })
                .ToList();
            File.WriteAllText(path, JsonSerializer.Serialize(rows, Json));
        }
        catch (Exception ex)
        {
            Logger.Log(ex);
        }
    }

    private static string PathFor(string channel)
    {
        var name = (channel ?? "").Trim().TrimStart('#').ToLowerInvariant();
        foreach (var bad in Path.GetInvalidFileNameChars())
            name = name.Replace(bad, '_');
        return name.Length == 0 ? "" : Path.Combine(Folder, name + "-nicks.json");
    }
}
