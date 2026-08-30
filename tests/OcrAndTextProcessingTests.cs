using System;
using System.Text.Json;
using KuronekoPict.Models;
using KuronekoPict.Services;
using KuronekoPict.Services.Tts;
using Xunit;

namespace KuronekoPict.Tests
{
    public class OcrAndTextProcessingTests
    {
        [Fact]
        public void CleanAndSanitizeLine_ShouldCorrectGameFontOcrErrors()
        {
            var ocrService = new OcrService();
            
            // ユーザー事例: MODLJLE -> MODULE, YOLJR -> YOUR, Povver -> Power, SHLJT DOVVN -> SHUT DOWN
            var line1 = "MODLJLE Priority exceeds YOLJR Povver capacity.";
            var cleaned1 = ocrService.CleanAndSanitizeLine(line1);

            Assert.Contains("MODULE", cleaned1);
            Assert.Contains("YOUR", cleaned1);
            Assert.Contains("Power", cleaned1);

            var line2 = "Please SHLJT DOVVN the lower priority units.";
            var cleaned2 = ocrService.CleanAndSanitizeLine(line2);

            Assert.Contains("SHUT", cleaned2);
            Assert.Contains("DOWN", cleaned2);
        }

        [Fact]
        public void CleanAndFormatOcrText_ShouldPreserveExplicitLineBreaks()
        {
            var ocrService = new OcrService();
            var input = "Line 1: Item A\nLine 2: Item B\nLine 3: Item C";
            var result = ocrService.CleanAndFormatOcrText(input);

            var lines = result.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(3, lines.Length);
            Assert.Equal("Line 1: Item A", lines[0]);
            Assert.Equal("Line 2: Item B", lines[1]);
            Assert.Equal("Line 3: Item C", lines[2]);
        }

        [Fact]
        public void CleanAndFormatOcrText_ShouldJoinHyphenatedWords()
        {
            var ocrService = new OcrService();
            var input = "This is an inter-\r\nactive application with high per-\r\nformance.";
            var result = ocrService.CleanAndFormatOcrText(input);

            Assert.Contains("interactive application", result);
            Assert.Contains("performance.", result);
        }

        [Fact]
        public void CleanAndFormatOcrText_ShouldRemoveDecorativeSymbols()
        {
            var ocrService = new OcrService();
            var input = "◆ Quest Start ▶ Press [E] to interact. ------------------";
            var result = ocrService.CleanAndFormatOcrText(input);

            Assert.DoesNotContain("◆", result);
            Assert.DoesNotContain("▶", result);
            Assert.DoesNotContain("------------------", result);
            Assert.Contains("Quest Start Press [E] to interact.", result);
        }

        [Fact]
        public void ComputeHash_ShouldReturnIdenticalHashForSameText()
        {
            var text1 = "Sample text for hashing.";
            var text2 = "Sample text for hashing.";
            var text3 = "Different text.";

            var hash1 = OcrService.ComputeHash(text1);
            var hash2 = OcrService.ComputeHash(text2);
            var hash3 = OcrService.ComputeHash(text3);

            Assert.Equal(hash1, hash2);
            Assert.NotEqual(hash1, hash3);
        }

        [Fact]
        public void CleanTtsText_ShouldRemoveUrlsAndFilePaths()
        {
            var input = "Please check https://example.com/test and C:\\GameFiles\\App\\data.bin for more info!";
            var result = WindowsTtsEngine.CleanTtsText(input);

            Assert.DoesNotContain("https://example.com/test", result);
            Assert.DoesNotContain("C:\\GameFiles\\App\\data.bin", result);
            Assert.Contains("Please check and for more info", result);
        }

        [Fact]
        public void AppConfig_Serialization_ShouldWorkCorrectly()
        {
            var config = new AppConfig
            {
                FontSize = 24.5,
                OutputToFile = true,
                OutputFilePath = "test_output.txt",
                EnableTts = true,
                TtsEngineType = "VOICEVOX"
            };

            var json = JsonSerializer.Serialize(config);
            var deserialized = JsonSerializer.Deserialize<AppConfig>(json);

            Assert.NotNull(deserialized);
            Assert.Equal(24.5, deserialized.FontSize);
            Assert.True(deserialized.OutputToFile);
            Assert.Equal("test_output.txt", deserialized.OutputFilePath);
            Assert.True(deserialized.EnableTts);
            Assert.Equal("VOICEVOX", deserialized.TtsEngineType);
        }

        [Fact]
        public void QwenLlamaSharpEngine_ResolveModelPath_ShouldFindFileInAppDirectory()
        {
            var engine = new KuronekoPict.Services.Translation.QwenLlamaSharpEngine("Qwen2.5-0.5B-Instruct-Q4_K_M.gguf");
            var resolved = engine.ResolveModelPath();
            Assert.False(string.IsNullOrWhiteSpace(resolved));
        }
    }
}
