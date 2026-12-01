using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfAnimatedGif;

namespace BluberryJam;

// Plays animated emotes (GIF, animated WebP) in the emote pickers: the floating Emotes panel, the inline
// EmotePickerPanels, and the IRC picker. Only tiles inside the visible part of a watched ScrollViewer move;
// everything else shows its still frame. One shared timer drives every tile. Frames come from
// EmoteCatalog.GifClip, decoded off the UI thread two at a time and kept under a memory budget.
internal static class EmoteTileAnimator
{
    private const long ClipBudget = 96L * 1024 * 1024;   // decoded frame bytes kept for tiles
    private static readonly DispatcherTimer FrameTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private static readonly DispatcherTimer ScanTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private static readonly SemaphoreSlim DecodeGate = new(2, 2);
    private static readonly List<ScrollViewer> Viewers = new();
    private static readonly Dictionary<Image, Slot> Playing = new();
    private static readonly Dictionary<string, Clip?> Clips = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<string> ClipOrder = new();
    private static readonly HashSet<string> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static long _clipBytes;

    static EmoteTileAnimator()
    {
        FrameTimer.Tick += (_, _) => Advance();
        ScanTimer.Tick += (_, _) =>
        {
            ScanTimer.Stop();
            Scan();
        };
    }

    public static void Watch(ScrollViewer? viewer)
    {
        if (viewer == null || Viewers.Contains(viewer))
            return;
        Viewers.Add(viewer);
        viewer.ScrollChanged += (_, _) => Request();
        viewer.SizeChanged += (_, _) => Request();
        viewer.IsVisibleChanged += (_, _) => Request();
    }

    // Look again soon (throttled): after a scroll, a resize, showing or hiding, or new tiles.
    public static void Request()
    {
        if (!ScanTimer.IsEnabled)
            ScanTimer.Start();
    }

    private static bool Animated(string path) =>
        path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

    private static void Scan()
    {
        var seen = new HashSet<Image>();
        foreach (var viewer in Viewers)
        {
            if (!viewer.IsVisible || viewer.ActualWidth <= 0 || viewer.ActualHeight <= 0)
                continue;
            Collect(viewer, viewer, new Rect(viewer.RenderSize), seen);
        }

        foreach (var image in Playing.Keys.Where(image => !seen.Contains(image)).ToList())
            Stop(image);
        foreach (var image in seen)
        {
            if (Playing.ContainsKey(image) || image.Tag is not string path)
                continue;
            Playing[image] = new Slot(path);
            Load(path);
        }

        Kick();
    }

    // Walks the tiles, skipping any branch that lies outside the viewport.
    private static void Collect(DependencyObject parent, ScrollViewer viewer, Rect view, HashSet<Image> seen)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child || !child.IsVisible)
                continue;
            Rect bounds;
            try
            {
                bounds = child.TransformToAncestor(viewer).TransformBounds(new Rect(child.RenderSize));
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (!bounds.IntersectsWith(view))
                continue;
            if (child is Image { Tag: string path } image)
            {
                if (Animated(path))
                    seen.Add(image);
                continue;
            }

            Collect(child, viewer, view, seen);
        }
    }

    private static void Stop(Image image)
    {
        if (!Playing.Remove(image, out var slot))
            return;
        if (ImageBehavior.GetAnimatedSource(image) == null)
            image.Source = EmoteCatalog.Frame(slot.Path);
    }

    private static void Load(string path)
    {
        if (Clips.ContainsKey(path))
        {
            Touch(path);
            return;
        }

        if (!Pending.Add(path))
            return;
        var dispatcher = Dispatcher.CurrentDispatcher;
        Task.Run(async () =>
        {
            await DecodeGate.WaitAsync();
            (ImageSource[] Frames, int[] Delays)? decoded;
            try
            {
                decoded = EmoteCatalog.GifClip(path);
            }
            finally
            {
                DecodeGate.Release();
            }

            await dispatcher.BeginInvoke(() =>
            {
                Pending.Remove(path);
                var clip = decoded == null ? null : new Clip(decoded.Value.Frames, decoded.Value.Delays);
                Clips[path] = clip;
                _clipBytes += clip?.Bytes ?? 0;
                Touch(path);
                Trim();
                Kick();
            });
        });
    }

    private static void Touch(string path)
    {
        ClipOrder.Remove(path);
        ClipOrder.AddLast(path);
    }

    // Drops the least recently used clips over the budget, never one a visible tile is playing.
    private static void Trim()
    {
        var node = ClipOrder.First;
        while (_clipBytes > ClipBudget && node != null)
        {
            var next = node.Next;
            var path = node.Value;
            if (!Playing.Values.Any(slot => slot.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            {
                if (Clips.Remove(path, out var clip))
                    _clipBytes -= clip?.Bytes ?? 0;
                ClipOrder.Remove(node);
            }

            node = next;
        }
    }

    private static void Kick()
    {
        if (Playing.Count == 0)
        {
            FrameTimer.Stop();
            return;
        }

        if (!FrameTimer.IsEnabled)
        {
            FrameTimer.Interval = TimeSpan.FromMilliseconds(40);
            FrameTimer.Start();
        }
    }

    private static void Advance()
    {
        var now = Environment.TickCount64;
        var nextDue = long.MaxValue;
        foreach (var pair in Playing)
        {
            var image = pair.Key;
            var slot = pair.Value;
            if (!image.IsVisible || ImageBehavior.GetAnimatedSource(image) != null)
                continue;   // gone (the next scan drops it) or the hover animation has it
            if (!Clips.TryGetValue(slot.Path, out var clip))
            {
                nextDue = Math.Min(nextDue, now + 100);   // still decoding
                continue;
            }

            if (clip == null)
                continue;   // a still picture
            if (now < slot.Next)
            {
                nextDue = Math.Min(nextDue, slot.Next);
                continue;
            }

            var index = slot.Index % clip.Frames.Length;
            image.Source = clip.Frames[index];
            slot.Index = index + 1;
            slot.Next = now + clip.Delays[index];
            nextDue = Math.Min(nextDue, slot.Next);
        }

        if (nextDue == long.MaxValue)
        {
            FrameTimer.Stop();
            return;
        }

        var wait = Math.Max(15, nextDue - Environment.TickCount64);
        FrameTimer.Interval = TimeSpan.FromMilliseconds(Math.Min(wait, 1000));
    }

    private sealed class Slot
    {
        public Slot(string path) => Path = path;
        public string Path { get; }
        public int Index { get; set; }
        public long Next { get; set; }
    }

    private sealed class Clip
    {
        public Clip(ImageSource[] frames, int[] delays)
        {
            Frames = frames;
            Delays = delays;
            Bytes = frames.OfType<BitmapSource>().Sum(frame => (long)frame.PixelWidth * frame.PixelHeight * 4);
        }

        public ImageSource[] Frames { get; }
        public int[] Delays { get; }
        public long Bytes { get; }
    }
}
