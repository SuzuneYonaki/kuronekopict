using System;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Translation
{
    public interface ITranslator : IDisposable
    {
        string Name { get; }
        Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default);
        void IDisposable.Dispose() { }
    }
}
