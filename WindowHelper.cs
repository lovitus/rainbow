using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static Rainbow.NativeMethods;

namespace Rainbow
{
    /// <summary>
    /// Identifies a window for persistence and re-matching after HWND recreation.
    /// </summary>
    public class WindowIdentity
    {
        public IntPtr Hwnd { get; set; }
        public uint ProcessId { get; set; }
        public string ClassName { get; set; } = "";
        public string ExeName { get; set; } = "";
        public string TitlePattern { get; set; } = "";

        public static WindowIdentity FromHwnd(IntPtr hwnd)
        {
            var id = new WindowIdentity { Hwnd = hwnd };

            GetWindowThreadProcessId(hwnd, out uint pid);
            id.ProcessId = pid;

            var sb = new StringBuilder(256);
            GetClassName(hwnd, sb, 256);
            id.ClassName = sb.ToString();

            int len = GetWindowTextLength(hwnd);
            if (len > 0)
            {
                var tb = new StringBuilder(len + 1);
                GetWindowText(hwnd, tb, tb.Capacity);
                id.TitlePattern = tb.ToString();
            }

            try
            {
                IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc != IntPtr.Zero)
                {
                    var exeSb = new StringBuilder(1024);
                    uint size = GetModuleFileNameEx(hProc, IntPtr.Zero, exeSb, 1024);
                    if (size > 0)
                        id.ExeName = System.IO.Path.GetFileName(exeSb.ToString());
                    CloseHandle(hProc);
                }
            }
            catch { }

            return id;
        }
    }

    public static class WindowHelper
    {
        /// <summary>
        /// Given a screen point, find the best top-level window to target.
        /// </summary>
        public static IntPtr GetTargetWindow(int x, int y)
        {
            IntPtr hwnd = WindowFromPoint(new POINT(x, y));
            if (hwnd == IntPtr.Zero) return IntPtr.Zero;

            // Walk up to root owner
            IntPtr root = GetAncestor(hwnd, GA_ROOTOWNER);
            if (root == IntPtr.Zero)
                root = GetAncestor(hwnd, GA_ROOT);
            if (root == IntPtr.Zero)
                root = hwnd;

            if (!ShouldProcess(root))
            {
                // Fallback to GA_ROOT
                root = GetAncestor(hwnd, GA_ROOT);
                if (root == IntPtr.Zero || !ShouldProcess(root))
                    return IntPtr.Zero;
            }

            return root;
        }

        /// <summary>
        /// Filter out windows we shouldn't touch.
        /// </summary>
        public static bool ShouldProcess(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            if (!IsWindowVisible(hwnd)) return false;

            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return false;

            // Check cloaked
            int cloaked = 0;
            DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
            if (cloaked != 0) return false;

            // Skip tiny windows (menus, tooltips)
            if (GetWindowRect(hwnd, out RECT rc))
            {
                if (rc.Width < 50 || rc.Height < 30) return false;
            }

            return true;
        }

        /// <summary>
        /// Get the DWM visible frame bounds (accounts for invisible resize borders).
        /// Falls back to GetWindowRect.
        /// </summary>
        public static RECT GetVisibleBounds(IntPtr hwnd)
        {
            int hr = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT rect, Marshal.SizeOf<RECT>());
            if (hr == 0) return rect;

            GetWindowRect(hwnd, out RECT fallback);
            return fallback;
        }

        /// <summary>
        /// Determine the title bar rect (top strip) from visible bounds.
        /// </summary>
        public static RECT GetTitleBarRect(IntPtr hwnd)
        {
            var bounds = GetVisibleBounds(hwnd);
            // Standard title bar height ~30-32px; we use a reasonable default
            int titleHeight = Math.Min(32, bounds.Height);
            var result = new RECT();
            result.Left = bounds.Left;
            result.Top = bounds.Top;
            result.Right = bounds.Right;
            result.Bottom = bounds.Top + titleHeight;
            return result;
        }

        /// <summary>
        /// Classify how this window should be colored.
        /// </summary>
        public static WindowColorMode Classify(IntPtr hwnd)
        {
            // Try DWM caption color first
            uint testColor = 0x00FF0000; // blue in COLORREF (BBGGRR)
            int hr = DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref testColor, sizeof(uint));
            if (hr == 0)
            {
                // Revert: set to DWMWA_COLOR_DEFAULT = 0xFFFFFFFF
                uint defaultColor = 0xFFFFFFFF;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref defaultColor, sizeof(uint));
                return WindowColorMode.DwmCaption;
            }

            // Check if it's a permission issue (E_ACCESSDENIED = 0x80070005)
            if (hr == unchecked((int)0x80070005))
                return WindowColorMode.Elevated;

            return WindowColorMode.Overlay;
        }

        /// <summary>
        /// Apply color via DWM caption attribute.
        /// </summary>
        public static bool ApplyDwmColor(IntPtr hwnd, System.Windows.Media.Color color)
        {
            // COLORREF is 0x00BBGGRR
            uint colorRef = (uint)(color.R | (color.G << 8) | (color.B << 16));
            int hr = DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref colorRef, sizeof(uint));
            if (hr != 0) return false;

            // Auto text color based on luminance
            double luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
            uint textColor = luminance < 128 ? 0x00FFFFFFu : 0x00000000u; // white or black
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref textColor, sizeof(uint));

            return true;
        }

        /// <summary>
        /// Reset DWM caption color to default.
        /// </summary>
        public static void ResetDwmColor(IntPtr hwnd)
        {
            uint defaultVal = 0xFFFFFFFF;
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref defaultVal, sizeof(uint));
            DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref defaultVal, sizeof(uint));
        }
    }

    public enum WindowColorMode
    {
        DwmCaption,  // Can set DWMWA_CAPTION_COLOR directly
        Overlay,     // Need overlay window
        Elevated     // Need elevated helper
    }
}
