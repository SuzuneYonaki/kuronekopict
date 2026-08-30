using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KuronekoPict.Native;
using KuronekoPict.Services;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace KuronekoPict.Views
{
    public partial class SelectionOverlayWindow : Window
    {
        private Point _startPoint;
        private bool _isSelecting;
        private double _virtLeft;
        private double _virtTop;
        private double _virtWidth;
        private double _virtHeight;

        public SelectionOverlayWindow()
        {
            InitializeComponent();
            SetupBounds();
        }

        private void SetupBounds()
        {
            // マルチモニタ仮想スクリーン全体にウィンドウを配置
            _virtLeft = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            _virtTop = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            _virtWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            _virtHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

            this.Left = _virtLeft;
            this.Top = _virtTop;
            this.Width = _virtWidth;
            this.Height = _virtHeight;

            DimBackground.Width = _virtWidth;
            DimBackground.Height = _virtHeight;
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.RightButton == MouseButtonState.Pressed)
            {
                Close();
                return;
            }

            if (e.LeftButton == MouseButtonState.Pressed)
            {
                _startPoint = e.GetPosition(OverlayCanvas);
                _isSelecting = true;

                Canvas.SetLeft(SelectionBorder, _startPoint.X);
                Canvas.SetTop(SelectionBorder, _startPoint.Y);
                SelectionBorder.Width = 0;
                SelectionBorder.Height = 0;
                SelectionBorder.Visibility = Visibility.Visible;
            }
        }

        private void Window_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isSelecting) return;

            var currentPoint = e.GetPosition(OverlayCanvas);

            double x = Math.Min(_startPoint.X, currentPoint.X);
            double y = Math.Min(_startPoint.Y, currentPoint.Y);
            double w = Math.Abs(_startPoint.X - currentPoint.X);
            double h = Math.Abs(_startPoint.Y - currentPoint.Y);

            Canvas.SetLeft(SelectionBorder, x);
            Canvas.SetTop(SelectionBorder, y);
            SelectionBorder.Width = w;
            SelectionBorder.Height = h;
        }

        private void Window_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isSelecting) return;
            _isSelecting = false;

            double selLeft = Canvas.GetLeft(SelectionBorder);
            double selTop = Canvas.GetTop(SelectionBorder);
            double selWidth = SelectionBorder.Width;
            double selHeight = SelectionBorder.Height;

            this.Hide();

            if (selWidth > 5 && selHeight > 5)
            {
                // スクリーン物理ピクセル矩形を計算
                int captureX = (int)Math.Round(_virtLeft + selLeft);
                int captureY = (int)Math.Round(_virtTop + selTop);
                int captureW = (int)Math.Round(selWidth);
                int captureH = (int)Math.Round(selHeight);

                var rect = new Rectangle(captureX, captureY, captureW, captureH);

                try
                {
                    var bitmap = AppStateManager.Instance.CaptureService.CaptureRegion(rect);
                    _ = AppStateManager.Instance.ProcessBitmapAsync(bitmap, "ModeA", captureX, captureY);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"キャプチャ失敗: {ex.Message}", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        }
    }
}
