using System;
using KuronekoPict.Models;

namespace KuronekoPict.Services.Translation
{
    public static class TranslationEngineFactory
    {
        public static ITranslator CreateEngine(AppConfig config)
        {
            return config.TranslatorType switch
            {
                "Qwen" => new QwenLlamaSharpEngine(
                    config.QwenModelPath,
                    config.Device,
                    config.GpuLayerCount,
                    config.CpuThreads,
                    config.ContextSize,
                    config.QwenTemperature,
                    config.QwenSystemPrompt
                ),
                "LocalAI" => new LocalAiTranslator(config.LocalAiEndpoint, config.LocalAiModel),
                "DeepLWeb" => new DeepLWebTranslator(config.DeepLApiKey),
                "OfflineLocal" => new OfflineLocalTranslator(),
                _ => new GoogleWebTranslator()
            };
        }
    }
}
