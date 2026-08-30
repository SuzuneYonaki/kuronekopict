using System;
using System.Collections.Generic;
using System.Linq;
using System.Speech.Synthesis;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Tts
{
    public class Sapi5TtsEngine : ITtsEngine
    {
        public string Name => "SAPI5 (Desktop)";
        private readonly SpeechSynthesizer _synthesizer;
        private readonly object _lock = new();

        public Sapi5TtsEngine()
        {
            _synthesizer = new SpeechSynthesizer();
        }

        public IReadOnlyList<string> GetAvailableVoices()
        {
            return _synthesizer.GetInstalledVoices()
                .Where(v => v.Enabled)
                .Select(v => v.VoiceInfo.Name)
                .ToList();
        }

        public Task SpeakAsync(string text, int volume, double rate, string voiceName, CancellationToken ct = default)
        {
            var cleanedText = WindowsTtsEngine.CleanTtsText(text);
            if (string.IsNullOrWhiteSpace(cleanedText)) return Task.CompletedTask;

            Stop();

            lock (_lock)
            {
                if (!string.IsNullOrEmpty(voiceName))
                {
                    try { _synthesizer.SelectVoice(voiceName); } catch { }
                }

                _synthesizer.Volume = Math.Clamp(volume, 0, 100);
                // rate 0.5 - 2.0 -> -10 to 10
                int sapiRate = (int)Math.Round((rate - 1.0) * 10);
                _synthesizer.Rate = Math.Clamp(sapiRate, -10, 10);
            }

            var tcs = new TaskCompletionSource<bool>();

            void OnSpeakCompleted(object? sender, SpeakCompletedEventArgs e)
            {
                _synthesizer.SpeakCompleted -= OnSpeakCompleted;
                if (e.Cancelled)
                    tcs.TrySetCanceled();
                else if (e.Error != null)
                    tcs.TrySetException(e.Error);
                else
                    tcs.TrySetResult(true);
            }

            _synthesizer.SpeakCompleted += OnSpeakCompleted;
            _synthesizer.SpeakAsync(cleanedText);

            ct.Register(() =>
            {
                Stop();
                tcs.TrySetCanceled();
            });

            return tcs.Task;
        }

        public void Stop()
        {
            lock (_lock)
            {
                try
                {
                    _synthesizer.SpeakAsyncCancelAll();
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }
}
