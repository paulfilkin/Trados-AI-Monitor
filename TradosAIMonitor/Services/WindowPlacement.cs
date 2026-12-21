using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TradosAIMonitor.Services
{
    /// <summary>
    /// A rectangle in screen pixels. Left and Top are negative on a monitor to the left of, or above, the main one.
    /// </summary>
    public readonly record struct PixelRect(int Left, int Top, int Width, int Height);

    /// <summary>
    /// Where a window goes, in screen pixels, and the minimum size it can keep there, in WPF units.
    /// </summary>
    public readonly record struct WindowFit(PixelRect Bounds, double MinWidth, double MinHeight);

    /// <summary>
    /// Opens a window whole on the monitor that has the mouse pointer.
    /// WPF works out the first size at the main monitor's scaling and keeps those pixels on a monitor with less
    /// scaling, where the window can be larger than the screen.
    /// </summary>
    public static class WindowPlacement
    {
        private const double UNSCALED_DPI = 96.0;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int MDT_EFFECTIVE_DPI = 0;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        /// <summary>
        /// Centres a window in a monitor's working area, smaller than asked for where it would not fit.
        /// The sizes are in WPF units; scale is 1 at 100% and 2.25 at 225%.
        /// </summary>
        public static WindowFit Fit(PixelRect workArea, double scale, double width, double height, double minWidth, double minHeight)
        {
            var pixelWidth = Math.Min((int)Math.Round(width * scale), workArea.Width);
            var pixelHeight = Math.Min((int)Math.Round(height * scale), workArea.Height);

            var bounds = new PixelRect(
                workArea.Left + (workArea.Width - pixelWidth) / 2,
                workArea.Top + (workArea.Height - pixelHeight) / 2,
                pixelWidth,
                pixelHeight);

            return new WindowFit(
                bounds,
                Math.Min(minWidth, workArea.Width / scale),
                Math.Min(minHeight, workArea.Height / scale));
        }

        /// <summary>
        /// Places the window when it opens. Call it from the window's constructor, after InitializeComponent:
        /// once the window has a handle, its Width and Height can already hold the wrong size.
        /// </summary>
        public static void OpenOnPointerMonitor(Window window)
        {
            var width = window.Width;
            var height = window.Height;

            window.SourceInitialized += (_, _) => Place(window, width, height);
        }

        private static void Place(Window window, double width, double height)
        {
            try
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };

                if (!GetCursorPos(out var pointer))
                    return;

                var monitor = MonitorFromPoint(pointer, MONITOR_DEFAULTTONEAREST);
                if (!GetMonitorInfo(monitor, ref info) || GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpi, out _) != 0)
                {
                    LogManager.Warn("The monitor could not be read, so the window keeps its default position");
                    return;
                }

                var workArea = new PixelRect(
                    info.Work.Left,
                    info.Work.Top,
                    info.Work.Right - info.Work.Left,
                    info.Work.Bottom - info.Work.Top);
                var fit = Fit(workArea, dpi / UNSCALED_DPI, width, height, window.MinWidth, window.MinHeight);

                window.MinWidth = fit.MinWidth;
                window.MinHeight = fit.MinHeight;

                var handle = new WindowInteropHelper(window).Handle;

                // Move first: the window takes the monitor's scaling when it arrives, which changes its size
                SetWindowPos(handle, IntPtr.Zero, workArea.Left, workArea.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                SetWindowPos(handle, IntPtr.Zero, fit.Bounds.Left, fit.Bounds.Top, fit.Bounds.Width, fit.Bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            }
            catch (Exception ex)
            {
                LogManager.Error(ex, "Error placing the window");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
