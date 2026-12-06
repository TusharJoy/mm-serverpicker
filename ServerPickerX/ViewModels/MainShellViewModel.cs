using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ServerPickerX.Constants;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Audio;
using ServerPickerX.Services.Games;
using ServerPickerX.Services.Lifecycle;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.Network;
using ServerPickerX.Services.Presets;
using ServerPickerX.Services.Processes;
using ServerPickerX.Services.Recovery;
using ServerPickerX.Services.Servers;
using ServerPickerX.Services.SystemFirewalls;
using ServerPickerX.Services.Versions;
using ServerPickerX.Settings;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.ViewModels
{
    public enum ShellSection
    {
        GamePicker,
        Servers,
        Presets,
        Settings
    }

    public enum SettingsCategory
    {
        General,
        Appearance,
        Audio,
        Diagnostics,
        Recovery,
        About
    }

    public partial class MainShellViewModel : ViewModelBase
    {
        private readonly JsonSetting _settings;
        private readonly IGameCatalogService _gameCatalog;
        private readonly IServerDataServiceFactory _serverDataFactory;
        private readonly ISystemFirewallService _firewallService;
        private readonly IFirewallOwnershipService _ownershipService;
        private readonly IPingProbeService _pingProbeService;
        private readonly IPresetManagementService _presetService;
        private readonly IAudioFeedbackService _audioService;
        private readonly INetworkDiagnosticsService _diagnosticsService;
        private readonly INetworkRepairService _repairService;
        private readonly IApplicationResetService _resetService;
        private readonly IAppLifecycleCoordinator _lifecycle;
        private readonly IVersionService _versionService;
        private readonly ILocalizationService _localizationService;
        private readonly IProcessService _processService;
        private readonly ILoggerService _logger;
        private readonly ServerDefinitionProvider _definitionProvider;

        private IServerDataService? _activeServerDataService;
        private CancellationTokenSource? _gameLoadCts;
        private CancellationTokenSource? _pingCts;
        private TaskCompletionSource<ExitPromptOutcome>? _exitPromptTcs;
        private bool _suppressSettingsAutoSave;

        public bool IsPreviewMode => App.IsPreviewMode;
        public bool IsElevated => _lifecycle.IsElevated();
        public string AppVersion => VersionService.GetCurrentAssemblyVersion();
        public string PermissionBadgeText => IsPreviewMode
            ? "Preview Mode (Simulated)"
            : (IsElevated ? "Administrator" : "Standard User");

        // Navigation
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsGamePickerVisible))]
        [NotifyPropertyChangedFor(nameof(IsWorkspaceVisible))]
        [NotifyPropertyChangedFor(nameof(IsServersTabVisible))]
        [NotifyPropertyChangedFor(nameof(IsPresetsTabVisible))]
        [NotifyPropertyChangedFor(nameof(IsSettingsTabVisible))]
        private ShellSection currentSection = ShellSection.GamePicker;

        public bool IsGamePickerVisible => CurrentSection == ShellSection.GamePicker;
        public bool IsWorkspaceVisible => CurrentSection != ShellSection.GamePicker;
        public bool IsServersTabVisible => CurrentSection == ShellSection.Servers;
        public bool IsPresetsTabVisible => CurrentSection == ShellSection.Presets;
        public bool IsSettingsTabVisible => CurrentSection == ShellSection.Settings;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsGeneralSettingsVisible))]
        [NotifyPropertyChangedFor(nameof(IsAppearanceSettingsVisible))]
        [NotifyPropertyChangedFor(nameof(IsAudioSettingsVisible))]
        [NotifyPropertyChangedFor(nameof(IsDiagnosticsSettingsVisible))]
        [NotifyPropertyChangedFor(nameof(IsRecoverySettingsVisible))]
        [NotifyPropertyChangedFor(nameof(IsAboutSettingsVisible))]
        private SettingsCategory currentSettingsCategory = SettingsCategory.General;

        public bool IsGeneralSettingsVisible => CurrentSettingsCategory == SettingsCategory.General;
        public bool IsAppearanceSettingsVisible => CurrentSettingsCategory == SettingsCategory.Appearance;
        public bool IsAudioSettingsVisible => CurrentSettingsCategory == SettingsCategory.Audio;
        public bool IsDiagnosticsSettingsVisible => CurrentSettingsCategory == SettingsCategory.Diagnostics;
        public bool IsRecoverySettingsVisible => CurrentSettingsCategory == SettingsCategory.Recovery;
        public bool IsAboutSettingsVisible => CurrentSettingsCategory == SettingsCategory.About;

        // Game Catalog
        public ObservableCollection<GameCardModel> PrimaryGames { get; } = [];
        public ObservableCollection<GameCardModel> AlternativeGames { get; } = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ActiveGameSpotlightColor))]
        [NotifyPropertyChangedFor(nameof(ActiveGameDisplayName))]
        [NotifyPropertyChangedFor(nameof(ActiveGameAccentBrush))]
        private GameCardModel? selectedGame;

        public string ActiveGameDisplayName => SelectedGame?.DisplayName ?? "No Game Selected";
        public IBrush ActiveGameAccentBrush => SelectedGame?.AccentBrush ?? new SolidColorBrush(Color.Parse("#E5E5E5"));
        public Color ActiveGameSpotlightColor =>
            GameAccentLightingEnabled && SelectedGame != null
                ? SelectedGame.AccentColor
                : Colors.White;

        // Global Visual & Motion Settings
        [ObservableProperty]
        private bool glowEffectsEnabled = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(GlowIntensityPercentText))]
        private double glowIntensity = 0.75;

        public string GlowIntensityPercentText => $"{Math.Round(GlowIntensity * 100):F0}%";

        [ObservableProperty]
        private bool animationsEnabled = true;

        [ObservableProperty]
        private bool reducedMotion;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ActiveGameSpotlightColor))]
        private bool gameAccentLightingEnabled;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsCompactDensity))]
        [NotifyPropertyChangedFor(nameof(ServerRowPadding))]
        private string selectedListDensity = "Comfortable";

        public IReadOnlyList<string> ListDensityOptions { get; } = ["Comfortable", "Compact"];
        public bool IsCompactDensity => string.Equals(SelectedListDensity, "Compact", StringComparison.OrdinalIgnoreCase);
        public Avalonia.Thickness ServerRowPadding => IsCompactDensity
            ? new Avalonia.Thickness(12, 6)
            : new Avalonia.Thickness(14, 10);

        // Server Dashboard
        public ObservableCollection<ServerModel> AllServers { get; } = [];
        public ObservableCollection<ServerModel> FilteredServers { get; } = [];

        [ObservableProperty]
        private string searchText = string.Empty;

        [ObservableProperty]
        private string statusFilter = "All";

        [ObservableProperty]
        private string sortBy = "Pinned First";

        public IReadOnlyList<string> StatusFilterOptions { get; } =
            ["All", "Pinned", "Selected", "Blocked", "Partial", "Unblocked", "Reachable", "Unreachable"];
        public IReadOnlyList<string> SortOptions { get; } =
            ["Pinned First", "Name", "Latency", "Firewall Status"];

        [ObservableProperty]
        private bool isClustered;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDashboardReady))]
        [NotifyPropertyChangedFor(nameof(ShowDashboardCounters))]
        [NotifyPropertyChangedFor(nameof(CanBlockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockAll))]
        private bool isLoadingServers;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanBlockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockAll))]
        private bool isBusyOperation;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasServersLoadError))]
        [NotifyPropertyChangedFor(nameof(IsDashboardReady))]
        [NotifyPropertyChangedFor(nameof(ShowDashboardCounters))]
        [NotifyPropertyChangedFor(nameof(CanBlockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockAll))]
        private string serversLoadError = string.Empty;

        public bool HasServersLoadError => !string.IsNullOrWhiteSpace(ServersLoadError);
        public bool IsDashboardReady => !IsLoadingServers && !HasServersLoadError;
        public bool ShowDashboardCounters => IsDashboardReady && TotalServerCount > 0;
        public bool CanBlockSelected => SelectedGame != null && IsDashboardReady && !IsBusyOperation && HasSelectedServers;
        public bool CanUnblockSelected => SelectedGame != null && IsDashboardReady && !IsBusyOperation && HasSelectedServers;
        public bool CanUnblockAll => SelectedGame != null && IsDashboardReady && !IsBusyOperation && TotalServerCount > 0;

        [ObservableProperty]
        private bool hasNoFilteredServers;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDashboardCounters))]
        [NotifyPropertyChangedFor(nameof(CanUnblockAll))]
        private int totalServerCount;

        [ObservableProperty]
        private int blockedServerCount;

        [ObservableProperty]
        private int partiallyBlockedServerCount;

        [ObservableProperty]
        private int unblockedServerCount;

        [ObservableProperty]
        private int unknownFirewallCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelectedServers))]
        [NotifyPropertyChangedFor(nameof(CanBlockSelected))]
        [NotifyPropertyChangedFor(nameof(CanUnblockSelected))]
        private int selectedServerCount;

        public bool HasSelectedServers => SelectedServerCount > 0;

        [ObservableProperty]
        private int totalOwnedRulesAcrossAllGames;

        [ObservableProperty]
        private int legacyRulesAcrossSystem;

        [ObservableProperty]
        private string activePresetName = "None";

        // Toast Notifications & Activity History
        public ObservableCollection<ToastNotificationItem> Toasts { get; } = [];
        public ObservableCollection<ActivityLogEntry> ActivityHistory { get; } = [];

        // Startup Notices
        [ObservableProperty]
        private bool showFirstLaunchNotice;

        [ObservableProperty]
        private bool firstLaunchDontShowAgain;

        [ObservableProperty]
        private bool hasStartupRuleWarning;

        [ObservableProperty]
        private string startupRuleWarningMessage = string.Empty;

        // Presets Tab
        public ObservableCollection<PresetModel> Presets { get; } = [];
        public ObservableCollection<PresetModel> FilteredPresets { get; } = [];
        public ObservableCollection<PresetServerModel> EditingPresetServers { get; } = [];

        [ObservableProperty]
        private string presetSearchText = string.Empty;

        private HashSet<string> _loadedPresetBlockedKeys = new(StringComparer.OrdinalIgnoreCase);
        private PresetModel? _pendingUnsavedNextPreset;
        private Action? _pendingUnsavedContinuation;
        private bool _suppressUnsavedPresetGuard;

        [ObservableProperty]
        private bool hasUnsavedPresetEdits;

        [ObservableProperty]
        private bool showUnsavedPresetDialog;

        [ObservableProperty]
        private string unsavedPresetPromptText = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelectedPreset))]
        private PresetModel? selectedPresetItem;

        public bool HasSelectedPreset => SelectedPresetItem != null;

        // Save Preset Dialog
        [ObservableProperty]
        private bool showSavePresetDialog;

        [ObservableProperty]
        private string newPresetNameInput = string.Empty;

        [ObservableProperty]
        private bool savePresetSelectionAsAllowed = true;

        [ObservableProperty]
        private string savePresetPreviewText = string.Empty;

        // Rename Preset Dialog
        [ObservableProperty]
        private bool showRenamePresetDialog;

        [ObservableProperty]
        private string renamePresetInput = string.Empty;

        // Import/Export Preset Dialog
        [ObservableProperty]
        private bool showPresetJsonDialog;

        [ObservableProperty]
        private bool isPresetJsonImportMode;

        [ObservableProperty]
        private string presetJsonPayload = string.Empty;

        [ObservableProperty]
        private string presetJsonFeedback = string.Empty;

        // Block-All Confirmation Dialog
        [ObservableProperty]
        private bool showBlockAllConfirmDialog;

        private List<ServerModel> _pendingBlockAllTargets = [];

        // Exit / Cleanup Warning Dialogs
        [ObservableProperty]
        private bool showExitWarningDialog;

        [ObservableProperty]
        private int exitWarningBlockedCount;

        [ObservableProperty]
        private bool exitWarningDoNotShowAgain;

        [ObservableProperty]
        private bool showCleanupFailureDialog;

        [ObservableProperty]
        private string cleanupFailureMessage = string.Empty;

        // Network Reset Confirmation Dialog
        [ObservableProperty]
        private bool showNetworkResetConfirmDialog;

        // Settings Search & Preferences
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSettingsSearchQuery))]
        private string settingsSearchText = string.Empty;

        public bool HasSettingsSearchQuery => !string.IsNullOrWhiteSpace(SettingsSearchText);

        [ObservableProperty]
        private string settingsSearchHint = string.Empty;

        [ObservableProperty]
        private string selectedCloseBehavior = "Exit";

        public IReadOnlyList<string> CloseBehaviorOptions { get; } = ["Exit", "MinimizeToTray"];

        [ObservableProperty]
        private bool unblockOnExit = true;

        [ObservableProperty]
        private bool warnBeforeExitWithBlockedServers = true;

        [ObservableProperty]
        private bool rememberLastGame;

        [ObservableProperty]
        private bool restoreLastPresetOnStartup;

        [ObservableProperty]
        private bool versionCheckOnStartup = true;

        [ObservableProperty]
        private string selectedLanguage = Locales.English;

        public IReadOnlyList<string> LanguageOptions => Locales.All;

        [ObservableProperty]
        private string selectedRenderMode = RenderModes.Software;

        public IReadOnlyList<string> RenderModeOptions =>
            OperatingSystem.IsWindows() ? RenderModes.AllWindows
            : OperatingSystem.IsMacOS() ? RenderModes.AllMac
            : RenderModes.AllLinux;

        [ObservableProperty]
        private bool audioFeedbackEnabled = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AudioVolumePercentText))]
        private double audioVolume = 0.30;

        public string AudioVolumePercentText => $"{Math.Round(AudioVolume * 100):F0}%";

        [ObservableProperty]
        private string audioStatusMessage = string.Empty;

        [ObservableProperty]
        private string versionCheckStatusMessage = string.Empty;

        // Network Diagnostics
        [ObservableProperty]
        private bool isRunningDiagnostics;

        [ObservableProperty]
        private string diagnosticsTimestampText = "Not run yet";

        public ObservableCollection<DiagnosticCheckItem> DiagnosticChecks { get; } = [];
        public ObservableCollection<FirewallOwnershipRule> InspectedOwnedRules { get; } = [];
        public ObservableCollection<string> DetectedConflicts { get; } = [];

        [ObservableProperty]
        private string networkRepairStatusMessage = string.Empty;

        // Recovery ("Reset ServerPicker+")
        [ObservableProperty]
        private bool resetRemoveFirewallRules = true;

        [ObservableProperty]
        private bool resetIncludeLegacyRules;

        [ObservableProperty]
        private bool resetClearCachedInfo = true;

        [ObservableProperty]
        private bool resetClearPresetState = true;

        [ObservableProperty]
        private bool resetRestorePreferences = true;

        [ObservableProperty]
        private bool resetDeleteCustomPresets;

        [ObservableProperty]
        private bool resetClearLogs;

        [ObservableProperty]
        private bool resetRestoreServerDefinitions;

        [ObservableProperty]
        private string recoveryPreviewSummary = "Loading impact preview...";

        [ObservableProperty]
        private bool showAppResetConfirmDialog;

        [ObservableProperty]
        private bool isResettingApp;

        [ObservableProperty]
        private bool hasResetOutcomes;

        public ObservableCollection<ResetCategoryOutcome> ResetOutcomes { get; } = [];

        public event Action? RequestTrayMinimize;
        public event Action? RequestForceApplicationExit;

        public MainShellViewModel(
            JsonSetting settings,
            IGameCatalogService gameCatalog,
            IServerDataServiceFactory serverDataFactory,
            ISystemFirewallService firewallService,
            IFirewallOwnershipService ownershipService,
            IPingProbeService pingProbeService,
            IPresetManagementService presetService,
            IAudioFeedbackService audioService,
            INetworkDiagnosticsService diagnosticsService,
            INetworkRepairService repairService,
            IApplicationResetService resetService,
            IAppLifecycleCoordinator lifecycle,
            IVersionService versionService,
            ILocalizationService localizationService,
            IProcessService processService,
            ILoggerService logger,
            ServerDefinitionProvider definitionProvider)
        {
            _settings = settings;
            _gameCatalog = gameCatalog;
            _serverDataFactory = serverDataFactory;
            _firewallService = firewallService;
            _ownershipService = ownershipService;
            _pingProbeService = pingProbeService;
            _presetService = presetService;
            _audioService = audioService;
            _diagnosticsService = diagnosticsService;
            _repairService = repairService;
            _resetService = resetService;
            _lifecycle = lifecycle;
            _versionService = versionService;
            _localizationService = localizationService;
            _processService = processService;
            _logger = logger;
            _definitionProvider = definitionProvider;
        }

        public async Task InitializeAsync(string? initialScreen = null, string? initialGameId = null)
        {
            await _settings.LoadSettingsAsync();
            SyncPropertiesFromSettings();

            try
            {
                string langCode = _settings.language.Replace(" ", string.Empty).Split('|')[1];
                await _localizationService.SetLanguage(langCode);
            }
            catch
            {
            }

            ReloadGameCatalog();

            if (!_settings.has_seen_first_launch_notice)
            {
                FirstLaunchDontShowAgain = false;
                ShowFirstLaunchNotice = true;
            }

            await RefreshGlobalOwnershipCountsAsync();

            if (TotalOwnedRulesAcrossAllGames > 0 || LegacyRulesAcrossSystem > 0)
            {
                StartupRuleWarningMessage = (TotalOwnedRulesAcrossAllGames, LegacyRulesAcrossSystem) switch
                {
                    ( > 0, > 0) => $"Detected {TotalOwnedRulesAcrossAllGames} active ServerPicker+-owned rule(s) and {LegacyRulesAcrossSystem} legacy Server Picker X rule(s).",
                    ( > 0, 0) => $"Detected {TotalOwnedRulesAcrossAllGames} active ServerPicker+-owned rule(s) from a previous session.",
                    (0, > 0) => $"Detected {LegacyRulesAcrossSystem} legacy Server Picker X rule(s). Review under Recovery to migrate or remove.",
                    _ => string.Empty
                };
                HasStartupRuleWarning = !string.IsNullOrWhiteSpace(StartupRuleWarningMessage);
            }

            if (_settings.WasCorruptedOnLoad)
            {
                AddToast("Settings Restored", "Corrupted settings.json was backed up and defaults were restored.", ToastSeverity.Warning);
            }

            RecordActivity("Startup", $"Initialized {AppMetadata.AppName} ({PermissionBadgeText}).", ToastSeverity.Info);

            if (!_audioService.IsAudioAvailable && !string.IsNullOrWhiteSpace(_audioService.LastDiagnosticMessage))
            {
                AudioStatusMessage = _audioService.LastDiagnosticMessage;
            }

            // Startup game restoration + optional startup-only preset restoration
            if (!string.IsNullOrWhiteSpace(initialGameId))
            {
                GameCardModel? requested = _gameCatalog.GetGameById(initialGameId);
                if (requested != null)
                {
                    await SelectGameInternalAsync(requested, allowStartupPresetRestore: false, suppressAudio: true);
                }
            }
            else if (_settings.remember_last_game && !string.IsNullOrWhiteSpace(_settings.game_mode))
            {
                GameCardModel? remembered = _gameCatalog.GetGameByMode(_settings.game_mode);
                if (remembered != null)
                {
                    await SelectGameInternalAsync(remembered, allowStartupPresetRestore: _settings.restore_last_preset_on_startup, suppressAudio: true);
                }
            }

            if (!string.IsNullOrWhiteSpace(initialScreen))
            {
                await ApplyPreviewScreenAsync(initialScreen);
            }

            if (!IsPreviewMode)
            {
                _ = _versionService.CheckVersionAsync();
            }
        }

        private async Task RefreshGlobalOwnershipCountsAsync(CancellationToken ct = default)
        {
            FirewallInspectionResult inspection = await _firewallService.InspectOwnedRulesAsync(includeLegacy: true, ct);
            if (!inspection.Succeeded)
            {
                return;
            }

            TotalOwnedRulesAcrossAllGames = inspection.Rules.Count(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled);
            LegacyRulesAcrossSystem = inspection.Rules.Count(r => r.Origin == FirewallRuleOrigin.LegacyServerPickerX && r.IsEnabled);
        }

        private async Task ApplyPreviewScreenAsync(string screen)
        {
            switch (screen.ToLowerInvariant())
            {
                case "game-picker":
                    CurrentSection = ShellSection.GamePicker;
                    break;
                case "dashboard":
                case "servers":
                    if (SelectedGame == null && PrimaryGames.Count > 0)
                    {
                        await SelectGameInternalAsync(PrimaryGames[0], allowStartupPresetRestore: false, suppressAudio: true);
                    }
                    CurrentSection = ShellSection.Servers;
                    break;
                case "presets":
                    if (SelectedGame == null && PrimaryGames.Count > 0)
                    {
                        await SelectGameInternalAsync(PrimaryGames[0], allowStartupPresetRestore: false, suppressAudio: true);
                    }
                    CurrentSection = ShellSection.Presets;
                    break;
                case "settings":
                    CurrentSection = ShellSection.Settings;
                    CurrentSettingsCategory = SettingsCategory.General;
                    break;
                case "appearance":
                    CurrentSection = ShellSection.Settings;
                    CurrentSettingsCategory = SettingsCategory.Appearance;
                    break;
                case "audio":
                    CurrentSection = ShellSection.Settings;
                    CurrentSettingsCategory = SettingsCategory.Audio;
                    break;
                case "diagnostics":
                    CurrentSection = ShellSection.Settings;
                    CurrentSettingsCategory = SettingsCategory.Diagnostics;
                    await RunDiagnosticsAsync();
                    break;
                case "recovery":
                    CurrentSection = ShellSection.Settings;
                    CurrentSettingsCategory = SettingsCategory.Recovery;
                    await RefreshRecoveryPreviewAsync();
                    break;
                case "first-launch":
                    FirstLaunchDontShowAgain = false;
                    ShowFirstLaunchNotice = true;
                    break;
                case "save-preset":
                    if (SelectedGame == null && PrimaryGames.Count > 0)
                    {
                        await SelectGameInternalAsync(PrimaryGames[0], allowStartupPresetRestore: false, suppressAudio: true);
                    }
                    if (AllServers.Count > 0)
                    {
                        AllServers[0].IsSelected = true;
                        AllServers[Math.Min(1, AllServers.Count - 1)].IsSelected = true;
                    }
                    OpenSavePresetDialog();
                    break;
                case "exit-warning":
                    ExitWarningBlockedCount = Math.Max(2, TotalOwnedRulesAcrossAllGames);
                    ShowExitWarningDialog = true;
                    break;
            }
        }

        private void SyncPropertiesFromSettings()
        {
            _suppressSettingsAutoSave = true;
            try
            {
                IsClustered = _settings.is_clustered;
                GlowEffectsEnabled = _settings.glow_effects_enabled;
                GlowIntensity = _settings.glow_intensity;
                AnimationsEnabled = _settings.animations_enabled;
                ReducedMotion = _settings.reduced_motion;
                GameAccentLightingEnabled = _settings.game_accent_lighting_enabled;
                SelectedListDensity = ListDensityOptions.Contains(_settings.list_density) ? _settings.list_density : "Comfortable";

                SelectedCloseBehavior = _settings.close_behavior;
                UnblockOnExit = _settings.unblock_on_exit;
                WarnBeforeExitWithBlockedServers = _settings.warn_before_exit_with_blocked_servers;
                RememberLastGame = _settings.remember_last_game;
                RestoreLastPresetOnStartup = _settings.restore_last_preset_on_startup;
                VersionCheckOnStartup = _settings.version_check_on_startup;
                SelectedLanguage = Locales.All.Contains(_settings.language) ? _settings.language : Locales.English;
                SelectedRenderMode = RenderModeOptions.Contains(_settings.render_mode) ? _settings.render_mode : RenderModes.Software;
                AudioFeedbackEnabled = _settings.audio_feedback_enabled;
                AudioVolume = _settings.audio_volume;
            }
            finally
            {
                _suppressSettingsAutoSave = false;
            }
        }

        private void ReloadGameCatalog()
        {
            PrimaryGames.Clear();
            AlternativeGames.Clear();
            foreach (GameCardModel game in _gameCatalog.GetPrimaryGames())
            {
                game.IsCurrentGame = SelectedGame?.Id == game.Id;
                PrimaryGames.Add(game);
            }

            foreach (GameCardModel alt in _gameCatalog.GetAlternativeGames())
            {
                alt.IsCurrentGame = SelectedGame?.Id == alt.Id;
                AlternativeGames.Add(alt);
            }
        }

        [RelayCommand]
        private async Task DismissFirstLaunchNoticeAsync()
        {
            _audioService.Play(TactileSoundKind.Confirm);
            ShowFirstLaunchNotice = false;
            if (FirstLaunchDontShowAgain)
            {
                _settings.has_seen_first_launch_notice = true;
                await _settings.SaveSettingsAsync();
            }
        }

        [RelayCommand]
        private async Task CleanupStartupRulesAsync()
        {
            FirewallCleanupResult result = await _firewallService.RemoveAllOwnedRulesAsync(includeLegacy: false);
            if (result.Succeeded)
            {
                await RefreshGlobalOwnershipCountsAsync();
                HasStartupRuleWarning = TotalOwnedRulesAcrossAllGames > 0 || LegacyRulesAcrossSystem > 0;
                if (HasStartupRuleWarning && LegacyRulesAcrossSystem > 0)
                {
                    StartupRuleWarningMessage = $"Removed ServerPicker+-owned rules. {LegacyRulesAcrossSystem} legacy Server Picker X rule(s) remain for review in Recovery.";
                }

                await RefreshServerFirewallStatesAsync();
                _audioService.Play(TactileSoundKind.Confirm);
                RecordActivity("Firewall", $"Removed {result.RemovedCount} ServerPicker+-owned rule(s).", ToastSeverity.Success);
                AddToast("Rules Cleaned Up", $"Removed {result.RemovedCount} ServerPicker+-owned rule(s).", ToastSeverity.Success);
            }
            else
            {
                _audioService.Play(TactileSoundKind.Error);
                RecordActivity("Firewall", "Failed to clean up all owned rules.", ToastSeverity.Error);
                AddToast("Cleanup Failed", "Some rules could not be removed. Inspect under Recovery.", ToastSeverity.Error);
            }
        }

        [RelayCommand]
        private async Task InspectStartupRulesAsync()
        {
            _audioService.Play(TactileSoundKind.Navigation);
            CurrentSection = ShellSection.Settings;
            CurrentSettingsCategory = SettingsCategory.Recovery;
            await RefreshRecoveryPreviewAsync();
        }

        [RelayCommand]
        private void DismissStartupRuleWarning()
        {
            _audioService.Play(TactileSoundKind.SelectionTick);
            HasStartupRuleWarning = false;
        }

        [RelayCommand]
        public Task SelectGameAsync(GameCardModel? game)
            => SelectGameInternalAsync(game, allowStartupPresetRestore: false, suppressAudio: false);

        private async Task SelectGameInternalAsync(GameCardModel? game, bool allowStartupPresetRestore, bool suppressAudio = false)
        {
            if (game == null)
            {
                return;
            }

            if (!suppressAudio)
            {
                _audioService.Play(TactileSoundKind.GameSelect);
            }
            _gameLoadCts?.Cancel();
            _gameLoadCts = new CancellationTokenSource();
            CancellationToken ct = _gameLoadCts.Token;

            SelectedGame = game;
            foreach (GameCardModel item in PrimaryGames.Concat(AlternativeGames))
            {
                item.IsCurrentGame = item.Id == game.Id;
            }

            _settings.game_mode = game.GameMode;
            await _settings.SaveSettingsAsync();

            CurrentSection = ShellSection.Servers;
            RecordActivity("Game", $"Switched active view to {game.DisplayName}.", ToastSeverity.Info);

            await LoadServersForCurrentGameAsync(ct);
            LoadPresetsForCurrentGame();

            // Strictly startup-only preset restoration; mid-session game switches never mutate firewall rules
            if (allowStartupPresetRestore && !IsLoadingServers && AllServers.Count > 0)
            {
                string lastPresetName = _settings.GetLastSelectedPresetNameByGameMode();
                PresetModel? preset = string.IsNullOrWhiteSpace(lastPresetName)
                    ? null
                    : _settings.GetPresetByGameMode(game.GameMode, lastPresetName);
                if (preset != null)
                {
                    await ApplyPresetAsync(preset);
                }
            }
        }

        [RelayCommand]
        private void SwitchGame()
        {
            if (CurrentSection == ShellSection.Presets && HasUnsavedPresetEdits && SelectedPresetItem != null)
            {
                _pendingUnsavedNextPreset = null;
                _pendingUnsavedContinuation = SwitchGame;
                UnsavedPresetPromptText = $"'{SelectedPresetItem.Name}' has unsaved server changes. Save or discard before switching games?";
                ShowUnsavedPresetDialog = true;
                return;
            }

            _audioService.Play(TactileSoundKind.Navigation);
            _pingCts?.Cancel();
            CurrentSection = ShellSection.GamePicker;
        }

        [RelayCommand]
        private async Task NavigateToSectionAsync(ShellSection section)
        {
            if (section != ShellSection.Presets && CurrentSection == ShellSection.Presets && HasUnsavedPresetEdits && SelectedPresetItem != null)
            {
                _pendingUnsavedNextPreset = null;
                _pendingUnsavedContinuation = () => _ = NavigateToSectionAsync(section);
                UnsavedPresetPromptText = $"'{SelectedPresetItem.Name}' has unsaved server changes. Save or discard before leaving Presets?";
                ShowUnsavedPresetDialog = true;
                return;
            }

            _audioService.Play(TactileSoundKind.Navigation);
            if (section is ShellSection.Servers or ShellSection.Presets && SelectedGame == null && PrimaryGames.Count > 0)
            {
                await SelectGameInternalAsync(PrimaryGames[0], allowStartupPresetRestore: false, suppressAudio: true);
            }

            CurrentSection = section;
            if (section == ShellSection.Presets)
            {
                LoadPresetsForCurrentGame();
            }
            else if (section == ShellSection.Settings && CurrentSettingsCategory == SettingsCategory.Recovery)
            {
                await RefreshRecoveryPreviewAsync();
            }
        }

        [RelayCommand]
        private async Task SelectSettingsCategoryAsync(SettingsCategory category)
        {
            _audioService.Play(TactileSoundKind.Navigation);
            CurrentSettingsCategory = category;

            if (category == SettingsCategory.Recovery)
            {
                await RefreshRecoveryPreviewAsync();
            }
            else if (category == SettingsCategory.Diagnostics && DiagnosticChecks.Count == 0)
            {
                await RunDiagnosticsAsync();
            }
        }

        partial void OnSettingsSearchTextChanged(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                SettingsSearchHint = string.Empty;
                return;
            }

            string q = value.Trim().ToLowerInvariant();
            if (q.Contains("glow") || q.Contains("motion") || q.Contains("density") || q.Contains("compact") || q.Contains("render") || q.Contains("oled") || q.Contains("accent"))
            {
                CurrentSettingsCategory = SettingsCategory.Appearance;
                SettingsSearchHint = "Jumped to Appearance";
            }
            else if (q.Contains("sound") || q.Contains("audio") || q.Contains("volume"))
            {
                CurrentSettingsCategory = SettingsCategory.Audio;
                SettingsSearchHint = "Jumped to Audio";
            }
            else if (q.Contains("dns") || q.Contains("diag") || q.Contains("vpn") || q.Contains("steam") || q.Contains("gateway") || q.Contains("repair"))
            {
                CurrentSettingsCategory = SettingsCategory.Diagnostics;
                SettingsSearchHint = "Jumped to Network Diagnostics";
            }
            else if (q.Contains("reset") || q.Contains("recover") || q.Contains("legacy") || q.Contains("activity") || q.Contains("backup"))
            {
                CurrentSettingsCategory = SettingsCategory.Recovery;
                SettingsSearchHint = "Jumped to Recovery";
            }
            else if (q.Contains("about") || q.Contains("license") || q.Contains("gpl") || q.Contains("github") || q.Contains("version"))
            {
                CurrentSettingsCategory = SettingsCategory.About;
                SettingsSearchHint = "Jumped to About";
            }
            else if (q.Contains("tray") || q.Contains("exit") || q.Contains("close") || q.Contains("preset") || q.Contains("lang") || q.Contains("game") || q.Contains("update"))
            {
                CurrentSettingsCategory = SettingsCategory.General;
                SettingsSearchHint = "Jumped to General";
            }
            else
            {
                SettingsSearchHint = "No matching setting section";
            }
        }

        [RelayCommand]
        private async Task RetryLoadServersAsync()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            await LoadServersForCurrentGameAsync(CancellationToken.None);
        }

        public async Task LoadServersForCurrentGameAsync(CancellationToken ct = default)
        {
            if (SelectedGame == null)
            {
                return;
            }

            IsLoadingServers = true;
            ServersLoadError = string.Empty;
            ClearServerListWithListeners();
            FilteredServers.Clear();
            ActivePresetName = "None";

            try
            {
                _activeServerDataService = _serverDataFactory.CreateForGameMode(SelectedGame.GameMode);
                bool loaded = await _activeServerDataService.LoadServersAsync();
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                if (!loaded)
                {
                    ServersLoadError = $"Unable to fetch relay servers for {SelectedGame.DisplayName}. Check internet connection or Steam API status.";
                    return;
                }

                PopulateServerListFromActiveService();
                await RefreshServerFirewallStatesAsync(ct);
                UpdateLowPingRecommendations();
                _ = RefreshLatencyInternalAsync(playAudioOnCompletion: false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                ServersLoadError = $"Failed to load servers: {ex.Message}";
                await _logger.LogErrorAsync("LoadServersForCurrentGameAsync failed", ex.Message);
            }
            finally
            {
                IsLoadingServers = false;
                UpdateCounts();
            }
        }

        private void PopulateServerListFromActiveService()
        {
            if (_activeServerDataService == null || SelectedGame == null)
            {
                return;
            }

            ServerData data = _activeServerDataService.GetServerData();
            List<ServerModel> source = IsClustered ? data.ClusteredServers : data.UnclusteredServers;

            ClearServerListWithListeners();
            foreach (ServerModel server in source)
            {
                server.IsSelected = false;
                server.IsPinned = _settings.IsServerPinned(SelectedGame.GameMode, GetServerKey(server));
                server.PropertyChanged += OnServerModelPropertyChanged;
                AllServers.Add(server);
            }

            UpdateLowPingRecommendations();
            ApplyServerFilterAndSort();
        }

        private void ClearServerListWithListeners()
        {
            foreach (ServerModel server in AllServers)
            {
                server.PropertyChanged -= OnServerModelPropertyChanged;
            }

            AllServers.Clear();
        }

        private void OnServerModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ServerModel.IsSelected)
                or nameof(ServerModel.FirewallState)
                or nameof(ServerModel.IsPinned))
            {
                UpdateCounts();
            }
        }

        public async Task RefreshServerFirewallStatesAsync(CancellationToken ct = default)
        {
            if (SelectedGame == null)
            {
                return;
            }

            FirewallInspectionResult inspection = await _firewallService.InspectOwnedRulesAsync(includeLegacy: true, ct);
            if (!inspection.Succeeded)
            {
                // Failed firewall inspection must never report servers as Unblocked; mark Unknown instead
                foreach (ServerModel server in AllServers)
                {
                    server.HasOverlappingRelays = false;
                    server.OverlappingGamesSummary = string.Empty;
                    server.FirewallState = ServerFirewallState.Unknown;
                }

                UpdateCounts();
                string detail = string.IsNullOrWhiteSpace(inspection.ErrorMessage)
                    ? "Could not inspect system firewall state. Elevation or firewall service access may be unavailable."
                    : $"Could not inspect system firewall state: {inspection.ErrorMessage}";
                await _logger.LogWarningAsync(detail);
                RecordActivity("Firewall", detail, ToastSeverity.Warning);
                return;
            }

            IReadOnlyList<FirewallOwnershipRule> owned = inspection.Rules;
            TotalOwnedRulesAcrossAllGames = owned.Count(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled);
            LegacyRulesAcrossSystem = owned.Count(r => r.Origin == FirewallRuleOrigin.LegacyServerPickerX && r.IsEnabled);

            var activeKeysForGame = owned
                .Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus &&
                            r.IsEnabled &&
                            r.GameId.Equals(SelectedGame.Id, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.ServerKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var blockedIpsAcrossOtherGames = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (FirewallOwnershipRule rule in owned.Where(r =>
                         r.Origin == FirewallRuleOrigin.ServerPickerPlus &&
                         r.IsEnabled &&
                         !r.GameId.Equals(SelectedGame.Id, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (string ip in rule.RemoteAddresses)
                {
                    if (!blockedIpsAcrossOtherGames.TryGetValue(ip, out HashSet<string>? games))
                    {
                        games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        blockedIpsAcrossOtherGames[ip] = games;
                    }

                    games.Add(string.IsNullOrWhiteSpace(rule.GameId) ? "other" : rule.GameId);
                }
            }

            foreach (ServerModel server in AllServers)
            {
                string key = GetServerKey(server);
                bool directlyBlocked = activeKeysForGame.Contains(key);

                var sharedGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (RelayModel relay in server.RelayModels)
                {
                    if (blockedIpsAcrossOtherGames.TryGetValue(relay.IPv4, out HashSet<string>? games))
                    {
                        foreach (string g in games)
                        {
                            sharedGames.Add(g);
                        }
                    }
                }

                server.HasOverlappingRelays = sharedGames.Count > 0;
                server.OverlappingGamesSummary = sharedGames.Count > 0
                    ? $"Shares relay IPs with active blocks in: {string.Join(", ", sharedGames)}"
                    : string.Empty;

                server.FirewallState = directlyBlocked
                    ? ServerFirewallState.Blocked
                    : (sharedGames.Count > 0 ? ServerFirewallState.Partial : ServerFirewallState.Unblocked);
            }

            UpdateCounts();
        }

        private void UpdateLowPingRecommendations()
        {
            foreach (ServerModel server in AllServers)
            {
                server.IsRecommendedLowPing = false;
            }

            foreach (ServerModel top in ComputeRecommendedLowPingServers(AllServers, DateTime.UtcNow, maxCount: 3))
            {
                top.IsRecommendedLowPing = true;
            }
        }

        public static IReadOnlyList<ServerModel> ComputeRecommendedLowPingServers(
            IEnumerable<ServerModel> servers,
            DateTime utcNow,
            int maxCount = 3)
        {
            var freshWindow = TimeSpan.FromMinutes(10);

            return servers
                .Select(s => new { Server = s, Score = ComputeLowPingStabilityScore(s, utcNow, freshWindow) })
                .Where(x => x.Score.HasValue)
                .OrderBy(x => x.Score!.Value)
                .ThenBy(x => x.Server.LastRttMs ?? long.MaxValue)
                .Take(maxCount)
                .Select(x => x.Server)
                .ToList();
        }

        private static double? ComputeLowPingStabilityScore(ServerModel server, DateTime utcNow, TimeSpan freshWindow)
        {
            if (server.Reachability != ServerReachability.Reachable || !server.LastRttMs.HasValue || server.LastRttMs.Value < 0)
            {
                return null;
            }

            if (server.LastPingTimestampUtc.HasValue && (utcNow - server.LastPingTimestampUtc.Value) > freshWindow)
            {
                return null;
            }

            double? loss = server.LastLossPercent ?? ParsePacketLossPercent(server.PacketLoss);
            if (loss.HasValue && loss.Value > 10.0)
            {
                return null;
            }

            IReadOnlyList<long> history = server.PingHistory;
            double avgRtt = history != null && history.Count > 0
                ? history.Average()
                : server.LastRttMs.Value;

            double jitterPenalty = 0;
            if (history != null && history.Count >= 2)
            {
                double mean = history.Average();
                double variance = history.Average(sample => Math.Pow(sample - mean, 2));
                jitterPenalty = Math.Sqrt(variance) * 0.75;
            }

            double lossPenalty = (loss ?? 0d) * 3.0;
            return avgRtt + jitterPenalty + lossPenalty;
        }

        private static double? ParsePacketLossPercent(string? packetLossText)
        {
            if (string.IsNullOrWhiteSpace(packetLossText))
            {
                return null;
            }

            string clean = packetLossText.Replace("%", string.Empty, StringComparison.Ordinal).Trim();
            return double.TryParse(clean, out double parsed) ? parsed : null;
        }

        partial void OnSearchTextChanged(string value) => ApplyServerFilterAndSort();
        partial void OnStatusFilterChanged(string value) => ApplyServerFilterAndSort();
        partial void OnSortByChanged(string value) => ApplyServerFilterAndSort();
        partial void OnPresetSearchTextChanged(string value) => FilterPresets();

        public void ApplyServerFilterAndSort()
        {
            IEnumerable<ServerModel> query = AllServers;

            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                string term = SearchText.Trim();
                query = query.Where(s =>
                    s.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    s.Description.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            query = StatusFilter switch
            {
                "Pinned" => query.Where(s => s.IsPinned),
                "Selected" => query.Where(s => s.IsSelected),
                "Blocked" => query.Where(s => s.FirewallState == ServerFirewallState.Blocked),
                "Partial" => query.Where(s => s.FirewallState == ServerFirewallState.Partial),
                "Unblocked" => query.Where(s => s.FirewallState == ServerFirewallState.Unblocked),
                "Reachable" => query.Where(s => s.Reachability == ServerReachability.Reachable),
                "Unreachable" => query.Where(s => s.Reachability == ServerReachability.Unreachable),
                _ => query
            };

            query = SortBy switch
            {
                "Latency" => query.OrderBy(s => ParsePingSortValue(s.Ping)).ThenBy(s => s.Description, StringComparer.OrdinalIgnoreCase),
                "Firewall Status" => query.OrderBy(s => s.FirewallState).ThenBy(s => s.Description, StringComparer.OrdinalIgnoreCase),
                "Name" => query.OrderBy(s => s.Description, StringComparer.OrdinalIgnoreCase),
                _ => query.OrderByDescending(s => s.IsPinned).ThenBy(s => s.Description, StringComparer.OrdinalIgnoreCase)
            };

            FilteredServers.Clear();
            foreach (ServerModel item in query)
            {
                FilteredServers.Add(item);
            }

            HasNoFilteredServers = !IsLoadingServers && !HasServersLoadError && FilteredServers.Count == 0;
            UpdateCounts();
        }

        private static double ParsePingSortValue(string? pingText)
        {
            if (string.IsNullOrWhiteSpace(pingText))
            {
                return double.MaxValue;
            }

            string clean = pingText.Replace("ms", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            return double.TryParse(clean, out double val) ? val : double.MaxValue;
        }

        private void UpdateCounts()
        {
            TotalServerCount = AllServers.Count;
            BlockedServerCount = AllServers.Count(s => s.FirewallState == ServerFirewallState.Blocked);
            PartiallyBlockedServerCount = AllServers.Count(s => s.FirewallState == ServerFirewallState.Partial);
            UnblockedServerCount = AllServers.Count(s => s.FirewallState == ServerFirewallState.Unblocked);
            UnknownFirewallCount = AllServers.Count(s => s.FirewallState is ServerFirewallState.Unknown or ServerFirewallState.OperationInProgress);
            SelectedServerCount = AllServers.Count(s => s.IsSelected);
            NotifyFirewallActionCommandStates();
        }

        partial void OnIsBusyOperationChanged(bool value) => NotifyFirewallActionCommandStates();
        partial void OnIsLoadingServersChanged(bool value) => NotifyFirewallActionCommandStates();
        partial void OnServersLoadErrorChanged(string value) => NotifyFirewallActionCommandStates();
        partial void OnSelectedGameChanged(GameCardModel? value) => NotifyFirewallActionCommandStates();

        private void NotifyFirewallActionCommandStates()
        {
            OnPropertyChanged(nameof(CanBlockSelected));
            OnPropertyChanged(nameof(CanUnblockSelected));
            OnPropertyChanged(nameof(CanUnblockAll));
            BlockSelectedCommand.NotifyCanExecuteChanged();
            UnblockSelectedCommand.NotifyCanExecuteChanged();
            UnblockAllCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        private void ToggleServerSelection(ServerModel? server)
        {
            if (server == null)
            {
                return;
            }

            server.IsSelected = !server.IsSelected;
            _audioService.Play(TactileSoundKind.SelectionTick);
        }

        [RelayCommand]
        private async Task TogglePinServerAsync(ServerModel? server)
        {
            if (server == null || SelectedGame == null)
            {
                return;
            }

            bool nowPinned = await _settings.TogglePinnedServerAsync(SelectedGame.GameMode, GetServerKey(server));
            server.IsPinned = nowPinned;
            _audioService.Play(TactileSoundKind.SelectionTick);
            ApplyServerFilterAndSort();
        }

        [RelayCommand]
        private void ToggleListDensity()
        {
            _audioService.Play(TactileSoundKind.Toggle);
            SelectedListDensity = IsCompactDensity ? "Comfortable" : "Compact";
        }

        [RelayCommand]
        private void SelectAllServers()
        {
            _audioService.Play(TactileSoundKind.SelectionTick);
            foreach (ServerModel server in FilteredServers)
            {
                server.IsSelected = true;
            }

            UpdateCounts();
        }

        [RelayCommand]
        private void ClearServerSelection()
        {
            _audioService.Play(TactileSoundKind.SelectionTick);
            foreach (ServerModel server in AllServers)
            {
                server.IsSelected = false;
            }

            UpdateCounts();
        }

        [RelayCommand]
        private async Task ToggleClusterModeAsync()
        {
            if (_activeServerDataService == null || IsBusyOperation)
            {
                return;
            }

            _audioService.Play(TactileSoundKind.Toggle);
            IsClustered = !IsClustered;
            _settings.is_clustered = IsClustered;
            await _settings.SaveSettingsAsync();

            PopulateServerListFromActiveService();
            await RefreshServerFirewallStatesAsync();
            _ = RefreshLatencyInternalAsync(playAudioOnCompletion: false);
        }

        [RelayCommand]
        private Task RefreshLatencyAsync() => RefreshLatencyInternalAsync(playAudioOnCompletion: true);

        private async Task RefreshLatencyInternalAsync(bool playAudioOnCompletion)
        {
            if (AllServers.Count == 0)
            {
                return;
            }

            _pingCts?.Cancel();
            _pingCts = new CancellationTokenSource();
            CancellationToken ct = _pingCts.Token;

            List<ServerModel> snapshot = [.. AllServers];
            await Task.WhenAll(snapshot.Select(s => s.PingServerAsync(_pingProbeService, ct)));

            if (!ct.IsCancellationRequested)
            {
                UpdateLowPingRecommendations();
                if (playAudioOnCompletion)
                {
                    _audioService.Play(TactileSoundKind.Confirm);
                    AddToast("Latency Refreshed", $"Updated ping across {snapshot.Count} server(s).", ToastSeverity.Info);
                }
            }
        }

        [RelayCommand]
        private void OpenRecommendedLowPingPresetDialog()
        {
            if (SelectedGame == null || AllServers.Count == 0)
            {
                return;
            }

            IReadOnlyList<ServerModel> topLowPing = ComputeRecommendedLowPingServers(AllServers, DateTime.UtcNow, maxCount: 3);

            if (topLowPing.Count == 0)
            {
                _audioService.Play(TactileSoundKind.Error);
                AddToast("No Reachable Servers", "Refresh latency for stable, low-loss servers first to preview recommendations.", ToastSeverity.Warning);
                return;
            }

            foreach (ServerModel s in AllServers)
            {
                s.IsSelected = topLowPing.Contains(s);
            }

            UpdateCounts();
            _audioService.Play(TactileSoundKind.ButtonClick);
            NewPresetNameInput = $"{SelectedGame.DisplayName} Low Ping";
            SavePresetSelectionAsAllowed = true;
            UpdateSavePresetPreview();
            ShowSavePresetDialog = true;
        }

        [RelayCommand(CanExecute = nameof(CanBlockSelected))]
        private async Task BlockSelectedAsync()
        {
            if (SelectedGame == null || IsBusyOperation)
            {
                return;
            }

            List<ServerModel> selected = AllServers.Where(s => s.IsSelected).ToList();
            if (selected.Count == 0)
            {
                _audioService.Play(TactileSoundKind.Error);
                AddToast("No Servers Selected", "Select at least one server first.", ToastSeverity.Warning);
                return;
            }

            if (AllServers.Count > 0 && AllServers.All(s => s.IsSelected || s.FirewallState == ServerFirewallState.Blocked))
            {
                _pendingBlockAllTargets = selected;
                ShowBlockAllConfirmDialog = true;
                return;
            }

            await ExecuteBlockServersAsync(selected);
        }

        [RelayCommand]
        private async Task ConfirmBlockAllAsync()
        {
            ShowBlockAllConfirmDialog = false;
            List<ServerModel> targets = _pendingBlockAllTargets;
            _pendingBlockAllTargets = [];
            if (targets.Count > 0)
            {
                await ExecuteBlockServersAsync(targets);
            }
        }

        [RelayCommand]
        private void CancelBlockAll()
        {
            ShowBlockAllConfirmDialog = false;
            _pendingBlockAllTargets = [];
        }

        private async Task ExecuteBlockServersAsync(IReadOnlyList<ServerModel> targets)
        {
            if (SelectedGame == null)
            {
                return;
            }

            IsBusyOperation = true;
            foreach (ServerModel s in targets)
            {
                s.FirewallState = ServerFirewallState.OperationInProgress;
            }

            try
            {
                FirewallOperationResult result = await _firewallService.BlockServersAsync(
                    SelectedGame.Id,
                    SelectedGame.GameMode,
                    targets);

                await RefreshServerFirewallStatesAsync();
                if (result.Succeeded)
                {
                    _audioService.Play(TactileSoundKind.Confirm);
                    string msg = $"Blocked {result.SucceededCount} of {targets.Count} server(s) for {SelectedGame.DisplayName}. Firewall state verified.";
                    RecordActivity("Firewall", msg, ToastSeverity.Success);
                    AddToast("Servers Blocked", msg, ToastSeverity.Success);
                }
                else
                {
                    _audioService.Play(TactileSoundKind.Error);
                    string title = result.SucceededCount > 0 ? "Block Partially Failed" : "Block Failed";
                    string errText = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? $"Block servers failed for {SelectedGame.DisplayName}. Check log: {AppPaths.GetLogFilePath()}"
                        : result.ErrorMessage;
                    RecordActivity("Firewall", errText, ToastSeverity.Error);
                    AddToast(title, errText, ToastSeverity.Error);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        // ---- Quick region switching (used by the tray / menu bar icon) ----

        /// <summary>Short text describing which regions currently let game traffic through.</summary>
        public string GetActiveRegionSummary()
        {
            if (SelectedGame == null || AllServers.Count == 0)
            {
                return "No game loaded";
            }

            List<ServerModel> open = AllServers.Where(s => s.FirewallState == ServerFirewallState.Unblocked).ToList();
            if (open.Count == AllServers.Count)
            {
                return "All regions open";
            }

            if (open.Count == 0)
            {
                return "All regions blocked";
            }

            return open.Count <= 2
                ? string.Join(", ", open.Select(s => s.Name))
                : $"{open.Count} regions open";
        }

        /// <summary>Servers worth offering in the tray: pinned ones plus anything in Singapore, else the lowest-ping few.</summary>
        public IReadOnlyList<ServerModel> GetQuickSwitchServers()
        {
            static bool IsSingapore(ServerModel s) =>
                s.Name.Contains("Singapore", StringComparison.OrdinalIgnoreCase) ||
                s.Description.Contains("Singapore", StringComparison.OrdinalIgnoreCase);

            List<ServerModel> list = AllServers.Where(s => s.IsPinned || IsSingapore(s)).ToList();
            if (list.Count == 0)
            {
                list = AllServers
                    .Where(s => s.LastRttMs.HasValue)
                    .OrderBy(s => s.LastRttMs)
                    .Take(8)
                    .ToList();
            }

            return list;
        }

        /// <summary>Lets <paramref name="target"/> through and blocks every other server for the active game.</summary>
        public async Task PlayOnlyRegionAsync(ServerModel target)
        {
            if (SelectedGame == null || IsBusyOperation)
            {
                return;
            }

            if (target.FirewallState == ServerFirewallState.Blocked)
            {
                IsBusyOperation = true;
                try
                {
                    FirewallOperationResult unblock = await _firewallService.UnblockServersAsync(
                        SelectedGame.Id, SelectedGame.GameMode, [target]);
                    if (!unblock.Succeeded)
                    {
                        string err = string.IsNullOrWhiteSpace(unblock.ErrorMessage)
                            ? $"Could not unblock {target.Name}."
                            : unblock.ErrorMessage;
                        _audioService.Play(TactileSoundKind.Error);
                        RecordActivity("Firewall", err, ToastSeverity.Error);
                        AddToast("Switch Failed", err, ToastSeverity.Error);
                        return;
                    }
                }
                finally
                {
                    IsBusyOperation = false;
                }
            }

            List<ServerModel> others = AllServers
                .Where(s => !ReferenceEquals(s, target) && s.FirewallState != ServerFirewallState.Blocked)
                .ToList();
            if (others.Count > 0)
            {
                await ExecuteBlockServersAsync(others);
            }
            else
            {
                await RefreshServerFirewallStatesAsync();
            }

            AddToast("Region Switched", $"Playing on {target.Name} only.", ToastSeverity.Success);
        }

        /// <summary>Removes every ServerPicker+ block for the active game.</summary>
        public async Task AllowAllRegionsAsync()
        {
            if (SelectedGame == null || IsBusyOperation)
            {
                return;
            }

            List<ServerModel> blocked = AllServers.Where(s => s.FirewallState == ServerFirewallState.Blocked).ToList();
            if (blocked.Count == 0)
            {
                return;
            }

            IsBusyOperation = true;
            try
            {
                FirewallOperationResult result = await _firewallService.UnblockServersAsync(
                    SelectedGame.Id, SelectedGame.GameMode, blocked);
                await RefreshServerFirewallStatesAsync();
                if (result.Succeeded)
                {
                    AddToast("Regions Open", "All regions are allowed again.", ToastSeverity.Success);
                }
                else
                {
                    AddToast("Unblock Failed", string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Could not unblock servers." : result.ErrorMessage, ToastSeverity.Error);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        [RelayCommand(CanExecute = nameof(CanUnblockSelected))]
        private async Task UnblockSelectedAsync()
        {
            if (SelectedGame == null || IsBusyOperation)
            {
                return;
            }

            List<ServerModel> selected = AllServers.Where(s => s.IsSelected).ToList();
            if (selected.Count == 0)
            {
                _audioService.Play(TactileSoundKind.Error);
                AddToast("No Servers Selected", "Select at least one server to unblock.", ToastSeverity.Warning);
                return;
            }

            IsBusyOperation = true;
            try
            {
                FirewallOperationResult result = await _firewallService.UnblockServersAsync(
                    SelectedGame.Id,
                    SelectedGame.GameMode,
                    selected);

                await RefreshServerFirewallStatesAsync();
                if (result.Succeeded)
                {
                    _audioService.Play(TactileSoundKind.Confirm);
                    string msg = $"Unblocked {result.SucceededCount} of {selected.Count} server(s) for {SelectedGame.DisplayName}. Firewall state verified.";
                    RecordActivity("Firewall", msg, ToastSeverity.Success);
                    AddToast("Servers Unblocked", msg, ToastSeverity.Success);
                }
                else
                {
                    _audioService.Play(TactileSoundKind.Error);
                    string title = result.SucceededCount > 0 ? "Unblock Partially Failed" : "Unblock Failed";
                    string errText = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? $"Unblock servers failed for {SelectedGame.DisplayName}. Check log: {AppPaths.GetLogFilePath()}"
                        : result.ErrorMessage;
                    RecordActivity("Firewall", errText, ToastSeverity.Error);
                    AddToast(title, errText, ToastSeverity.Error);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        [RelayCommand(CanExecute = nameof(CanUnblockAll))]
        private async Task UnblockAllAsync()
        {
            if (SelectedGame == null || IsBusyOperation || AllServers.Count == 0)
            {
                return;
            }

            IsBusyOperation = true;
            try
            {
                FirewallOperationResult result = await _firewallService.UnblockServersAsync(
                    SelectedGame.Id,
                    SelectedGame.GameMode,
                    AllServers.ToList());

                await RefreshServerFirewallStatesAsync();

                if (result.Succeeded)
                {
                    ActivePresetName = "None";
                    await _settings.ClearLastSelectedPresetNameByGameModeAsync();
                    _audioService.Play(TactileSoundKind.Confirm);
                    string msg = $"Unblocked all {result.SucceededCount} server(s) for {SelectedGame.DisplayName}.";
                    RecordActivity("Firewall", msg, ToastSeverity.Success);
                    AddToast("All Servers Unblocked", $"Removed ServerPicker+ blocks for {SelectedGame.DisplayName}.", ToastSeverity.Success);
                }
                else
                {
                    _audioService.Play(TactileSoundKind.Error);
                    string errText = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? $"Failed to clear all firewall rules for {SelectedGame.DisplayName}. Check log: {AppPaths.GetLogFilePath()}"
                        : result.ErrorMessage;
                    RecordActivity("Firewall", errText, ToastSeverity.Error);
                    AddToast("Unblock All Failed", errText, ToastSeverity.Error);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        // Preset Creation Workflow
        [RelayCommand]
        private void OpenSavePresetDialog()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            NewPresetNameInput = $"{SelectedGame?.DisplayName ?? "Game"} Preset";
            SavePresetSelectionAsAllowed = true;
            UpdateSavePresetPreview();
            ShowSavePresetDialog = true;
        }

        partial void OnSavePresetSelectionAsAllowedChanged(bool value) => UpdateSavePresetPreview();

        private void UpdateSavePresetPreview()
        {
            List<ServerModel> selected = AllServers.Where(s => s.IsSelected).ToList();
            PresetPreviewSummary preview = _presetService.PreviewFromSelection(
                AllServers.ToList(),
                selected,
                IsClustered,
                SavePresetSelectionAsAllowed);

            SavePresetPreviewText = $"{preview.ResultingAllowedCount} server(s) allowed · {preview.ResultingBlockedCount} server(s) will be blocked.";
        }

        [RelayCommand]
        private void CancelSavePreset() => ShowSavePresetDialog = false;

        [RelayCommand]
        private async Task SavePresetOnlyAsync() => await SavePresetInternalAsync(applyImmediately: false);

        [RelayCommand]
        private async Task SaveAndApplyPresetAsync() => await SavePresetInternalAsync(applyImmediately: true);

        private async Task SavePresetInternalAsync(bool applyImmediately)
        {
            if (SelectedGame == null || string.IsNullOrWhiteSpace(NewPresetNameInput))
            {
                _audioService.Play(TactileSoundKind.Error);
                return;
            }

            List<ServerModel> selected = AllServers.Where(s => s.IsSelected).ToList();
            PresetModel saved = await _presetService.CreateFromSelectionAsync(
                NewPresetNameInput,
                SelectedGame.GameMode,
                AllServers.ToList(),
                selected,
                IsClustered,
                SavePresetSelectionAsAllowed);

            ShowSavePresetDialog = false;
            LoadPresetsForCurrentGame();
            SelectedPresetItem = Presets.FirstOrDefault(p => p.Name.Equals(saved.Name, StringComparison.OrdinalIgnoreCase));

            if (applyImmediately)
            {
                await ApplyPresetAsync(saved);
            }
            else
            {
                _audioService.Play(TactileSoundKind.Confirm);
                RecordActivity("Preset", $"Saved preset '{saved.Name}' ({saved.BlockedServerKeys.Count} blocked).", ToastSeverity.Success);
                AddToast("Preset Saved", $"Saved '{saved.Name}'.", ToastSeverity.Success);
            }
        }

        private void LoadPresetsForCurrentGame()
        {
            Presets.Clear();
            if (SelectedGame == null)
            {
                FilteredPresets.Clear();
                return;
            }

            foreach (PresetModel preset in _settings.GetPresetsByGameMode(SelectedGame.GameMode))
            {
                Presets.Add(preset);
            }

            FilterPresets();
            if (SelectedPresetItem == null && Presets.Count > 0)
            {
                SelectedPresetItem = Presets[0];
            }
        }

        private void FilterPresets()
        {
            FilteredPresets.Clear();
            IEnumerable<PresetModel> query = Presets;
            if (!string.IsNullOrWhiteSpace(PresetSearchText))
            {
                string term = PresetSearchText.Trim();
                query = query.Where(p => p.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
            }

            foreach (PresetModel preset in query)
            {
                FilteredPresets.Add(preset);
            }
        }

        partial void OnSelectedPresetItemChanged(PresetModel? oldValue, PresetModel? newValue)
        {
            if (_suppressUnsavedPresetGuard)
            {
                return;
            }

            if (HasUnsavedPresetEdits && oldValue != null && !ReferenceEquals(oldValue, newValue))
            {
                _pendingUnsavedNextPreset = newValue;
                _pendingUnsavedContinuation = null;
                UnsavedPresetPromptText = $"'{oldValue.Name}' has unsaved server changes. Save or discard before switching presets?";
                ShowUnsavedPresetDialog = true;

                void RestoreSelection()
                {
                    _suppressUnsavedPresetGuard = true;
                    try
                    {
                        SelectedPresetItem = oldValue;
                    }
                    finally
                    {
                        _suppressUnsavedPresetGuard = false;
                    }
                }

                if (Avalonia.Application.Current != null)
                {
                    Dispatcher.UIThread.Post(RestoreSelection);
                }
                else
                {
                    RestoreSelection();
                }

                return;
            }

            PopulateEditingPresetServers(newValue);
        }

        private void PopulateEditingPresetServers(PresetModel? value)
        {
            foreach (PresetServerModel existing in EditingPresetServers)
            {
                existing.PropertyChanged -= OnEditingPresetServerChanged;
            }

            EditingPresetServers.Clear();
            _loadedPresetBlockedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (value == null)
            {
                HasUnsavedPresetEdits = false;
                return;
            }

            var blockedSet = (value.BlockedServerKeys ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _loadedPresetBlockedKeys = blockedSet;
            foreach (ServerModel server in AllServers)
            {
                string key = GetServerKey(server);
                var entry = new PresetServerModel(server, key, blockedSet.Contains(key));
                entry.PropertyChanged += OnEditingPresetServerChanged;
                EditingPresetServers.Add(entry);
            }

            HasUnsavedPresetEdits = false;
        }

        private void OnEditingPresetServerChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PresetServerModel.IsBlocked))
            {
                _audioService.Play(TactileSoundKind.Toggle);
                UpdateUnsavedPresetState();
            }
        }

        private void UpdateUnsavedPresetState()
        {
            if (SelectedPresetItem == null)
            {
                HasUnsavedPresetEdits = false;
                return;
            }

            var current = EditingPresetServers
                .Where(s => s.IsBlocked)
                .Select(s => s.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            HasUnsavedPresetEdits = !current.SetEquals(_loadedPresetBlockedKeys);
        }

        [RelayCommand]
        private void RevertPresetServerEdits()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            PopulateEditingPresetServers(SelectedPresetItem);
        }

        [RelayCommand]
        private void CancelUnsavedPresetDialog()
        {
            _pendingUnsavedNextPreset = null;
            _pendingUnsavedContinuation = null;
            ShowUnsavedPresetDialog = false;
        }

        [RelayCommand]
        private void DiscardAndProceedUnsavedPreset()
        {
            PresetModel? nextPreset = _pendingUnsavedNextPreset;
            Action? continuation = _pendingUnsavedContinuation;
            _pendingUnsavedNextPreset = null;
            _pendingUnsavedContinuation = null;
            ShowUnsavedPresetDialog = false;

            HasUnsavedPresetEdits = false;
            PopulateEditingPresetServers(SelectedPresetItem);

            if (nextPreset != null)
            {
                SelectedPresetItem = nextPreset;
            }

            continuation?.Invoke();
        }

        [RelayCommand]
        private async Task SaveAndProceedUnsavedPresetAsync()
        {
            PresetModel? nextPreset = _pendingUnsavedNextPreset;
            Action? continuation = _pendingUnsavedContinuation;
            _pendingUnsavedNextPreset = null;
            _pendingUnsavedContinuation = null;
            ShowUnsavedPresetDialog = false;

            await SavePresetServerEditsAsync();

            if (nextPreset != null)
            {
                SelectedPresetItem = nextPreset;
            }

            continuation?.Invoke();
        }

        [RelayCommand]
        private async Task ApplySelectedPresetAsync()
        {
            if (SelectedPresetItem != null)
            {
                await ApplyPresetAsync(SelectedPresetItem);
            }
        }

        public async Task ApplyPresetAsync(PresetModel preset)
        {
            if (SelectedGame == null || IsBusyOperation)
            {
                return;
            }

            IsBusyOperation = true;
            try
            {
                if (IsClustered != preset.IsClustered)
                {
                    IsClustered = preset.IsClustered;
                    _settings.is_clustered = preset.IsClustered;
                    await _settings.SaveSettingsAsync();
                    PopulateServerListFromActiveService();
                }

                FirewallOperationResult unblockResult = await _firewallService.UnblockServersAsync(
                    SelectedGame.Id,
                    SelectedGame.GameMode,
                    AllServers.ToList());

                var blockedKeys = (preset.BlockedServerKeys ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
                List<ServerModel> toBlock = AllServers.Where(s => blockedKeys.Contains(GetServerKey(s))).ToList();
                FirewallOperationResult? blockResult = toBlock.Count > 0
                    ? await _firewallService.BlockServersAsync(SelectedGame.Id, SelectedGame.GameMode, toBlock)
                    : null;

                await RefreshServerFirewallStatesAsync();

                bool unblockOk = unblockResult.Succeeded;
                bool blockOk = blockResult?.Succeeded ?? true;
                if (unblockOk && blockOk)
                {
                    ActivePresetName = preset.Name;
                    await _settings.SetLastSelectedPresetNameByGameModeAsync(preset.Name);
                    _audioService.Play(TactileSoundKind.Confirm);
                    string msg = $"Applied '{preset.Name}' ({toBlock.Count} server(s) blocked).";
                    RecordActivity("Preset", msg, ToastSeverity.Success);
                    AddToast("Preset Applied", $"Applied '{preset.Name}' ({toBlock.Count} blocked).", ToastSeverity.Success);
                }
                else
                {
                    _audioService.Play(TactileSoundKind.Error);
                    string errDetail = !unblockOk
                        ? unblockResult.ErrorMessage
                        : (blockResult?.ErrorMessage ?? $"Applying preset '{preset.Name}' failed.");
                    if (string.IsNullOrWhiteSpace(errDetail))
                    {
                        errDetail = $"Preset '{preset.Name}' failed to apply. Log: {AppPaths.GetLogFilePath()}";
                    }
                    RecordActivity("Preset", errDetail, ToastSeverity.Error);
                    AddToast("Preset Apply Failed", errDetail, ToastSeverity.Error);
                }
            }
            finally
            {
                IsBusyOperation = false;
            }
        }

        [RelayCommand]
        private async Task DuplicateSelectedPresetAsync()
        {
            if (SelectedPresetItem == null)
            {
                return;
            }

            PresetModel? copy = await _presetService.DuplicatePresetAsync(SelectedPresetItem);
            LoadPresetsForCurrentGame();
            if (copy != null)
            {
                SelectedPresetItem = Presets.FirstOrDefault(p => p.Name == copy.Name);
                _audioService.Play(TactileSoundKind.Confirm);
                AddToast("Preset Duplicated", $"Created '{copy.Name}'.", ToastSeverity.Success);
            }
        }

        [RelayCommand]
        private async Task DeleteSelectedPresetAsync()
        {
            if (SelectedPresetItem == null || SelectedGame == null)
            {
                return;
            }

            string name = SelectedPresetItem.Name;
            await _settings.RemovePresetAsync(SelectedGame.GameMode, name);
            if (ActivePresetName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                ActivePresetName = "None";
                await _settings.ClearLastSelectedPresetNameByGameModeAsync();
            }

            SelectedPresetItem = null;
            LoadPresetsForCurrentGame();
            _audioService.Play(TactileSoundKind.Confirm);
            RecordActivity("Preset", $"Deleted preset '{name}'.", ToastSeverity.Info);
            AddToast("Preset Deleted", $"Deleted '{name}'.", ToastSeverity.Info);
        }

        [RelayCommand]
        private void OpenRenamePresetDialog()
        {
            if (SelectedPresetItem == null)
            {
                return;
            }

            _audioService.Play(TactileSoundKind.ButtonClick);
            RenamePresetInput = SelectedPresetItem.Name;
            ShowRenamePresetDialog = true;
        }

        [RelayCommand]
        private void CancelRenamePreset() => ShowRenamePresetDialog = false;

        [RelayCommand]
        private async Task ConfirmRenamePresetAsync()
        {
            if (SelectedPresetItem == null || string.IsNullOrWhiteSpace(RenamePresetInput))
            {
                return;
            }

            bool ok = await _presetService.RenamePresetAsync(SelectedPresetItem, RenamePresetInput, overwriteIfExists: false);
            if (!ok)
            {
                _audioService.Play(TactileSoundKind.Error);
                AddToast("Rename Failed", "A preset with that name already exists.", ToastSeverity.Error);
                return;
            }

            string renamed = SelectedPresetItem.Name;
            ShowRenamePresetDialog = false;
            LoadPresetsForCurrentGame();
            SelectedPresetItem = Presets.FirstOrDefault(p => p.Name.Equals(renamed, StringComparison.OrdinalIgnoreCase));
            _audioService.Play(TactileSoundKind.Confirm);
            AddToast("Preset Renamed", $"Renamed to '{renamed}'.", ToastSeverity.Success);
        }

        [RelayCommand]
        private async Task SavePresetServerEditsAsync()
        {
            if (SelectedPresetItem == null)
            {
                return;
            }

            SelectedPresetItem.BlockedServerKeys = EditingPresetServers
                .Where(s => s.IsBlocked)
                .Select(s => s.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .ToList();

            await _settings.AddOrUpdatePresetAsync(SelectedPresetItem);
            _loadedPresetBlockedKeys = SelectedPresetItem.BlockedServerKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            HasUnsavedPresetEdits = false;
            _audioService.Play(TactileSoundKind.Confirm);
            AddToast("Preset Updated", $"Saved changes to '{SelectedPresetItem.Name}'.", ToastSeverity.Success);
        }

        [RelayCommand]
        private void OpenExportPresetsDialog()
        {
            if (Presets.Count == 0)
            {
                _audioService.Play(TactileSoundKind.Error);
                AddToast("Nothing to Export", "No presets exist for this game yet.", ToastSeverity.Warning);
                return;
            }

            _audioService.Play(TactileSoundKind.ButtonClick);
            IsPresetJsonImportMode = false;
            PresetJsonPayload = _presetService.ExportPresetsToJson(Presets.ToList());
            PresetJsonFeedback = $"Exported {Presets.Count} preset(s). Copy JSON below.";
            ShowPresetJsonDialog = true;
        }

        [RelayCommand]
        private void OpenImportPresetsDialog()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            IsPresetJsonImportMode = true;
            PresetJsonPayload = string.Empty;
            PresetJsonFeedback = "Paste ServerPicker+ preset JSON to validate and import.";
            ShowPresetJsonDialog = true;
        }

        [RelayCommand]
        private void ClosePresetJsonDialog() => ShowPresetJsonDialog = false;

        [RelayCommand]
        private async Task ConfirmImportPresetsAsync()
        {
            PresetImportResult result = await _presetService.ImportPresetsFromJsonAsync(PresetJsonPayload);
            if (result.Succeeded)
            {
                LoadPresetsForCurrentGame();
                ShowPresetJsonDialog = false;
                _audioService.Play(TactileSoundKind.Confirm);
                AddToast("Presets Imported", $"Imported {result.ImportedCount} preset(s).", ToastSeverity.Success);
            }
            else
            {
                _audioService.Play(TactileSoundKind.Error);
                PresetJsonFeedback = result.ErrorMessage;
            }
        }

        // Settings Auto-Persistence
        partial void OnGlowEffectsEnabledChanged(bool value) => PersistToggleSetting(s => s.glow_effects_enabled = value);
        partial void OnGlowIntensityChanged(double value) => PersistSetting(s => s.glow_intensity = value);
        partial void OnAnimationsEnabledChanged(bool value) => PersistToggleSetting(s => s.animations_enabled = value);
        partial void OnReducedMotionChanged(bool value) => PersistToggleSetting(s => s.reduced_motion = value);
        partial void OnGameAccentLightingEnabledChanged(bool value) => PersistToggleSetting(s => s.game_accent_lighting_enabled = value);
        partial void OnSelectedListDensityChanged(string value) => PersistSetting(s => s.list_density = value);
        partial void OnSelectedCloseBehaviorChanged(string value) => PersistSetting(s => s.close_behavior = value);
        partial void OnUnblockOnExitChanged(bool value) => PersistToggleSetting(s => s.unblock_on_exit = value);
        partial void OnWarnBeforeExitWithBlockedServersChanged(bool value) => PersistToggleSetting(s => s.warn_before_exit_with_blocked_servers = value);
        partial void OnRememberLastGameChanged(bool value) => PersistToggleSetting(s => s.remember_last_game = value);
        partial void OnRestoreLastPresetOnStartupChanged(bool value) => PersistToggleSetting(s => s.restore_last_preset_on_startup = value);
        partial void OnVersionCheckOnStartupChanged(bool value) => PersistToggleSetting(s => s.version_check_on_startup = value);

        partial void OnAudioFeedbackEnabledChanged(bool value)
        {
            PersistSetting(s => s.audio_feedback_enabled = value);
            if (!value)
            {
                _audioService.Stop();
                AudioStatusMessage = "Interface sounds muted.";
            }
            else
            {
                AudioStatusMessage = string.Empty;
                if (!_suppressSettingsAutoSave)
                {
                    _audioService.Play(TactileSoundKind.Toggle);
                }
            }
        }

        partial void OnAudioVolumeChanged(double value)
        {
            double clamped = Math.Clamp(value, 0.0, 1.0);
            PersistSetting(s => s.audio_volume = clamped);
            if (clamped <= 0.0001)
            {
                _audioService.Stop();
                if (!_suppressSettingsAutoSave)
                {
                    AudioStatusMessage = "Volume is 0% (silent).";
                }
            }
            else if (!_suppressSettingsAutoSave && AudioStatusMessage.StartsWith("Volume is 0%", StringComparison.Ordinal))
            {
                AudioStatusMessage = string.Empty;
            }
        }

        private void PersistToggleSetting(Action<JsonSetting> apply)
        {
            if (!_suppressSettingsAutoSave)
            {
                _audioService.Play(TactileSoundKind.Toggle);
            }

            PersistSetting(apply);
        }

        partial void OnSelectedRenderModeChanged(string value)
        {
            if (_suppressSettingsAutoSave || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            _ = _settings.SetRenderModeAsync(value);
            AddToast("Render Mode Updated", "Restart ServerPicker+ for graphics backend change to take effect.", ToastSeverity.Info);
        }

        partial void OnSelectedLanguageChanged(string value)
        {
            if (_suppressSettingsAutoSave || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            _ = ApplyLanguageAsync(value);
        }

        private async Task ApplyLanguageAsync(string localeDisplay)
        {
            await _settings.SetLanguageAsync(localeDisplay);
            try
            {
                string code = localeDisplay.Replace(" ", string.Empty).Split('|')[1];
                await _localizationService.SetLanguage(code);
                AddToast("Language Updated", $"Applied {localeDisplay} (English fallback for new views).", ToastSeverity.Info);
            }
            catch
            {
            }
        }

        private void PersistSetting(Action<JsonSetting> apply)
        {
            if (_suppressSettingsAutoSave)
            {
                return;
            }

            apply(_settings);
            _ = _settings.SaveSettingsAsync();
        }

        [RelayCommand]
        private async Task PreviewAudioAsync()
        {
            AudioPlaybackResult result = await _audioService.PlayPreviewAsync();
            if (result.Succeeded)
            {
                AudioStatusMessage = $"Preview chime played at {AudioVolumePercentText}.";
                return;
            }

            AudioStatusMessage = string.IsNullOrWhiteSpace(result.DiagnosticMessage)
                ? "Audio preview did not play."
                : result.DiagnosticMessage;

            if (result.Status is AudioPlaybackStatus.Unavailable or AudioPlaybackStatus.Failed)
            {
                AddToast("Audio Unavailable", AudioStatusMessage, ToastSeverity.Warning);
            }
        }

        [RelayCommand]
        private async Task RestoreAudioDefaultsAsync()
        {
            AudioFeedbackEnabled = true;
            AudioVolume = 0.30;
            AudioPlaybackResult result = await _audioService.PlayPreviewAsync();
            AudioStatusMessage = result.Succeeded
                ? "Restored default audio settings (Enabled · 30%)."
                : $"Restored defaults (Enabled · 30%). {result.DiagnosticMessage}".Trim();
        }

        [RelayCommand]
        private async Task CheckUpdatesNowAsync()
        {
            VersionCheckStatusMessage = "Checking GitHub releases...";
            VersionCheckResult result = await _versionService.CheckForUpdatesAsync(isManual: true);
            VersionCheckStatusMessage = result.Message;
            _audioService.Play(result.Status == VersionCheckStatus.NetworkError ? TactileSoundKind.Error : TactileSoundKind.Confirm);
        }

        // Network Diagnostics & Repair
        [RelayCommand]
        public async Task RunDiagnosticsAsync()
        {
            if (IsRunningDiagnostics)
            {
                return;
            }

            IsRunningDiagnostics = true;
            try
            {
                NetworkDiagnosticsReport report = await _diagnosticsService.RunDiagnosticsAsync();
                DiagnosticChecks.Clear();
                foreach (DiagnosticCheckItem item in report.Checks)
                {
                    DiagnosticChecks.Add(item);
                }

                InspectedOwnedRules.Clear();
                foreach (FirewallOwnershipRule rule in report.OwnedRules)
                {
                    InspectedOwnedRules.Add(rule);
                }

                DetectedConflicts.Clear();
                foreach (string conflict in report.DetectedConflicts)
                {
                    DetectedConflicts.Add(conflict);
                }

                DiagnosticsTimestampText = $"Last checked: {report.GeneratedAtUtc.ToLocalTime():HH:mm:ss}";
                RecordActivity("Diagnostics", "Completed read-only network diagnostics.", ToastSeverity.Info);
            }
            finally
            {
                IsRunningDiagnostics = false;
            }
        }

        [RelayCommand]
        private async Task ExportDiagnosticsReportAsync()
        {
            NetworkDiagnosticsReport report = await _diagnosticsService.RunDiagnosticsAsync();
            string text = _diagnosticsService.FormatReportText(report);
            string filePath = Path.Combine(
                AppPaths.GetLogsDirectory(),
                $"diagnostics_{DateTime.UtcNow:yyyyMMdd_HHmmss}.txt");
            await File.WriteAllTextAsync(filePath, text);
            _audioService.Play(TactileSoundKind.Confirm);
            NetworkRepairStatusMessage = $"Diagnostic report exported to: {filePath}";
            AddToast("Diagnostics Exported", "Saved diagnostic report to logs directory.", ToastSeverity.Success);
        }

        [RelayCommand]
        private async Task FlushDnsCacheAsync()
        {
            NetworkRepairActionResult res = await _repairService.FlushDnsCacheAsync();
            NetworkRepairStatusMessage = res.Message;
            _audioService.Play(res.Succeeded ? TactileSoundKind.Confirm : TactileSoundKind.Error);
            AddToast(res.Succeeded ? "DNS Flushed" : "DNS Flush Failed", res.Message, res.Succeeded ? ToastSeverity.Success : ToastSeverity.Error);
        }

        [RelayCommand]
        private async Task RepairManagedFirewallAsync()
        {
            NetworkRepairActionResult res = await _repairService.RepairManagedFirewallStateAsync();
            NetworkRepairStatusMessage = res.Message;
            await RefreshServerFirewallStatesAsync();
            await RunDiagnosticsAsync();
            _audioService.Play(res.Succeeded ? TactileSoundKind.Confirm : TactileSoundKind.Error);
        }

        [RelayCommand]
        private async Task OpenAdapterSettingsAsync()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            NetworkRepairActionResult res = await _repairService.OpenNetworkAdapterSettingsAsync();
            NetworkRepairStatusMessage = res.Message;
        }

        [RelayCommand]
        private async Task OpenOsTroubleshooterAsync()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            NetworkRepairActionResult res = await _repairService.OpenOsNetworkTroubleshooterAsync();
            NetworkRepairStatusMessage = res.Message;
        }

        [RelayCommand]
        private void RequestFullNetworkReset()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            ShowNetworkResetConfirmDialog = true;
        }

        [RelayCommand]
        private void CancelFullNetworkReset() => ShowNetworkResetConfirmDialog = false;

        [RelayCommand]
        private async Task ConfirmFullNetworkResetAsync()
        {
            ShowNetworkResetConfirmDialog = false;
            NetworkRepairActionResult res = await _repairService.OpenOsFullNetworkResetUiAsync();
            NetworkRepairStatusMessage = res.Message;
        }

        // Complete Application Recovery ("Reset ServerPicker+")
        [RelayCommand]
        public async Task RefreshRecoveryPreviewAsync()
        {
            ResetImpactPreview preview = await _resetService.PreviewResetImpactAsync();
            RecoveryPreviewSummary =
                $"{preview.OwnedFirewallRuleCount} ServerPicker+-owned rule(s) · {preview.LegacyFirewallRuleCount} legacy rule(s) · " +
                $"{preview.CachedRevisionCount} cached revision(s) · {preview.CustomPresetCount} custom preset(s) · " +
                $"{preview.LogFileCount} log file(s)";
        }

        [RelayCommand]
        private void RequestAppReset()
        {
            _audioService.Play(TactileSoundKind.ButtonClick);
            ShowAppResetConfirmDialog = true;
        }

        [RelayCommand]
        private void CancelAppReset() => ShowAppResetConfirmDialog = false;

        [RelayCommand]
        private async Task ConfirmAppResetAsync()
        {
            ShowAppResetConfirmDialog = false;
            IsResettingApp = true;
            try
            {
                var options = new ApplicationResetOptions
                {
                    RemoveOwnedFirewallRules = ResetRemoveFirewallRules,
                    IncludeVerifiedLegacyRules = ResetIncludeLegacyRules,
                    ClearCachedServerInfo = ResetClearCachedInfo,
                    ClearRememberedPresetState = ResetClearPresetState,
                    RestoreDefaultPreferences = ResetRestorePreferences,
                    DeleteCustomPresets = ResetDeleteCustomPresets,
                    ClearApplicationLogs = ResetClearLogs,
                    RestoreDefaultServerDefinitions = ResetRestoreServerDefinitions
                };

                ApplicationResetResult result = await _resetService.ExecuteResetAsync(options);
                ResetOutcomes.Clear();
                foreach (ResetCategoryOutcome item in result.Outcomes)
                {
                    ResetOutcomes.Add(item);
                }

                HasResetOutcomes = ResetOutcomes.Count > 0;
                SyncPropertiesFromSettings();
                await RefreshRecoveryPreviewAsync();
                await RefreshGlobalOwnershipCountsAsync();
                HasStartupRuleWarning = TotalOwnedRulesAcrossAllGames > 0 || LegacyRulesAcrossSystem > 0;

                if (result.Succeeded)
                {
                    _audioService.Play(TactileSoundKind.Confirm);
                    SelectedGame = null;
                    ClearServerListWithListeners();
                    FilteredServers.Clear();
                    ReloadGameCatalog();
                    if (result.RequiresGamePickerRedirect)
                    {
                        CurrentSection = ShellSection.GamePicker;
                    }
                    RecordActivity("Recovery", "Reset ServerPicker+ completed and backup saved.", ToastSeverity.Success);
                    AddToast("Reset Complete", "ServerPicker+ restored cleanly. Pre-reset backup saved.", ToastSeverity.Success);
                }
                else
                {
                    _audioService.Play(TactileSoundKind.Error);
                    RecordActivity("Recovery", "Reset completed with failed step(s).", ToastSeverity.Error);
                    AddToast("Reset Partial Failure", "One or more recovery steps failed. Check details below.", ToastSeverity.Error);
                }
            }
            finally
            {
                IsResettingApp = false;
            }
        }

        // About & External Links
        [RelayCommand]
        private Task OpenForkRepositoryAsync() => _processService.OpenUrl(AppMetadata.RepositoryUrl);

        [RelayCommand]
        private Task OpenUpstreamRepositoryAsync() => _processService.OpenUrl(AppMetadata.UpstreamRepositoryUrl);

        [RelayCommand]
        private Task OpenLogsDirectoryAsync()
        {
            string logsDir = AppPaths.GetLogsDirectory();
            return _processService.OpenUrl(new Uri(logsDir).AbsoluteUri);
        }

        // Shutdown & Tray Coordination
        public async Task<bool> HandleCloseRequestAsync(bool forceExit)
        {
            ShutdownResult result = await _lifecycle.RequestCloseAsync(
                forceExit,
                PromptExitWithBlocksInternalAsync);

            switch (result.Decision)
            {
                case ShutdownDecision.MinimizeToTray:
                    if (!_settings.has_seen_tray_notice)
                    {
                        _settings.has_seen_tray_notice = true;
                        await _settings.SaveSettingsAsync();
                        AddToast("Minimized to Tray", "ServerPicker+ stays active in tray. Existing blocks remain active.", ToastSeverity.Info);
                    }
                    RequestTrayMinimize?.Invoke();
                    return false;

                case ShutdownDecision.CleanupFailed:
                    CleanupFailureMessage = result.Message;
                    ShowCleanupFailureDialog = true;
                    return false;

                case ShutdownDecision.Cancelled:
                    return false;

                default:
                    return true;
            }
        }

        private async Task<ExitPromptOutcome> PromptExitWithBlocksInternalAsync(int activeRuleCount)
        {
            ExitWarningBlockedCount = activeRuleCount;
            ExitWarningDoNotShowAgain = false;
            _exitPromptTcs = new TaskCompletionSource<ExitPromptOutcome>();
            ShowExitWarningDialog = true;

            return await _exitPromptTcs.Task;
        }

        [RelayCommand]
        private void ExitUnblockAndExit()
        {
            ShowExitWarningDialog = false;
            _exitPromptTcs?.TrySetResult(new ExitPromptOutcome(ExitPromptChoice.UnblockAndExit, ExitWarningDoNotShowAgain));
        }

        [RelayCommand]
        private void ExitKeepBlocksAndExit()
        {
            ShowExitWarningDialog = false;
            _exitPromptTcs?.TrySetResult(new ExitPromptOutcome(ExitPromptChoice.KeepBlocksAndExit, ExitWarningDoNotShowAgain));
        }

        [RelayCommand]
        private void CancelExit()
        {
            ShowExitWarningDialog = false;
            _exitPromptTcs?.TrySetResult(new ExitPromptOutcome(ExitPromptChoice.Cancel, false));
        }

        [RelayCommand]
        private async Task RetryExitCleanupAsync()
        {
            ShowCleanupFailureDialog = false;
            bool shouldClose = await HandleCloseRequestAsync(forceExit: true);
            if (shouldClose)
            {
                RequestForceApplicationExit?.Invoke();
            }
        }

        [RelayCommand]
        private void ForceExitWithRemainingRules()
        {
            ShowCleanupFailureDialog = false;
            RequestForceApplicationExit?.Invoke();
        }

        [RelayCommand]
        private void DismissCleanupFailureDialog() => ShowCleanupFailureDialog = false;

        public void AddToast(string title, string message, ToastSeverity severity)
        {
            var toast = new ToastNotificationItem
            {
                Title = title,
                Message = message,
                Severity = severity
            };

            void Enqueue()
            {
                while (Toasts.Count >= 3)
                {
                    Toasts.RemoveAt(0);
                }

                Toasts.Add(toast);
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.8) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    Toasts.Remove(toast);
                };
                timer.Start();
            }

            if (Avalonia.Application.Current != null && !Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(Enqueue);
            }
            else
            {
                Enqueue();
            }
        }

        [RelayCommand]
        private void DismissToast(ToastNotificationItem? toast)
        {
            if (toast != null)
            {
                Toasts.Remove(toast);
            }
        }

        private void RecordActivity(string category, string message, ToastSeverity severity)
        {
            var entry = new ActivityLogEntry
            {
                Category = category,
                Message = message,
                Severity = severity
            };

            if (Avalonia.Application.Current != null && !Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() =>
                {
                    ActivityHistory.Insert(0, entry);
                    while (ActivityHistory.Count > 30)
                    {
                        ActivityHistory.RemoveAt(ActivityHistory.Count - 1);
                    }
                });
            }
            else
            {
                ActivityHistory.Insert(0, entry);
                while (ActivityHistory.Count > 30)
                {
                    ActivityHistory.RemoveAt(ActivityHistory.Count - 1);
                }
            }
        }

        private string GetServerKey(ServerModel server)
            => IsClustered ? server.Description : server.Name;
    }
}
