namespace BluberryJam;

public class HighlightEntry
{
    public string Word { get; set; } = "";
    public string Color { get; set; } = "Orange";
    public string Note { get; set; } = "No Sound";
}

public class HighlightRow
{
    public string Word { get; set; } = "";
    public string Color { get; set; } = "Orange";
    public string Note { get; set; } = "No Sound";
    public System.Windows.Media.Brush Sample { get; set; } = System.Windows.Media.Brushes.Orange;
    public System.Windows.Media.Brush Ink { get; set; } = System.Windows.Media.Brushes.Black;
}

public readonly record struct HighlightRule(string Word, string Color, string Note);

public readonly record struct HighlightHit(int Start, int Length, string Color, string Note);

public static class Highlights
{
    public static readonly string[] Names =
    [
        "Orange", "Yellow", "Green", "Aquamarine", "Light pink", "Purple", "Red", "Blue"
    ];

    public static string NoteForColor(string? color)
    {
        var name = Canonical(color);
        var index = Array.IndexOf(Names, name);
        if (index < 0 || index + 1 >= NoteNames.Length)
            return "Do";
        return NoteNames[index + 1];
    }

    public static string Canonical(string? color)
    {
        foreach (var name in Names)
        {
            if (name.Equals(color, StringComparison.OrdinalIgnoreCase))
                return name;
        }

        return "Orange";
    }

    public static bool DarkLetters(string color) =>
        Canonical(color) is "Orange" or "Yellow" or "Green" or "Aquamarine" or "Light pink";

    public static System.Windows.Media.Color Fill(string color) => Canonical(color) switch
    {
        "Yellow" => System.Windows.Media.Color.FromRgb(0xFF, 0xEB, 0x3B),
        "Green" => System.Windows.Media.Color.FromRgb(0x69, 0xF0, 0xAE),
        "Aquamarine" => System.Windows.Media.Color.FromRgb(0x7F, 0xFF, 0xD4),
        "Light pink" => System.Windows.Media.Color.FromRgb(0xFF, 0xB6, 0xC1),
        "Purple" => System.Windows.Media.Color.FromRgb(0x7E, 0x57, 0xC2),
        "Red" => System.Windows.Media.Color.FromRgb(0xE5, 0x39, 0x35),
        "Blue" => System.Windows.Media.Color.FromRgb(0x33, 0x66, 0xFF),
        _ => System.Windows.Media.Color.FromRgb(0xFF, 0x98, 0x00)
    };

    public static readonly string[] NoteNames =
    [
        "No Sound", "Do", "Re", "Mi", "Fa", "So", "La", "Ti", "High Do"
    ];

    public static string CanonicalNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return "No Sound";
        foreach (var name in NoteNames)
        {
            if (name.Equals(note, StringComparison.OrdinalIgnoreCase))
                return name;
        }

        return "No Sound";
    }

    public static string ArrivalNote(string name)
    {
        var notes = NoteNames.Where(note => Frequency(note) > 0).ToArray();
        if (notes.Length == 0 || string.IsNullOrWhiteSpace(name))
            return "Do";
        var hash = 0;
        foreach (var letter in name.Trim())
            hash = unchecked(hash * 31 + char.ToLowerInvariant(letter));
        return notes[(int)((uint)hash % (uint)notes.Length)];
    }

    public static double Frequency(string? note) => CanonicalNote(note) switch
    {
        "Do" => 523.25,
        "Re" => 587.33,
        "Mi" => 659.25,
        "Fa" => 698.46,
        "So" => 783.99,
        "La" => 880.00,
        "Ti" => 987.77,
        "High Do" => 1046.50,
        _ => 0
    };

    // 0 is silent. 100 keeps the original loudness. Every chime reads this in PlayWav.
    public static int Volume { get; set; } = 100;

    public static void PlayNotes(IEnumerable<string> notes)
    {
        var freqs = notes.Select(Frequency).Where(freq => freq > 0).Distinct().OrderBy(freq => freq).ToArray();
        if (freqs.Length == 0)
            return;
        PlayWav(BuildWav(freqs));
    }

    public static void PlaySnap()
    {
        PlayWav(BuildWav(new[] { 880.0, 1320.0 }));
    }

    public static void PlayBrightG()
    {
        PlayWav(BuildChord(783.99, 987.77, 1174.66));
    }

    public static void PlayStreamElementsChime()
    {
        PlayWav(BuildChord(659.25, 830.61, 987.77));
    }

    private static byte[]? _timerChime;

    // Three short tones, then the same phrase twice more. Not a highlight note.
    public static void PlayTimerChime()
    {
        _timerChime ??= BuildTimerChime();
        PlayWav(_timerChime);
    }

    public static void PlayChord(IEnumerable<string> notes)
    {
        var freqs = notes.Select(Frequency).Where(freq => freq > 0).Distinct().ToArray();
        if (freqs.Length == 0)
            return;
        PlayWav(BuildChord(freqs));
    }

    private static void PlayWav(byte[] wav)
    {
        var volume = Math.Clamp(Volume, 0, 100);
        if (volume <= 0)
            return;
        if (volume < 100)
            wav = ScaleWav(wav, volume / 100.0);
        PlaySound(IntPtr.Zero, IntPtr.Zero, 0);
        if (_bellMemory != IntPtr.Zero)
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(_bellMemory);
            _bellMemory = IntPtr.Zero;
        }

        _bellMemory = System.Runtime.InteropServices.Marshal.AllocHGlobal(wav.Length);
        System.Runtime.InteropServices.Marshal.Copy(wav, 0, _bellMemory, wav.Length);
        PlaySound(_bellMemory, IntPtr.Zero, 0x0001 | 0x0004 | 0x0002);
    }

    public static List<HighlightHit> Matches(string? text, IReadOnlyList<HighlightRule> rules)
    {
        var found = new List<HighlightHit>();
        text = Compose(text);
        if (string.IsNullOrEmpty(text) || rules.Count == 0)
            return found;

        var used = new bool[text.Length];
        foreach (var rule in rules.Where(rule => !string.IsNullOrWhiteSpace(rule.Word)).OrderByDescending(rule => rule.Word.Length))
        {
            var word = Compose(rule.Word.Trim());
            var index = 0;
            while (index <= text.Length - word.Length)
            {
                var at = text.IndexOf(word, index, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                    break;
                var end = at + word.Length;
                var free = (at == 0 || !IsWord(text[at - 1])) && (end == text.Length || !IsWord(text[end]));
                for (var i = at; free && i < end; i++)
                {
                    if (used[i])
                        free = false;
                }

                if (free)
                {
                    for (var i = at; i < end; i++)
                        used[i] = true;
                    found.Add(new HighlightHit(at, word.Length, Canonical(rule.Color), CanonicalNote(rule.Note)));
                }

                index = at + 1;
            }
        }

        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        return found;
    }

    public static string? ColorForWhole(string? text, IReadOnlyList<HighlightRule> rules)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var hits = Matches(text, rules);
        if (hits.Count == 1 && hits[0].Start == 0 && hits[0].Length == text.Length)
            return hits[0].Color;
        return null;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c);

    public static string Compose(string? text) =>
        string.IsNullOrEmpty(text) ? "" : text.Normalize(System.Text.NormalizationForm.FormC);

    public static bool WholeWord(string? text, string? word)
    {
        text = Compose(text);
        word = Compose(word);
        if (text.Length == 0 || word.Length == 0)
            return false;
        var index = 0;
        while (index <= text.Length - word.Length)
        {
            var at = text.IndexOf(word, index, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                return false;
            var end = at + word.Length;
            if ((at == 0 || !IsWord(text[at - 1])) && (end == text.Length || !IsWord(text[end])))
                return true;
            index = at + 1;
        }
        return false;
    }

    private static IntPtr _bellMemory;

    [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "PlaySound")]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    private static byte[] BuildWav(double[] freqs)
    {
        const int rate = 44100;
        var tone = (int)(rate * 0.34);
        var step = (int)(rate * 0.18);
        var total = step * (freqs.Length - 1) + tone;
        var pcm = new short[total];
        for (var n = 0; n < freqs.Length; n++)
        {
            var start = n * step;
            var freq = freqs[n];
            for (var i = 0; i < tone; i++)
            {
                var t = i / (double)rate;
                var env = t < 0.01 ? t / 0.01 : Math.Exp(-(t - 0.01) * 9.0);
                var wave = Math.Sin(2 * Math.PI * freq * t) + 0.28 * Math.Sin(2 * Math.PI * freq * 2.4 * t);
                var mixed = pcm[start + i] + (int)(env * wave * 0.22 * 32767);
                pcm[start + i] = (short)Math.Clamp(mixed, -32767, 32767);
            }
        }

        return WrapWav(pcm);
    }

    private static byte[] BuildChord(params double[] freqs)
    {
        const int rate = 44100;
        var tone = (int)(rate * 0.34);
        var pcm = new short[tone];
        for (var i = 0; i < tone; i++)
        {
            var t = i / (double)rate;
            var env = t < 0.01 ? t / 0.01 : Math.Exp(-(t - 0.01) * 9.0);
            double wave = 0;
            foreach (var freq in freqs)
                wave += Math.Sin(2 * Math.PI * freq * t) + 0.28 * Math.Sin(2 * Math.PI * freq * 2.4 * t);
            var mixed = (int)(env * wave * 0.16 * 32767);
            pcm[i] = (short)Math.Clamp(mixed, -32767, 32767);
        }

        return WrapWav(pcm);
    }

    private static byte[] BuildTimerChime()
    {
        const int rate = 44100;
        double[] tones = [659.25, 783.99, 1046.50];
        var tone = (int)(rate * 0.13);
        var gap = (int)(rate * 0.045);
        var pause = (int)(rate * 0.20);
        var phrase = tones.Length * (tone + gap);
        var pcm = new short[phrase * 3 + pause * 2];
        var cursor = 0;
        for (var rep = 0; rep < 3; rep++)
        {
            foreach (var freq in tones)
            {
                for (var i = 0; i < tone; i++)
                {
                    var t = i / (double)rate;
                    var env = t < 0.006 ? t / 0.006 : Math.Exp(-(t - 0.006) * 12.0);
                    var wave = Math.Sin(2 * Math.PI * freq * t) + 0.22 * Math.Sin(4 * Math.PI * freq * t);
                    pcm[cursor + i] = (short)Math.Clamp((int)(env * wave * 0.42 * 32767), -32767, 32767);
                }

                cursor += tone + gap;
            }

            if (rep < 2)
                cursor += pause;
        }

        return WrapWav(pcm);
    }

    private static byte[] ScaleWav(byte[] wav, double gain)
    {
        if (wav.Length <= 44)
            return wav;
        var scaled = new byte[wav.Length];
        Buffer.BlockCopy(wav, 0, scaled, 0, wav.Length);
        for (var i = 44; i + 1 < scaled.Length; i += 2)
        {
            var sample = (short)(scaled[i] | (scaled[i + 1] << 8));
            var mixed = (int)Math.Round(sample * gain);
            mixed = Math.Clamp(mixed, -32767, 32767);
            scaled[i] = (byte)(mixed & 0xFF);
            scaled[i + 1] = (byte)((mixed >> 8) & 0xFF);
        }

        return scaled;
    }

    private static byte[] WrapWav(short[] pcm)
    {
        const int rate = 44100;
        var bytes = new byte[44 + pcm.Length * 2];
        bytes[0] = (byte)'R'; bytes[1] = (byte)'I'; bytes[2] = (byte)'F'; bytes[3] = (byte)'F';
        WriteInt(bytes, 4, bytes.Length - 8);
        bytes[8] = (byte)'W'; bytes[9] = (byte)'A'; bytes[10] = (byte)'V'; bytes[11] = (byte)'E';
        bytes[12] = (byte)'f'; bytes[13] = (byte)'m'; bytes[14] = (byte)'t'; bytes[15] = (byte)' ';
        WriteInt(bytes, 16, 16);
        bytes[20] = 1; bytes[21] = 0;
        bytes[22] = 1; bytes[23] = 0;
        WriteInt(bytes, 24, rate);
        WriteInt(bytes, 28, rate * 2);
        bytes[32] = 2; bytes[33] = 0;
        bytes[34] = 16; bytes[35] = 0;
        bytes[36] = (byte)'d'; bytes[37] = (byte)'a'; bytes[38] = (byte)'t'; bytes[39] = (byte)'a';
        WriteInt(bytes, 40, pcm.Length * 2);
        for (var i = 0; i < pcm.Length; i++)
        {
            var sample = pcm[i];
            bytes[44 + i * 2] = (byte)(sample & 0xFF);
            bytes[45 + i * 2] = (byte)((sample >> 8) & 0xFF);
        }

        return bytes;
    }

    private static void WriteInt(byte[] bytes, int offset, int value)
    {
        bytes[offset] = (byte)(value & 0xFF);
        bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
        bytes[offset + 2] = (byte)((value >> 16) & 0xFF);
        bytes[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
