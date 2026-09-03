using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using KuronekoPict.Models;
using KuronekoPict.Native;
using KuronekoPict.Services;

namespace KuronekoPict.Views
{
    public partial class ResultDisplayOverlay : Window
    {
        private IntPtr _hwnd = IntPtr.Zero;
        public bool IsClickThroughEnabled { get; private set; } = false;
        private bool _isInitialized = false;
        private readonly DispatcherTimer _saveDebounceTimer;
        private OcrResultItem? _currentResult;

        // 再利用可能なブラシインスタンス (縁線なし・フラットマスク)
        private static readonly SolidColorBrush CardBubbleBgBrush = new(System.Windows.Media.Color.FromArgb(0xF2, 0x12, 0x15, 0x20));
        private static readonly CornerRadius CardBubbleRadius = new(6);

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
            this.Width = Math.Max(280, config.OverlayWidth);
            this.Height = Math.Max(150, config.OverlayHeight);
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
                _currentResult = item;

                TxtTranslated.Text = item.TranslatedText;
                TxtOriginal.Text = item.OriginalText;
                ModeBadge.Text = $"[{item.TriggerMode}]";

                RenderCardFlowLayout(item);

                if (!this.IsVisible && AppStateManager.Instance.Config.EnableOverlay)
                {
                    this.Show();
                }
            });
        }

        /// <summary>
        /// カード型ではインプレース（画面の散らばった絶対座標）に過度に拘束されず、
        /// 文字の起点（先頭）からの文章のつながり・段落フローを重視して滑らかに写し出します。
        /// </summary>
        public void RenderCardFlowLayout(OcrResultItem item)
        {
            CardFlowPanel.Children.Clear();

            var validLines = item.Lines?.Where(l => !string.IsNullOrWhiteSpace(l.TranslatedText)).ToList();
            if (validLines == null || validLines.Count == 0)
            {
                // 行情報がない場合はテキストビューに切り替え
                FlowScrollViewer.Visibility = Visibility.Collapsed;
                TextScrollViewer.Visibility = Visibility.Visible;
                ToggleViewMode.IsChecked = false;
                ToggleViewMode.Content = "📄 全文";
                return;
            }

            if (ToggleViewMode.IsChecked == true)
            {
                FlowScrollViewer.Visibility = Visibility.Visible;
                TextScrollViewer.Visibility = Visibility.Collapsed;
            }
            else
            {
                FlowScrollViewer.Visibility = Visibility.Collapsed;
                TextScrollViewer.Visibility = Visibility.Visible;
                return;
            }

            // 行を行番号・Y座標順にソートし、段落（または自然な文章ブロック）としてまとめる
            var sortedLines = validLines.OrderBy(l => l.Y).ThenBy(l => l.X).ToList();

            // 文章の起点からのつながり重視:
            // 各行を独立した散乱バブルにするのではなく、起点から左揃えで美しく整頓されたブロックを形成
            double baseFontSize = Math.Clamp(TxtTranslated.FontSize, 12, 32);

            foreach (var line in sortedLines)
            {
                var border = new Border
                {
                    Background = CardBubbleBgBrush,
                    BorderThickness = new Thickness(0),
                    CornerRadius = CardBubbleRadius,
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 6),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
                };

                var textBlock = new TextBlock
                {
                    Text = line.TranslatedText.TrimEnd(' ', '\t', '\r', '\n', '\u3000', '\u00A0'),
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = baseFontSize,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = baseFontSize * 1.35
                };

                border.Child = textBlock;
                CardFlowPanel.Children.Add(border);
            }
        }

        private void ToggleViewMode_Click(object sender, RoutedEventArgs e)
        {
            if (ToggleViewMode.IsChecked == true)
            {
                ToggleViewMode.Content = "📖 文章フロー";
                FlowScrollViewer.Visibility = Visibility.Visible;
                TextScrollViewer.Visibility = Visibility.Collapsed;
                if (_currentResult != null)
                {
                    RenderCardFlowLayout(_currentResult);
                }
            }
            else
            {
                ToggleViewMode.Content = "📄 全文";
                FlowScrollViewer.Visibility = Visibility.Collapsed;
                TextScrollViewer.Visibility = Visibility.Visible;
            }
        }

        public void ClearResult()
        {
            Dispatcher.Invoke(() =>
            {
                TxtTranslated.Text = string.Empty;
                TxtOriginal.Text = string.Empty;
                CardFlowPanel.Children.Clear();
                _currentResult = null;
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

                if (_currentResult != null && FlowScrollViewer.Visibility == Visibility.Visible)
                {
                    RenderCardFlowLayout(_currentResult);
                }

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
            if (_currentResult != null && FlowScrollViewer.Visibility == Visibility.Visible)
            {
                RenderCardFlowLayout(_currentResult);
            }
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
