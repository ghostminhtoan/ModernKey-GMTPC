using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ModernKey
{
    public partial class RegionSelectorWindow : Window
    {
        private System.Windows.Point _startPoint;
        private bool _isDragging;

        public Rectangle? SelectedScreenRect { get; private set; }

        public RegionSelectorWindow()
        {
            InitializeComponent();

            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            MouseLeftButtonDown += RegionSelectorWindow_MouseLeftButtonDown;
            MouseMove += RegionSelectorWindow_MouseMove;
            MouseLeftButtonUp += RegionSelectorWindow_MouseLeftButtonUp;
            KeyDown += RegionSelectorWindow_KeyDown;
        }

        private void RegionSelectorWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                SelectedScreenRect = null;
                DialogResult = false;
                Close();
            }
        }

        private void RegionSelectorWindow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _startPoint = e.GetPosition(RootCanvas);
            _isDragging = true;
            SelectionBorder.Visibility = Visibility.Visible;
            Canvas.SetLeft(SelectionBorder, _startPoint.X);
            Canvas.SetTop(SelectionBorder, _startPoint.Y);
            SelectionBorder.Width = 0;
            SelectionBorder.Height = 0;
            CaptureMouse();
        }

        private void RegionSelectorWindow_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;

            System.Windows.Point current = e.GetPosition(RootCanvas);
            double x = Math.Min(_startPoint.X, current.X);
            double y = Math.Min(_startPoint.Y, current.Y);
            double w = Math.Abs(current.X - _startPoint.X);
            double h = Math.Abs(current.Y - _startPoint.Y);

            Canvas.SetLeft(SelectionBorder, x);
            Canvas.SetTop(SelectionBorder, y);
            SelectionBorder.Width = w;
            SelectionBorder.Height = h;

            HintText.Text = string.Format("Vùng chọn: {0} x {1} (Thả chuột để dịch, ESC để hủy)", (int)w, (int)h);
        }

        private void RegionSelectorWindow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            ReleaseMouseCapture();

            System.Windows.Point endPoint = e.GetPosition(RootCanvas);
            double x = Math.Min(_startPoint.X, endPoint.X);
            double y = Math.Min(_startPoint.Y, endPoint.Y);
            double w = Math.Abs(endPoint.X - _startPoint.X);
            double h = Math.Abs(endPoint.Y - _startPoint.Y);

            if (w < 15 || h < 15)
            {
                SelectedScreenRect = null;
                DialogResult = false;
                Close();
                return;
            }

            PresentationSource source = PresentationSource.FromVisual(this);
            double dpiX = 1.0;
            double dpiY = 1.0;
            if (source != null && source.CompositionTarget != null)
            {
                dpiX = source.CompositionTarget.TransformToDevice.M11;
                dpiY = source.CompositionTarget.TransformToDevice.M22;
            }

            int screenX = (int)Math.Round((Left + x) * dpiX);
            int screenY = (int)Math.Round((Top + y) * dpiY);
            int screenW = (int)Math.Round(w * dpiX);
            int screenH = (int)Math.Round(h * dpiY);

            SelectedScreenRect = new Rectangle(screenX, screenY, screenW, screenH);
            DialogResult = true;
            Close();
        }
    }
}
