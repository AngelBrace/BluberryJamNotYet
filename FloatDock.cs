using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BluberryJam;

sealed class FloatDock
{
    const double Snap = 28;
    const double Join = 4;

    public double Horizontal { get; set; }
    public double Vertical { get; set; }
    const int WmEnterSizeMove = 0x0231;
    const int WmExitSizeMove = 0x0232;
    const int WmMoving = 0x0216;
    const int WmSizing = 0x0214;

    readonly Dictionary<Window, Latch> _latches = new();
    bool _busy;

    public void Attach(Window window, Func<IReadOnlyList<Window>> others)
    {
        if (_latches.ContainsKey(window))
            return;
        var latch = new Latch(others);
        _latches[window] = latch;
        window.SourceInitialized += (_, _) => Hook(window, latch);
        window.Closed += (_, _) => Detach(window);
    }

    void Hook(Window window, Latch latch)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        if (source == null)
            return;
        latch.Source = source;
        latch.Owner = this;
        latch.Window = window;
        latch.Hook = latch.OnMessage;
        source.AddHook(latch.Hook);
    }

    void Detach(Window window)
    {
        if (!_latches.Remove(window, out var latch))
            return;
        if (latch.Source != null && latch.Hook != null)
            latch.Source.RemoveHook(latch.Hook);
    }

    IntPtr Message(Window window, Latch latch, int msg, IntPtr wParam, IntPtr lParam)
    {
        if (_busy)
            return IntPtr.Zero;
        if (msg == WmEnterSizeMove)
        {
            latch.Moving = false;
            latch.Sizing = false;
            latch.Ready = false;
            latch.Origin = Bounds(window);
            latch.Links.Clear();
        }
        else if (msg == WmMoving)
        {
            latch.Moving = true;
        }
        else if (msg == WmSizing)
        {
            latch.Sizing = true;
            SizeTogether(window, latch, (int)wParam, lParam);
        }
        else if (msg == WmExitSizeMove && (latch.Moving || latch.Sizing))
        {
            Settle(window, latch);
        }

        return IntPtr.Zero;
    }

    void SizeTogether(Window window, Latch latch, int edge, IntPtr lParam)
    {
        var proposed = ToDip(window, Marshal.PtrToStructure<RECT>(lParam));
        var origin = latch.Origin;
        var work = WorkArea(window);
        var edges = SizingEdges(edge);
        if (!latch.Ready)
        {
            if (edges.Left || edges.Right)
                Remember(latch, origin, edges.Right ? origin.Right : origin.Left, vertical: true);
            if (edges.Top || edges.Bottom)
                Remember(latch, origin, edges.Bottom ? origin.Bottom : origin.Top, vertical: false);
            latch.Ready = true;
        }

        if (edges.Left)
            proposed.X = Pull(origin.Left, proposed.Left, work.Left, outwardIsLower: true);
        if (edges.Right)
            proposed.Width = Pull(origin.Right, proposed.Right, work.Right, outwardIsLower: false) - origin.Left;
        if (edges.Top)
            proposed.Y = Pull(origin.Top, proposed.Top, work.Top, outwardIsLower: true);
        if (edges.Bottom)
            proposed.Height = Pull(origin.Bottom, proposed.Bottom, work.Bottom, outwardIsLower: false) - origin.Top;

        var next = origin;
        if (edges.Left || edges.Right)
        {
            var oldX = edges.Left ? origin.Left : origin.Right;
            var newX = edges.Left ? proposed.Left : proposed.Right;
            newX = MoveLine(window, latch, oldX, newX, vertical: true, selfHigh: edges.Right, origin);
            next = edges.Left
                ? new Rect(newX, next.Top, Math.Max(window.MinWidth, origin.Right - newX), next.Height)
                : new Rect(origin.Left, next.Top, Math.Max(window.MinWidth, newX - origin.Left), next.Height);
        }

        if (edges.Top || edges.Bottom)
        {
            var oldY = edges.Top ? origin.Top : origin.Bottom;
            var newY = edges.Top ? proposed.Top : proposed.Bottom;
            newY = MoveLine(window, latch, oldY, newY, vertical: false, selfHigh: edges.Bottom, origin);
            next = edges.Top
                ? new Rect(next.Left, newY, next.Width, Math.Max(window.MinHeight, origin.Bottom - newY))
                : new Rect(next.Left, origin.Top, next.Width, Math.Max(window.MinHeight, newY - origin.Top));
        }

        Marshal.StructureToPtr(ToPixel(window, next), lParam, false);
    }

    void Remember(Latch latch, Rect self, double edge, bool vertical)
    {
        var seen = new HashSet<Window>();
        var queue = new Queue<Rect>();
        queue.Enqueue(self);
        while (queue.Count > 0)
        {
            var span = queue.Dequeue();
            foreach (var other in latch.Others())
            {
                if (!seen.Add(other) || other.WindowState != WindowState.Normal)
                    continue;
                var bounds = Bounds(other);
                var high = vertical ? bounds.Right : bounds.Bottom;
                var low = vertical ? bounds.Left : bounds.Top;
                var gap = vertical ? Horizontal : Vertical;
                var onHigh = Math.Abs(high - edge) <= Join;
                var onLow = Math.Abs(low - edge) <= Join;
                var offset = 0.0;
                if (!onHigh && !onLow && gap > 0)
                {
                    if (Math.Abs(low - (edge + gap)) <= Join)
                    {
                        onLow = true;
                        offset = gap;
                    }
                    else if (Math.Abs(high - (edge - gap)) <= Join)
                    {
                        onHigh = true;
                        offset = -gap;
                    }
                }

                if (!onHigh && !onLow)
                    continue;
                var crossA1 = vertical ? span.Top : span.Left;
                var crossA2 = vertical ? span.Bottom : span.Right;
                var crossB1 = vertical ? bounds.Top : bounds.Left;
                var crossB2 = vertical ? bounds.Bottom : bounds.Right;
                if (Math.Max(crossA1, crossB1) - Math.Min(crossA2, crossB2) > 8)
                    continue;
                latch.Links.Add(new Link(other, vertical, onHigh, offset, bounds));
                queue.Enqueue(bounds);
            }
        }
    }

    double MoveLine(Window window, Latch latch, double oldEdge, double newEdge, bool vertical, bool selfHigh, Rect self)
    {
        var delta = newEdge - oldEdge;
        var min = vertical ? window.MinWidth : window.MinHeight;
        var size = vertical ? self.Width : self.Height;
        if (selfHigh && delta < 0)
            delta = Math.Max(delta, min - size);
        else if (!selfHigh && delta > 0)
            delta = Math.Min(delta, size - min);

        var links = latch.Links.Where(item => item.Vertical == vertical).ToList();
        foreach (var link in links)
        {
            var otherMin = vertical ? link.Window.MinWidth : link.Window.MinHeight;
            var otherSize = vertical ? link.Start.Width : link.Start.Height;
            if (link.High && delta < 0)
                delta = Math.Max(delta, otherMin - otherSize);
            else if (!link.High && delta > 0)
                delta = Math.Min(delta, otherSize - otherMin);
        }

        var edge = oldEdge + delta;
        _busy = true;
        try
        {
            foreach (var link in links)
            {
                var bounds = link.Start;
                var other = link.Window;
                var line = edge + link.Offset;
                if (vertical)
                {
                    if (link.High)
                        other.Width = Math.Max(other.MinWidth, line - bounds.Left);
                    else
                    {
                        other.Left = line;
                        other.Width = Math.Max(other.MinWidth, bounds.Right - line);
                    }
                }
                else if (link.High)
                {
                    other.Height = Math.Max(other.MinHeight, line - bounds.Top);
                }
                else
                {
                    other.Top = line;
                    other.Height = Math.Max(other.MinHeight, bounds.Bottom - line);
                }
            }
        }
        finally
        {
            _busy = false;
        }

        return edge;
    }

    static double Pull(double oldEdge, double proposed, double screen, bool outwardIsLower)
    {
        if (Math.Abs(oldEdge - screen) > Join)
            return proposed;
        if (outwardIsLower)
            return proposed < screen ? screen : proposed;
        return proposed > screen ? screen : proposed;
    }

    void Settle(Window window, Latch latch)
    {
        var snapped = SnapRect(window, latch, Bounds(window));
        if (snapped == Bounds(window))
            return;
        _busy = true;
        try
        {
            window.Left = snapped.Left;
            window.Top = snapped.Top;
            window.Width = Math.Max(window.MinWidth, snapped.Width);
            window.Height = Math.Max(window.MinHeight, snapped.Height);
            Highlights.PlaySnap();
        }
        finally
        {
            _busy = false;
        }
    }

    Rect SnapRect(Window window, Latch latch, Rect rect)
    {
        var work = WorkArea(window);
        var others = latch.Others().Where(item => item.WindowState == WindowState.Normal).Select(Bounds).ToList();
        var left = Nearest(rect.Left, work.Left, Beside(others, rect, vertical: true, low: true));
        var right = Nearest(rect.Right, work.Right, Beside(others, rect, vertical: true, low: false));
        var top = Nearest(rect.Top, work.Top, Beside(others, rect, vertical: false, low: true));
        var bottom = Nearest(rect.Bottom, work.Bottom, Beside(others, rect, vertical: false, low: false));

        if (left is double lowX && right is double highX && highX - lowX >= window.MinWidth)
        {
            rect.X = lowX;
            rect.Width = highX - lowX;
        }
        else if (left is double stickLeft)
        {
            rect.X = stickLeft;
        }
        else if (right is double stickRight)
        {
            rect.X = stickRight - rect.Width;
        }

        if (top is double lowY && bottom is double highY && highY - lowY >= window.MinHeight)
        {
            rect.Y = lowY;
            rect.Height = highY - lowY;
        }
        else if (top is double stickTop)
        {
            rect.Y = stickTop;
        }
        else if (bottom is double stickBottom)
        {
            rect.Y = stickBottom - rect.Height;
        }

        return rect;
    }

    IEnumerable<double> Beside(List<Rect> others, Rect rect, bool vertical, bool low)
    {
        var space = vertical ? Horizontal : Vertical;
        var reach = Snap + Math.Max(space, 0);
        foreach (var other in others)
        {
            var gap = vertical
                ? Math.Max(rect.Top, other.Top) - Math.Min(rect.Bottom, other.Bottom)
                : Math.Max(rect.Left, other.Left) - Math.Min(rect.Right, other.Right);
            if (gap > reach)
                continue;
            if (vertical)
            {
                yield return low ? other.Left : other.Right;
                yield return low ? other.Right + space : other.Left - space;
            }
            else
            {
                yield return low ? other.Top : other.Bottom;
                yield return low ? other.Bottom + space : other.Top - space;
            }
        }
    }

    static double? Nearest(double edge, double screen, IEnumerable<double> more)
    {
        double? best = null;
        var distance = Snap;
        void Consider(double candidate)
        {
            var gap = Math.Abs(edge - candidate);
            if (gap > distance)
                return;
            distance = gap;
            best = candidate;
        }

        Consider(screen);
        foreach (var candidate in more)
            Consider(candidate);
        return best;
    }

    static (bool Left, bool Right, bool Top, bool Bottom) SizingEdges(int edge) => edge switch
    {
        1 => (true, false, false, false),
        2 => (false, true, false, false),
        3 => (false, false, true, false),
        4 => (true, false, true, false),
        5 => (false, true, true, false),
        6 => (false, false, false, true),
        7 => (true, false, false, true),
        8 => (false, true, false, true),
        _ => (false, false, false, false)
    };

    static Rect Bounds(Window window) => new(window.Left, window.Top, window.Width, window.Height);

    static Rect WorkArea(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return SystemParameters.WorkArea;
        var dpi = VisualTreeHelper.GetDpi(window);
        var area = info.rcWork;
        return new Rect(
            area.Left / dpi.DpiScaleX,
            area.Top / dpi.DpiScaleY,
            (area.Right - area.Left) / dpi.DpiScaleX,
            (area.Bottom - area.Top) / dpi.DpiScaleY);
    }

    static Rect ToDip(Window window, RECT rect)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        return new Rect(
            rect.Left / dpi.DpiScaleX,
            rect.Top / dpi.DpiScaleY,
            (rect.Right - rect.Left) / dpi.DpiScaleX,
            (rect.Bottom - rect.Top) / dpi.DpiScaleY);
    }

    static RECT ToPixel(Window window, Rect rect)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        return new RECT
        {
            Left = (int)Math.Round(rect.Left * dpi.DpiScaleX),
            Top = (int)Math.Round(rect.Top * dpi.DpiScaleY),
            Right = (int)Math.Round(rect.Right * dpi.DpiScaleX),
            Bottom = (int)Math.Round(rect.Bottom * dpi.DpiScaleY)
        };
    }

    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    sealed class Latch
    {
        public Latch(Func<IReadOnlyList<Window>> others) => Others = others;
        public Func<IReadOnlyList<Window>> Others { get; }
        public HwndSource? Source { get; set; }
        public HwndSourceHook? Hook { get; set; }
        public FloatDock? Owner { get; set; }
        public Window? Window { get; set; }
        public bool Moving { get; set; }
        public bool Sizing { get; set; }
        public bool Ready { get; set; }
        public Rect Origin { get; set; }
        public List<Link> Links { get; } = new();

        public IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (Owner == null || Window == null)
                return IntPtr.Zero;
            return Owner.Message(Window, this, msg, wParam, lParam);
        }
    }

    sealed class Link
    {
        public Link(Window window, bool vertical, bool high, double offset, Rect start)
        {
            Window = window;
            Vertical = vertical;
            High = high;
            Offset = offset;
            Start = start;
        }

        public Window Window { get; }
        public bool Vertical { get; }
        public bool High { get; }
        public double Offset { get; }
        public Rect Start { get; }
    }
}
