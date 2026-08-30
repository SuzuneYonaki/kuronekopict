using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Translation
{
    public class LocalAiTranslator : ITranslator
    {
        public string Name => "Local AI (Ollama / CPU 推論)";
        private readonly HttpClient _httpClient;
        private string _endpoint;
        private string _modelName;

        public LocalAiTranslator(string endpoint = "http://127.0.0.1:11434", string modelName = "gemma2:2b")
        {
            _endpoint = endpoint.TrimEnd('/');
            _modelName = string.IsNullOrWhiteSpace(modelName) ? "gemma2:2b" : modelName;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        }

        public void Configure(string endpoint, string modelName)
        {
            _endpoint = endpoint.TrimEnd('/');
            _modelName = string.IsNullOrWhiteSpace(modelName) ? "gemma2:2b" : modelName;
        }

        public async Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            try
            {
                // Ollama /api/chat または /api/generate を呼び出し
                var prompt = $"Translate the following English game/UI text into natural Japanese. Preserve line breaks. Output ONLY the translated Japanese text without notes, explanations, or quotes:\n\n{text}";

                var requestBody = new
                {
                    model = _modelName,
                    prompt = prompt,
                    stream = false,
                    options = new
                    {
                        temperature = 0.2,
                        top_p = 0.9
                    }
                };

                var json = JsonSerializer.Serialize(requestBody);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                var url = $"{_endpoint}/api/generate";
                var response = await _httpClient.PostAsync(url, content, ct);
                
                if (response.IsSuccessStatusCode)
                {
                    var resJson = await response.Content.ReadAsStringAsync(ct);
                    using var doc = JsonDocument.Parse(resJson);
                    if (doc.RootElement.TryGetProperty("response", out var respProp))
                    {
                        var result = respProp.GetString();
                        if (!string.IsNullOrWhiteSpace(result))
                        {
                            return result.Trim('\"', ' ', '\r', '\n');
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // ローカルAI未起動時はフォールバック案内
                return $"[Local AI エラー (Ollama未起動等)]: {ex.Message}";
            }

            return text;
        }
    }
}
