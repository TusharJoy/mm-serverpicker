using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using ServerPickerX.Constants;
using ServerPickerX.Models;
using ServerPickerX.Services.Audio;
using ServerPickerX.Services.DependencyInjection;
using ServerPickerX.Services.Lifecycle;
using ServerPickerX.ViewModels;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ServerPickerX.Views
{
    public partial class MainWindow : Window
    {
        public static MainWindow? Instance { get; private set; }

        public static string? InitialPreviewScreen { get; set; }
        public static string? InitialPreviewGameId { get; set; }

        public static bool IsDebugBuild
        {
            get
            {
#if DEBUG
                return true;
#else
                return false;
#endif
            }
        }

        private readonly MainShellViewModel _shellViewModel;
        private TrayIcon? _trayIcon;
        private bool _forceBypassClosePrompt;
        private bool _isClosingFlowActive;

        public MainWindow()
        {
            InitializeComponent();
            Instance = this;

            if (OperatingSystem.IsMacOS())
            {
                // Use the real macOS traffic-light buttons (drawn over our title bar) instead of the Windows-style ones.
                WindowDecorations = WindowDecorations.Full;
                ExtendClientAreaToDecorationsHint = true;
                ExtendClientAreaTitleBarHeightHint = -1;
                WindowButtons.IsVisible = false;
                TitleContent.Margin = new Thickness(80, 0, 0, 0);

                // Sidebar and title bar are translucent: let macOS blur the desktop behind them (vibrancy).
                TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur];
                Background = Brushes.Transparent;
                RootBorder.Background = Brushes.Transparent;
            }

            _shellViewModel = ServiceLocator.GetRequiredService<MainShellViewModel>();
            DataContext = _shellViewModel;

            _shellViewModel.RequestTrayMinimize += MinimizeToTray;
            _shellViewModel.RequestForceApplicationExit += ForceExitApplication;
        }

        private async void Window_Loaded(object? sender, RoutedEventArgs e)
        {
            SetupTrayIcon();
            await _shellViewModel.InitializeAsync(InitialPreviewScreen, InitialPreviewGameId);
            UpdateTrayMenuText();
        }

        public void OpenSettings()
        {
            RestoreFromTray();
            _shellViewModel.NavigateToSectionCommand.Execute(ShellSection.Settings);
        }

        public void ActivateFromExternalSignal()
        {
            Dispatcher.UIThread.Post(RestoreFromTray);
        }

        private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        }

        private void MinimizeBtn_Click(object? sender, RoutedEventArgs e)
            => WindowState = WindowState.Minimized;

        private void MaximizeBtn_Click(object? sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void CloseBtn_Click(object? sender, RoutedEventArgs e)
            => Close();

        private async void Window_Closing(object? sender, WindowClosingEventArgs e)
        {
            if (_forceBypassClosePrompt)
            {
                CleanupOnExit();
                return;
            }

            if (_isClosingFlowActive)
            {
                e.Cancel = true;
                return;
            }

            e.Cancel = true;
            _isClosingFlowActive = true;
            try
            {
                bool shouldExit = await _shellViewModel.HandleCloseRequestAsync(forceExit: false);
                if (shouldExit)
                {
                    ForceExitApplication();
                }
            }
            finally
            {
                _isClosingFlowActive = false;
            }
        }

        private void MinimizeToTray()
        {
            if (_trayIcon == null)
            {
                // Fallback for Linux environments without system tray support
                WindowState = WindowState.Minimized;
                return;
            }

            Hide();
            UpdateTrayMenuText();
        }

        private void RestoreFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
        }

        private void ForceExitApplication()
        {
            _forceBypassClosePrompt = true;
            CleanupOnExit();

            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
            else
            {
                Close();
            }
        }

        private void CleanupOnExit()
        {
            if (_trayIcon != null)
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }

            if (ServiceLocator.GetService<IAudioFeedbackService>() is IDisposable audioDisposable)
            {
                audioDisposable.Dispose();
            }

            ServiceLocator.GetService<IAppLifecycleCoordinator>()?.ReleaseSingleInstance();
        }

        private void SetupTrayIcon()
        {
            if (App.IsPreviewMode)
            {
                return; // Keep preview runs self-contained without registering global OS tray icons
            }

            try
            {
                _trayIcon = new TrayIcon
                {
                    ToolTipText = AppMetadata.AppName,
                    Menu = BuildTrayMenu(),
                    IsVisible = true
                };

                ApplyTrayIcon();

                _trayIcon.Clicked += (_, _) => RestoreFromTray();
                _shellViewModel.AllServers.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(RefreshTray);
                _shellViewModel.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName is nameof(MainShellViewModel.ActiveGameDisplayName)
                        or nameof(MainShellViewModel.TotalOwnedRulesAcrossAllGames)
                        or nameof(MainShellViewModel.IsBusyOperation)
                        or nameof(MainShellViewModel.BlockedServerCount))
                    {
                        Dispatcher.UIThread.Post(RefreshTray);
                    }
                };

                if (OperatingSystem.IsMacOS() && Application.Current?.PlatformSettings is { } platformSettings)
                {
                    // Menu bar is light or dark with the system appearance, so swap the glyph to stay visible.
                    platformSettings.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(ApplyTrayIcon);
                }
            }
            catch
            {
                // Graceful fallback on Linux desktops without SNI / AppIndicator tray support
                _trayIcon = null;
            }
        }

        private void ApplyTrayIcon()
        {
            if (_trayIcon == null)
            {
                return;
            }

            try
            {
                using var iconStream = AssetLoader.Open(ResolveTrayIconUri());
                _trayIcon.Icon = new WindowIcon(iconStream);
            }
            catch
            {
            }
        }

        private void RefreshTray()
        {
            if (_trayIcon == null)
            {
                return;
            }

            _trayIcon.Menu = BuildTrayMenu();
            UpdateTrayMenuText();
        }

        private NativeMenu BuildTrayMenu()
        {
            var menu = new NativeMenu();

            var openItem = new NativeMenuItem("Open ServerPicker+");
            openItem.Click += (_, _) => RestoreFromTray();
            menu.Items.Add(openItem);
            menu.Items.Add(new NativeMenuItemSeparator());

            menu.Items.Add(new NativeMenuItem($"Game: {_shellViewModel.ActiveGameDisplayName}") { IsEnabled = false });
            menu.Items.Add(new NativeMenuItem($"Region: {_shellViewModel.GetActiveRegionSummary()}") { IsEnabled = false });
            menu.Items.Add(new NativeMenuItem($"Blocked rules: {_shellViewModel.TotalOwnedRulesAcrossAllGames}") { IsEnabled = false });

            IReadOnlyList<ServerModel> quick = _shellViewModel.GetQuickSwitchServers();
            if (quick.Count > 0)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                bool busy = _shellViewModel.IsBusyOperation;
                foreach (ServerModel server in quick)
                {
                    ServerModel target = server;
                    var item = new NativeMenuItem($"Play only {target.Name}") { IsEnabled = !busy };
                    item.Click += async (_, _) => await _shellViewModel.PlayOnlyRegionAsync(target);
                    menu.Items.Add(item);
                }

                var allowAll = new NativeMenuItem("Allow all regions") { IsEnabled = !busy };
                allowAll.Click += async (_, _) => await _shellViewModel.AllowAllRegionsAsync();
                menu.Items.Add(allowAll);
            }

            menu.Items.Add(new NativeMenuItemSeparator());

            var unblockAllItem = new NativeMenuItem("Unblock all application-managed servers");
            unblockAllItem.Click += async (_, _) => await _shellViewModel.CleanupStartupRulesCommand.ExecuteAsync(null);
            menu.Items.Add(unblockAllItem);

            var exitItem = new NativeMenuItem("Exit");
            exitItem.Click += async (_, _) =>
            {
                RestoreFromTray();
                bool shouldExit = await _shellViewModel.HandleCloseRequestAsync(forceExit: true);
                if (shouldExit)
                {
                    ForceExitApplication();
                }
            };
            menu.Items.Add(exitItem);

            return menu;
        }

        private void UpdateTrayMenuText()
        {
            if (_trayIcon != null)
            {
                _trayIcon.ToolTipText = $"{AppMetadata.AppName} · {_shellViewModel.ActiveGameDisplayName} · {_shellViewModel.GetActiveRegionSummary()}";
            }
        }

        private static Uri ResolveTrayIconUri()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                    if (key?.GetValue("SystemUsesLightTheme") is int lightTheme && lightTheme == 1)
                    {
                        return new Uri("avares://ServerPickerPlus/Assets/branding/tray-light.ico");
                    }
                }
            }
            catch
            {
                // Safe fallback to dark taskbar icon
            }

            if (OperatingSystem.IsMacOS())
            {
                bool lightMenuBar = Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light;
                return new Uri(lightMenuBar
                    ? "avares://ServerPickerPlus/Assets/branding/tray-light.png"
                    : "avares://ServerPickerPlus/Assets/branding/tray-dark.png");
            }

            return OperatingSystem.IsWindows()
                ? new Uri("avares://ServerPickerPlus/Assets/branding/tray-dark.ico")
                : new Uri("avares://ServerPickerPlus/Assets/branding/tray-dark.png");
        }
    }
}
