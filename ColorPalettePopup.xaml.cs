using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Rainbow
{
    public partial class ColorPalettePopup : Window
    {
        public event Action<Color>? ColorSelected;
        public event Action? ResetRequested;

        private bool _hueDragging;
        private double _currentHue;

        private static readonly string[] PresetColors = new[]
        {
            "#FF0000", "#FF5722", "#FF9800", "#FFC107", "#FFEB3B", "#8BC34A", "#4CAF50", "#009688",
            "#00BCD4", "#03A9F4", "#2196F3", "#3F51B5", "#673AB7", "#9C27B0", "#E91E63", "#795548",
            "#607D8B", "#9E9E9E", "#000000", "#FFFFFF", "#F44336", "#E040FB", "#7C4DFF", "#448AFF",
            "#18FFFF", "#69F0AE", "#EEFF41", "#FFD740", "#FF6E40", "#263238", "#37474F", "#455A64",
        };

        public ColorPalettePopup()
        {
            InitializeComponent();
            BuildPresetGrid();
        }

        private void BuildPresetGrid()
        {
            foreach (var hex in PresetColors)
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                var rect = new Border
                {
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(3),
                    Background = new SolidColorBrush(color),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(80, 80, 80)),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    ToolTip = hex
                };
                rect.MouseLeftButtonDown += (s, e) =>
                {
                    ColorSelected?.Invoke(color);
                    Hide();
                };
                ColorGrid.Children.Add(rect);
            }
        }

        private void HueCanvas_MouseDown(object sender, MouseButtonEventArgs e)
        {
            _hueDragging = true;
            HueCanvas.CaptureMouse();
            UpdateHueFromMouse(e.GetPosition(HueCanvas).X);
        }

        private void HueCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (_hueDragging)
                UpdateHueFromMouse(e.GetPosition(HueCanvas).X);
        }

        private void HueCanvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            _hueDragging = false;
            HueCanvas.ReleaseMouseCapture();
        }

        private void UpdateHueFromMouse(double x)
        {
            double w = HueCanvas.ActualWidth;
            if (w <= 0) return;
            x = Math.Clamp(x, 0, w);
            _currentHue = (x / w) * 360.0;

            Canvas.SetLeft(HueThumb, x - 2);

            var color = HsvToRgb(_currentHue, 1.0, 1.0);
            PreviewSwatch.Background = new SolidColorBrush(color);
            HexInput.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        private void HexInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                ApplyHex();
        }

        private void ApplyHexBtn_Click(object sender, RoutedEventArgs e) => ApplyHex();

        private void ApplyHex()
        {
            try
            {
                string text = HexInput.Text.Trim();
                if (!text.StartsWith("#")) text = "#" + text;
                var color = (Color)ColorConverter.ConvertFromString(text);
                PreviewSwatch.Background = new SolidColorBrush(color);
                ColorSelected?.Invoke(color);
                Hide();
            }
            catch { }
        }

        private void PreviewSwatch_Click(object sender, MouseButtonEventArgs e)
        {
            if (PreviewSwatch.Background is SolidColorBrush brush)
            {
                ColorSelected?.Invoke(brush.Color);
                Hide();
            }
        }

        private void ResetBtn_Click(object sender, RoutedEventArgs e)
        {
            ResetRequested?.Invoke();
            Hide();
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            Hide();
        }

        public static Color HsvToRgb(double h, double s, double v)
        {
            h = h % 360;
            double c = v * s;
            double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
            double m = v - c;
            double r, g, b;

            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }

            return Color.FromRgb(
                (byte)((r + m) * 255),
                (byte)((g + m) * 255),
                (byte)((b + m) * 255));
        }
    }
}
