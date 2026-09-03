using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using KuronekoPict.Models;
using KuronekoPict.Services.Translation;
using KuronekoPict.Services.Tts;
using MessageBox = System.Windows.MessageBox;

namespace KuronekoPict.Services
{
    public class AppStateManager
    {
        public static AppStateManager Instance { get; } = new AppStateManager();

        public AppConfig Config { get; private set; }
        public CaptureService CaptureService { get; }
        public OcrService OcrService { get; }
        public OutputService OutputService { get; }
        public HotkeyService HotkeyService { get; }

        public ITranslator Translator { get; private set; } = null!;
        public ITtsEngine TtsEngine { get; private set; } = null!;

        // 直近2件の履歴バッファ
        private readonly List<OcrResultItem> _historyBuffer = new();
        public IReadOnlyList<OcrResultItem> HistoryBuffer => _historyBuffer;
        private int _currentHistoryIndex = -1;
        public event EventHandler<OcrResultItem?>? CurrentResultChanged;
        public event EventHandler<bool>? ProcessingStateChanged;

        private CancellationTokenSource? _currentPipelineCts;
        private CancellationTokenSource? _currentTtsCts;
        private string _lastOcrHash = string.Empty;
        private readonly object _pipelineLock = new();

        private AppStateManager()
        {
            Config = AppConfig.Load();
            CaptureService = new CaptureService();
            OcrService = new OcrService();
            OutputService = new OutputService();
            HotkeyService = new HotkeyService();

            UpdateTranslator();
            UpdateTtsEngine();
        }

        public void ReloadConfig(AppConfig newConfig)
        {
            Config = newConfig;
            Config.Save();
            UpdateTranslator();
            UpdateTtsEngine();
        }

        public void UpdateTranslator()
        {
            Translator?.Dispose();
            Translator = TranslationEngineFactory.CreateEngine(Config);
        }

        public void UpdateTtsEngine()
        {
            TtsEngine = Config.TtsEngineType switch
            {
                "EdgeOnline" => new OnlineMultilingualTtsEngine(),
                "VOICEVOX" => new VoicevoxTtsEngine(Config.VoicevoxEndpoint, Config.VoicevoxSpeakerId),
                "SAPI5" => new Sapi5TtsEngine(),
                _ => new WindowsTtsEngine()
            };
        }

        public void AddResult(OcrResultItem item)
        {
            lock (_historyBuffer)
            {
                _historyBuffer.Add(item);
                // 直近2件のみ保持
                while (_historyBuffer.Count > 2)
                {
                    _historyBuffer.RemoveAt(0);
                }
                _currentHistoryIndex = _historyBuffer.Count - 1;
            }
            CurrentResultChanged?.Invoke(this, item);
        }

        public void ShowPreviousResult()
        {
            lock (_historyBuffer)
            {
                if (_historyBuffer.Count == 0) return;
                _currentHistoryIndex = Math.Max(0, _currentHistoryIndex - 1);
                var item = _historyBuffer[_currentHistoryIndex];
                CurrentResultChanged?.Invoke(this, item);
            }
        }

        public void ShowNextResult()
        {
            lock (_historyBuffer)
            {
                if (_historyBuffer.Count == 0) return;
                _currentHistoryIndex = Math.Min(_historyBuffer.Count - 1, _currentHistoryIndex + 1);
                var item = _historyBuffer[_currentHistoryIndex];
                CurrentResultChanged?.Invoke(this, item);
            }
        }

        public void StopTts()
        {
            _currentTtsCts?.Cancel();
            TtsEngine?.Stop();
        }

        /// <summary>
        /// キャプチャしたBitmapからOCR・翻訳・TTS・ファイル出力までを一貫して実行します。
        /// </summary>
        public async Task ProcessBitmapAsync(Bitmap bitmap, string triggerMode, double originX = 0, double originY = 0)
        {
            // 前のパイプライン処理があればキャンセル
            lock (_pipelineLock)
            {
                _currentPipelineCts?.Cancel();
                _currentPipelineCts = new CancellationTokenSource();
            }

            var ct = _currentPipelineCts.Token;

            try
            {
                ProcessingStateChanged?.Invoke(this, true);

                // 1. OCR実行 (詳細情報・行座標付き)
                var ocrResult = await OcrService.RecognizeDetailedAsync(bitmap);
                var ocrText = ocrResult.FullText;
                if (string.IsNullOrWhiteSpace(ocrText))
                {
                    return;
                }

                ct.ThrowIfCancellationRequested();

                var hash = OcrService.ComputeHash(ocrText);
                string translatedText;
                List<OcrLineItem> lineItems = new();

                // 2. テキストハッシュキャッシュチェック
                if (hash == _lastOcrHash && _historyBuffer.Count > 0)
                {
                    var last = _historyBuffer[^1];
                    translatedText = last.TranslatedText;
                }
                else
                {
                    // 3. 翻訳実行 (改行を維持して翻訳)
                    translatedText = await Translator.TranslateAsync(ocrText, Config.SourceLang, Config.TargetLang, ct);
                    _lastOcrHash = hash;
                }

                // 常に最新キャプチャの行座標 (ocrResult.Lines) に翻訳行をマッピング
                var transLines = translatedText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                for (int i = 0; i < ocrResult.Lines.Count; i++)
                {
                    var lineInfo = ocrResult.Lines[i];
                    var lineTrans = (i < transLines.Length ? transLines[i] : string.Empty).TrimEnd(' ', '\t', '\r', '\n', '\u3000', '\u00A0');
                    lineItems.Add(new OcrLineItem(lineInfo.Text.TrimEnd(), lineTrans, lineInfo.X, lineInfo.Y, lineInfo.Width, lineInfo.Height));
                }

                ct.ThrowIfCancellationRequested();

                var resultItem = new OcrResultItem(ocrText, translatedText, hash, triggerMode, originX, originY, lineItems);
                AddResult(resultItem);

                // 4. ファイル出力
                await OutputService.WriteResultAsync(Config, resultItem);

                // 5. TTS音声合成
                if (Config.EnableTts)
                {
                    PlayTts(translatedText);
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled
            }
            catch (Exception ex)
            {
                MessageBox.Show($"処理中にエラーが発生しました: {ex.Message}", "KuronekoPict", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                ProcessingStateChanged?.Invoke(this, false);
                bitmap.Dispose();
            }
        }

        private void PlayTts(string text)
        {
            _currentTtsCts?.Cancel();
            _currentTtsCts = new CancellationTokenSource();
            var ct = _currentTtsCts.Token;

            Task.Run(async () =>
            {
                try
                {
                    await TtsEngine.SpeakAsync(text, Config.TtsVolume, Config.TtsRate, Config.TtsVoiceName, ct);
                }
                catch (OperationCanceledException) { }
                catch { }
            }, ct);
        }
    }
}
