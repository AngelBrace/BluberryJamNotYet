using System.Runtime.InteropServices;

namespace BluberryJam;

public static class DisplayMode
{
    public static bool TryApply(IntPtr window, int angle, int landscapeWidth, int landscapeHeight, out string message)
    {
        message = "";
        if (window == IntPtr.Zero)
        {
            message = "The window is not open yet.";
            return false;
        }

        var device = DeviceFromWindow(window);
        if (device.Length == 0)
        {
            message = "Could not find the monitor BluberryJam is on.";
            return false;
        }

        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(device, -1, ref mode))
        {
            message = "Could not read this monitor.";
            return false;
        }

        var orient = angle switch
        {
            90 => 1,
            180 => 2,
            270 => 3,
            _ => 0
        };
        var portraitNow = mode.dmDisplayOrientation is 1 or 3;
        var width = landscapeWidth > 0 ? landscapeWidth : (portraitNow ? mode.dmPelsHeight : mode.dmPelsWidth);
        var height = landscapeHeight > 0 ? landscapeHeight : (portraitNow ? mode.dmPelsWidth : mode.dmPelsHeight);
        if (orient is 1 or 3)
            (width, height) = (Math.Min(width, height), Math.Max(width, height));
        else
            (width, height) = (Math.Max(width, height), Math.Min(width, height));

        if (mode.dmDisplayOrientation == orient && mode.dmPelsWidth == width && mode.dmPelsHeight == height)
        {
            message = Describe(angle, width, height);
            return true;
        }

        mode.dmDisplayOrientation = orient;
        mode.dmPelsWidth = width;
        mode.dmPelsHeight = height;
        mode.dmFields = 0x80000 | 0x100000 | 0x80 | 0x400000;
        mode.dmSize = (short)Marshal.SizeOf<DevMode>();

        var test = ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 0x02, IntPtr.Zero);
        if (test != 0)
        {
            message = "This monitor cannot use that size and turn. It stayed as it was.";
            return false;
        }

        var applied = ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 0x01, IntPtr.Zero);
        if (applied != 0)
            applied = ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 0, IntPtr.Zero);
        if (applied != 0)
        {
            message = "This monitor could not be changed. It stayed as it was.";
            return false;
        }

        message = Describe(angle, width, height);
        return true;
    }

    private static string Describe(int angle, int width, int height)
    {
        var turn = angle switch
        {
            90 => "Portrait",
            180 => "Upside down",
            270 => "Portrait flipped",
            _ => "Normal"
        };
        return $"{turn}. {width}×{height} on this monitor.";
    }

    private static string DeviceFromWindow(IntPtr window)
    {
        var monitor = MonitorFromWindow(window, 2);
        var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) ? info.Device : "";
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string device, int mode, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string device, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr param);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }
}
