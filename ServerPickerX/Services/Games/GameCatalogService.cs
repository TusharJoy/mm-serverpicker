using Avalonia.Media;
using Avalonia.Media.Imaging;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Servers;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ServerPickerX.Services.Games
{
    public interface IGameCatalogService
    {
        IReadOnlyList<GameCardModel> GetAllGames();
        IReadOnlyList<GameCardModel> GetPrimaryGames();
        IReadOnlyList<GameCardModel> GetAlternativeGames();
        GameCardModel? GetGameByMode(string gameMode);
        GameCardModel? GetGameById(string gameId);
    }

    public sealed class GameCatalogService : IGameCatalogService
    {
        private readonly ServerDefinitionProvider _definitionProvider;

        public GameCatalogService(ServerDefinitionProvider definitionProvider)
        {
            _definitionProvider = definitionProvider;
        }

        public IReadOnlyList<GameCardModel> GetAllGames()
        {
            return _definitionProvider.GetDefinitions()
                .Select(CreateGameCard)
                .ToList();
        }

        public IReadOnlyList<GameCardModel> GetPrimaryGames()
            => GetAllGames().Where(g => g.IsPrimary).ToList();

        public IReadOnlyList<GameCardModel> GetAlternativeGames()
            => GetAllGames().Where(g => !g.IsPrimary).ToList();

        public GameCardModel? GetGameByMode(string gameMode)
        {
            return GetAllGames().FirstOrDefault(
                g => g.GameMode.Equals(gameMode, StringComparison.OrdinalIgnoreCase));
        }

        public GameCardModel? GetGameById(string gameId)
        {
            return GetAllGames().FirstOrDefault(
                g => g.Id.Equals(gameId, StringComparison.OrdinalIgnoreCase));
        }

        private static GameCardModel CreateGameCard(ServerDefinition definition)
        {
            (string displayName, string subtitle, string iconPath, string accentHex, bool isPrimary, double cornerPx, double edgeBleedPx) =
                definition.Id.ToLowerInvariant() switch
                {
                    "cs2" => ("Counter-Strike 2", "Global Valve SDR Relays", "/Assets/games/cs.png", "#FFAB29", true, 0.0, 0.0),
                    "deadlock" => ("Deadlock", "Valve SDR Relays", "/Assets/games/deadlock.png", "#EFDCBA", true, 0.0, 0.0),
                    "marathon" => ("Marathon", "Steam Datagram Relays", "/Assets/games/marathon.png", "#BFFF00", true, 0.0, 0.0),
                    "the_finals" => ("THE FINALS", "Steam Datagram Relays", "/Assets/games/finals.png", "#FFB81C", true, 0.0, 0.0),
                    "cs2_perfect_world" => ("CS2 Perfect World", "China Mainland Relays", "/Assets/games/cs.png", "#FFAB29", false, 0.0, 0.0),
                    _ => (
                        string.IsNullOrWhiteSpace(definition.DisplayName) ? definition.GameMode : definition.DisplayName,
                        $"App ID {definition.AppId}",
                        string.Empty,
                        "#E5E5E5",
                        false,
                        0.0,
                        0.0)
                };

            Color accentColor = Color.Parse(accentHex);
            Bitmap? bitmap = string.IsNullOrWhiteSpace(iconPath)
                ? null
                : ResourceHelper.LoadImageFromResource(iconPath);

            return new GameCardModel
            {
                Id = definition.Id,
                GameMode = definition.GameMode,
                DisplayName = displayName,
                Subtitle = subtitle,
                AppId = definition.AppId,
                IconPath = iconPath,
                IconBitmap = bitmap,
                IconCornerRadius = new Avalonia.CornerRadius(cornerPx),
                IconImageMargin = new Avalonia.Thickness(edgeBleedPx),
                AccentColor = accentColor,
                AccentBrush = new SolidColorBrush(accentColor),
                IsPrimary = isPrimary
            };
        }
    }
}
