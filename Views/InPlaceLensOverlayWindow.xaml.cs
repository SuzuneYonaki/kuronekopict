using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using KuronekoPict.Models;
using KuronekoPict.Native;
using KuronekoPict.Services;

namespace KuronekoPict.Views
{
    public partial class InPlaceLensOverlayWindow : Window
    {
        private bool _isLensEnabled = true;
        private OcrResultItem? _currentResult;

        // 再利用可能なブラシインスタンス (GPU & メモリ最適化)
        private static readonly SolidColorBrush BubbleBackgroundBrush = new(System.Windows.Media.Color.FromArgb(0xF6, 0x12, 0x15, 0x20));
        private static readonly SolidColorBrush BubbleBorderBrush = new(System.Windows.Media.Color.FromArgb(0xCC, 0x00, 0xD2, 0xFF));
        private static readonly Thickness BubbleThickness = new(1.5);
        private static readonly CornerRadius BubbleRadius = new(4);

        public InPlaceLensOverlayWindow()
        {
            InitializeComponent();
            // 初期状態はサイズ 0 で非表示
            this.Left = 0;
            this.Top = 0;
            this.Width = 10;
            this.Height = 10;
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE,
                new IntPtr(exStyle | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE));
        }

        /// <summary>
        /// 検出されたテキスト群の最小外接矩形に合わせてウィンドウを瞬時にフィットさせ、超低負荷でインプレース描画します。
        /// ディスプレイ枠からはみ出さないよう座標とサイズを厳密にクランプ・伸長します。
        /// </summary>
        public void RenderLensBlocks(OcrResultItem item)
        {
            _currentResult = item;

            Dispatcher.Invoke(() =>
            {
                LensCanvas.Children.Clear();

                if (!_isLensEnabled || item.Lines == null || item.Lines.Count == 0)
                {
                    this.Hide();
                    return;
                }

                var config = AppStateManager.Instance.Config;
                double scale = Math.Clamp(config.LensScale, 0.5, 3.0);

                var validLines = item.Lines.Where(l => !string.IsNullOrWhiteSpace(l.TranslatedText)).ToList();
                if (validLines.Count == 0)
                {
                    this.Hide();
                    return;
                }

                // 1. 対象ディスプレイの作業領域を取得 (ディスプレイ枠はみ出し防止用)
                var screens = Screen.AllScreens;
                int targetIdx = (config.TargetMonitorIndex >= 0 && config.TargetMonitorIndex < screens.Length) ? config.TargetMonitorIndex : 0;
                var targetScreen = screens[targetIdx];
                var sBounds = targetScreen.Bounds;

                double screenLeft = sBounds.Left;
                double screenTop = sBounds.Top;
                double screenRight = sBounds.Right;
                double screenBottom = sBounds.Bottom;
                double screenWidth = sBounds.Width;
                double screenHeight = sBounds.Height;

                // 2. テキスト全体の絶対座標バウンディングボックスを計算
                double minX = double.MaxValue;
                double minY = double.MaxValue;
                double maxX = double.MinValue;
                double maxY = double.MinValue;

                foreach (var line in validLines)
                {
                    double absX = item.CaptureOriginX + line.X;
                    double absY = item.CaptureOriginY + line.Y;
                    double absRight = absX + (line.Width * scale);
                    double absBottom = absY + (line.Height * scale);

                    minX = Math.Min(minX, absX);
                    minY = Math.Min(minY, absY);
                    maxX = Math.Max(maxX, absRight);
                    maxY = Math.Max(maxY, absBottom);
                }

                // 余白（マージン）をスケーリングに合わせて確保
                double margin = 20 * scale;
                double rawLeft = minX - margin;
                double rawTop = minY - margin;
                double rawWidth = (maxX - minX) + (margin * 2) + (80 * scale);
                double rawHeight = (maxY - minY) + (margin * 2) + (40 * scale);

                // ディスプレイ境界内へクランプ（はみ出し防止）
                double winWidth = Math.Min(rawWidth, screenWidth);
                double winHeight = Math.Min(rawHeight, screenHeight);
                double winLeft = Math.Clamp(rawLeft, screenLeft, screenRight - winWidth);
                double winTop = Math.Clamp(rawTop, screenTop, screenBottom - winHeight);

                // ウィンドウサイズ・位置を適用
                this.Left = winLeft;
                this.Top = winTop;
                this.Width = winWidth;
                this.Height = winHeight;
                LensCanvas.Width = winWidth;
                LensCanvas.Height = winHeight;

                // 3. 各テキストブロックを配置 (間隔・隙間を埋めるスマートマスク & スケール適用)
                var bubblePadding = new Thickness(8 * scale, 3 * scale, 8 * scale, 3 * scale);

                foreach (var line in validLines)
                {
                    double absX = item.CaptureOriginX + line.X;
                    double absY = item.CaptureOriginY + line.Y;

                    // ウィンドウ内の相対座標
                    double relX = absX - winLeft;
                    double relY = absY - winTop;

                    // フォントサイズを行の高さとスケール倍率に合わせて最適化 (最小10pt, 最大72pt)
                    double baseFontSize = Math.Clamp(line.Height * 0.76, 12, 40);
                    double fontSize = Math.Clamp(baseFontSize * scale, 10, 72);

                    // バブル幅の計算（画面幅を超えないようにクランプ）
                    double bubbleWidth = Math.Min(Math.Max((line.Width + 16) * scale, 40 * scale), winWidth - 10);

                    var border = new Border
                    {
                        Background = BubbleBackgroundBrush,
                        BorderBrush = BubbleBorderBrush,
                        BorderThickness = BubbleThickness,
                        CornerRadius = BubbleRadius,
                        Padding = bubblePadding,
                        MinWidth = bubbleWidth,
                        MaxWidth = winWidth - 10
                    };

                    var textBlock = new TextBlock
                    {
                        Text = line.TranslatedText,
                        Foreground = System.Windows.Media.Brushes.White,
                        FontSize = fontSize,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    };

                    border.Child = textBlock;

                    // ウィンドウ枠からはみ出さないように配置座標をクランプ
                    double posX = Math.Clamp(relX - (6 * scale), 0, Math.Max(0, winWidth - bubbleWidth));
                    double posY = Math.Clamp(relY - (3 * scale), 0, Math.Max(0, winHeight - 30));

                    Canvas.SetLeft(border, posX);
                    Canvas.SetTop(border, posY);

                    LensCanvas.Children.Add(border);
                }

                if (LensCanvas.Children.Count > 0)
                {
                    this.Show();
                }
                else
                {
                    this.Hide();
                }
            });
        }

        public void ChangeScale(double delta)
        {
            Dispatcher.Invoke(() =>
            {
                var config = AppStateManager.Instance.Config;
                double newScale = Math.Round(Math.Clamp(config.LensScale + delta, 0.5, 3.0), 2);
                if (Math.Abs(config.LensScale - newScale) < 0.01) return;

                config.LensScale = newScale;
                config.Save();

                if (_currentResult != null && this.IsVisible)
                {
                    RenderLensBlocks(_currentResult);
                }
            });
        }

        public void ToggleVisibility()
        {
            Dispatcher.Invoke(() =>
            {
                if (this.IsVisible)
                {
                    // 非表示化 & リソース完全解放
                    this.Hide();
                    LensCanvas.Children.Clear();
                    _isLensEnabled = false;
                }
                else
                {
                    _isLensEnabled = true;
                    if (_currentResult != null)
                    {
                        RenderLensBlocks(_currentResult);
                    }
                }
            });
        }

        public void ClearOverlay()
        {
            Dispatcher.Invoke(() =>
            {
                LensCanvas.Children.Clear();
                this.Hide();
            });
        }
    }
}
