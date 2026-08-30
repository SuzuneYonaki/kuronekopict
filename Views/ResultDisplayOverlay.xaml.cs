using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using KuronekoPict.Models;
using KuronekoPict.Native;
using KuronekoPict.Services;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace KuronekoPict.Views
{
    public partial class ResultDisplayOverlay : Window
    {
        private IntPtr _hwnd = IntPtr.Zero;
        public bool IsClickThroughEnabled { get; private set; } = false;
        private bool _isInitialized = false;
        private readonly DispatcherTimer _saveDebounceTimer;

        public ResultDisplayOverlay()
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

            AppStateManager.Instance.CurrentResultChanged += OnCurrentResultChanged;
            AppStateManager.Instance.ProcessingStateChanged += OnProcessingStateChanged;
        }

        private void ApplySavedBounds()
        {
            var config = AppStateManager.Instance.Config;
            this.Left = config.OverlayX;
            this.Top = config.OverlayY;
            this.Width = Math.Max(250, config.OverlayWidth);
            this.Height = Math.Max(120, config.OverlayHeight);
            TxtTranslated.FontSize = Math.Max(10, config.FontSize);
            _isInitialized = true;
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle | NativeMethods.WS_EX_TOOLWINDOW));
        }

        private void OnProcessingStateChanged(object? sender, bool isProcessing)
        {
            Dispatcher.Invoke(() =>
            {
                ProcessingIndicator.Visibility = isProcessing ? Visibility.Visible : Visibility.Collapsed;
            });
        }

        private void OnCurrentResultChanged(object? sender, OcrResultItem? item)
        {
            Dispatcher.Invoke(() =>
            {
                if (item == null) return;

                TxtTranslated.Text = item.TranslatedText;
                TxtOriginal.Text = item.OriginalText;
                ModeBadge.Text = $"[{item.TriggerMode}]";

                if (!this.IsVisible && AppStateManager.Instance.Config.EnableOverlay)
                {
                    this.Show();
                }
            });
        }

        public void ClearResult()
        {
            Dispatcher.Invoke(() =>
            {
                TxtTranslated.Text = string.Empty;
                TxtOriginal.Text = string.Empty;
                this.Hide();
            });
        }

        private void RootBorder_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                var src = e.OriginalSource as DependencyObject;
                if (!IsInteractiveElement(src))
                {
                    this.DragMove();
                }
            }
        }

        private static bool IsInteractiveElement(DependencyObject? obj)
        {
            while (obj != null && obj is not Window)
            {
                if (obj is System.Windows.Controls.Primitives.ButtonBase ||
                    obj is System.Windows.Controls.Primitives.ScrollBar ||
                    obj is System.Windows.Controls.Expander)
                {
                    return true;
                }
                // TextBox上でのクリックはテキスト選択を優先
                if (obj is System.Windows.Controls.TextBox)
                {
                    return true;
                }
                obj = System.Windows.Media.VisualTreeHelper.GetParent(obj);
            }
            return false;
        }

        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // Ctrl + Alt + マウスホイールでフォントサイズ動的拡大/縮小
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                double change = e.Delta > 0 ? 1.5 : -1.5;
                double newSize = Math.Clamp(TxtTranslated.FontSize + change, 10, 50);
                TxtTranslated.FontSize = newSize;

                var config = AppStateManager.Instance.Config;
                config.FontSize = newSize;
                config.Save();

                e.Handled = true;
            }
        }

        private void ToggleClickThrough_Checked(object sender, RoutedEventArgs e)
        {
            EnableClickThrough();
        }

        private void ToggleClickThrough_Unchecked(object sender, RoutedEventArgs e)
        {
            DisableClickThrough();
        }

        public void ToggleClickThroughMode()
        {
            if (IsClickThroughEnabled)
            {
                DisableClickThrough();
            }
            else
            {
                EnableClickThrough();
            }
        }

        public void EnableClickThrough()
        {
            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.EnableClickThrough(_hwnd);
                IsClickThroughEnabled = true;
                RootBorder.Opacity = 0.75;
                ClickThroughBadge.Visibility = Visibility.Visible;
                ToggleClickThrough.IsChecked = true;
            }
        }

        public void DisableClickThrough()
        {
            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.DisableClickThrough(_hwnd);
                IsClickThroughEnabled = false;
                RootBorder.Opacity = 1.0;
                ClickThroughBadge.Visibility = Visibility.Collapsed;
                ToggleClickThrough.IsChecked = false;
            }
        }

        private void Window_MouseEnter(object sender, MouseEventArgs e)
        {
            RootBorder.BorderBrush = System.Windows.Media.Brushes.DeepSkyBlue;
        }

        private void Window_MouseLeave(object sender, MouseEventArgs e)
        {
            RootBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
        }

        private void BtnPrev_Click(object sender, RoutedEventArgs e)
        {
            AppStateManager.Instance.ShowPreviousResult();
        }

        private void BtnNext_Click(object sender, RoutedEventArgs e)
        {
            AppStateManager.Instance.ShowNextResult();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Hide();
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
            config.OverlayX = this.Left;
            config.OverlayY = this.Top;
            config.OverlayWidth = this.Width;
            config.OverlayHeight = this.Height;
            config.Save();
        }

        public void ResetPosition()
        {
            this.Left = (SystemParameters.PrimaryScreenWidth - 500) / 2;
            this.Top = (SystemParameters.PrimaryScreenHeight - 200) / 2;
            this.Width = 500;
            this.Height = 200;
            FlushBoundsToConfig();
        }
    }
}
