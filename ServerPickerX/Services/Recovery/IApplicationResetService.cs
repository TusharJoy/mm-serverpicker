using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.Servers;
using ServerPickerX.Services.SystemFirewalls;
using ServerPickerX.Settings;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Recovery
{
    public sealed record ApplicationResetOptions
    {
        public bool RemoveOwnedFirewallRules { get; init; } = true;
        public bool IncludeVerifiedLegacyRules { get; init; } = false;
        public bool ClearCachedServerInfo { get; init; } = true;
        public bool ClearRememberedPresetState { get; init; } = true;
        public bool RestoreDefaultPreferences { get; init; } = true;
        public bool DeleteCustomPresets { get; init; } = false;
        public bool ClearApplicationLogs { get; init; } = false;
        public bool RestoreDefaultServerDefinitions { get; init; } = false;
    }

    public sealed record ResetImpactPreview
    {
        public int OwnedFirewallRuleCount { get; init; }
        public int LegacyFirewallRuleCount { get; init; }
        public int CachedRevisionCount { get; init; }
        public int RememberedPresetCount { get; init; }
        public int CustomPresetCount { get; init; }
        public int LogFileCount { get; init; }
    }

    public sealed record ResetCategoryOutcome(
        string CategoryName,
        CleanupCategoryStatus Status,
        string Detail
    );

    public sealed record ApplicationResetResult
    {
        public bool Succeeded { get; init; }
        public bool RequiresGamePickerRedirect { get; init; }
        public string BackupDirectory { get; init; } = string.Empty;
        public IReadOnlyList<ResetCategoryOutcome> Outcomes { get; init; } = [];
    }

    public interface IApplicationResetService
    {
        Task<ResetImpactPreview> PreviewResetImpactAsync(CancellationToken cancellationToken = default);
        Task<ApplicationResetResult> ExecuteResetAsync(ApplicationResetOptions options, CancellationToken cancellationToken = default);
    }

    public sealed class ApplicationResetService : IApplicationResetService
    {
        private readonly ISystemFirewallService _firewallService;
        private readonly JsonSetting _jsonSetting;
        private readonly ILoggerService _logger;
        private readonly string _definitionsPath;
        private readonly string _logsDirectory;
        private readonly string _backupsDirectory;

        public ApplicationResetService(
            ISystemFirewallService firewallService,
            JsonSetting jsonSetting,
            ILoggerService logger)
            : this(
                firewallService,
                jsonSetting,
                logger,
                Path.Combine(AppContext.BaseDirectory, "ServerDefinitions.json"),
                AppPaths.GetLogsDirectory(),
                AppPaths.GetBackupsDirectory())
        {
        }

        public ApplicationResetService(
            ISystemFirewallService firewallService,
            JsonSetting jsonSetting,
            ILoggerService logger,
            string definitionsPath,
            string logsDirectory,
            string backupsDirectory)
        {
            _firewallService = firewallService;
            _jsonSetting = jsonSetting;
            _logger = logger;
            _definitionsPath = definitionsPath;
            _logsDirectory = logsDirectory;
            _backupsDirectory = backupsDirectory;
        }

        public async Task<ResetImpactPreview> PreviewResetImpactAsync(CancellationToken cancellationToken = default)
        {
            FirewallInspectionResult inspection = await _firewallService.InspectOwnedRulesAsync(includeLegacy: true, cancellationToken);
            IReadOnlyList<FirewallOwnershipRule> rules = inspection.Succeeded ? inspection.Rules : [];
            int logCount = Directory.Exists(_logsDirectory)
                ? Directory.GetFiles(_logsDirectory, "*.txt").Length
                : 0;

            return new ResetImpactPreview
            {
                OwnedFirewallRuleCount = rules.Count(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled),
                LegacyFirewallRuleCount = rules.Count(r => r.Origin == FirewallRuleOrigin.LegacyServerPickerX && r.IsEnabled),
                CachedRevisionCount = _jsonSetting.server_revisions?.Count ?? 0,
                RememberedPresetCount = _jsonSetting.last_selected_preset_names?.Count ?? 0,
                CustomPresetCount = _jsonSetting.server_presets?.Count ?? 0,
                LogFileCount = logCount
            };
        }

        public async Task<ApplicationResetResult> ExecuteResetAsync(
            ApplicationResetOptions options,
            CancellationToken cancellationToken = default)
        {
            var outcomes = new List<ResetCategoryOutcome>();
            string backupFolder = Path.Combine(_backupsDirectory, $"reset_{DateTime.UtcNow:yyyyMMdd_HHmmss}");

            // Create safety backup before mutating files
            try
            {
                Directory.CreateDirectory(backupFolder);
                if (File.Exists(_jsonSetting.jsonFilePath))
                {
                    File.Copy(_jsonSetting.jsonFilePath, Path.Combine(backupFolder, "settings.json"), overwrite: true);
                }

                if (File.Exists(_definitionsPath))
                {
                    File.Copy(_definitionsPath, Path.Combine(backupFolder, "ServerDefinitions.json"), overwrite: true);
                }
            }
            catch (Exception ex)
            {
                await _logger.LogWarningAsync($"Pre-reset backup encountered an error: {ex.Message}");
            }

            // 1. Firewall cleanup MUST succeed and be verified BEFORE clearing settings/ownership state
            bool firewallCleanupFailed = false;
            if (options.RemoveOwnedFirewallRules)
            {
                FirewallCleanupResult fwResult = await _firewallService.RemoveAllOwnedRulesAsync(
                    includeLegacy: options.IncludeVerifiedLegacyRules,
                    cancellationToken);

                if (!fwResult.Succeeded)
                {
                    firewallCleanupFailed = true;
                    string err = string.Join("; ", fwResult.Errors.Select(e => e.Message));
                    outcomes.Add(new ResetCategoryOutcome(
                        "Application-Owned Firewall Rules",
                        CleanupCategoryStatus.Failed,
                        string.IsNullOrWhiteSpace(err) ? "One or more owned rules could not be removed." : err));
                }
                else if (fwResult.RemovedCount > 0)
                {
                    outcomes.Add(new ResetCategoryOutcome(
                        "Application-Owned Firewall Rules",
                        CleanupCategoryStatus.Removed,
                        $"Removed {fwResult.RemovedCount} verified rule(s). Unrelated system rules untouched."));
                }
                else
                {
                    outcomes.Add(new ResetCategoryOutcome(
                        "Application-Owned Firewall Rules",
                        CleanupCategoryStatus.AlreadyAbsent,
                        "No active ServerPicker+ rules were found."));
                }
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome(
                    "Application-Owned Firewall Rules",
                    CleanupCategoryStatus.Skipped,
                    "Skipped by user selection."));
            }

            if (firewallCleanupFailed)
            {
                // Do not delete essential ownership/settings state if firewall cleanup failed
                return new ApplicationResetResult
                {
                    Succeeded = false,
                    RequiresGamePickerRedirect = false,
                    BackupDirectory = backupFolder,
                    Outcomes = outcomes
                };
            }

            bool settingsModified = false;

            // 2. Clear cached server revisions
            if (options.ClearCachedServerInfo)
            {
                int count = _jsonSetting.server_revisions.Count;
                _jsonSetting.server_revisions.Clear();
                settingsModified |= count > 0;
                outcomes.Add(new ResetCategoryOutcome(
                    "Cached Server Information",
                    count > 0 ? CleanupCategoryStatus.Removed : CleanupCategoryStatus.AlreadyAbsent,
                    count > 0 ? $"Cleared {count} cached revision record(s)." : "No cached revisions present."));
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome("Cached Server Information", CleanupCategoryStatus.Skipped, "Skipped by user selection."));
            }

            // 3. Clear remembered active-preset state
            if (options.ClearRememberedPresetState)
            {
                int count = _jsonSetting.last_selected_preset_names.Count;
                _jsonSetting.last_selected_preset_names.Clear();
                settingsModified |= count > 0;
                outcomes.Add(new ResetCategoryOutcome(
                    "Remembered Preset State",
                    count > 0 ? CleanupCategoryStatus.Removed : CleanupCategoryStatus.AlreadyAbsent,
                    count > 0 ? $"Cleared {count} remembered active-preset entry(s)." : "No remembered preset state present."));
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome("Remembered Preset State", CleanupCategoryStatus.Skipped, "Skipped by user selection."));
            }

            // 4. Delete custom presets (only if explicitly selected)
            List<PresetModel> preservedPresets = [.. (_jsonSetting.server_presets ?? [])];
            if (options.DeleteCustomPresets)
            {
                int count = preservedPresets.Count;
                _jsonSetting.server_presets = [];
                settingsModified |= count > 0;
                outcomes.Add(new ResetCategoryOutcome(
                    "Custom Presets",
                    count > 0 ? CleanupCategoryStatus.Removed : CleanupCategoryStatus.AlreadyAbsent,
                    count > 0 ? $"Deleted {count} custom preset(s) (backed up)." : "No custom presets present."));
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome(
                    "Custom Presets",
                    CleanupCategoryStatus.Skipped,
                    $"Preserved {preservedPresets.Count} custom preset(s)."));
            }

            // 5. Restore default preferences
            if (options.RestoreDefaultPreferences)
            {
                var savedRevisions = new Dictionary<string, string>(_jsonSetting.server_revisions, StringComparer.OrdinalIgnoreCase);
                var savedLastPresets = new Dictionary<string, string>(_jsonSetting.last_selected_preset_names, StringComparer.OrdinalIgnoreCase);

                _jsonSetting.ResetToDefaults();
                if (!options.DeleteCustomPresets)
                {
                    _jsonSetting.server_presets = preservedPresets;
                }

                if (!options.ClearCachedServerInfo)
                {
                    _jsonSetting.server_revisions = savedRevisions;
                }

                if (!options.ClearRememberedPresetState)
                {
                    _jsonSetting.last_selected_preset_names = savedLastPresets;
                }

                settingsModified = true;
                outcomes.Add(new ResetCategoryOutcome(
                    "Application Preferences",
                    CleanupCategoryStatus.Removed,
                    "Restored default ServerPicker+ preferences."));
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome("Application Preferences", CleanupCategoryStatus.Skipped, "Skipped by user selection."));
            }

            if (settingsModified)
            {
                bool saved = await _jsonSetting.SaveSettingsAsync();
                if (!saved)
                {
                    outcomes.Add(new ResetCategoryOutcome("Settings Persistence", CleanupCategoryStatus.Failed, "Failed to write updated settings file."));
                    return new ApplicationResetResult
                    {
                        Succeeded = false,
                        RequiresGamePickerRedirect = false,
                        BackupDirectory = backupFolder,
                        Outcomes = outcomes
                    };
                }
            }

            // 6. Clear application logs
            if (options.ClearApplicationLogs)
            {
                try
                {
                    if (Directory.Exists(_logsDirectory))
                    {
                        string[] logFiles = Directory.GetFiles(_logsDirectory, "*.txt");
                        foreach (string file in logFiles)
                        {
                            File.Delete(file);
                        }

                        outcomes.Add(new ResetCategoryOutcome(
                            "Application Logs",
                            logFiles.Length > 0 ? CleanupCategoryStatus.Removed : CleanupCategoryStatus.AlreadyAbsent,
                            logFiles.Length > 0 ? $"Deleted {logFiles.Length} log file(s)." : "No log files present."));
                    }
                    else
                    {
                        outcomes.Add(new ResetCategoryOutcome("Application Logs", CleanupCategoryStatus.AlreadyAbsent, "Log directory does not exist."));
                    }
                }
                catch (Exception ex)
                {
                    outcomes.Add(new ResetCategoryOutcome("Application Logs", CleanupCategoryStatus.Failed, ex.Message));
                }
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome("Application Logs", CleanupCategoryStatus.Skipped, "Skipped by user selection."));
            }

            // 7. Restore default ServerDefinitions.json after backup
            if (options.RestoreDefaultServerDefinitions)
            {
                try
                {
                    List<ServerDefinition> defaults = ServerDefinitionProvider.LoadEmbeddedDefaults()
                                                      ?? ServerDefinitionProvider.CreateDefaultServerDefinitions();
                    string? dir = Path.GetDirectoryName(_definitionsPath);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    string serialized = JsonSerializer.Serialize(defaults, ServerDefinitionJsonContext.Default.ListServerDefinition);
                    await File.WriteAllTextAsync(_definitionsPath, serialized, cancellationToken);

                    outcomes.Add(new ResetCategoryOutcome(
                        "Server Definitions",
                        CleanupCategoryStatus.Removed,
                        $"Restored {defaults.Count} default game definitions (backup saved)."));
                }
                catch (Exception ex)
                {
                    outcomes.Add(new ResetCategoryOutcome("Server Definitions", CleanupCategoryStatus.Failed, ex.Message));
                }
            }
            else
            {
                outcomes.Add(new ResetCategoryOutcome("Server Definitions", CleanupCategoryStatus.Skipped, "Skipped by user selection."));
            }

            bool allSucceeded = outcomes.All(o => o.Status != CleanupCategoryStatus.Failed);
            return new ApplicationResetResult
            {
                Succeeded = allSucceeded,
                RequiresGamePickerRedirect = allSucceeded,
                BackupDirectory = backupFolder,
                Outcomes = outcomes
            };
        }
    }
}
