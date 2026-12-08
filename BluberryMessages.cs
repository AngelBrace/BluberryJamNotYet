using System.Text.Json.Serialization;

namespace BluberryJam;

public readonly struct BerryRow
{
    public string? Color { get; init; }
    public string Message { get; init; }
}

public static class BluberryMessages
{
    public const string Green = "green";
    public const string Blue = "blue";
    public const string Magenta = "magenta";
    public const string Grey = "grey";

    public static readonly string[] DefaultGreen =
    {
        "Blue @nickname blu9Hihi",
        "Blue @nickname blu9Hihi hi",
        "Blue @nickname blu9Hihi greetings",
        "Blue",
        "Magenta",
        "Grey",
        "Green"
    };

    public static readonly string[] DefaultBlue =
    {
        "Magenta @ blu9Byebye",
        "Magenta @ blu9Byebye seeya",
        "Magenta @ blu9Byebye take care",
        "Magenta @ blu9Byebye goodnight",
        "Magenta",
        "Grey",
        "Green",
        "Blue"
    };

    public static readonly string[] DefaultMagenta =
    {
        "@ wb",
        "@ welcome back",
        "Grey",
        "Green",
        "Blue",
        "Magenta"
    };

    public static readonly string[] DefaultGrey =
    {
        "Green",
        "Blue",
        "Magenta",
        "Grey"
    };

    public static readonly string[] DefaultGifts =
    {
        "@ blu9LoveMew",
        "@ W"
    };

    public static bool TryColor(string word, out string color)
    {
        color = (word ?? "").Trim().ToLowerInvariant() switch
        {
            "green" => Green,
            "blue" => Blue,
            "magenta" => Magenta,
            "grey" => Grey,
            _ => ""
        };
        return color.Length > 0;
    }

    public static BerryRow Parse(string? raw)
    {
        var line = (raw ?? "").Trim();
        if (line.Length == 0)
            return new BerryRow { Message = "" };
        var space = -1;
        for (var i = 0; i < line.Length; i++)
        {
            if (char.IsWhiteSpace(line[i]))
            {
                space = i;
                break;
            }
        }

        var first = space < 0 ? line : line[..space];
        var rest = space < 0 ? "" : line[(space + 1)..].Trim();
        if (TryColor(first, out var color))
            return new BerryRow { Color = color, Message = rest };
        return new BerryRow { Color = null, Message = line };
    }

    // @nickname and a lone @ become @Nick. @AlreadyANick stays as written.
    public static string Fill(string? message, string? nick)
    {
        var name = (nick ?? "").Trim().TrimStart('@');
        var at = "@" + name;
        var source = message ?? "";
        var built = new System.Text.StringBuilder(source.Length + at.Length);
        var i = 0;
        while (i < source.Length)
        {
            if (char.IsWhiteSpace(source[i]))
            {
                built.Append(source[i]);
                i++;
                continue;
            }

            var start = i;
            while (i < source.Length && !char.IsWhiteSpace(source[i]))
                i++;
            var token = source[start..i];
            if (token.Equals("@nickname", StringComparison.OrdinalIgnoreCase) || token == "@")
                built.Append(at);
            else
                built.Append(token);
        }

        return built.ToString().Trim();
    }

    public static string WordForState(string? state)
    {
        return state switch
        {
            "blue" => Blue,
            "pink" or "magenta" => Magenta,
            "grey" => Grey,
            _ => Green
        };
    }

    public static string BoardState(string? color)
    {
        return color switch
        {
            Blue => ForgetPerson.Blue,
            Magenta => ForgetPerson.Pink,
            Grey => ForgetPerson.Grey,
            _ => ForgetPerson.Green
        };
    }

    public static List<string> Kept(IEnumerable<string>? rows, IReadOnlyList<string> fallback)
    {
        if (rows == null)
            return fallback.ToList();
        var kept = new List<string>();
        foreach (var row in rows)
        {
            var line = (row ?? "").Trim();
            if (line.Length > 0)
                kept.Add(line);
        }

        return kept;
    }

    public static List<string> FromText(string? text)
    {
        var kept = new List<string>();
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0)
                kept.Add(line);
        }

        return kept;
    }
}

public class BluberryMessageLists
{
    [JsonPropertyName("green")]
    public List<string>? Green { get; set; }

    [JsonPropertyName("blue")]
    public List<string>? Blue { get; set; }

    [JsonPropertyName("magenta")]
    public List<string>? Magenta { get; set; }

    [JsonPropertyName("grey")]
    public List<string>? Grey { get; set; }

    public List<string> ForWord(string word)
    {
        return word switch
        {
            BluberryMessages.Blue => BluberryMessages.Kept(Blue, BluberryMessages.DefaultBlue),
            BluberryMessages.Magenta => BluberryMessages.Kept(Magenta, BluberryMessages.DefaultMagenta),
            BluberryMessages.Grey => BluberryMessages.Kept(Grey, BluberryMessages.DefaultGrey),
            _ => BluberryMessages.Kept(Green, BluberryMessages.DefaultGreen)
        };
    }
}
