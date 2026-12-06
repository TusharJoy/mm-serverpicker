using ServerPickerX.Constants;
using System;
using System.IO;

namespace ServerPickerX.Helpers
{
    public static class AppPaths
    {
        private static string? _overrideDataDirectory;

        public static void SetOverrideDataDirectory(string? directoryPath)
        {
            _overrideDataDirectory = string.IsNullOrWhiteSpace(directoryPath) ? null : directoryPath;
        }

        public static string GetUserDataDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_overrideDataDirectory))
            {
                Directory.CreateDirectory(_overrideDataDirectory);
                return _overrideDataDirectory;
            }

            string baseFolder = OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
                : OperatingSystem.IsMacOS()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
                : (Environment.GetEnvironmentVariable("XDG_CONFIG_HOME")
                   ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"));

            if (string.IsNullOrWhiteSpace(baseFolder))
            {
                baseFolder = AppContext.BaseDirectory;
            }

            string appDir = Path.Combine(baseFolder, AppMetadata.ExecutableName);
            Directory.CreateDirectory(appDir);
            return appDir;
        }

        public static string GetSettingsFilePath()
            => Path.Combine(GetUserDataDirectory(), "settings.json");

        public static string GetLegacySettingsFilePath()
            => Path.Combine(AppContext.BaseDirectory, "settings.json");

        public static string GetLogsDirectory()
        {
            string logsDir = Path.Combine(GetUserDataDirectory(), "logs");
            Directory.CreateDirectory(logsDir);
            return logsDir;
        }

        public static string GetLogFilePath()
            => Path.Combine(GetLogsDirectory(), AppMetadata.LogFileName);

        public static string GetBackupsDirectory()
        {
            string backupsDir = Path.Combine(GetUserDataDirectory(), "backups");
            Directory.CreateDirectory(backupsDir);
            return backupsDir;
        }
    }
}
