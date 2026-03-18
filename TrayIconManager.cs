using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rainbow
{
    /// <summary>
    /// Manages the system tray (NotifyIcon) using WinForms interop.
    /// </summary>
    public class TrayIconManager : IDisposable
    {
        private NotifyIcon _notifyIcon;
        public event Action? ShowRequested;
        public event Action? ExitRequested;

        public TrayIconManager()
        {
            _notifyIcon = new NotifyIcon
            {
                Text = "Rainbow – Title Bar Colorizer",
                Visible = false
            };

            // Generate a small rainbow icon programmatically
            _notifyIcon.Icon = CreateRainbowIcon();

            _notifyIcon.DoubleClick += (s, e) => ShowRequested?.Invoke();

            var menu = new ContextMenuStrip();
            menu.Items.Add("Show", null, (s, e) => ShowRequested?.Invoke());
            menu.Items.Add("-");
            menu.Items.Add("Exit", null, (s, e) => ExitRequested?.Invoke());
            _notifyIcon.ContextMenuStrip = menu;
        }

        public void Show()
        {
            _notifyIcon.Visible = true;
        }

        public void Hide()
        {
            _notifyIcon.Visible = false;
        }

        private static Icon CreateRainbowIcon()
        {
            using var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            g.Clear(System.Drawing.Color.Transparent);

            // Draw a small colored square with rainbow stripes
            System.Drawing.Color[] colors = {
                System.Drawing.Color.Red,
                System.Drawing.Color.Orange,
                System.Drawing.Color.Yellow,
                System.Drawing.Color.Green,
                System.Drawing.Color.DodgerBlue,
                System.Drawing.Color.BlueViolet
            };

            int stripeH = 16 / colors.Length;
            for (int i = 0; i < colors.Length; i++)
            {
                using var brush = new SolidBrush(colors[i]);
                g.FillRectangle(brush, 1, 1 + i * stripeH, 14, stripeH);
            }

            // Round corners illusion: clear corners
            bmp.SetPixel(0, 0, System.Drawing.Color.Transparent);
            bmp.SetPixel(15, 0, System.Drawing.Color.Transparent);
            bmp.SetPixel(0, 15, System.Drawing.Color.Transparent);
            bmp.SetPixel(15, 15, System.Drawing.Color.Transparent);

            return Icon.FromHandle(bmp.GetHicon());
        }

        public void Dispose()
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
    }
}
