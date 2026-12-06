using Moq;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Settings;
using Xunit;

namespace ServerPickerX.Tests.Services.Settings
{
    [CollectionDefinition("AppPaths", DisableParallelization = true)]
    public class AppPathsCollection { }

    [Collection("AppPaths")]
    public class SettingsMigrationTests : IDisposable
    {
        private readonly string _tempDir;

        public SettingsMigrationTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"spplus-settings-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            AppPaths.SetOverrideDataDirectory(_tempDir);
        }

        public void Dispose()
        {
            AppPaths.SetOverrideDataDirectory(null);
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch
            {
            }
        }

        [Fact]
        public void Defaults_MatchApprovedPreferences()
        {
            var settings = new JsonSetting(Path.Combine(_tempDir, "settings.json"));

            Assert.False(settings.game_accent_lighting_enabled);
            Assert.False(settings.remember_last_game);
            Assert.False(settings.restore_last_preset_on_startup);
            Assert.Equal("Exit", settings.close_behavior);
            Assert.True(settings.unblock_on_exit);
            Assert.True(settings.warn_before_exit_with_blocked_servers);
            Assert.True(settings.glow_effects_enabled);
            Assert.True(settings.audio_feedback_enabled);
            Assert.InRange(settings.audio_volume, 0.25, 0.35);
            Assert.Equal(0.30, settings.audio_volume, 2);
        }

        [Fact]
        public async Task SaveAndLoad_RoundTripsAllPreferencesAtomically()
        {
            string path = Path.Combine(_tempDir, "settings.json");
            var settings = new JsonSetting(new Mock<IMessageBoxService>().Object, new Mock<ILoggerService>().Object, path)
            {
                game_mode = "THE FINALS",
                close_behavior = "MinimizeToTray",
                unblock_on_exit = false,
                remember_last_game = true,
                restore_last_preset_on_startup = true,
                glow_intensity = 0.55,
                reduced_motion = true,
                game_accent_lighting_enabled = true,
                audio_volume = 0.15
            };

            bool saved = await settings.SaveSettingsAsync();
            Assert.True(saved);

            var reloaded = new JsonSetting(new Mock<IMessageBoxService>().Object, new Mock<ILoggerService>().Object, path);
            await reloaded.LoadSettingsAsync();

            Assert.Equal("THE FINALS", reloaded.game_mode);
            Assert.Equal("MinimizeToTray", reloaded.close_behavior);
            Assert.False(reloaded.unblock_on_exit);
            Assert.True(reloaded.remember_last_game);
            Assert.True(reloaded.restore_last_preset_on_startup);
            Assert.Equal(0.55, reloaded.glow_intensity, 2);
            Assert.True(reloaded.reduced_motion);
            Assert.True(reloaded.game_accent_lighting_enabled);
            Assert.Equal(0.15, reloaded.audio_volume, 2);
        }

        [Fact]
        public async Task LoadSettingsAsync_MigratesLegacySettingsAndPreservesPresets()
        {
            string legacyPath = Path.Combine(_tempDir, "legacy_settings.json");
            string targetPath = Path.Combine(_tempDir, "user_settings.json");

            await File.WriteAllTextAsync(legacyPath, """
            {
              "game_mode": "Deadlock",
              "render_mode": "Vulkan (GPU)",
              "language": "English | en-us",
              "server_revisions": { "1422450": "1794268433" },
              "is_clustered": true,
              "version_check_on_startup": false,
              "server_presets": [
                {
                  "Name": "EU Only",
                  "GameMode": "Deadlock",
                  "IsClustered": true,
                  "BlockedServerKeys": ["iad", "lax"]
                }
              ],
              "last_selected_preset_names": { "Deadlock": "EU Only" }
            }
            """);

            var settings = new JsonSetting(new Mock<IMessageBoxService>().Object, new Mock<ILoggerService>().Object, targetPath, legacyPath);
            await settings.LoadSettingsAsync();

            Assert.True(settings.WasMigratedFromLegacy);
            Assert.Equal("Deadlock", settings.game_mode);
            Assert.Equal("Vulkan (GPU)", settings.render_mode);
            Assert.True(settings.is_clustered);
            Assert.False(settings.version_check_on_startup);
            Assert.Single(settings.server_presets);
            Assert.Equal("EU Only", settings.GetLastSelectedPresetNameByGameMode());
            Assert.True(File.Exists(targetPath));
        }

        [Fact]
        public async Task LoadSettingsAsync_CorruptedJson_BacksUpAndRestoresDefaults()
        {
            string path = Path.Combine(_tempDir, "corrupted_settings.json");
            await File.WriteAllTextAsync(path, "{ broken json !!!");

            var settings = new JsonSetting(new Mock<IMessageBoxService>().Object, new Mock<ILoggerService>().Object, path);
            await settings.LoadSettingsAsync();

            Assert.True(settings.WasCorruptedOnLoad);
            Assert.Equal("Counter Strike 2", settings.game_mode);
            Assert.NotEmpty(Directory.GetFiles(AppPaths.GetBackupsDirectory(), "settings.corrupted.*.json"));
        }
    }
}
