using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Tts
{
    public interface ITtsEngine
    {
        string Name { get; }
        Task SpeakAsync(string text, int volume, double rate, string voiceName, CancellationToken ct = default);
        void Stop();
        IReadOnlyList<string> GetAvailableVoices();
    }
}
