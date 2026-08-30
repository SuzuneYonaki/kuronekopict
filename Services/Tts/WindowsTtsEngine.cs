using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace KuronekoPict.Services.Tts
{
    public class WindowsTtsEngine : ITtsEngine
    {
        public string Name => "Windows Speech (WinRT)";
        private readonly SpeechSynthesizer _synthesizer;
        private readonly MediaPlayer _mediaPlayer;
        private readonly object _lock = new();

        public WindowsTtsEngine()
        {
            _synthesizer = new SpeechSynthesizer();
            _mediaPlayer = new MediaPlayer();
        }

        public IReadOnlyList<string> GetAvailableVoices()
        {
            return SpeechSynthesizer.AllVoices.Select(v => v.DisplayName).ToList();
        }

        public async Task SpeakAsync(string text, int volume, double rate, string voiceName, CancellationToken ct = default)
        {
            var cleanedText = CleanTtsText(text);
            if (string.IsNullOrWhiteSpace(cleanedText)) return;

            Stop();

            lock (_lock)
            {
                if (!string.IsNullOrEmpty(voiceName))
                {
                    var voice = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.DisplayName == voiceName || v.Description == voiceName);
                    if (voice != null)
                    {
                        _synthesizer.Voice = voice;
                    }
                }

                _synthesizer.Options.SpeakingRate = Math.Clamp(rate, 0.5, 2.0);
                _mediaPlayer.Volume = Math.Clamp(volume / 100.0, 0.0, 1.0);
            }

            ct.ThrowIfCancellationRequested();

            var stream = await _synthesizer.SynthesizeTextToStreamAsync(cleanedText);
            ct.ThrowIfCancellationRequested();

            var tcs = new TaskCompletionSource<bool>();

            void OnMediaEnded(MediaPlayer sender, object args)
            {
                _mediaPlayer.MediaEnded -= OnMediaEnded;
                tcs.TrySetResult(true);
            }

            void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
            {
                _mediaPlayer.MediaFailed -= OnMediaFailed;
                tcs.TrySetException(new Exception($"再生エラー: {args.ErrorMessage}"));
            }

            _mediaPlayer.MediaEnded += OnMediaEnded;
            _mediaPlayer.MediaFailed += OnMediaFailed;

            _mediaPlayer.Source = MediaSource.CreateFromStream(stream, stream.ContentType);
            _mediaPlayer.Play();

            using var reg = ct.Register(() =>
            {
                Stop();
                tcs.TrySetCanceled();
            });

            await tcs.Task;
        }

        public void Stop()
        {
            lock (_lock)
            {
                try
                {
                    _mediaPlayer.Pause();
                    _mediaPlayer.Source = null;
                }
                catch
                {
                    // Ignore
                }
            }
        }

        /// <summary>
        /// URLや特殊記号を読み上げないように無音化・スキップ
        /// </summary>
        public static string CleanTtsText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            // URLの除去
            text = Regex.Replace(text, @"https?:\/\/[^\s]+", " ");

            // ファイルパスの除去 (例: C:\ProgramFiles\App\test.exe または "C:\Program Files\App")
            text = Regex.Replace(text, @"(?:""[a-zA-Z]:\\[^""]+""|[a-zA-Z]:\\(?:[^\s\\/:*?""<>|]+\\)*[^\s\\/:*?""<>|]+)", " ");

            // 不要な記号の除去
            text = Regex.Replace(text, @"[#@\<\>\[\]{}|\\^~_`*+=/]+", " ");

            // 連続空白を単一化
            text = Regex.Replace(text, @"\s+", " ").Trim();

            return text;
        }
    }
}
