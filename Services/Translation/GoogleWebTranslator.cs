using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Translation
{
    public class GoogleWebTranslator : ITranslator
    {
        public string Name => "Google (Web API)";
        private readonly HttpClient _httpClient;

        public GoogleWebTranslator()
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _httpClient = new HttpClient(handler);
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            _httpClient.Timeout = TimeSpan.FromSeconds(6);
        }

        public async Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var sl = string.IsNullOrEmpty(sourceLang) ? "auto" : sourceLang;
            var tl = string.IsNullOrEmpty(targetLang) ? "ja" : targetLang;

            // 全文（改行を含むバッチ全体）を1回のHTTPリクエストで高速翻訳
            return await TranslateSingleBlockAsync(text.Trim(), sl, tl, ct);
        }

        private async Task<string> TranslateSingleBlockAsync(string text, string sl, string tl, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            // 1. Google Chrome Extension エンドポイント (高速・制限が極めて緩く改行もそのまま保持)
            try
            {
                var result = await TryTranslateChromeExAsync(text, sl, tl, ct);
                if (!string.IsNullOrWhiteSpace(result)) return result;
            }
            catch { }

            // 2. Google GTX エンドポイント (標準・改行保持)
            try
            {
                var result = await TryTranslateGtxAsync(text, sl, tl, ct);
                if (!string.IsNullOrWhiteSpace(result)) return result;
            }
            catch { }

            // 3. Google Mobile Web エンドポイント (HTMLスクレイピング)
            try
            {
                var result = await TryTranslateGoogleMobileAsync(text, sl, tl, ct);
                if (!string.IsNullOrWhiteSpace(result)) return result;
            }
            catch { }

            // 4. MyMemory Translation API (外部無料フォールバック)
            try
            {
                var result = await TryTranslateMyMemoryAsync(text, sl, tl, ct);
                if (!string.IsNullOrWhiteSpace(result)) return result;
            }
            catch { }

            return text; // フォールバック時は原文をそのまま返す
        }

        private async Task<string> TryTranslateChromeExAsync(string text, string sl, string tl, CancellationToken ct)
        {
            var encodedText = Uri.EscapeDataString(text);
            var url = $"https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl={sl}&tl={tl}&q={encodedText}";
            var response = await _httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return string.Empty;

            var jsonStr = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(jsonStr);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                var sb = new StringBuilder();
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    sb.Append(item.GetString());
                }
                return sb.ToString();
            }
            return string.Empty;
        }

        private async Task<string> TryTranslateGtxAsync(string text, string sl, string tl, CancellationToken ct)
        {
            var encodedText = Uri.EscapeDataString(text);
            var url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={sl}&tl={tl}&dt=t&q={encodedText}";
            var response = await _httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return string.Empty;

            var jsonStr = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(jsonStr);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                var segments = root[0];
                var sb = new StringBuilder();
                foreach (var seg in segments.EnumerateArray())
                {
                    if (seg.GetArrayLength() > 0)
                    {
                        var part = seg[0].GetString();
                        if (!string.IsNullOrEmpty(part))
                        {
                            sb.Append(part);
                        }
                    }
                }
                return sb.ToString();
            }
            return string.Empty;
        }

        private async Task<string> TryTranslateGoogleMobileAsync(string text, string sl, string tl, CancellationToken ct)
        {
            var encodedText = Uri.EscapeDataString(text);
            var url = $"https://translate.google.com/m?sl={sl}&tl={tl}&q={encodedText}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("User-Agent", "Mozilla/5.0 (iPhone; CPU iPhone OS 16_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.0 Mobile/15E148 Safari/604.1");
            
            var response = await _httpClient.SendAsync(req, ct);
            if (!response.IsSuccessStatusCode) return string.Empty;

            var html = await response.Content.ReadAsStringAsync(ct);
            var match = Regex.Match(html, @"<div[^>]*class=""result-container""[^>]*>(.*?)<\/div>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (match.Success)
            {
                var decoded = WebUtility.HtmlDecode(match.Groups[1].Value);
                return decoded.Trim();
            }
            return string.Empty;
        }

        private async Task<string> TryTranslateMyMemoryAsync(string text, string sl, string tl, CancellationToken ct)
        {
            var s = sl == "auto" ? "en" : sl;
            var encodedText = Uri.EscapeDataString(text);
            var url = $"https://api.mymemory.translated.net/get?q={encodedText}&langpair={s}|{tl}";
            var response = await _httpClient.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return string.Empty;

            var jsonStr = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(jsonStr);
            if (doc.RootElement.TryGetProperty("responseData", out var respData) &&
                respData.TryGetProperty("translatedText", out var transText))
            {
                var val = transText.GetString();
                if (!string.IsNullOrEmpty(val))
                {
                    return WebUtility.HtmlDecode(val);
                }
            }
            return string.Empty;
        }
    }
}
