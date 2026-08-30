using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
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
        /// マルチパス前処理（アップスケール + グレースケール + エッジ強調）により認識精度を極大化します。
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

            const float scale = 2.0f;
            using var processedBitmap = PreprocessImageEnhanced(bitmap, scale);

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
                var lineText = CleanAndSanitizeLine(line.Text);
                if (string.IsNullOrWhiteSpace(lineText)) continue;

                // スケールを元画像の座標系に戻す
                var rect = line.Words.Count > 0
                    ? new RectangleF(
                        (float)(line.Words[0].BoundingRect.X / scale),
                        (float)(line.Words[0].BoundingRect.Y / scale),
                        (float)((line.Words[^1].BoundingRect.Right - line.Words[0].BoundingRect.Left) / scale),
                        (float)(line.Words[0].BoundingRect.Height / scale))
                    : new RectangleF(0, 0, 0, 0);

                lineList.Add(new OcrLineInfo(lineText, rect.X, rect.Y, rect.Width, rect.Height));
                rawLines.Add(lineText);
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
        /// OCR精度向上のための高品質画像前処理:
        /// 1. 2xバイキュービック拡大 (小文字・細いフォントの潰れ防止)
        /// 2. グレースケール化 & コントラスト・シャープネス最適化 (背景ノイズ除去)
        /// </summary>
        private Bitmap PreprocessImageEnhanced(Bitmap src, float scale)
        {
            int newWidth = (int)Math.Max(1, src.Width * scale);
            int newHeight = (int)Math.Max(1, src.Height * scale);

            var dest = new Bitmap(newWidth, newHeight, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dest))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;

                // ITU-R BT.709 準拠の高品質グレースケール + コントラストストレッチ
                float c = 1.45f;
                float b = 0.05f;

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

                g.DrawImage(src, new Rectangle(0, 0, newWidth, newHeight),
                    0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attributes);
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
            text = Regex.Replace(text, @"[ \t]+", " ").Trim();

            return text;
        }

        /// <summary>
        /// 元の画面上の改行を忠実に保持・再現したフォーマット
        /// </summary>
        public string FormatPreservingNewlines(List<string> lines)
        {
            if (lines == null || lines.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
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

            return sb.ToString().TrimEnd();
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
