using System;
using System.Collections.Generic;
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

        // 再利用可能なブラシインスタンス (縁の線を完全除去し、背景マスクのみでフラット化)
        private static readonly SolidColorBrush BubbleBackgroundBrush = new(System.Windows.Media.Color.FromArgb(0xF2, 0x12, 0x15, 0x20));
        private static readonly SolidColorBrush BubbleBorderBrush = System.Windows.Media.Brushes.Transparent;
        private static readonly Thickness BubbleThickness = new(0);
        private static readonly CornerRadius BubbleRadius = new(4);

        private class LayoutBubble
        {
            public OcrLineItem Line { get; set; } = null!;
            public double OriginalAbsX { get; set; }
            public double OriginalAbsY { get; set; }
            public double FontSize { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
            public double PlacedX { get; set; }
            public double PlacedY { get; set; }
        }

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
        /// ディスプレイ枠からはみ出さないよう座標とサイズを厳密にクランプし、
        /// 拡大時にバブル同士が重なって隠れないよう、垂直方向に自動スナップ（平坦化整列）して配置します。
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

                // 1. テキスト全体の絶対座標バウンディングボックスを計算 (Y軸昇順にソート)
                var sortedLines = validLines.OrderBy(l => item.CaptureOriginY + l.Y)
                                            .ThenBy(l => item.CaptureOriginX + l.X)
                                            .ToList();

                double minX = double.MaxValue;
                double minY = double.MaxValue;
                double maxX = double.MinValue;
                double maxY = double.MinValue;

                var bubbleList = new List<LayoutBubble>();

                foreach (var line in sortedLines)
                {
                    double absX = item.CaptureOriginX + line.X;
                    double absY = item.CaptureOriginY + line.Y;

                    double baseFontSize = Math.Clamp(line.Height * 0.76, 12, 40);
                    double fontSize = Math.Clamp(baseFontSize * scale, 10, 72);

                    double bubbleWidth = Math.Max((line.Width + 16) * scale, 40 * scale);
                    double bubbleHeight = Math.Max(line.Height * scale, fontSize * 1.35 + 8 * scale);

                    minX = Math.Min(minX, absX);
                    minY = Math.Min(minY, absY);
                    maxX = Math.Max(maxX, absX + bubbleWidth);
                    maxY = Math.Max(maxY, absY + bubbleHeight);

                    bubbleList.Add(new LayoutBubble
                    {
                        Line = line,
                        OriginalAbsX = absX,
                        OriginalAbsY = absY,
                        FontSize = fontSize,
                        Width = bubbleWidth,
                        Height = bubbleHeight
                    });
                }

                // 2. キャプチャ位置が存在するディスプレイを動的に特定 (マルチディスプレイ対応)
                // Mode C (固定枠) や Mode A (任意矩形) が別ディスプレイ上で行われた場合でも、
                // そのディスプレイの作業領域内で正しく位置決め・クランプされるようにする
                var capturePoint = new System.Drawing.Point((int)Math.Max(item.CaptureOriginX, minX), (int)Math.Max(item.CaptureOriginY, minY));
                var targetScreen = Screen.FromPoint(capturePoint);
                var sBounds = targetScreen.Bounds;

                double screenLeft = sBounds.Left;
                double screenTop = sBounds.Top;
                double screenRight = sBounds.Right;
                double screenBottom = sBounds.Bottom;
                double screenWidth = sBounds.Width;
                double screenHeight = sBounds.Height;

                // 余白（マージン）
                double margin = 20 * scale;
                double rawLeft = minX - margin;
                double rawTop = minY - margin;
                double rawWidth = (maxX - minX) + (margin * 2) + (80 * scale);

                double winWidth = Math.Min(rawWidth, screenWidth);
                double winLeft = Math.Clamp(rawLeft, screenLeft, screenRight - winWidth);
                double winTop = Math.Clamp(rawTop, screenTop, screenBottom - 100);

                // 3. 重なり防止・スナップレイアウト（ボックスウィンドウ型では文字の起点からのつながりを重視）
                bool isBoxMode = string.Equals(item.TriggerMode, "ModeC", StringComparison.OrdinalIgnoreCase);
                double commonLeftX = bubbleList.Count > 0 ? bubbleList.Min(b => b.OriginalAbsX - winLeft) : 0;

                double snapGap = 4 * scale;
                var placedRects = new List<Rect>();
                double maxCalculatedBottom = 0;

                foreach (var bubble in bubbleList)
                {
                    double relX = bubble.OriginalAbsX - winLeft;
                    double relY = bubble.OriginalAbsY - winTop;

                    double posX;
                    double posY;

                    if (isBoxMode)
                    {
                        // ボックスウィンドウ型: インプレースに過度に拘束されず、文字の起点からの写し出しのつながりを重視
                        posX = Math.Clamp(commonLeftX, 0, Math.Max(0, winWidth - bubble.Width));
                        posY = Math.Max(0, relY - (2 * scale));

                        // 直前のバブルの真下に自然な行間（つながり）でスタック
                        if (placedRects.Count > 0)
                        {
                            posY = Math.Max(posY, placedRects[^1].Bottom + (5 * scale));
                        }
                    }
                    else
                    {
                        // 通常のインプレース上書き: 元の位置を基本とし、垂直衝突時のみ下へスナップ
                        posX = Math.Clamp(relX - (4 * scale), 0, Math.Max(0, winWidth - bubble.Width));
                        posY = Math.Max(0, relY - (2 * scale));

                        double currentRight = posX + bubble.Width;
                        foreach (var prev in placedRects)
                        {
                            bool overlapX = (posX < prev.Right) && (currentRight > prev.Left);
                            if (overlapX && posY < prev.Bottom + snapGap)
                            {
                                posY = prev.Bottom + snapGap;
                            }
                        }
                    }

                    bubble.PlacedX = posX;
                    bubble.PlacedY = posY;

                    var placedRect = new Rect(posX, posY, bubble.Width, bubble.Height);
                    placedRects.Add(placedRect);
                    maxCalculatedBottom = Math.Max(maxCalculatedBottom, placedRect.Bottom);
                }

                // ウィンドウの高さをスナップ後の最大底辺に合わせて自動伸長
                double calculatedHeight = maxCalculatedBottom + (margin * 2);
                double winHeight = Math.Min(calculatedHeight, screenHeight);

                // ウィンドウが画面下部を突き抜けないようにクランプ
                if (winTop + winHeight > screenBottom)
                {
                    winTop = Math.Max(screenTop, screenBottom - winHeight);
                }

                // ウィンドウサイズ・位置を適用
                this.Left = winLeft;
                this.Top = winTop;
                this.Width = winWidth;
                this.Height = winHeight;
                LensCanvas.Width = winWidth;
                LensCanvas.Height = winHeight;

                // 4. 各テキストブロック（枠線なし・フラットマスク）を Canvas に配置
                var bubblePadding = new Thickness(8 * scale, 3 * scale, 8 * scale, 3 * scale);

                foreach (var bubble in bubbleList)
                {
                    var border = new Border
                    {
                        Background = BubbleBackgroundBrush,
                        BorderBrush = BubbleBorderBrush,
                        BorderThickness = BubbleThickness,
                        CornerRadius = BubbleRadius,
                        Padding = bubblePadding,
                        MinWidth = bubble.Width,
                        MaxWidth = winWidth - 10
                    };

                    var textBlock = new TextBlock
                    {
                        Text = bubble.Line.TranslatedText.TrimEnd(' ', '\t', '\r', '\n', '\u3000', '\u00A0'),
                        Foreground = System.Windows.Media.Brushes.White,
                        FontSize = bubble.FontSize,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    };

                    border.Child = textBlock;

                    Canvas.SetLeft(border, bubble.PlacedX);
                    Canvas.SetTop(border, bubble.PlacedY);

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
