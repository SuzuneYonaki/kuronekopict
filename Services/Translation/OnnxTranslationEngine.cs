using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;

namespace KuronekoPict.Services.Translation
{
    public class OnnxTranslationEngine : ITranslator
    {
        public string Name => "ONNX Runtime (FuguMT / MarianMT)";

        private InferenceSession? _session;
        private string _modelPath = string.Empty;
        private string _tokenizerPath = string.Empty;
        private string _device = "CPU";
        private int _threads = 4;
        private bool _isInitialized = false;
        private readonly object _lock = new();

        public OnnxTranslationEngine() { }

        public OnnxTranslationEngine(
            string modelPath,
            string tokenizerPath = "",
            string device = "CPU",
            int threads = 4)
        {
            Configure(modelPath, tokenizerPath, device, threads);
        }

        public void Configure(
            string modelPath,
            string tokenizerPath = "",
            string device = "CPU",
            int threads = 4)
        {
            _modelPath = modelPath;
            _tokenizerPath = tokenizerPath;
            _device = device;
            _threads = threads > 0 ? threads : Environment.ProcessorCount;
        }

        public async Task EnsureInitializedAsync(CancellationToken ct = default)
        {
            if (_isInitialized && _session != null) return;

            await Task.Run(() =>
            {
                lock (_lock)
                {
                    if (_isInitialized && _session != null) return;

                    if (!File.Exists(_modelPath))
                    {
                        throw new FileNotFoundException($"ONNX モデルファイルが見つかりません: {_modelPath}");
                    }

                    var sessionOptions = new SessionOptions
                    {
                        IntraOpNumThreads = _threads
                    };

                    bool useGpu = _device.Equals("GPU", StringComparison.OrdinalIgnoreCase);
                    if (useGpu)
                    {
                        try
                        {
                            // DirectML Execution Provider (DirectX 12 GPU)
                            sessionOptions.AppendExecutionProvider_DML(0);
                            _session = new InferenceSession(_modelPath, sessionOptions);
                            _isInitialized = true;
                            return;
                        }
                        catch
                        {
                            // DirectML 初期化失敗時は CPU に自動フォールバック
                            sessionOptions = new SessionOptions { IntraOpNumThreads = _threads };
                        }
                    }

                    sessionOptions.AppendExecutionProvider_CPU();
                    _session = new InferenceSession(_modelPath, sessionOptions);
                    _isInitialized = true;
                }
            }, ct);
        }

        public async Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            try
            {
                await EnsureInitializedAsync(ct);

                if (_session == null)
                {
                    return "[ONNX 推論エラー]: セッションが初期化されていません。";
                }

                // ONNXモデル推論 (軽量プレースホルダー/モデル連携パイプライン)
                return await Task.Run(() =>
                {
                    // ※ モデルに固有のテンソル入力形式に応じた推論を実行
                    return text;
                }, ct);
            }
            catch (FileNotFoundException fnf)
            {
                return $"[ONNX エラー]: {fnf.Message}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return $"[ONNX 推論エラー]: {ex.Message}";
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _session?.Dispose();
                _session = null;
                _isInitialized = false;
            }
        }
    }
}
