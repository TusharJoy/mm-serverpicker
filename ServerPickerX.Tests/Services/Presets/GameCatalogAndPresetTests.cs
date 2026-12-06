using Moq;
using ServerPickerX.Models;
using ServerPickerX.Services.Games;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.Presets;
using ServerPickerX.Services.Servers;
using ServerPickerX.Settings;
using Xunit;

namespace ServerPickerX.Tests.Services.Presets
{
    public class GameCatalogAndPresetTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly ServerDefinitionProvider _definitionProvider;
        private readonly JsonSetting _settings;
        private readonly PresetManagementService _presetService;

        public GameCatalogAndPresetTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"spplus-preset-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            _definitionProvider = new ServerDefinitionProvider(new Mock<ILoggerService>().Object, Path.Combine(_tempDir, "defs.json"));
            _settings = new JsonSetting(Path.Combine(_tempDir, "settings.json"));
            _presetService = new PresetManagementService(_settings, _definitionProvider);
        }

        public void Dispose()
        {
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
        public void GameCatalogService_ExposesFourPrimaryGamesAndPerfectWorldAlternative()
        {
            var catalog = new GameCatalogService(_definitionProvider);

            IReadOnlyList<GameCardModel> primary = catalog.GetPrimaryGames();
            IReadOnlyList<GameCardModel> alternatives = catalog.GetAlternativeGames();

            Assert.Equal(4, primary.Count);
            Assert.Contains(primary, g => g.Id == "cs2" && g.AppId == 730);
            Assert.Contains(primary, g => g.Id == "deadlock" && g.AppId == 1422450);
            Assert.Contains(primary, g => g.Id == "marathon" && g.AppId == 3065800);
            Assert.Contains(primary, g => g.Id == "the_finals" && g.AppId == 2073850);

            Assert.Contains(alternatives, g => g.Id == "cs2_perfect_world" && g.AppId == 730);
        }

        [Fact]
        public async Task PresetManagementService_AllowListModeBlocksUnselectedServers()
        {
            var all = new List<ServerModel>
            {
                new() { Name = "fra", Description = "Frankfurt" },
                new() { Name = "ams", Description = "Amsterdam" },
                new() { Name = "iad", Description = "Sterling" }
            };
            var selected = new List<ServerModel> { all[0], all[1] };

            PresetModel created = await _presetService.CreateFromSelectionAsync(
                "EU Only",
                "Counter Strike 2",
                all,
                selected,
                isClustered: false,
                selectionRepresentsAllowed: true);

            Assert.True(created.IsAllowList);
            Assert.Equal(["iad"], created.BlockedServerKeys);
        }

        [Fact]
        public async Task PresetManagementService_ExportImportAndValidation_HandlesMalformedAndDuplicates()
        {
            var p1 = new PresetModel
            {
                Name = "Low Ping",
                GameMode = "THE FINALS",
                IsClustered = false,
                BlockedServerKeys = ["lax", "syd"]
            };
            await _settings.AddOrUpdatePresetAsync(p1);

            string exported = _presetService.ExportPresetsToJson([p1]);
            PresetImportResult dupImport = await _presetService.ImportPresetsFromJsonAsync(exported);
            Assert.True(dupImport.Succeeded);
            Assert.Equal(1, dupImport.ImportedCount);
            Assert.NotNull(_settings.GetPresetByGameMode("THE FINALS", "Low Ping (2)"));

            PresetImportResult badImport = await _presetService.ImportPresetsFromJsonAsync("{ not valid json");
            Assert.False(badImport.Succeeded);

            PresetImportResult invalidGameImport = await _presetService.ImportPresetsFromJsonAsync(
                "[{\"Name\":\"X\",\"GameMode\":\"UnknownGame99\",\"BlockedServerKeys\":[\"a\"]}]");
            Assert.False(invalidGameImport.Succeeded);
            Assert.Equal(1, invalidGameImport.SkippedCount);
        }

        [Fact]
        public async Task PresetManagementService_RenameAndDuplicate_UpdatesSettings()
        {
            var original = new PresetModel
            {
                Name = "Starter",
                GameMode = "Marathon",
                BlockedServerKeys = ["sgp"]
            };
            await _settings.AddOrUpdatePresetAsync(original);

            PresetModel? dup = await _presetService.DuplicatePresetAsync(original);
            Assert.NotNull(dup);
            Assert.Equal("Starter (Copy)", dup!.Name);

            bool renamed = await _presetService.RenamePresetAsync(dup, "Renamed Copy");
            Assert.True(renamed);
            Assert.NotNull(_settings.GetPresetByGameMode("Marathon", "Renamed Copy"));
        }
    }
}
