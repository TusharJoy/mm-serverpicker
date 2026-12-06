using ServerPickerX.Models;
using ServerPickerX.Services.Servers;
using ServerPickerX.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Presets
{
    public sealed record PresetExportEnvelope
    {
        public int FormatVersion { get; init; } = 1;
        public string Application { get; init; } = "ServerPicker+";
        public DateTime ExportedAtUtc { get; init; } = DateTime.UtcNow;
        public List<PresetModel> Presets { get; init; } = [];
    }

    public sealed record PresetPreviewSummary
    {
        public int SelectedCount { get; init; }
        public int TotalAvailableCount { get; init; }
        public int ResultingBlockedCount { get; init; }
        public int ResultingAllowedCount { get; init; }
        public IReadOnlyList<string> BlockedServerKeys { get; init; } = [];
    }

    public sealed record PresetImportResult
    {
        public bool Succeeded { get; init; }
        public int ImportedCount { get; init; }
        public int SkippedCount { get; init; }
        public IReadOnlyList<string> Warnings { get; init; } = [];
        public string ErrorMessage { get; init; } = string.Empty;
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        AllowTrailingCommas = true)]
    [JsonSerializable(typeof(PresetExportEnvelope))]
    [JsonSerializable(typeof(PresetModel))]
    [JsonSerializable(typeof(List<PresetModel>))]
    internal partial class PresetJsonContext : JsonSerializerContext
    {
    }

    public interface IPresetManagementService
    {
        PresetPreviewSummary PreviewFromSelection(
            IReadOnlyList<ServerModel> allServers,
            IReadOnlyList<ServerModel> selectedServers,
            bool isClustered,
            bool selectionRepresentsAllowed);

        Task<PresetModel> CreateFromSelectionAsync(
            string name,
            string gameMode,
            IReadOnlyList<ServerModel> allServers,
            IReadOnlyList<ServerModel> selectedServers,
            bool isClustered,
            bool selectionRepresentsAllowed);

        Task<PresetModel?> DuplicatePresetAsync(PresetModel source);
        Task<bool> RenamePresetAsync(PresetModel preset, string newName, bool overwriteIfExists = false);
        string ExportPresetsToJson(IReadOnlyList<PresetModel> presets);
        Task<PresetImportResult> ImportPresetsFromJsonAsync(string json, string? targetGameModeFilter = null);
    }

    public sealed class PresetManagementService : IPresetManagementService
    {
        private readonly JsonSetting _jsonSetting;
        private readonly ServerDefinitionProvider _definitionProvider;

        public PresetManagementService(JsonSetting jsonSetting, ServerDefinitionProvider definitionProvider)
        {
            _jsonSetting = jsonSetting;
            _definitionProvider = definitionProvider;
        }

        public PresetPreviewSummary PreviewFromSelection(
            IReadOnlyList<ServerModel> allServers,
            IReadOnlyList<ServerModel> selectedServers,
            bool isClustered,
            bool selectionRepresentsAllowed)
        {
            HashSet<string> selectedKeys = selectedServers
                .Select(s => GetServerKey(s, isClustered))
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            List<string> allKeys = allServers
                .Select(s => GetServerKey(s, isClustered))
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            List<string> blockedKeys = selectionRepresentsAllowed
                ? allKeys.Where(k => !selectedKeys.Contains(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList()
                : allKeys.Where(selectedKeys.Contains).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

            return new PresetPreviewSummary
            {
                SelectedCount = selectedKeys.Count,
                TotalAvailableCount = allKeys.Count,
                ResultingBlockedCount = blockedKeys.Count,
                ResultingAllowedCount = Math.Max(0, allKeys.Count - blockedKeys.Count),
                BlockedServerKeys = blockedKeys
            };
        }

        public async Task<PresetModel> CreateFromSelectionAsync(
            string name,
            string gameMode,
            IReadOnlyList<ServerModel> allServers,
            IReadOnlyList<ServerModel> selectedServers,
            bool isClustered,
            bool selectionRepresentsAllowed)
        {
            string normalizedName = EnsureUniqueName(name.Trim(), gameMode);
            PresetPreviewSummary preview = PreviewFromSelection(allServers, selectedServers, isClustered, selectionRepresentsAllowed);

            var preset = new PresetModel
            {
                Name = normalizedName,
                GameMode = gameMode,
                IsClustered = isClustered,
                IsAllowList = selectionRepresentsAllowed,
                LastModifiedUtc = DateTime.UtcNow,
                BlockedServerKeys = preview.BlockedServerKeys.ToList()
            };

            await _jsonSetting.AddOrUpdatePresetAsync(preset);
            return preset;
        }

        public async Task<PresetModel?> DuplicatePresetAsync(PresetModel source)
        {
            if (source == null)
            {
                return null;
            }

            string copyName = EnsureUniqueName($"{source.Name} (Copy)", source.GameMode);
            var duplicate = new PresetModel
            {
                Name = copyName,
                GameMode = source.GameMode,
                IsClustered = source.IsClustered,
                IsAllowList = source.IsAllowList,
                LastModifiedUtc = DateTime.UtcNow,
                BlockedServerKeys = (source.BlockedServerKeys ?? []).ToList()
            };

            await _jsonSetting.AddOrUpdatePresetAsync(duplicate);
            return duplicate;
        }

        public async Task<bool> RenamePresetAsync(PresetModel preset, string newName, bool overwriteIfExists = false)
        {
            string trimmed = (newName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return false;
            }

            if (trimmed.Equals(preset.Name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            PresetModel? collision = _jsonSetting.GetPresetByGameMode(preset.GameMode, trimmed);
            if (collision != null && !overwriteIfExists)
            {
                return false;
            }

            string oldName = preset.Name;
            await _jsonSetting.RemovePresetAsync(preset.GameMode, oldName);
            if (collision != null)
            {
                await _jsonSetting.RemovePresetAsync(preset.GameMode, trimmed);
            }

            preset.Name = trimmed;
            preset.LastModifiedUtc = DateTime.UtcNow;
            await _jsonSetting.AddOrUpdatePresetAsync(preset);

            if (_jsonSetting.last_selected_preset_names.TryGetValue(preset.GameMode, out string? lastSelected) &&
                lastSelected.Equals(oldName, StringComparison.OrdinalIgnoreCase))
            {
                _jsonSetting.last_selected_preset_names[preset.GameMode] = trimmed;
                await _jsonSetting.SaveSettingsAsync();
            }

            return true;
        }

        public string ExportPresetsToJson(IReadOnlyList<PresetModel> presets)
        {
            var envelope = new PresetExportEnvelope
            {
                FormatVersion = 1,
                Application = "ServerPicker+",
                ExportedAtUtc = DateTime.UtcNow,
                Presets = presets.Select(p => new PresetModel
                {
                    Name = p.Name,
                    GameMode = p.GameMode,
                    IsClustered = p.IsClustered,
                    IsAllowList = p.IsAllowList,
                    LastModifiedUtc = p.LastModifiedUtc,
                    BlockedServerKeys = (p.BlockedServerKeys ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                }).ToList()
            };

            return JsonSerializer.Serialize(envelope, PresetJsonContext.Default.PresetExportEnvelope);
        }

        public async Task<PresetImportResult> ImportPresetsFromJsonAsync(string json, string? targetGameModeFilter = null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new PresetImportResult { Succeeded = false, ErrorMessage = "Preset JSON payload is empty." };
            }

            List<PresetModel>? candidates = null;
            try
            {
                PresetExportEnvelope? envelope = JsonSerializer.Deserialize(json, PresetJsonContext.Default.PresetExportEnvelope);
                if (envelope?.Presets is { Count: > 0 })
                {
                    candidates = envelope.Presets;
                }
            }
            catch (JsonException)
            {
            }

            if (candidates == null)
            {
                try
                {
                    candidates = JsonSerializer.Deserialize(json, PresetJsonContext.Default.ListPresetModel);
                }
                catch (JsonException)
                {
                }
            }

            if (candidates == null)
            {
                try
                {
                    PresetModel? single = JsonSerializer.Deserialize(json, PresetJsonContext.Default.PresetModel);
                    if (single != null && !string.IsNullOrWhiteSpace(single.Name))
                    {
                        candidates = [single];
                    }
                }
                catch (JsonException ex)
                {
                    return new PresetImportResult
                    {
                        Succeeded = false,
                        ErrorMessage = $"Invalid preset JSON format: {ex.Message}"
                    };
                }
            }

            if (candidates == null || candidates.Count == 0)
            {
                return new PresetImportResult
                {
                    Succeeded = false,
                    ErrorMessage = "No valid preset entries were found in the imported JSON."
                };
            }

            var warnings = new List<string>();
            int imported = 0;
            int skipped = 0;
            HashSet<string> validGameModes = _definitionProvider.GetGameModes()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (PresetModel raw in candidates)
            {
                if (raw == null || string.IsNullOrWhiteSpace(raw.Name))
                {
                    skipped++;
                    warnings.Add("Skipped an entry with an empty preset name.");
                    continue;
                }

                string gameMode = string.IsNullOrWhiteSpace(raw.GameMode)
                    ? (targetGameModeFilter ?? _jsonSetting.game_mode)
                    : raw.GameMode.Trim();

                if (!validGameModes.Contains(gameMode))
                {
                    skipped++;
                    warnings.Add($"Skipped '{raw.Name}': unrecognized game mode '{gameMode}'.");
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(targetGameModeFilter) &&
                    !gameMode.Equals(targetGameModeFilter, StringComparison.OrdinalIgnoreCase))
                {
                    skipped++;
                    warnings.Add($"Skipped '{raw.Name}': belongs to '{gameMode}'.");
                    continue;
                }

                string uniqueName = EnsureUniqueName(raw.Name.Trim(), gameMode);
                if (!uniqueName.Equals(raw.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add($"Renamed duplicate preset '{raw.Name}' to '{uniqueName}'.");
                }

                await _jsonSetting.AddOrUpdatePresetAsync(new PresetModel
                {
                    Name = uniqueName,
                    GameMode = gameMode,
                    IsClustered = raw.IsClustered,
                    IsAllowList = raw.IsAllowList,
                    LastModifiedUtc = DateTime.UtcNow,
                    BlockedServerKeys = (raw.BlockedServerKeys ?? [])
                        .Where(k => !string.IsNullOrWhiteSpace(k))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                });
                imported++;
            }

            return new PresetImportResult
            {
                Succeeded = imported > 0,
                ImportedCount = imported,
                SkippedCount = skipped,
                Warnings = warnings,
                ErrorMessage = imported == 0 ? "No compatible presets could be imported." : string.Empty
            };
        }

        private string EnsureUniqueName(string baseName, string gameMode)
        {
            string candidate = string.IsNullOrWhiteSpace(baseName) ? "New Preset" : baseName;
            if (_jsonSetting.GetPresetByGameMode(gameMode, candidate) == null)
            {
                return candidate;
            }

            for (int i = 2; ; i++)
            {
                string next = $"{candidate} ({i})";
                if (_jsonSetting.GetPresetByGameMode(gameMode, next) == null)
                {
                    return next;
                }
            }
        }

        private static string GetServerKey(ServerModel server, bool isClustered)
        {
            return isClustered ? server.Description : server.Name;
        }
    }
}
