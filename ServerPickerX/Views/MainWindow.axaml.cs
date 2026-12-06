using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using ServerPickerX.Constants;
using ServerPickerX.Services.Audio;
using ServerPickerX.Services.DependencyInjection;
using ServerPickerX.Services.Lifecycle;
using ServerPickerX.ViewModels;
using System;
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
                var openItem = new NativeMenuItem("Open ServerPicker+");
                openItem.Click += (_, _) => RestoreFromTray();

                var gameStatusItem = new NativeMenuItem($"Game: {_shellViewModel.ActiveGameDisplayName}") { IsEnabled = false };
                var blockedStatusItem = new NativeMenuItem($"Blocked rules: {_shellViewModel.TotalOwnedRulesAcrossAllGames}") { IsEnabled = false };

                var unblockAllItem = new NativeMenuItem("Unblock all application-managed servers");
                unblockAllItem.Click += async (_, _) => await _shellViewModel.CleanupStartupRulesCommand.ExecuteAsync(null);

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

                var menu = new NativeMenu();
                menu.Items.Add(openItem);
                menu.Items.Add(new NativeMenuItemSeparator());
                menu.Items.Add(gameStatusItem);
                menu.Items.Add(blockedStatusItem);
                menu.Items.Add(new NativeMenuItemSeparator());
                menu.Items.Add(unblockAllItem);
                menu.Items.Add(exitItem);

                _trayIcon = new TrayIcon
                {
                    ToolTipText = AppMetadata.AppName,
                    Menu = menu,
                    IsVisible = true
                };

                try
                {
                    using var iconStream = AssetLoader.Open(ResolveTrayIconUri());
                    _trayIcon.Icon = new WindowIcon(iconStream);
                }
                catch
                {
                }

                _trayIcon.Clicked += (_, _) => RestoreFromTray();
                _shellViewModel.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName is nameof(MainShellViewModel.ActiveGameDisplayName)
                        or nameof(MainShellViewModel.TotalOwnedRulesAcrossAllGames))
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            gameStatusItem.Header = $"Game: {_shellViewModel.ActiveGameDisplayName}";
                            blockedStatusItem.Header = $"Blocked rules: {_shellViewModel.TotalOwnedRulesAcrossAllGames}";
                        });
                    }
                };
            }
            catch
            {
                // Graceful fallback on Linux desktops without SNI / AppIndicator tray support
                _trayIcon = null;
            }
        }

        private void UpdateTrayMenuText()
        {
            if (_trayIcon != null)
            {
                _trayIcon.ToolTipText = $"{AppMetadata.AppName} · {_shellViewModel.ActiveGameDisplayName} ({_shellViewModel.TotalOwnedRulesAcrossAllGames} blocked)";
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

            return OperatingSystem.IsWindows()
                ? new Uri("avares://ServerPickerPlus/Assets/branding/tray-dark.ico")
                : new Uri("avares://ServerPickerPlus/Assets/branding/tray-dark.png");
        }
    }
}
