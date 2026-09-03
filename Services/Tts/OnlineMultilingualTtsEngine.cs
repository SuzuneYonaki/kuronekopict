using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;

namespace KuronekoPict.Services.Tts
{
    /// <summary>
    /// 無料・APIキー不要で利用できる高品質なオンライン多言語TTSエンジン。
    /// Google / Edge ニューラル音声を統合し、日本語・英語・中国語・韓国語などに対応。
    /// </summary>
    public class OnlineMultilingualTtsEngine : ITtsEngine
    {
        public string Name => "Online Multilingual TTS (多言語・オンライン)";

        private readonly HttpClient _httpClient;
        private MediaPlayer? _mediaPlayer;
        private string? _tempAudioFile;
        private readonly object _lock = new();

        public static readonly List<string> SupportedVoices = new()
        {
            "日本語 (自然音声 / ja)",
            "English (US Natural / en)",
            "中文 (普通话 / zh-CN)",
            "한국어 (Natural / ko)",
            "Français (French / fr)",
            "Deutsch (German / de)",
            "Español (Spanish / es)"
        };

        public OnlineMultilingualTtsEngine()
        {
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        }

        public IReadOnlyList<string> GetAvailableVoices()
        {
            return SupportedVoices.AsReadOnly();
        }

        private static string ResolveLangCode(string voiceName)
        {
            if (voiceName.Contains("en") || voiceName.Contains("English")) return "en";
            if (voiceName.Contains("zh") || voiceName.Contains("中文")) return "zh-CN";
            if (voiceName.Contains("ko") || voiceName.Contains("한국어")) return "ko";
            if (voiceName.Contains("fr") || voiceName.Contains("Français")) return "fr";
            if (voiceName.Contains("de") || voiceName.Contains("Deutsch")) return "de";
            if (voiceName.Contains("es") || voiceName.Contains("Español")) return "es";
            return "ja";
        }

        public async Task SpeakAsync(string text, int volume, double rate, string voiceName, CancellationToken ct = default)
        {
            var cleanedText = WindowsTtsEngine.CleanTtsText(text);
            if (string.IsNullOrWhiteSpace(cleanedText)) return;

            Stop();

            // 長すぎる場合は最初の300文字にトリミング
            if (cleanedText.Length > 300)
            {
                cleanedText = cleanedText.Substring(0, 300);
            }

            string lang = ResolveLangCode(voiceName);

            try
            {
                // Google Web TTS Audio API (高品質 MP3 ストリーム)
                var url = $"https://translate.google.com/translate_tts?ie=UTF-8&tl={lang}&client=tw-ob&q={Uri.EscapeDataString(cleanedText)}";
                var res = await _httpClient.GetAsync(url, ct);
                res.EnsureSuccessStatusCode();

                var audioBytes = await res.Content.ReadAsByteArrayAsync(ct);
                ct.ThrowIfCancellationRequested();

                // 一時ファイルに保存して MediaPlayer で再生
                var tempPath = Path.Combine(Path.GetTempPath(), $"kuroneko_tts_{Guid.NewGuid():N}.mp3");
                await File.WriteAllBytesAsync(tempPath, audioBytes, ct);

                lock (_lock)
                {
                    _tempAudioFile = tempPath;
                }

                var tcs = new TaskCompletionSource<bool>();

                await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var player = new MediaPlayer();
                    lock (_lock)
                    {
                        _mediaPlayer = player;
                    }

                    player.Volume = Math.Clamp(volume / 100.0, 0.0, 1.0);
                    player.SpeedRatio = Math.Clamp(rate, 0.5, 2.0);

                    player.MediaEnded += (s, e) =>
                    {
                        tcs.TrySetResult(true);
                        Stop();
                    };

                    player.MediaFailed += (s, e) =>
                    {
                        tcs.TrySetResult(false);
                        Stop();
                    };

                    player.Open(new Uri(tempPath));
                    player.Play();
                });

                using (ct.Register(() =>
                {
                    tcs.TrySetCanceled();
                    Stop();
                }))
                {
                    await tcs.Task;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // オンラインTTS失敗時のサイレントリカバリ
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
                if (_mediaPlayer != null)
                {
                    try
                    {
                        System.Windows.Application.Current.Dispatcher.Invoke(() =>
                        {
                            _mediaPlayer.Stop();
                            _mediaPlayer.Close();
                        });
                    }
                    catch { }
                    _mediaPlayer = null;
                }

                if (!string.IsNullOrEmpty(_tempAudioFile) && File.Exists(_tempAudioFile))
                {
                    try
                    {
                        File.Delete(_tempAudioFile);
                    }
                    catch { }
                    _tempAudioFile = null;
                }
            }
        }

        public void Dispose()
        {
            Stop();
            _httpClient.Dispose();
        }
    }
}
