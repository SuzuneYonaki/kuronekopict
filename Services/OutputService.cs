using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using KuronekoPict.Models;

namespace KuronekoPict.Services
{
    public class OutputService
    {
        private readonly object _fileLock = new();

        public async Task WriteResultAsync(AppConfig config, OcrResultItem item)
        {
            if (!config.OutputToFile || string.IsNullOrWhiteSpace(config.OutputFilePath)) return;

            await Task.Run(() =>
            {
                lock (_fileLock)
                {
                    try
                    {
                        var path = config.OutputFilePath;
                        if (!Path.IsPathRooted(path))
                        {
                            path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);
                        }

                        var dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        {
                            Directory.CreateDirectory(dir);
                        }

                        var sb = new StringBuilder();
                        sb.AppendLine($"--- [{item.Timestamp:yyyy-MM-dd HH:mm:ss}] ({item.TriggerMode}) ---");
                        sb.AppendLine("[Original]");
                        sb.AppendLine(item.OriginalText);
                        sb.AppendLine("[Translated]");
                        sb.AppendLine(item.TranslatedText);
                        sb.AppendLine();

                        if (config.OutputAppend)
                        {
                            File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                        }
                        else
                        {
                            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
                        }
                    }
                    catch
                    {
                        // File write exception handled silently
                    }
                }
            });
        }
    }
}
