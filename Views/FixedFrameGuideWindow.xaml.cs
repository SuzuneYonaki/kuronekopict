using System;
using System.Drawing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using KuronekoPict.Native;
using KuronekoPict.Services;

namespace KuronekoPict.Views
{
    public partial class FixedFrameGuideWindow : Window
    {
        private bool _isInitialized = false;
        private readonly DispatcherTimer _saveDebounceTimer;

        public FixedFrameGuideWindow()
        {
            InitializeComponent();

            _saveDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(500)
            };
            _saveDebounceTimer.Tick += (s, e) =>
            {
                _saveDebounceTimer.Stop();
                FlushBoundsToConfig();
            };

            ApplySavedBounds();
        }

        private void ApplySavedBounds()
        {
            var config = AppStateManager.Instance.Config;
            this.Left = config.FixedFrameX;
            this.Top = config.FixedFrameY;
            this.Width = Math.Max(100, config.FixedFrameWidth);
            this.Height = Math.Max(80, config.FixedFrameHeight);
            _isInitialized = true;
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            // ToolWindow スタイルを設定してAlt+Tab等から除外
            var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle | NativeMethods.WS_EX_TOOLWINDOW));
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                this.DragMove();
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            HideFrame();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape)
            {
                HideFrame();
            }
        }

        public void HideFrame()
        {
            this.Hide();
            AppStateManager.Instance.Config.IsFixedFrameVisible = false;
            FlushBoundsToConfig();
        }

        private void Window_LocationChanged(object sender, EventArgs e)
        {
            RequestSaveBounds();
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RequestSaveBounds();
        }

        private void RequestSaveBounds()
        {
            if (!_isInitialized) return;
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Start();
        }

        private void FlushBoundsToConfig()
        {
            if (!_isInitialized) return;
            var config = AppStateManager.Instance.Config;
            config.FixedFrameX = this.Left;
            config.FixedFrameY = this.Top;
            config.FixedFrameWidth = this.Width;
            config.FixedFrameHeight = this.Height;
            config.Save();
        }

        /// <summary>
        /// 固定枠の内側（タイトルバーや枠線を除いた純粋なターゲット領域）をキャプチャしてBitmapを返します。
        /// </summary>
        public Bitmap CaptureInnerArea()
        {
            double borderThickness = 3;
            double titleBarHeight = 26;

            double innerLeft = this.Left + borderThickness;
            double innerTop = this.Top + titleBarHeight;
            double innerWidth = this.Width - (borderThickness * 2);
            double innerHeight = this.Height - titleBarHeight - borderThickness;

            if (innerWidth <= 0 || innerHeight <= 0)
            {
                throw new InvalidOperationException("固定枠のサイズが小さすぎます。");
            }

            var rect = new Rectangle((int)Math.Round(innerLeft), (int)Math.Round(innerTop), (int)Math.Round(innerWidth), (int)Math.Round(innerHeight));
            return AppStateManager.Instance.CaptureService.CaptureRegion(rect);
        }

        public void ResetPosition()
        {
            this.Left = (SystemParameters.PrimaryScreenWidth - 600) / 2;
            this.Top = (SystemParameters.PrimaryScreenHeight - 400) / 2;
            this.Width = 600;
            this.Height = 400;
            FlushBoundsToConfig();
        }
    }
}
