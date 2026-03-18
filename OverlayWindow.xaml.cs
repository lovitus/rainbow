using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static Rainbow.NativeMethods;

namespace Rainbow
{
    public partial class OverlayWindow : Window
    {
        private IntPtr _targetHwnd;
        private IntPtr _locationHook;
        private WinEventDelegate? _locationHookProc;
        private Color _color;
        private IntPtr _myHwnd;
        private bool _win32Visible;

        private const int GWLP_HWNDPARENT = -8;

        public event Action<IntPtr>? Detached;

        public OverlayWindow()
        {
            InitializeComponent();
            ShowActivated = false; // CRITICAL: never steal activation
            SourceInitialized += OnSourceInitialized;
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            _myHwnd = new WindowInteropHelper(this).Handle;
            MakeClickThrough();

            // Set OWNER to target window — the OS guarantees owned windows
            // are always above their owner in z-order. This eliminates all
            // manual z-order management and the flicker it causes.
            if (_targetHwnd != IntPtr.Zero)
            {
                SetWindowLongPtr(_myHwnd, GWLP_HWNDPARENT, _targetHwnd);
            }
        }

        private void MakeClickThrough()
        {
            if (_myHwnd == IntPtr.Zero) return;
            int exStyle = GetWindowLong(_myHwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            SetWindowLongPtr(_myHwnd, GWL_EXSTYLE, (IntPtr)exStyle);
        }

        /// <summary>
        /// Apply 80% transparency (alpha=51) to the given color.
        /// </summary>
        private static Color ApplyOverlayAlpha(Color c)
        {
            return Color.FromArgb(51, c.R, c.G, c.B); // ~20% opaque = 80% transparent
        }

        public void Attach(IntPtr targetHwnd, Color color)
        {
            _targetHwnd = targetHwnd;
            _color = color;
            OverlayBorder.Background = new SolidColorBrush(ApplyOverlayAlpha(color));

            Show();
            UpdatePosition();
            InstallHooks();
        }

        public void UpdateColor(Color color)
        {
            _color = color;
            OverlayBorder.Background = new SolidColorBrush(ApplyOverlayAlpha(color));
        }

        public IntPtr TargetHwnd => _targetHwnd;

        /// <summary>
        /// Update overlay position to match target title bar.
        /// Z-order is managed by the OS via owner relationship — NEVER touched here.
        /// </summary>
        private void UpdatePosition()
        {
            if (_targetHwnd == IntPtr.Zero || _myHwnd == IntPtr.Zero) return;

            if (!IsWindowVisible(_targetHwnd) || IsIconic(_targetHwnd))
            {
                Win32Hide();
                return;
            }

            var rect = WindowHelper.GetTitleBarRect(_targetHwnd);
            if (rect.Width <= 0 || rect.Height <= 0) return;

            uint flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
            if (!_win32Visible) flags |= SWP_SHOWWINDOW;

            SetWindowPos(_myHwnd, IntPtr.Zero,
                rect.Left, rect.Top, rect.Width, rect.Height, flags);
            _win32Visible = true;
        }

        private void Win32Hide()
        {
            if (_win32Visible && _myHwnd != IntPtr.Zero)
            {
                SetWindowPos(_myHwnd, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
                _win32Visible = false;
            }
        }

        private void InstallHooks()
        {
            GetWindowThreadProcessId(_targetHwnd, out uint pid);

            // Hook for location/size/minimize/destroy of the TARGET process only.
            // No foreground hook needed — owner relationship handles z-order.
            _locationHookProc = new WinEventDelegate(LocationEventCallback);
            _locationHook = SetWinEventHook(
                EVENT_SYSTEM_MINIMIZESTART, EVENT_OBJECT_LOCATIONCHANGE,
                IntPtr.Zero, _locationHookProc,
                pid, 0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        }

        private void LocationEventCallback(IntPtr hWinEventHook, uint eventType,
            IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (hwnd != _targetHwnd) return;

            switch (eventType)
            {
                case EVENT_OBJECT_LOCATIONCHANGE:
                    Dispatcher.InvokeAsync(UpdatePosition);
                    break;
                case EVENT_SYSTEM_MINIMIZESTART:
                    Dispatcher.InvokeAsync(Win32Hide);
                    break;
                case EVENT_SYSTEM_MINIMIZEEND:
                    Dispatcher.InvokeAsync(UpdatePosition);
                    break;
                case EVENT_OBJECT_DESTROY:
                    Dispatcher.InvokeAsync(() => Detach());
                    break;
            }
        }

        public void Detach()
        {
            var target = _targetHwnd;
            _targetHwnd = IntPtr.Zero;
            UninstallHooks();
            Close();
            Detached?.Invoke(target);
        }

        private void UninstallHooks()
        {
            if (_locationHook != IntPtr.Zero)
            {
                UnhookWinEvent(_locationHook);
                _locationHook = IntPtr.Zero;
            }
            _locationHookProc = null;
        }

        protected override void OnClosed(EventArgs e)
        {
            UninstallHooks();
            base.OnClosed(e);
        }

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    }
}
