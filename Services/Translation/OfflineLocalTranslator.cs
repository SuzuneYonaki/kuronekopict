using System;
using System.Threading;
using System.Threading.Tasks;

namespace KuronekoPict.Services.Translation
{
    public class OfflineLocalTranslator : ITranslator
    {
        public string Name => "Offline / CTranslate2 (Local)";

        public Task<string> TranslateAsync(string text, string sourceLang, string targetLang, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(text)) return Task.FromResult(string.Empty);

            // CTranslate2やローカル推論ライブラリとのブリッジ用スタブ/フォールバック
            // 外部CTranslate2 Pythonサービスやネイティブdllを統合可能
            return Task.FromResult($"[Offline Local]: {text}");
        }
    }
}
