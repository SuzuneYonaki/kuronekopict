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
    public class VoicevoxSpeakerInfo
    {
        public string Name { get; set; } = string.Empty;
        public int Id { get; set; }
        public string DisplayName => $"{Name} [ID: {Id}]";
    }

    public class VoicevoxTtsEngine : ITtsEngine
    {
        public string Name => "VOICEVOX (HTTP API)";
        private readonly HttpClient _httpClient;
        private string _endpoint;
        private int _speakerId;
        private SoundPlayer? _currentPlayer;
        private readonly object _lock = new();

        private static readonly List<string> CachedVoices = new();
        private static readonly Dictionary<string, int> VoiceNameToId = new();

        public VoicevoxTtsEngine(string endpoint = "http://127.0.0.1:50021", int speakerId = 1)
        {
            _endpoint = endpoint.TrimEnd('/');
            _speakerId = speakerId;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        }

        public void Configure(string endpoint, int speakerId)
        {
            _endpoint = endpoint.TrimEnd('/');
            _speakerId = speakerId;
        }

        /// <summary>
        /// VOICEVOX エンジンから登録されている話者・スタイル一覧を動的に同期取得
        /// </summary>
        public IReadOnlyList<string> GetAvailableVoices()
        {
            if (CachedVoices.Count > 0)
            {
                return CachedVoices.AsReadOnly();
            }

            try
            {
                var speakers = FetchSpeakersAsync().GetAwaiter().GetResult();
                if (speakers.Count > 0)
                {
                    return speakers.AsReadOnly();
                }
            }
            catch
            {
                // 通信失敗時はデフォルト
            }

            return new List<string> { "四国めたん (ノーマル) [ID: 2]", "ずんだもん (ノーマル) [ID: 3]", "春日部つむぎ (ノーマル) [ID: 8]", "雨晴はう (ノーマル) [ID: 10]", "波音リツ (ノーマル) [ID: 9]" };
        }

        /// <summary>
        /// GET /speakers を非同期で取得してキャッシュを更新
        /// </summary>
        public async Task<List<string>> FetchSpeakersAsync(CancellationToken ct = default)
        {
            var list = new List<string>();
            try
            {
                var url = $"{_endpoint}/speakers";
                var res = await _httpClient.GetAsync(url, ct);
                if (!res.IsSuccessStatusCode) return list;

                var json = await res.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);

                CachedVoices.Clear();
                VoiceNameToId.Clear();

                foreach (var speaker in doc.RootElement.EnumerateArray())
                {
                    string speakerName = speaker.GetProperty("name").GetString() ?? "Unknown";
                    if (speaker.TryGetProperty("styles", out var styles))
                    {
                        foreach (var style in styles.EnumerateArray())
                        {
                            string styleName = style.GetProperty("name").GetString() ?? "ノーマル";
                            int id = style.GetProperty("id").GetInt32();
                            string displayName = $"{speakerName} ({styleName}) [ID: {id}]";

                            list.Add(displayName);
                            CachedVoices.Add(displayName);
                            VoiceNameToId[displayName] = id;
                        }
                    }
                }
            }
            catch
            {
                // VOICEVOX未起動または通信不可
            }

            return list;
        }

        public static int? GetSpeakerIdFromDisplayName(string displayName)
        {
            if (VoiceNameToId.TryGetValue(displayName, out int id))
            {
                return id;
            }

            // [ID: 12] のような正規表現で抽出フォールバック
            var match = System.Text.RegularExpressions.Regex.Match(displayName, @"\[ID:\s*(\d+)\]");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int parsedId))
            {
                return parsedId;
            }

            return null;
        }

        public async Task SpeakAsync(string text, int volume, double rate, string voiceName, CancellationToken ct = default)
        {
            var cleanedText = WindowsTtsEngine.CleanTtsText(text);
            if (string.IsNullOrWhiteSpace(cleanedText)) return;

            Stop();

            // 指定された voiceName から speakerId を解決
            int speakerToUse = _speakerId;
            if (!string.IsNullOrEmpty(voiceName))
            {
                var resolvedId = GetSpeakerIdFromDisplayName(voiceName);
                if (resolvedId.HasValue)
                {
                    speakerToUse = resolvedId.Value;
                }
            }

            try
            {
                // 1. Audio Query 作成
                var queryUrl = $"{_endpoint}/audio_query?text={Uri.EscapeDataString(cleanedText)}&speaker={speakerToUse}";
                var queryRes = await _httpClient.PostAsync(queryUrl, null, ct);
                queryRes.EnsureSuccessStatusCode();

                var queryJson = await queryRes.Content.ReadAsStringAsync(ct);

                // 2. 音量・速度の反映
                using var doc = JsonDocument.Parse(queryJson);
                var root = doc.RootElement.Clone();

                // 速度と音量のJSONプロパティ調整
                var queryObj = JsonSerializer.Deserialize<Dictionary<string, object>>(queryJson);
                if (queryObj != null)
                {
                    queryObj["speedScale"] = rate;
                    queryObj["volumeScale"] = Math.Clamp(volume / 100.0, 0.0, 2.0);
                    queryJson = JsonSerializer.Serialize(queryObj);
                }

                // 3. Synthesis 音声合成
                var synthUrl = $"{_endpoint}/synthesis?speaker={speakerToUse}";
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
                catch { }
            }
        }

        public void Dispose()
        {
            Stop();
            _httpClient.Dispose();
        }
    }
}
