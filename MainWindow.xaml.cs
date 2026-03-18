using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Rainbow.NativeMethods;
using Color = System.Windows.Media.Color;

namespace Rainbow
{
    public partial class MainWindow : Window
    {
        private TrayIconManager? _tray;
        private ColorPalettePopup? _palette;
        private Color _currentColor = Color.FromRgb(0x21, 0x96, 0xF3); // Material Blue

        private bool _isDragging;
        private IntPtr _highlightHwnd;
        private OverlayWindow? _dragHighlight; // Preview highlight while dragging

        // Active overlays keyed by target HWND
        private readonly Dictionary<IntPtr, OverlayWindow> _overlays = new();

        // Tracked DWM-colored windows
        private readonly Dictionary<IntPtr, Color> _dwmColoredWindows = new();

        // Window identities for persistence
        private readonly List<(WindowIdentity Id, Color Color, WindowColorMode Mode)> _rules = new();

        // WinEvent hook for detecting foreground changes (for auto-replay)
        private IntPtr _globalHook;
        private WinEventDelegate? _globalHookProc;

        public MainWindow()
        {
            InitializeComponent();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Set window icon (same rainbow icon used for tray)
            SetWindowIcon();

            // Position near top-right of primary screen
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 20;
            Top = wa.Top + 20;

            // Setup tray
            _tray = new TrayIconManager();
            _tray.Show(); // Show tray icon immediately on startup
            _tray.ShowRequested += () =>
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            };
            _tray.ExitRequested += () =>
            {
                CleanupAll();
                _tray.Dispose();
                Application.Current.Shutdown();
            };

            // Setup palette
            _palette = new ColorPalettePopup();
            _palette.ColorSelected += OnColorSelected;
            _palette.ResetRequested += OnResetRequested;

            // Install global foreground hook for auto-replay
            _globalHookProc = GlobalWinEventCallback;
            _globalHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND,
                IntPtr.Zero, _globalHookProc,
                0, 0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        }

        private void SetWindowIcon()
        {
            try
            {
                // Create a 32x32 rainbow-stripe icon programmatically
                using var bmp = new System.Drawing.Bitmap(32, 32);
                using var g = System.Drawing.Graphics.FromImage(bmp);
                g.Clear(System.Drawing.Color.Transparent);
                System.Drawing.Color[] stripes = {
                    System.Drawing.Color.FromArgb(244, 67, 54),
                    System.Drawing.Color.FromArgb(255, 152, 0),
                    System.Drawing.Color.FromArgb(255, 235, 59),
                    System.Drawing.Color.FromArgb(76, 175, 80),
                    System.Drawing.Color.FromArgb(33, 150, 243),
                    System.Drawing.Color.FromArgb(156, 39, 176)
                };
                int stripeH = 32 / stripes.Length;
                for (int i = 0; i < stripes.Length; i++)
                {
                    using var brush = new System.Drawing.SolidBrush(stripes[i]);
                    g.FillRectangle(brush, 2, 2 + i * stripeH, 28, stripeH);
                }
                IntPtr hIcon = bmp.GetHicon();
                var iconSource = Imaging.CreateBitmapSourceFromHIcon(
                    hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                iconSource.Freeze();
                Icon = iconSource;
            }
            catch { }
        }

        #region Window Chrome

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && !_isDragging && !DragHandle.IsMouseOver)
                DragMove();
        }

        private void MinBtn_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_isDragging) return;
            MinimizeToTray();
        }

        private void CloseBtn_Click(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (_isDragging) return;
            MinimizeToTray();
        }

        private void MinimizeToTray()
        {
            Hide();
        }

        #endregion

        #region Color Palette

        private void ColorBtn_MouseEnter(object sender, MouseEventArgs e)
        {
            if (_isDragging) return;
            if (_palette == null || _palette.IsVisible) return;

            // Determine where to open the palette: left or above
            var screenPos = ColorBtn.PointToScreen(new Point(0, 0));
            double paletteWidth = 230;
            double paletteHeight = 280;

            double left, top;

            // Try left first
            if (screenPos.X - paletteWidth - 4 >= 0)
            {
                left = screenPos.X - paletteWidth - 4;
                top = screenPos.Y - 10;
            }
            else
            {
                // Open above
                left = screenPos.X - 10;
                top = screenPos.Y - paletteHeight - 4;
            }

            _palette.Left = left;
            _palette.Top = top;
            _palette.Width = paletteWidth;
            _palette.Height = paletteHeight;
            _palette.Show();
            _palette.Activate();
        }

        private void OnColorSelected(Color color)
        {
            _currentColor = color;
            ColorBtn.Background = new SolidColorBrush(color);
        }

        private void OnResetRequested()
        {
            // Reset all colored windows
            foreach (var kv in _dwmColoredWindows.ToList())
            {
                WindowHelper.ResetDwmColor(kv.Key);
            }
            _dwmColoredWindows.Clear();

            foreach (var kv in _overlays.ToList())
            {
                kv.Value.Detach();
            }
            _overlays.Clear();
            _rules.Clear();
        }

        #endregion

        #region Drag Handle

        private void DragHandle_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            _isDragging = true;
            _highlightHwnd = IntPtr.Zero;
            DragHandle.CaptureMouse();
            Mouse.OverrideCursor = Cursors.Cross;
            e.Handled = true;
        }

        private void DragHandle_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;

            GetCursorPos(out POINT pt);
            IntPtr target = WindowHelper.GetTargetWindow(pt.X, pt.Y);

            // Exclude our own windows
            var myHwnd = new WindowInteropHelper(this).Handle;
            if (target == myHwnd) target = IntPtr.Zero;
            if (_palette != null && _palette.IsVisible)
            {
                var palHwnd = new WindowInteropHelper(_palette).Handle;
                if (target == palHwnd) target = IntPtr.Zero;
            }

            if (target != _highlightHwnd)
            {
                // Remove old highlight
                _dragHighlight?.Close();
                _dragHighlight = null;

                _highlightHwnd = target;

                if (target != IntPtr.Zero)
                {
                    // Show preview highlight — set geometry BEFORE Show to avoid flicker
                    var titleRect = WindowHelper.GetTitleBarRect(target);
                    _dragHighlight = new OverlayWindow();
                    _dragHighlight.Left = titleRect.Left;
                    _dragHighlight.Top = titleRect.Top;
                    _dragHighlight.Width = titleRect.Width;
                    _dragHighlight.Height = titleRect.Height;
                    var previewColor = Color.FromArgb(51, _currentColor.R, _currentColor.G, _currentColor.B);
                    _dragHighlight.OverlayBorder.Background = new SolidColorBrush(previewColor);
                    _dragHighlight.Topmost = true; // preview is always on top during drag
                    _dragHighlight.Show(); // ShowActivated=false prevents stealing focus
                }
            }

            e.Handled = true;
        }

        private void DragHandle_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            DragHandle.ReleaseMouseCapture();
            Mouse.OverrideCursor = null;

            _dragHighlight?.Close();
            _dragHighlight = null;

            if (_highlightHwnd != IntPtr.Zero)
            {
                ApplyColorToWindow(_highlightHwnd, _currentColor);
            }

            _highlightHwnd = IntPtr.Zero;
            e.Handled = true;
        }

        #endregion

        #region Apply Color Logic

        private void ApplyColorToWindow(IntPtr hwnd, Color color)
        {
            var mode = WindowHelper.Classify(hwnd);

            switch (mode)
            {
                case WindowColorMode.DwmCaption:
                    if (WindowHelper.ApplyDwmColor(hwnd, color))
                    {
                        _dwmColoredWindows[hwnd] = color;
                        // Remove overlay if one exists
                        if (_overlays.TryGetValue(hwnd, out var old))
                        {
                            old.Detach();
                            _overlays.Remove(hwnd);
                        }
                    }
                    else
                    {
                        // Fallback to overlay
                        CreateOrUpdateOverlay(hwnd, color);
                    }
                    break;

                case WindowColorMode.Overlay:
                    CreateOrUpdateOverlay(hwnd, color);
                    break;

                case WindowColorMode.Elevated:
                    // For elevated windows, try overlay first (it may still work)
                    CreateOrUpdateOverlay(hwnd, color);
                    break;
            }

            // Save rule for persistence
            var identity = WindowIdentity.FromHwnd(hwnd);
            _rules.RemoveAll(r => r.Id.Hwnd == hwnd);
            _rules.Add((identity, color, mode));
        }

        private void CreateOrUpdateOverlay(IntPtr hwnd, Color color)
        {
            if (_overlays.TryGetValue(hwnd, out var existing))
            {
                try
                {
                    if (existing.TargetHwnd != IntPtr.Zero)
                    {
                        existing.UpdateColor(color);
                        return;
                    }
                }
                catch { }
                // Stale or dead overlay — remove and recreate
                _overlays.Remove(hwnd);
            }

            var overlay = new OverlayWindow();
            overlay.Detached += OnOverlayDetached;
            overlay.Attach(hwnd, color);
            _overlays[hwnd] = overlay;
        }

        private void OnOverlayDetached(IntPtr targetHwnd)
        {
            _overlays.Remove(targetHwnd);
        }

        #endregion

        #region Auto-Replay (Foreground / Window Recreation)

        private void GlobalWinEventCallback(IntPtr hWinEventHook, uint eventType,
            IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (hwnd == IntPtr.Zero) return;
            if (eventType == EVENT_SYSTEM_FOREGROUND || eventType == EVENT_SYSTEM_MINIMIZEEND)
            {
                Dispatcher.InvokeAsync(() => TryReplayForWindow(hwnd));
            }
        }

        private void TryReplayForWindow(IntPtr hwnd)
        {
            // Check if this hwnd is already tracked with DWM color
            if (_dwmColoredWindows.ContainsKey(hwnd))
            {
                // Re-apply (some apps reset on focus)
                WindowHelper.ApplyDwmColor(hwnd, _dwmColoredWindows[hwnd]);
                return;
            }

            // Check rules by identity match (for recreated windows)
            GetWindowThreadProcessId(hwnd, out uint pid);
            var sb = new System.Text.StringBuilder(256);
            GetClassName(hwnd, sb, 256);
            string cls = sb.ToString();

            string exeName = "";
            try
            {
                IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc != IntPtr.Zero)
                {
                    var exeSb = new System.Text.StringBuilder(1024);
                    if (GetModuleFileNameEx(hProc, IntPtr.Zero, exeSb, 1024) > 0)
                        exeName = System.IO.Path.GetFileName(exeSb.ToString());
                    CloseHandle(hProc);
                }
            }
            catch { }

            foreach (var rule in _rules)
            {
                if (rule.Id.Hwnd == hwnd) continue; // Already handled above
                if (rule.Id.ClassName == cls && rule.Id.ExeName == exeName)
                {
                    // Match found - re-apply
                    ApplyColorToWindow(hwnd, rule.Color);
                    break;
                }
            }
        }

        #endregion

        #region Cleanup

        private void CleanupAll()
        {
            if (_globalHook != IntPtr.Zero)
            {
                UnhookWinEvent(_globalHook);
                _globalHook = IntPtr.Zero;
            }
            _globalHookProc = null;

            foreach (var kv in _dwmColoredWindows)
                WindowHelper.ResetDwmColor(kv.Key);
            _dwmColoredWindows.Clear();

            foreach (var kv in _overlays)
                kv.Value.Detach();
            _overlays.Clear();

            _dragHighlight?.Close();
            _palette?.Close();
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Don't actually close, minimize to tray
            e.Cancel = true;
            MinimizeToTray();
        }

        #endregion
    }
}
