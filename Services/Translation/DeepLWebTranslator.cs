using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Translation
{
    public class DeepLWebTranslator : ITranslator
    {
        public string Name => "DeepL (API)";
        private readonly HttpClient _httpClient;
        private string _apiKey;

        public DeepLWebTranslator(string apiKey = "")
        {
            _apiKey = apiKey;
            _httpClient = new HttpClient();
            _httpClient.Timeout = TimeSpan.FromSeconds(5);
        }

        public void SetApiKey(string apiKey)
        {
            _apiKey = apiKey;
        }

        public async Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            if (string.IsNullOrWhiteSpace(_apiKey))
            {
                return "[DeepLエラー: APIキーが設定されていません]";
            }

            try
            {
                var isFreePlan = _apiKey.EndsWith(":fx");
                var endpoint = isFreePlan
                    ? "https://api-free.deepl.com/v2/translate"
                    : "https://api.deepl.com/v2/translate";

                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.Add("Authorization", $"DeepL-Auth-Key {_apiKey}");

                var contentList = new List<KeyValuePair<string, string>>
                {
                    new KeyValuePair<string, string>("text", text),
                    new KeyValuePair<string, string>("target_lang", targetLang.ToUpper())
                };
                if (!string.IsNullOrEmpty(sourceLang) && !sourceLang.Equals("auto", StringComparison.OrdinalIgnoreCase))
                {
                    contentList.Add(new KeyValuePair<string, string>("source_lang", sourceLang.ToUpper()));
                }

                request.Content = new FormUrlEncodedContent(contentList);

                var response = await _httpClient.SendAsync(request, ct);
                response.EnsureSuccessStatusCode();

                var jsonStr = await response.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(jsonStr);

                var translations = doc.RootElement.GetProperty("translations");
                if (translations.GetArrayLength() > 0)
                {
                    return translations[0].GetProperty("text").GetString() ?? text;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return $"[DeepLエラー]: {ex.Message}";
            }

            return text;
        }
    }
}
