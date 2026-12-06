using Avalonia;
using Avalonia.Media;
using ServerPickerX.Constants;
using ServerPickerX.Helpers;
using ServerPickerX.Settings;
using System;
using System.IO;
using System.Text.Json;

namespace ServerPickerX
{
    internal sealed class Program
    {
        [STAThread]
        public static void Main(string[] args) => BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);

        public static AppBuilder BuildAvaloniaApp()
        {
            AppBuilder builder = AppBuilder.Configure<App>().UsePlatformDetect();

            // macOS uses Avalonia's native (Metal) backend with its defaults; render-mode overrides only apply on Windows/Linux.
            if (OperatingSystem.IsWindows())
            {
                builder = builder.With(new Win32PlatformOptions { RenderingMode = ResolveWindowsRenderMode() });
            }
            else if (OperatingSystem.IsLinux())
            {
                builder = builder.With(new X11PlatformOptions { RenderingMode = ResolveLinuxRenderMode() });
            }

            if (OperatingSystem.IsMacOS())
            {
                // Native look: use the macOS system UI font (San Francisco) instead of the bundled Inter.
                builder = builder.With(new FontManagerOptions { DefaultFamilyName = ".AppleSystemUIFont" });
            }
            else
            {
                builder = builder.WithInterFont();
            }

            return builder
#if DEBUG
                .WithDeveloperTools()
#endif
                .LogToTrace();
        }

        private static string? ResolveRenderModeFromSettings()
        {
            try
            {
                string primaryPath = AppPaths.GetSettingsFilePath();
                string legacyPath = AppPaths.GetLegacySettingsFilePath();
                string? targetPath = File.Exists(primaryPath)
                    ? primaryPath
                    : (File.Exists(legacyPath) ? legacyPath : null);

                if (targetPath == null)
                {
                    return null;
                }

                using FileStream settingsFile = File.OpenRead(targetPath);
                JsonSetting? localSettings = JsonSerializer.Deserialize(
                    settingsFile,
                    SourceGenerationContext.Default.JsonSetting);

                return localSettings?.render_mode;
            }
            catch
            {
                return null;
            }
        }

        private static Win32RenderingMode[] ResolveWindowsRenderMode()
        {
            string? renderMode = ResolveRenderModeFromSettings();
            if (string.IsNullOrWhiteSpace(renderMode))
            {
                return [Win32RenderingMode.Software];
            }

            return [RenderModes.ResolveWindowsRenderMode(renderMode)];
        }

        private static X11RenderingMode[] ResolveLinuxRenderMode()
        {
            string? renderMode = ResolveRenderModeFromSettings();
            if (string.IsNullOrWhiteSpace(renderMode))
            {
                return [X11RenderingMode.Software];
            }

            return [RenderModes.ResolveLinuxRenderMode(renderMode)];
        }
    }
}
