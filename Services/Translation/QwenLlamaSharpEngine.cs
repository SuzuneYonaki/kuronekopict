using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LLama;
using LLama.Common;
using LLama.Sampling;

namespace KuronekoPict.Services.Translation
{
    public class QwenLlamaSharpEngine : ITranslator
    {
        public string Name => "Qwen (LLamaSharp / GGUF)";

        private LLamaWeights? _weights;
        private ModelParams? _modelParams;
        private StatelessExecutor? _executor;
        private string _modelPath = string.Empty;
        private string _device = "CPU";
        private int _gpuLayers = 0;
        private int _threads = 4;
        private int _contextSize = 2048;
        private float _temperature = 0.1f;
        private string _systemPrompt = "You are a master-level OCR text repair and English-to-Japanese translator. The user's input may contain noisy, garbled, or misread OCR characters. Intelligently reconstruct the true intended English text from context, then translate it accurately and naturally into Japanese. Output only the Japanese translation without any explanation.";
        private bool _isInitialized = false;
        private readonly object _lock = new();

        public QwenLlamaSharpEngine() { }

        public QwenLlamaSharpEngine(
            string modelPath,
            string device = "CPU",
            int gpuLayers = 0,
            int threads = 4,
            int contextSize = 2048,
            float temperature = 0.1f,
            string? systemPrompt = null)
        {
            Configure(modelPath, device, gpuLayers, threads, contextSize, temperature, systemPrompt);
        }

        public void Configure(
            string modelPath,
            string device = "CPU",
            int gpuLayers = 0,
            int threads = 4,
            int contextSize = 2048,
            float temperature = 0.1f,
            string? systemPrompt = null)
        {
            _modelPath = modelPath;
            _device = device;
            _gpuLayers = gpuLayers;
            _threads = threads > 0 ? threads : Environment.ProcessorCount;
            _contextSize = contextSize >= 2048 ? contextSize : 2048; // NoKvSlot防止のため最低2048を確保
            _temperature = temperature;
            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                _systemPrompt = systemPrompt;
            }
        }

        public string ResolveModelPath()
        {
            if (!string.IsNullOrWhiteSpace(_modelPath) && File.Exists(_modelPath))
            {
                return Path.GetFullPath(_modelPath);
            }

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;

            // 1. BaseDirectory 直下
            if (!string.IsNullOrWhiteSpace(_modelPath))
            {
                var combined = Path.Combine(baseDir, _modelPath);
                if (File.Exists(combined)) return Path.GetFullPath(combined);

                var fileName = Path.GetFileName(_modelPath);
                var directInBase = Path.Combine(baseDir, fileName);
                if (File.Exists(directInBase)) return Path.GetFullPath(directInBase);
            }

            // 2. BaseDirectory 配下の .gguf ファイルを探索 (Qwen2.5-0.5B-Instruct-Q4_K_M.gguf 等)
            if (Directory.Exists(baseDir))
            {
                var ggufFiles = Directory.GetFiles(baseDir, "*.gguf", SearchOption.AllDirectories);
                if (ggufFiles.Length > 0)
                {
                    return Path.GetFullPath(ggufFiles[0]);
                }
            }

            return _modelPath;
        }

        public async Task EnsureInitializedAsync(CancellationToken ct = default)
        {
            if (_isInitialized && _weights != null && _modelParams != null) return;

            await Task.Run(() =>
            {
                lock (_lock)
                {
                    if (_isInitialized && _weights != null && _modelParams != null) return;

                    var resolvedPath = ResolveModelPath();
                    if (!File.Exists(resolvedPath))
                    {
                        throw new FileNotFoundException($"Qwen GGUF モデルファイルが見つかりません。アプリフォルダ内に配置してください: {_modelPath}");
                    }

                    int layersToUse = (_device.Equals("GPU", StringComparison.OrdinalIgnoreCase)) ? Math.Max(1, _gpuLayers) : 0;
                    uint ctx = (uint)Math.Max(2048, _contextSize);
                    uint batch = Math.Min(512u, ctx);

                    try
                    {
                        _modelParams = new ModelParams(resolvedPath)
                        {
                            ContextSize = ctx,
                            BatchSize = batch,
                            GpuLayerCount = layersToUse,
                            Threads = _threads
                        };

                        _weights = LLamaWeights.LoadFromFile(_modelParams);
                        _executor = new StatelessExecutor(_weights, _modelParams);
                        _isInitialized = true;
                    }
                    catch (Exception) when (layersToUse > 0)
                    {
                        // GPU初期化失敗時のCPU自動フォールバック
                        Dispose();

                        _modelParams = new ModelParams(resolvedPath)
                        {
                            ContextSize = ctx,
                            BatchSize = batch,
                            GpuLayerCount = 0,
                            Threads = _threads
                        };

                        _weights = LLamaWeights.LoadFromFile(_modelParams);
                        _executor = new StatelessExecutor(_weights, _modelParams);
                        _device = "CPU (Fallback)";
                        _isInitialized = true;
                    }
                }
            }, ct);
        }

        public async Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            try
            {
                await EnsureInitializedAsync(ct);

                if (_weights == null || _modelParams == null || _executor == null)
                {
                    return "[Qwen 推論エラー]: エンジンが初期化されていません。";
                }

                return await Task.Run(async () =>
                {
                    // 入力テキストが長すぎる場合の安全なトリミング (1500文字以内)
                    var safeInput = text.Length > 1500 ? text.Substring(0, 1500) : text;

                    // Qwen2.5 Instruct の標準 ChatML テンプレート
                    var prompt = $"<|im_start|>system\n{_systemPrompt}<|im_end|>\n<|im_start|>user\n{safeInput}<|im_end|>\n<|im_start|>assistant\n";

                    var inferenceParams = new InferenceParams
                    {
                        SamplingPipeline = new DefaultSamplingPipeline
                        {
                            Temperature = _temperature,
                            TopP = 0.9f
                        },
                        AntiPrompts = new[] { "<|im_end|>", "<|endoftext|>", "user:", "User:", "<|im_start|>" },
                        MaxTokens = 512
                    };

                    var sb = new StringBuilder();
                    await foreach (var token in _executor.InferAsync(prompt, inferenceParams, ct))
                    {
                        sb.Append(token);
                    }

                    var result = sb.ToString().Trim();
                    // 不要な ChatML タグ等のサニタイズ
                    result = result.Replace("<|im_end|>", "").Replace("<|endoftext|>", "").Replace("<|im_start|>", "").Trim();
                    return string.IsNullOrWhiteSpace(result) ? text : result;
                }, ct);
            }
            catch (FileNotFoundException fnf)
            {
                return $"[Qwen エラー]: {fnf.Message}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 詳細なデバッグログを保存
                try
                {
                    var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "qwen_debug.log");
                    File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
                }
                catch { }

                return $"[Qwen 推論エラー]: {ex.Message}";
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _weights?.Dispose();
                _weights = null;
                _modelParams = null;
                _executor = null;
                _isInitialized = false;
            }
        }
    }
}
