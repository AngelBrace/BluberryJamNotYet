using System.Windows.Controls;

namespace BluberryJam;

internal static class NickComplete
{
    private sealed class Slot
    {
        public int Cycle = -1;
        public string Key = "";
        public bool Guard;
        public bool Hooked;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBox, Slot> Slots = new();

    public static bool Try(TextBox box, bool reverse, IReadOnlyList<string> names, bool bareWord = false)
    {
        if (box.IsReadOnly)
            return false;
        var slot = Slots.GetOrCreateValue(box);
        if (!slot.Hooked)
        {
            slot.Hooked = true;
            box.TextChanged += (_, _) =>
            {
                if (slot.Guard)
                    return;
                slot.Cycle = -1;
                slot.Key = "";
            };
        }

        var text = box.Text ?? "";
        var caret = Math.Clamp(box.CaretIndex, 0, text.Length);
        var atSign = true;
        if (!AtNick(text, caret, out var at, out var end, out var partial))
        {
            if (!bareWord || !AtWord(text, caret, out at, out end, out partial))
                return false;
            atSign = false;
        }

        var matches = names
            .Where(name => name.Length > 0 && (partial.Length == 0 || name.StartsWith(partial, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (matches.Count == 0)
            return false;

        var key = (atSign ? "" : "w") + at + ":" + partial;
        if (slot.Cycle < 0 || !key.Equals(slot.Key, StringComparison.Ordinal))
        {
            slot.Cycle = 0;
            slot.Key = key;
        }
        else if (reverse)
            slot.Cycle = (slot.Cycle - 1 + matches.Count) % matches.Count;
        else
            slot.Cycle = (slot.Cycle + 1) % matches.Count;

        var pick = (atSign ? "@" : "") + matches[slot.Cycle];
        var next = text[..at] + pick + text[end..];
        slot.Guard = true;
        box.Text = next;
        box.CaretIndex = at + pick.Length;
        slot.Guard = false;
        return true;
    }

    private static bool AtNick(string text, int caret, out int at, out int end, out string partial)
    {
        at = -1;
        end = caret;
        partial = "";
        if (text.Length == 0 || caret < 0)
            return false;

        var atPos = text.LastIndexOf('@', Math.Min(caret, text.Length - 1));
        if (atPos < 0)
            return false;
        if (atPos > 0 && !char.IsWhiteSpace(text[atPos - 1]))
            return false;

        var slice = text[atPos..caret];
        if (slice.Length > 1 && slice[1..].Any(char.IsWhiteSpace))
            return false;

        partial = caret > atPos + 1 ? text[(atPos + 1)..caret] : "";
        end = caret;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
            end++;
        at = atPos;
        return true;
    }

    // The word under the caret, when the box is a name list or a search and the user did not type @.
    private static bool AtWord(string text, int caret, out int at, out int end, out string partial)
    {
        at = caret;
        end = caret;
        partial = "";
        if (text.Length == 0 || caret <= 0)
            return false;

        var left = Math.Min(caret, text.Length);
        while (left > 0 && IsNickChar(text[left - 1]))
            left--;
        if (left == Math.Min(caret, text.Length))
            return false;
        if (left > 0 && text[left - 1] == '@')
            return false;

        var right = Math.Min(caret, text.Length);
        while (right < text.Length && IsNickChar(text[right]))
            right++;
        if (right < text.Length && text[right] == '@')
            return false;

        at = left;
        end = right;
        partial = text[left..Math.Min(caret, text.Length)];
        return partial.Length > 0;
    }

    private static bool IsNickChar(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_';
}
