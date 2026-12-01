using System.Globalization;
using System.Text.RegularExpressions;

namespace BluberryJam;

public static class Cheer
{
    private static readonly Regex Prefix = new(@"^(?i)cheer\d+\s*", RegexOptions.Compiled);

    public static bool TryApply(string? text, string? amount, out string line)
    {
        line = text ?? "";
        var digits = (amount ?? "").Trim();
        if (digits.Length == 0 || digits.Length > 7 || !digits.All(char.IsAsciiDigit))
            return false;
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var bits) || bits < 1)
            return false;

        var body = Prefix.Replace(line, "");
        line = "Cheer" + bits.ToString(CultureInfo.InvariantCulture) + " " + body.TrimStart();
        return true;
    }
}
