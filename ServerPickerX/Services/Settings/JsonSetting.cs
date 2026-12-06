using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.DependencyInjection;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Services.Servers;
using ServerPickerX.Services.Settings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ServerPickerX.Settings
{
    [JsonSerializable(typeof(JsonSetting))]
    [JsonSerializable(typeof(PresetModel))]
    [JsonSerializable(typeof(List<PresetModel>))]
    internal partial class SourceGenerationContext : JsonSerializerContext { }

    public class JsonSetting : ISetting
    {
        public virtual string warning { get; private set; } = "Do not modify settings here! Only modify settings through ServerPicker+.";

        public virtual int schema_version { get; set; } = 2;

        public virtual string game_mode { set; get; } = "Counter Strike 2";

        public virtual string render_mode { set; get; } = "Software (CPU)";

        public virtual string language { set; get; } = "English | en-us";

        public virtual Dictionary<string, string> server_revisions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public virtual bool is_clustered { get; set; } = false;

        public virtual bool version_check_on_startup { get; set; } = true;

        public virtual List<PresetModel> server_presets { get; set; } = [];

        public virtual Dictionary<string, string> last_selected_preset_names { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        // Lifecycle & Startup Preferences
        public virtual bool has_seen_first_launch_notice { get; set; } = false;
        public virtual bool remember_last_game { get; set; } = false;
        public virtual bool restore_last_preset_on_startup { get; set; } = false;
        public virtual string close_behavior { get; set; } = "Exit";
        public virtual bool unblock_on_exit { get; set; } = true;
        public virtual bool warn_before_exit_with_blocked_servers { get; set; } = true;

        // Visual & Motion Preferences (True OLED Black, game-specific lighting OFF by default)
        public virtual bool glow_effects_enabled { get; set; } = true;
        public virtual double glow_intensity { get; set; } = 0.75;
        public virtual bool animations_enabled { get; set; } = true;
        public virtual bool reduced_motion { get; set; } = false;
        public virtual bool game_accent_lighting_enabled { get; set; } = false;

        // Tactile Audio Preferences
        public virtual bool audio_feedback_enabled { get; set; } = true;
        public virtual double audio_volume { get; set; } = 0.30;

        public virtual Dictionary<string, List<string>> pinned_server_keys { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public virtual string list_density { get; set; } = "Comfortable";

        // Internal Tracking
        public virtual bool has_seen_tray_notice { get; set; } = false;
        public virtual bool last_session_had_active_blocks { get; set; } = false;

        [JsonIgnore]
        public readonly string jsonFilePath;

        [JsonIgnore]
        public readonly string? legacyJsonFilePath;

        [JsonIgnore]
        public bool WasCorruptedOnLoad { get; private set; }

        [JsonIgnore]
        public bool WasMigratedFromLegacy { get; private set; }

        [JsonIgnore]
        public readonly JsonSerializerOptions serializerOptions = new()
        {
            TypeInfoResolver = SourceGenerationContext.Default,
            WriteIndented = true,
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        [JsonIgnore]
        private IMessageBoxService? _messageBoxService { get; set; }

        [JsonIgnore]
        private ILoggerService? _loggerService { get; set; }

        public JsonSetting()
        {
            jsonFilePath = AppPaths.GetSettingsFilePath();
            legacyJsonFilePath = AppPaths.GetLegacySettingsFilePath();
        }

        public JsonSetting(string customFilePath, string? customLegacyPath = null)
        {
            jsonFilePath = customFilePath;
            legacyJsonFilePath = customLegacyPath;
        }

        public JsonSetting(
            IMessageBoxService messageBoxService,
            ILoggerService logger)
            : this()
        {
            _messageBoxService = messageBoxService;
            _loggerService = logger;
        }

        public JsonSetting(
            IMessageBoxService messageBoxService,
            ILoggerService logger,
            string customFilePath,
            string? customLegacyPath = null)
            : this(customFilePath, customLegacyPath)
        {
            _messageBoxService = messageBoxService;
            _loggerService = logger;
        }

        public virtual async Task LoadSettingsAsync()
        {
            WasCorruptedOnLoad = false;
            WasMigratedFromLegacy = false;

            try
            {
                string? targetDirectory = Path.GetDirectoryName(jsonFilePath);
                if (!string.IsNullOrWhiteSpace(targetDirectory))
                {
                    Directory.CreateDirectory(targetDirectory);
                }

                // Migrate legacy ./settings.json on first launch if target settings file does not exist yet
                if (!File.Exists(jsonFilePath) &&
                    !string.IsNullOrWhiteSpace(legacyJsonFilePath) &&
                    !string.Equals(Path.GetFullPath(jsonFilePath), Path.GetFullPath(legacyJsonFilePath), StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(legacyJsonFilePath))
                {
                    await MigrateFromPathAsync(legacyJsonFilePath);
                    return;
                }

                if (!File.Exists(jsonFilePath))
                {
                    await SaveSettingsAsync();
                    return;
                }

                await ReadAndApplyFromFileAsync(jsonFilePath);
            }
            catch (JsonException ex)
            {
                WasCorruptedOnLoad = true;
                await BackupCorruptedFileAsync(jsonFilePath);
                if (_loggerService != null)
                {
                    await _loggerService.LogErrorAsync("Corrupted settings.json detected; backed up and restored defaults", ex.Message);
                }

                ResetToDefaults();
                await SaveSettingsAsync();
            }
            catch (Exception ex)
            {
                if (_loggerService != null)
                {
                    await _loggerService.LogErrorAsync("An error has occurred while loading json settings", ex.Message);
                }

                if (_messageBoxService != null)
                {
                    await _messageBoxService.ShowMessageBoxAsync("Error", "An error has occurred while loading settings.");
                }
            }
        }

        public virtual async Task<bool> SaveSettingsAsync()
        {
            try
            {
                string? directory = Path.GetDirectoryName(jsonFilePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string tempPath = jsonFilePath + $".tmp.{Guid.NewGuid():N}";
                await using (FileStream tempStream = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await JsonSerializer.SerializeAsync(tempStream, this, SourceGenerationContext.Default.JsonSetting);
                    await tempStream.FlushAsync();
                }

                File.Move(tempPath, jsonFilePath, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                if (_loggerService != null)
                {
                    await _loggerService.LogErrorAsync("An error has occurred while saving json settings", ex.Message);
                }

                if (_messageBoxService != null)
                {
                    await _messageBoxService.ShowMessageBoxAsync("Error", "An error has occurred while saving settings.");
                }

                return false;
            }
        }

        public virtual void ResetToDefaults()
        {
            schema_version = 2;
            game_mode = "Counter Strike 2";
            render_mode = "Software (CPU)";
            language = "English | en-us";
            server_revisions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            is_clustered = false;
            version_check_on_startup = true;
            server_presets = [];
            last_selected_preset_names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            has_seen_first_launch_notice = false;
            remember_last_game = false;
            restore_last_preset_on_startup = false;
            close_behavior = "Exit";
            unblock_on_exit = true;
            warn_before_exit_with_blocked_servers = true;
            glow_effects_enabled = true;
            glow_intensity = 0.75;
            animations_enabled = true;
            reduced_motion = false;
            game_accent_lighting_enabled = false;
            audio_feedback_enabled = true;
            audio_volume = 0.30;
            pinned_server_keys = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            list_density = "Comfortable";
            has_seen_tray_notice = false;
            last_session_had_active_blocks = false;
        }

        private async Task MigrateFromPathAsync(string sourcePath)
        {
            try
            {
                await ReadAndApplyFromFileAsync(sourcePath);
                schema_version = 2;
                WasMigratedFromLegacy = true;
                await SaveSettingsAsync();

                if (_loggerService != null)
                {
                    await _loggerService.LogInfoAsync($"Migrated legacy settings from '{sourcePath}' to '{jsonFilePath}'.");
                }
            }
            catch (JsonException ex)
            {
                WasCorruptedOnLoad = true;
                await BackupCorruptedFileAsync(sourcePath);
                if (_loggerService != null)
                {
                    await _loggerService.LogWarningAsync($"Legacy settings file '{sourcePath}' was unreadable ({ex.Message}); starting with defaults.");
                }

                ResetToDefaults();
                await SaveSettingsAsync();
            }
        }

        private async Task ReadAndApplyFromFileAsync(string path)
        {
            await using FileStream settingsFile = File.OpenRead(path);
            JsonSetting? localSettings = await JsonSerializer.DeserializeAsync(
                settingsFile,
                SourceGenerationContext.Default.JsonSetting);

            if (localSettings is null)
            {
                throw new JsonException("Deserialized settings payload was null.");
            }

            ApplyDeserializedValues(localSettings);
        }

        private void ApplyDeserializedValues(JsonSetting localSettings)
        {
            schema_version = localSettings.schema_version < 2 ? 2 : localSettings.schema_version;
            game_mode = string.IsNullOrWhiteSpace(localSettings.game_mode) ? "Counter Strike 2" : localSettings.game_mode;
            render_mode = string.IsNullOrWhiteSpace(localSettings.render_mode) ? "Software (CPU)" : localSettings.render_mode;
            language = string.IsNullOrWhiteSpace(localSettings.language) ? "English | en-us" : localSettings.language;
            server_revisions = localSettings.server_revisions != null
                ? new Dictionary<string, string>(localSettings.server_revisions, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            is_clustered = localSettings.is_clustered;
            version_check_on_startup = localSettings.version_check_on_startup;
            server_presets = (localSettings.server_presets ?? [])
                .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.GameMode))
                .ToList();
            last_selected_preset_names = localSettings.last_selected_preset_names != null
                ? new Dictionary<string, string>(localSettings.last_selected_preset_names, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            has_seen_first_launch_notice = localSettings.has_seen_first_launch_notice;
            remember_last_game = localSettings.remember_last_game;
            restore_last_preset_on_startup = localSettings.restore_last_preset_on_startup;
            close_behavior = localSettings.close_behavior is "MinimizeToTray" or "Exit"
                ? localSettings.close_behavior
                : "Exit";
            unblock_on_exit = localSettings.unblock_on_exit;
            warn_before_exit_with_blocked_servers = localSettings.warn_before_exit_with_blocked_servers;

            glow_effects_enabled = localSettings.glow_effects_enabled;
            glow_intensity = Math.Clamp(localSettings.glow_intensity <= 0 && localSettings.schema_version < 2 ? 0.75 : localSettings.glow_intensity, 0.0, 1.0);
            animations_enabled = localSettings.animations_enabled;
            reduced_motion = localSettings.reduced_motion;
            game_accent_lighting_enabled = localSettings.game_accent_lighting_enabled;

            audio_feedback_enabled = localSettings.audio_feedback_enabled;
            audio_volume = Math.Clamp(localSettings.audio_volume <= 0 && localSettings.schema_version < 2 ? 0.30 : localSettings.audio_volume, 0.0, 1.0);
            pinned_server_keys = localSettings.pinned_server_keys != null
                ? new Dictionary<string, List<string>>(localSettings.pinned_server_keys, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            list_density = localSettings.list_density is "Compact" or "Comfortable"
                ? localSettings.list_density
                : "Comfortable";

            has_seen_tray_notice = localSettings.has_seen_tray_notice;
            last_session_had_active_blocks = localSettings.last_session_had_active_blocks;
        }

        private static async Task BackupCorruptedFileAsync(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                string backupName = $"settings.corrupted.{DateTime.UtcNow:yyyyMMddHHmmss}.json";
                string backupPath = Path.Combine(AppPaths.GetBackupsDirectory(), backupName);
                await File.WriteAllBytesAsync(backupPath, await File.ReadAllBytesAsync(path));
            }
            catch
            {
                // Best-effort backup
            }
        }

        public async Task<string> GetRevisionByGameModeAsync()
        {
            try
            {
                string appId = GetCurrentAppId();
                return server_revisions.TryGetValue(appId, out string? revision) ? revision : "-1";
            }
            catch (InvalidOperationException ex)
            {
                if (_loggerService != null)
                {
                    await _loggerService.LogErrorAsync("An error has occurred while getting server revision by current game mode", ex.Message);
                }

                throw;
            }
        }

        public async Task SetRevisionByGameModeAsync(string revision)
        {
            try
            {
                string appId = GetCurrentAppId();
                server_revisions[appId] = revision;
                await SaveSettingsAsync();
            }
            catch (InvalidOperationException ex)
            {
                if (_loggerService != null)
                {
                    await _loggerService.LogErrorAsync("An error has occurred while setting server revision by current game mode", ex.Message);
                }

                throw;
            }
        }

        private string GetCurrentAppId()
        {
            ServerDefinitionProvider serverDefinitionProvider =
                ServiceLocator.GetRequiredService<ServerDefinitionProvider>();

            return serverDefinitionProvider.GetAppIdByGameMode(game_mode);
        }

        public async Task SetGameModeAsync(string gameMode)
        {
            game_mode = gameMode;
            await SaveSettingsAsync();
        }

        public async Task SetRenderModeAsync(string renderMode)
        {
            render_mode = renderMode;
            await SaveSettingsAsync();
        }

        public async Task SetLanguageAsync(string languageValue)
        {
            language = languageValue;
            await SaveSettingsAsync();
        }

        public string GetLastSelectedPresetNameByGameMode()
        {
            if (string.IsNullOrWhiteSpace(game_mode))
            {
                return string.Empty;
            }

            return last_selected_preset_names.TryGetValue(game_mode, out string? presetName)
                ? presetName
                : string.Empty;
        }

        public async Task SetLastSelectedPresetNameByGameModeAsync(string presetName)
        {
            if (string.IsNullOrWhiteSpace(game_mode))
            {
                return;
            }

            last_selected_preset_names[game_mode] = presetName;
            await SaveSettingsAsync();
        }

        public async Task ClearLastSelectedPresetNameByGameModeAsync()
        {
            if (string.IsNullOrWhiteSpace(game_mode))
            {
                return;
            }

            last_selected_preset_names.Remove(game_mode);
            await SaveSettingsAsync();
        }

        public List<PresetModel> GetPresetsByGameMode(string gameMode)
        {
            string normalizedGameMode = gameMode ?? string.Empty;

            return (server_presets ?? [])
                .Where(preset => (preset.GameMode ?? string.Empty).Equals(normalizedGameMode, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public PresetModel? GetPresetByGameMode(string gameMode, string presetName)
        {
            string normalizedGameMode = gameMode ?? string.Empty;
            string normalizedPresetName = presetName ?? string.Empty;

            return (server_presets ?? []).FirstOrDefault(preset =>
                (preset.GameMode ?? string.Empty).Equals(normalizedGameMode, StringComparison.OrdinalIgnoreCase) &&
                (preset.Name ?? string.Empty).Equals(normalizedPresetName, StringComparison.OrdinalIgnoreCase));
        }

        public bool HasDuplicatePresetNameByCurrentGameMode(string presetName)
        {
            string normalizedPresetName = presetName ?? string.Empty;

            return (server_presets ?? [])
                .Count(preset =>
                    (preset.GameMode ?? string.Empty).Equals(game_mode, StringComparison.OrdinalIgnoreCase) &&
                    (preset.Name ?? string.Empty).Equals(normalizedPresetName, StringComparison.OrdinalIgnoreCase)) > 1;
        }

        public async Task AddOrUpdatePresetAsync(PresetModel preset)
        {
            server_presets ??= [];

            PresetModel? existingPreset = GetPresetByGameMode(preset.GameMode, preset.Name);

            List<string> blockedServerKeys = preset.BlockedServerKeys
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (existingPreset == null)
            {
                server_presets.Add(new PresetModel
                {
                    Name = preset.Name,
                    GameMode = preset.GameMode,
                    IsClustered = preset.IsClustered,
                    BlockedServerKeys = blockedServerKeys,
                    IsAllowList = preset.IsAllowList,
                    LastModifiedUtc = preset.LastModifiedUtc == default ? DateTime.UtcNow : preset.LastModifiedUtc
                });
            }
            else
            {
                existingPreset.IsClustered = preset.IsClustered;
                existingPreset.BlockedServerKeys = blockedServerKeys;
                existingPreset.IsAllowList = preset.IsAllowList;
                existingPreset.LastModifiedUtc = DateTime.UtcNow;
            }

            await SaveSettingsAsync();
        }

        public bool IsServerPinned(string gameMode, string serverKey)
        {
            if (string.IsNullOrWhiteSpace(gameMode) || string.IsNullOrWhiteSpace(serverKey))
            {
                return false;
            }

            return pinned_server_keys.TryGetValue(gameMode, out List<string>? keys) &&
                   keys.Contains(serverKey, StringComparer.OrdinalIgnoreCase);
        }

        public async Task<bool> TogglePinnedServerAsync(string gameMode, string serverKey)
        {
            if (string.IsNullOrWhiteSpace(gameMode) || string.IsNullOrWhiteSpace(serverKey))
            {
                return false;
            }

            if (!pinned_server_keys.TryGetValue(gameMode, out List<string>? keys))
            {
                keys = [];
                pinned_server_keys[gameMode] = keys;
            }

            int idx = keys.FindIndex(k => k.Equals(serverKey, StringComparison.OrdinalIgnoreCase));
            bool nowPinned;
            if (idx >= 0)
            {
                keys.RemoveAt(idx);
                nowPinned = false;
            }
            else
            {
                keys.Add(serverKey);
                nowPinned = true;
            }

            await SaveSettingsAsync();
            return nowPinned;
        }

        public async Task RemovePresetAsync(string gameMode, string presetName)
        {
            server_presets ??= [];
            server_presets.RemoveAll(preset =>
                preset.GameMode.Equals(gameMode, StringComparison.OrdinalIgnoreCase) &&
                preset.Name.Equals(presetName, StringComparison.OrdinalIgnoreCase));

            await SaveSettingsAsync();
        }

        public async Task<bool> PrunePresetEntriesByGameModeAsync(
            string gameMode,
            HashSet<string> clusteredServerKeys,
            HashSet<string> unclusteredServerKeys)
        {
            if (string.IsNullOrWhiteSpace(gameMode))
            {
                return false;
            }

            server_presets ??= [];

            bool presetsChanged = false;

            foreach (PresetModel preset in server_presets.Where(preset =>
                         (preset.GameMode ?? string.Empty).Equals(gameMode, StringComparison.OrdinalIgnoreCase)))
            {
                HashSet<string> validServerKeys = preset.IsClustered
                    ? clusteredServerKeys
                    : unclusteredServerKeys;

                List<string> prunedServerKeys = (preset.BlockedServerKeys ?? [])
                    .Where(serverKey => !string.IsNullOrWhiteSpace(serverKey) && validServerKeys.Contains(serverKey))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(serverKey => serverKey, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                List<string> currentServerKeys = (preset.BlockedServerKeys ?? [])
                    .Where(serverKey => !string.IsNullOrWhiteSpace(serverKey))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(serverKey => serverKey, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (currentServerKeys.SequenceEqual(prunedServerKeys, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                preset.BlockedServerKeys = prunedServerKeys;
                presetsChanged = true;
            }

            if (!presetsChanged)
            {
                return false;
            }

            await SaveSettingsAsync();
            return true;
        }
    }
}
