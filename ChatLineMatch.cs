using System.Text;

namespace BluberryJam;

internal static class ChatLineMatch
{
    public static bool Same(ChatMessage a, ChatMessage b)
    {
        if (!string.Equals((a.User ?? "").Trim(), (b.User ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Close(a.Time, b.Time))
            return false;
        return SameBody(a.Text, b.Text);
    }

    public static bool Close(string? left, string? right)
    {
        var hasLeft = LogStamp.TryRead(left ?? "", out var atLeft);
        var hasRight = LogStamp.TryRead(right ?? "", out var atRight);
        if (!hasLeft || !hasRight)
            return false;
        return Math.Abs((atLeft - atRight).TotalSeconds) <= 4;
    }

    public static bool SameBody(string? left, string? right)
    {
        return string.Equals(SameText(left), SameText(right), StringComparison.Ordinal);
    }

    public static bool Echo(string? user, string? time, string? text, string? otherUser, string? otherTime, string? otherText)
    {
        if (!string.Equals((user ?? "").Trim(), (otherUser ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Close(time, otherTime))
            return false;
        return SameSpoken(text, otherText);
    }

    public static bool Echoes(ChatMessage left, ChatMessage right)
    {
        return Echo(left.User, left.Time, left.Text, right.User, right.Time, right.Text);
    }

    public static bool SameSpoken(string? left, string? right)
    {
        return string.Equals(CollapseRepeats(SameText(left)), CollapseRepeats(SameText(right)), StringComparison.Ordinal);
    }

    public static bool Richer(string? marks, string? text, string? otherMarks, string? otherText)
    {
        var words = WordCount(text);
        var otherWords = WordCount(otherText);
        if (words != otherWords)
            return words > otherWords;
        var badges = (marks ?? "").Length;
        var otherBadges = (otherMarks ?? "").Length;
        if (badges != otherBadges)
            return badges > otherBadges;
        return (text ?? "").Length > (otherText ?? "").Length;
    }

    public static string CollapseRepeats(string? text)
    {
        var body = (text ?? "").Trim();
        if (body.Length == 0)
            return "";
        var built = new StringBuilder(body.Length);
        var previous = "";
        var start = 0;
        for (var i = 0; i <= body.Length; i++)
        {
            if (i < body.Length && body[i] != ' ')
                continue;
            if (i > start)
            {
                var word = body[start..i];
                if (!word.Equals(previous, StringComparison.Ordinal))
                {
                    if (built.Length > 0)
                        built.Append(' ');
                    built.Append(word);
                    previous = word;
                }
            }

            start = i + 1;
        }

        return built.ToString();
    }

    private static int WordCount(string? text)
    {
        var body = Fold(text);
        if (body.Length == 0)
            return 0;
        var count = 1;
        foreach (var c in body)
        {
            if (c == ' ')
                count++;
        }

        return count;
    }

    public static string Prefer(string? current, string? incoming)
    {
        var kept = (current ?? "").Trim();
        var next = (incoming ?? "").Trim();
        if (kept.Length == 0)
            return next;
        if (next.Length == 0 || kept.Equals(next, StringComparison.Ordinal))
            return kept;
        if (!SameBody(kept, next))
            return SameSpoken(kept, next) && Richer("", next, "", kept) ? next : kept;
        var foldKept = Fold(kept);
        var foldNext = Fold(next);
        if (foldKept.Equals(foldNext, StringComparison.Ordinal))
        {
            if (kept.Equals(foldKept, StringComparison.Ordinal))
                return kept;
            if (next.Equals(foldNext, StringComparison.Ordinal))
                return next;
            return kept.Length <= next.Length ? kept : next;
        }

        return next.Length > kept.Length ? next : kept;
    }

    public static string SameText(string? text)
    {
        return StripLead(Fold(text));
    }

    public static string Fold(string? text)
    {
        var body = (text ?? "").Trim();
        if (body.Length == 0)
            return "";
        var built = new StringBuilder(body.Length);
        var space = false;
        foreach (var c in body)
        {
            if (char.IsWhiteSpace(c))
            {
                space = built.Length > 0;
                continue;
            }

            if (space && c is not (',' or '.' or ':' or ';' or '!' or '?'))
                built.Append(' ');
            space = false;
            built.Append(c);
        }

        return built.ToString();
    }

    public static string StripLead(string? text)
    {
        var body = (text ?? "").Trim();
        var nick = LeadNick(body);
        if (nick.Length == 0)
            return body;
        return body[(1 + nick.Length)..].TrimStart();
    }

    public static string LeadNick(string? text)
    {
        var body = (text ?? "").Trim();
        if (body.Length < 2 || body[0] != '@')
            return "";
        var end = 1;
        while (end < body.Length && IsNick(body[end]))
            end++;
        if (end == 1)
            return "";
        if (end < body.Length && !char.IsWhiteSpace(body[end]))
            return "";
        return body[1..end];
    }

    public static string LooseKey(string? user, string? time, string? text)
    {
        return Key(user, time, text, 0);
    }

    public static IEnumerable<string> LooseKeys(string? user, string? time, string? text)
    {
        yield return Key(user, time, text, 0);
        var spoken = SameText(text);
        var collapsed = CollapseRepeats(spoken);
        var repeat = !collapsed.Equals(spoken, StringComparison.Ordinal);
        if (!LogStamp.TryRead(time ?? "", out _))
        {
            if (repeat)
                yield return Key(user, time, collapsed, 0);
            yield break;
        }

        yield return Key(user, time, text, -1);
        yield return Key(user, time, text, 1);
        if (!repeat)
            yield break;
        yield return Key(user, time, collapsed, 0);
        yield return Key(user, time, collapsed, -1);
        yield return Key(user, time, collapsed, 1);
    }

    private static string Key(string? user, string? time, string? text, int shift)
    {
        var who = (user ?? "").Trim().ToLowerInvariant();
        var body = SameText(text);
        if (!LogStamp.TryRead(time ?? "", out var at))
            return who + "\u001f" + (time ?? "") + "\u001f" + body;
        var bucket = at.Ticks / (TimeSpan.TicksPerSecond * 5) + shift;
        return who + "\u001f" + bucket.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\u001f" + body;
    }

    private static bool IsNick(char c)
    {
        return c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_';
    }
}
