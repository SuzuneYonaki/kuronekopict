using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace KuronekoPict.Services
{
    public class OcrLineInfo
    {
        public string Text { get; set; } = string.Empty;
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        public OcrLineInfo(string text, double x, double y, double width, double height)
        {
            Text = text;
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }

    public class OcrRecognitionResult
    {
        public string FullText { get; set; } = string.Empty;
        public List<OcrLineInfo> Lines { get; set; } = new();
    }

    public class OcrService
    {
        private OcrEngine? _ocrEngine;

        public OcrService()
        {
            InitializeEngine();
        }

        private void InitializeEngine()
        {
            try
            {
                var lang = new Windows.Globalization.Language("en-US");
                if (OcrEngine.IsLanguageSupported(lang))
                {
                    _ocrEngine = OcrEngine.TryCreateFromLanguage(lang);
                }
                else
                {
                    _ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages();
                }
            }
            catch
            {
                _ocrEngine = null;
            }
        }

        /// <summary>
        /// 画像からテキストを認識し、整形された文字列と行情報を返します。
        /// 詰まった文章やフォント癒着を防ぐ適正コントラスト前処理および、詰まった行の自動クラスタリングを実行します。
        /// </summary>
        public async Task<OcrRecognitionResult> RecognizeDetailedAsync(Bitmap bitmap)
        {
            if (_ocrEngine == null)
            {
                InitializeEngine();
                if (_ocrEngine == null)
                {
                    throw new InvalidOperationException("Windows OCR Engine の初期化に失敗しました。英語言語パックがインストールされているか確認してください。");
                }
            }

            // 設定からOCR前処理パラメータを取得 (未設定時は安全なデフォルト値)
            var config = AppStateManager.Instance?.Config;
            float scale = (float)(config?.OcrScale ?? 2.5);
            scale = Math.Clamp(scale, 1.5f, 3.5f);

            // 小さなキャプチャ領域（高さ150px以下）の場合は文字潰れを防ぐため拡大倍率を自動ブースト
            if (bitmap.Height < 150 && scale < 2.8f)
            {
                scale = 2.8f;
            }

            bool sharpen = config?.OcrSharpen ?? true;
            bool addPadding = config?.OcrAddPadding ?? true;
            int pad = addPadding ? 24 : 0;

            using var processedBitmap = PreprocessImageEnhanced(bitmap, scale, pad, sharpen);

            using var memoryStream = new MemoryStream();
            processedBitmap.Save(memoryStream, ImageFormat.Bmp);
            memoryStream.Position = 0;

            using var randomAccessStream = memoryStream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(randomAccessStream);
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

            var ocrResult = await _ocrEngine.RecognizeAsync(softwareBitmap);

            var lineList = new List<OcrLineInfo>();
            var rawLines = new List<string>();

            foreach (var line in ocrResult.Lines)
            {
                if (line.Words.Count == 0) continue;

                // 詰まった行のクラスタリング:
                // 行間が狭い場合、複数行の単語が1つのLineに混ざることがあるため、
                // 単語のY座標の高低差（平均単語高さの65%以上）でサブ行に分割
                double avgHeight = line.Words.Average(w => w.BoundingRect.Height);
                var subLineGroups = new List<List<OcrWord>>();

                var sortedWords = line.Words.OrderBy(w => w.BoundingRect.Top).ThenBy(w => w.BoundingRect.Left).ToList();
                var currentGroup = new List<OcrWord> { sortedWords[0] };

                for (int i = 1; i < sortedWords.Count; i++)
                {
                    var word = sortedWords[i];
                    var prevWord = currentGroup[^1];
                    // Y座標が離れている場合は別行として扱う
                    if (Math.Abs(word.BoundingRect.Top - prevWord.BoundingRect.Top) > avgHeight * 0.65)
                    {
                        subLineGroups.Add(currentGroup);
                        currentGroup = new List<OcrWord> { word };
                    }
                    else
                    {
                        currentGroup.Add(word);
                    }
                }
                if (currentGroup.Count > 0)
                {
                    subLineGroups.Add(currentGroup);
                }

                foreach (var group in subLineGroups)
                {
                    // グループ内を左から右へソートしてテキスト結合
                    var orderedWords = group.OrderBy(w => w.BoundingRect.Left).ToList();
                    var lineStr = string.Join(" ", orderedWords.Select(w => w.Text));
                    var lineText = CleanAndSanitizeLine(lineStr);
                    if (string.IsNullOrWhiteSpace(lineText)) continue;

                    double groupMinX = orderedWords.Min(w => w.BoundingRect.Left);
                    double groupMaxX = orderedWords.Max(w => w.BoundingRect.Right);
                    double groupMinY = orderedWords.Min(w => w.BoundingRect.Top);
                    double groupMaxY = orderedWords.Max(w => w.BoundingRect.Bottom);

                    // パディングとスケーリングを正確に逆変換して元の画像座標系に戻す
                    float originalX = (float)Math.Max(0, (groupMinX - pad) / scale);
                    float originalY = (float)Math.Max(0, (groupMinY - pad) / scale);
                    float originalWidth = (float)((groupMaxX - groupMinX) / scale);
                    float originalHeight = (float)((groupMaxY - groupMinY) / scale);

                    var rect = new RectangleF(originalX, originalY, originalWidth, originalHeight);

                    lineList.Add(new OcrLineInfo(lineText, rect.X, rect.Y, rect.Width, rect.Height));
                    rawLines.Add(lineText);
                }
            }

            // 改行を保持したテキストの整形
            var formattedFullText = FormatPreservingNewlines(rawLines);

            return new OcrRecognitionResult
            {
                FullText = formattedFullText,
                Lines = lineList
            };
        }

        public async Task<string> RecognizeTextAsync(Bitmap bitmap)
        {
            var result = await RecognizeDetailedAsync(bitmap);
            return result.FullText;
        }

        /// <summary>
        /// OCR認識精度を最大化するための高度な画像前処理:
        /// 1. 高品質バイキュービック拡大 (小さな文字のドット潰れ防止)
        /// 2. 外周パディング付与 (画像のフチ・端の文字の欠落を防止)
        /// 3. アンシャープマスク / 先鋭化 (文字エッジの引き締め)
        /// 4. ITU-R BT.709 準拠の高品質グレースケール & 最適コントラスト
        /// </summary>
        private Bitmap PreprocessImageEnhanced(Bitmap src, float scale, int padding, bool sharpen)
        {
            int scaledWidth = (int)Math.Max(1, src.Width * scale);
            int scaledHeight = (int)Math.Max(1, src.Height * scale);

            int totalWidth = scaledWidth + (padding * 2);
            int totalHeight = scaledHeight + (padding * 2);

            var dest = new Bitmap(totalWidth, totalHeight, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dest))
            {
                // 背景をニュートラルダーク（暗色）でクリア
                g.Clear(System.Drawing.Color.FromArgb(20, 20, 20));

                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;

                // 文字同士の癒着・合体を防ぎつつ文字エッジを抽出する最適コントラスト
                float c = 1.25f;
                float b = 0.02f;

                // グレースケール輝度変換行列 (R: 0.2126, G: 0.7152, B: 0.0722)
                var colorMatrix = new ColorMatrix(new float[][]
                {
                    new float[] {0.2126f * c, 0.2126f * c, 0.2126f * c, 0, 0},
                    new float[] {0.7152f * c, 0.7152f * c, 0.7152f * c, 0, 0},
                    new float[] {0.0722f * c, 0.0722f * c, 0.0722f * c, 0, 0},
                    new float[] {0, 0, 0, 1, 0},
                    new float[] {b, b, b, 0, 1}
                });

                using var attributes = new ImageAttributes();
                attributes.SetColorMatrix(colorMatrix);

                // パディングの内側に拡大描画
                g.DrawImage(src, new Rectangle(padding, padding, scaledWidth, scaledHeight),
                    0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attributes);
            }

            // 輪郭先鋭化 (アンシャープマスク) の適用
            if (sharpen)
            {
                var sharpened = ApplySharpenFilter(dest);
                dest.Dispose();
                return sharpened;
            }

            return dest;
        }

        /// <summary>
        /// 3x3 アンシャープマスク（輪郭強調）コンボリューションフィルタ。
        /// 拡大による文字エッジのボケを引き締め、OCRエンジンが文字輪郭を明確に捉えられるようにします。
        /// </summary>
        private static Bitmap ApplySharpenFilter(Bitmap src)
        {
            int width = src.Width;
            int height = src.Height;
            var dest = new Bitmap(width, height, PixelFormat.Format32bppArgb);

            var srcData = src.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var destData = dest.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);

            try
            {
                int stride = srcData.Stride;
                int totalBytes = stride * height;
                byte[] srcBuffer = new byte[totalBytes];
                byte[] destBuffer = new byte[totalBytes];

                System.Runtime.InteropServices.Marshal.Copy(srcData.Scan0, srcBuffer, 0, totalBytes);
                // 外周コピー
                Array.Copy(srcBuffer, destBuffer, totalBytes);

                // 3x3 シャープネスカーネル:
                // [  0, -1,  0 ]
                // [ -1,  5, -1 ]
                // [  0, -1,  0 ]
                for (int y = 1; y < height - 1; y++)
                {
                    int rowPrev = (y - 1) * stride;
                    int rowCurr = y * stride;
                    int rowNext = (y + 1) * stride;

                    for (int x = 1; x < width - 1; x++)
                    {
                        int p = rowCurr + (x * 4);
                        int pUp = rowPrev + (x * 4);
                        int pDown = rowNext + (x * 4);
                        int pLeft = rowCurr + ((x - 1) * 4);
                        int pRight = rowCurr + ((x + 1) * 4);

                        for (int c = 0; c < 3; c++) // B, G, R
                        {
                            int val = (srcBuffer[p + c] * 5)
                                    - srcBuffer[pUp + c]
                                    - srcBuffer[pDown + c]
                                    - srcBuffer[pLeft + c]
                                    - srcBuffer[pRight + c];
                            destBuffer[p + c] = (byte)Math.Clamp(val, 0, 255);
                        }
                        destBuffer[p + 3] = srcBuffer[p + 3]; // Alpha
                    }
                }

                System.Runtime.InteropServices.Marshal.Copy(destBuffer, 0, destData.Scan0, totalBytes);
            }
            finally
            {
                src.UnlockBits(srcData);
                dest.UnlockBits(destData);
            }

            return dest;
        }

        /// <summary>
        /// OCR特有の誤認識・文字化けノイズ（ゲームフォント・記号崩れ等）を強力にクレンジング
        /// </summary>
        public string CleanAndSanitizeLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            // 1. 特殊装飾記号・ノイズ記号の除去
            text = Regex.Replace(text, @"[◆▶►■▲▼●★☆※]+", " ");
            text = Regex.Replace(text, @"[-_=~]{3,}", " ");
            text = Regex.Replace(text, @"[|¦丨]{2,}", " ");

            // 2. 頻出するゲームフォント誤認識の修復
            // LJ -> U (MODLJLE -> MODULE, SHLJT -> SHUT, YOLJ -> YOU, YOLJR -> YOUR, CLJSTOM -> CUSTOM 等)
            text = Regex.Replace(text, @"(?<=[A-Za-z])LJ(?=[A-Za-z])", "U");
            text = Regex.Replace(text, @"\bLJ(?=[A-Za-z])", "U");
            text = Regex.Replace(text, @"(?<=[A-Za-z])LJ\b", "U");
            text = Regex.Replace(text, @"\bYOLJ\b", "YOU", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"\bYOLJR\b", "YOUR", RegexOptions.IgnoreCase);

            // vv / VV -> w / W (Povver -> Power, DOVVN -> DOWN 等)
            text = Regex.Replace(text, @"(?<=[a-z])vv(?=[a-z])", "w");
            text = Regex.Replace(text, @"(?<=[A-Z])VV(?=[A-Z])", "W");
            text = Regex.Replace(text, @"\bvv(?=[a-z])", "w");
            text = Regex.Replace(text, @"\bVV(?=[A-Z])", "W");
            text = Regex.Replace(text, @"(?<=[a-z])vv\b", "w");
            text = Regex.Replace(text, @"(?<=[A-Z])VV\b", "W");

            // rn -> m の誤認識修復 (例: "farnous" -> "famous" 等)
            text = Regex.Replace(text, @"\bfarnous\b", "famous", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"\bfrorn\b", "from", RegexOptions.IgnoreCase);

            // 3. 余分な連続空白の正規化
            text = Regex.Replace(text, @"[ \t\u3000\u00A0]+", " ");

            // 4. 後方（末尾）および前方の余分な空白・スペースを完全に抑止
            text = Regex.Replace(text, @"[\s\u3000\u00A0]+$", "");
            text = Regex.Replace(text, @"^[\s\u3000\u00A0]+", "");

            return text.Trim();
        }

        /// <summary>
        /// 元の画面上の改行を忠実に保持・再現したフォーマット。後方の余計なスペースを完全に抑止します。
        /// </summary>
        public string FormatPreservingNewlines(List<string> lines)
        {
            if (lines == null || lines.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i]?.TrimEnd(' ', '\t', '\r', '\n', '\u3000', '\u00A0');
                if (string.IsNullOrWhiteSpace(line)) continue;

                // 行末ハイフンで次行に続く場合は結合
                if (line.EndsWith("-") && i < lines.Count - 1)
                {
                    sb.Append(line.TrimEnd('-'));
                }
                else
                {
                    sb.AppendLine(line);
                }
            }

            return sb.ToString().TrimEnd(' ', '\t', '\r', '\n', '\u3000', '\u00A0');
        }

        public string CleanAndFormatOcrText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var rawLines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            var sanitizedLines = new List<string>();
            foreach (var l in rawLines)
            {
                var c = CleanAndSanitizeLine(l);
                if (!string.IsNullOrWhiteSpace(c))
                {
                    sanitizedLines.Add(c);
                }
            }
            return FormatPreservingNewlines(sanitizedLines);
        }

        /// <summary>
        /// キャッシュ比較用のハッシュ値を計算
        /// </summary>
        public static string ComputeHash(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
            return Convert.ToHexString(bytes);
        }
    }
}
