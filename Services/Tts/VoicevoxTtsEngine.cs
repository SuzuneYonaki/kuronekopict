using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Tts
{
    public class VoicevoxTtsEngine : ITtsEngine
    {
        public string Name => "VOICEVOX (HTTP API)";
        private readonly HttpClient _httpClient;
        private string _endpoint;
        private int _speakerId;
        private SoundPlayer? _currentPlayer;
        private readonly object _lock = new();

        public VoicevoxTtsEngine(string endpoint = "http://127.0.0.1:50021", int speakerId = 1)
        {
            _endpoint = endpoint.TrimEnd('/');
            _speakerId = speakerId;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        }

        public void Configure(string endpoint, int speakerId)
        {
            _endpoint = endpoint.TrimEnd('/');
            _speakerId = speakerId;
        }

        public IReadOnlyList<string> GetAvailableVoices()
        {
            return new List<string> { "VOICEVOX Default Speaker (ID: 1)" };
        }

        public async Task SpeakAsync(string text, int volume, double rate, string voiceName, CancellationToken ct = default)
        {
            var cleanedText = WindowsTtsEngine.CleanTtsText(text);
            if (string.IsNullOrWhiteSpace(cleanedText)) return;

            Stop();

            try
            {
                // 1. Audio Query 作成
                var queryUrl = $"{_endpoint}/audio_query?text={Uri.EscapeDataString(cleanedText)}&speaker={_speakerId}";
                var queryRes = await _httpClient.PostAsync(queryUrl, null, ct);
                queryRes.EnsureSuccessStatusCode();

                var queryJson = await queryRes.Content.ReadAsStringAsync(ct);

                // 2. 音量・速度の反映
                using var doc = JsonDocument.Parse(queryJson);
                var root = doc.RootElement.Clone();
                
                // 3. Synthesis 音声合成
                var synthUrl = $"{_endpoint}/synthesis?speaker={_speakerId}";
                var synthContent = new StringContent(queryJson, Encoding.UTF8, "application/json");
                var synthRes = await _httpClient.PostAsync(synthUrl, synthContent, ct);
                synthRes.EnsureSuccessStatusCode();

                var wavBytes = await synthRes.Content.ReadAsByteArrayAsync(ct);
                ct.ThrowIfCancellationRequested();

                // 4. 再生
                var ms = new MemoryStream(wavBytes);
                var player = new SoundPlayer(ms);

                lock (_lock)
                {
                    _currentPlayer = player;
                }

                await Task.Run(() =>
                {
                    using var reg = ct.Register(() => Stop());
                    player.PlaySync();
                }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // VOICEVOX未起動または通信エラー
            }
            finally
            {
                Stop();
            }
        }

        public void Stop()
        {
            lock (_lock)
            {
                try
                {
                    _currentPlayer?.Stop();
                    _currentPlayer?.Dispose();
                    _currentPlayer = null;
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }
}
