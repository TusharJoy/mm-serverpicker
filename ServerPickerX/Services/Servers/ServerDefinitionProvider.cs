using ServerPickerX.Services.Loggers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ServerPickerX.Services.Servers
{
    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true)]
    [JsonSerializable(typeof(List<ServerDefinition>))]
    internal partial class ServerDefinitionJsonContext : JsonSerializerContext
    {
    }

    public class ServerDefinitionProvider
    {
        private readonly List<ServerDefinition> _serverDefinitions = [];

        public ServerDefinitionProvider(ILoggerService loggerService)
            : this(loggerService, Path.Combine(AppContext.BaseDirectory, "ServerDefinitions.json"))
        {
        }

        public ServerDefinitionProvider(ILoggerService loggerService, string definitionsPath)
        {
            try
            {
                if (!File.Exists(definitionsPath))
                {
                    List<ServerDefinition> defaults = LoadEmbeddedDefaults() ?? CreateDefaultServerDefinitions();
                    string? directory = Path.GetDirectoryName(definitionsPath);
                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    string serializedJson = JsonSerializer.Serialize(defaults, ServerDefinitionJsonContext.Default.ListServerDefinition);
                    File.WriteAllText(definitionsPath, serializedJson);
                    _serverDefinitions = defaults;
                    return;
                }

                string json = File.ReadAllText(definitionsPath);
                List<ServerDefinition>? loaded = JsonSerializer.Deserialize(json, ServerDefinitionJsonContext.Default.ListServerDefinition);
                _serverDefinitions = loaded is { Count: > 0 } ? loaded : (LoadEmbeddedDefaults() ?? CreateDefaultServerDefinitions());
            }
            catch (Exception ex)
            {
                _ = loggerService.LogErrorAsync("Failed to load ServerDefinitions.json; falling back to built-in defaults", ex.Message);
                _serverDefinitions = LoadEmbeddedDefaults() ?? CreateDefaultServerDefinitions();
            }
        }

        public IReadOnlyList<ServerDefinition> GetDefinitions() => _serverDefinitions.AsReadOnly();

        public IReadOnlyList<string> GetGameModes()
        {
            return _serverDefinitions
                .Select(definition => definition.GameMode)
                .Where(gameMode => !string.IsNullOrWhiteSpace(gameMode))
                .ToList()
                .AsReadOnly();
        }

        public ServerDefinition? GetServerDefinitionByGameMode(string gameMode)
        {
            return _serverDefinitions.FirstOrDefault(
                definition => definition.GameMode.Equals(gameMode, StringComparison.OrdinalIgnoreCase));
        }

        public ServerDefinition? GetServerDefinitionById(string id)
        {
            return _serverDefinitions.FirstOrDefault(
                definition => definition.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        }

        public string GetAppIdByGameMode(string gameMode)
        {
            ServerDefinition? definition = GetServerDefinitionByGameMode(gameMode);

            if (definition == null)
            {
                throw new InvalidOperationException($"Unsupported game mode: {gameMode}");
            }

            return definition.AppId.ToString();
        }

        public IReadOnlyList<string> GetGameModesByAppId(string appId)
        {
            return _serverDefinitions
                .Where(definition => definition.AppId.ToString() == appId)
                .Select(definition => definition.GameMode)
                .Where(gameMode => !string.IsNullOrWhiteSpace(gameMode))
                .ToList()
                .AsReadOnly();
        }

        public static List<ServerDefinition>? LoadEmbeddedDefaults()
        {
            try
            {
                Assembly assembly = typeof(ServerDefinitionProvider).Assembly;
                string? resourceName = assembly.GetManifestResourceNames()
                    .FirstOrDefault(name => name.EndsWith("ServerDefinitions.json", StringComparison.OrdinalIgnoreCase));

                if (resourceName == null)
                {
                    return null;
                }

                using Stream? stream = assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                {
                    return null;
                }

                return JsonSerializer.Deserialize(stream, ServerDefinitionJsonContext.Default.ListServerDefinition);
            }
            catch
            {
                return null;
            }
        }

        public static List<ServerDefinition> CreateDefaultServerDefinitions()
        {
            return
            [
                new ServerDefinition
                {
                    GameMode = "Counter Strike 2",
                    Id = "cs2",
                    DisplayName = "CS2",
                    AppId = 730,
                    KeywordFilterMode = "exclude",
                    Keywords = ["China"],
                    ClusterKeywords = ["Hong Kong", "Sweden", "India", "Netherlands"]
                },
                new ServerDefinition
                {
                    GameMode = "Counter Strike 2 (Perfect World)",
                    Id = "cs2_perfect_world",
                    DisplayName = "CS2 Perfect World",
                    AppId = 730,
                    KeywordFilterMode = "include",
                    Keywords = ["China"],
                    ClusterKeywords = ["Tencent", "Alibaba", "Perfect World"]
                },
                new ServerDefinition
                {
                    GameMode = "Deadlock",
                    Id = "deadlock",
                    DisplayName = "Deadlock",
                    AppId = 1422450,
                    KeywordFilterMode = "none",
                    Keywords = [],
                    ClusterKeywords = ["China", "Hong Kong", "Sweden", "India", "Netherlands"]
                },
                new ServerDefinition
                {
                    GameMode = "Marathon",
                    Id = "marathon",
                    DisplayName = "Marathon",
                    AppId = 3065800,
                    KeywordFilterMode = "none",
                    Keywords = [],
                    ClusterKeywords = ["Hong Kong", "Sweden", "India", "Netherlands"]
                },
                new ServerDefinition
                {
                    GameMode = "THE FINALS",
                    Id = "the_finals",
                    DisplayName = "THE FINALS",
                    AppId = 2073850,
                    KeywordFilterMode = "none",
                    Keywords = [],
                    ClusterKeywords = ["Sweden", "India", "Washington"]
                }
            ];
        }
    }
}
