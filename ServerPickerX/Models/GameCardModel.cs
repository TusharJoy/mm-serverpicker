using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ServerPickerX.Models
{
    public partial class GameCardModel : ObservableObject
    {
        public string Id { get; init; } = string.Empty;
        public string GameMode { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Subtitle { get; init; } = string.Empty;
        public int AppId { get; init; }
        public string IconPath { get; init; } = string.Empty;
        public Bitmap? IconBitmap { get; init; }
        public Avalonia.CornerRadius IconCornerRadius { get; init; }
        public Avalonia.Thickness IconImageMargin { get; init; }
        public Color AccentColor { get; init; } = Color.Parse("#E5E5E5");
        public IBrush AccentBrush { get; init; } = new SolidColorBrush(Color.Parse("#E5E5E5"));
        public bool IsPrimary { get; init; }
        public bool IsAssetAvailable => IconBitmap != null;

        [ObservableProperty]
        private bool isCurrentGame;

        [ObservableProperty]
        private int activeBlockedRuleCount;
    }
}
