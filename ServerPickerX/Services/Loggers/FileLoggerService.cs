using ServerPickerX.Helpers;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Loggers
{
    public class FileLoggerService : ILoggerService
    {
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public string LogFilePath => AppPaths.GetLogFilePath();

        public Task LogErrorAsync(string message, string? details = null)
        {
            string logMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] ERROR: {message}";
            if (!string.IsNullOrEmpty(details))
            {
                logMessage += $" | Details: {details}";
            }

            return WriteLineAsync(logMessage);
        }

        public Task LogInfoAsync(string message)
            => WriteLineAsync($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] INFO: {message}");

        public Task LogWarningAsync(string message)
            => WriteLineAsync($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] WARNING: {message}");

        private async Task WriteLineAsync(string line)
        {
            await _writeLock.WaitAsync();
            try
            {
                string path = LogFilePath;
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                await File.AppendAllTextAsync(path, line + Environment.NewLine);
            }
            catch
            {
                // Logging must never crash core operations
            }
            finally
            {
                _writeLock.Release();
            }
        }
    }
}
