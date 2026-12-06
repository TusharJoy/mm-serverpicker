using System;
using System.Net.Http;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using ServerPickerX.Services.Audio;
using ServerPickerX.Services.DependencyInjection;
using ServerPickerX.Services.Games;
using ServerPickerX.Services.Lifecycle;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Services.Network;
using ServerPickerX.Services.Presets;
using ServerPickerX.Services.Processes;
using ServerPickerX.Services.Recovery;
using ServerPickerX.Services.Servers;
using ServerPickerX.Services.SystemFirewalls;
using ServerPickerX.Services.Versions;
using ServerPickerX.Settings;
using ServerPickerX.ViewModels;
using ServerPickerX.Views;

namespace ServerPickerX
{
    public partial class App : Application
    {
        public static Action<IServiceCollection>? ConfigureTestOrPreviewServices { get; set; }
        public static bool IsPreviewMode { get; set; }

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);

            if (OperatingSystem.IsMacOS())
            {
                // macOS follows the system light/dark appearance; Windows and Linux keep the OLED dark look.
                RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
            }
        }

        // macOS: Cmd+, from the app menu opens Settings (the app-level NativeMenu is ignored on Windows and Linux).
        private void SettingsMenu_Click(object? sender, EventArgs e)
        {
            MainWindow.Instance?.OpenSettings();
        }

        public override void OnFrameworkInitializationCompleted()
        {
            var serviceCollection = new ServiceCollection();

            // Core singleton services
            serviceCollection.AddSingleton<ILoggerService, FileLoggerService>();
            serviceCollection.AddSingleton<IMessageBoxService, MessageBoxService>();
            serviceCollection.AddSingleton<IProcessService, ProcessService>();
            serviceCollection.AddSingleton<ILocalizationService, LocalizationService>();
            serviceCollection.AddSingleton<IVersionService, VersionService>();
            serviceCollection.AddSingleton<IPingProbeService, PingProbeService>();
            serviceCollection.AddSingleton<IFirewallOwnershipService, FirewallOwnershipService>();
            serviceCollection.AddSingleton<JsonSetting>();
            serviceCollection.AddSingleton<HttpClient>();
            serviceCollection.AddSingleton<ServerDefinitionProvider>();
            serviceCollection.AddSingleton<IGameCatalogService, GameCatalogService>();
            serviceCollection.AddSingleton<IPresetManagementService, PresetManagementService>();
            serviceCollection.AddSingleton<IAudioFeedbackService, AudioFeedbackService>();
            serviceCollection.AddSingleton<INetworkDiagnosticsService, NetworkDiagnosticsService>();
            serviceCollection.AddSingleton<INetworkRepairService, NetworkRepairService>();
            serviceCollection.AddSingleton<IApplicationResetService, ApplicationResetService>();
            serviceCollection.AddSingleton<IAppLifecycleCoordinator, AppLifecycleCoordinator>();
            serviceCollection.AddSingleton<IServerDataServiceFactory>(sp => new ServerDataServiceFactory(
                sp.GetRequiredService<ServerDefinitionProvider>(),
                sp.GetRequiredService<ILoggerService>(),
                sp.GetRequiredService<IMessageBoxService>(),
                sp.GetRequiredService<HttpClient>(),
                useMockData: IsPreviewMode));

            serviceCollection.AddTransient<IServerDataService>(serviceProvider =>
            {
                JsonSetting jsonSetting = serviceProvider.GetRequiredService<JsonSetting>();
                IServerDataServiceFactory factory = serviceProvider.GetRequiredService<IServerDataServiceFactory>();
                return factory.CreateForGameMode(jsonSetting.game_mode);
            });

            if (OperatingSystem.IsWindows())
            {
                RegisterWindowsFirewall(serviceCollection);
            }

            serviceCollection.AddTransient<LinuxFirewallService>();
            serviceCollection.AddTransient<MacFirewallService>();
            serviceCollection.AddTransient<ISystemFirewallService>(serviceProvider =>
            {
                ILoggerService loggerService = serviceProvider.GetRequiredService<ILoggerService>();

                if (OperatingSystem.IsWindows())
                {
                    return serviceProvider.GetRequiredService<WindowsFirewallService>();
                }

                if (OperatingSystem.IsLinux())
                {
                    return serviceProvider.GetRequiredService<LinuxFirewallService>();
                }

                if (OperatingSystem.IsMacOS())
                {
                    return serviceProvider.GetRequiredService<MacFirewallService>();
                }

                var ex = new PlatformNotSupportedException("Firewall services are only available for Windows, Linux and macOS");
                _ = loggerService.LogErrorAsync(ex.Message);
                throw ex;
            });

            serviceCollection.AddTransient<MainShellViewModel>();

            ConfigureTestOrPreviewServices?.Invoke(serviceCollection);

            ServiceLocator.Initialize(serviceCollection.BuildServiceProvider());

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                IAppLifecycleCoordinator lifecycle = ServiceLocator.GetRequiredService<IAppLifecycleCoordinator>();
                if (!IsPreviewMode && !lifecycle.TryAcquireSingleInstance())
                {
                    lifecycle.SignalPrimaryInstanceToActivate();
                    desktop.Shutdown(0);
                    return;
                }

                var mainWindow = new MainWindow();
                desktop.MainWindow = mainWindow;

                if (!IsPreviewMode)
                {
                    lifecycle.StartActivationListener(() => mainWindow.ActivateFromExternalSignal());
                }
            }

            base.OnFrameworkInitializationCompleted();
        }

        [SupportedOSPlatform("windows")]
        private static void RegisterWindowsFirewall(IServiceCollection serviceCollection)
        {
            serviceCollection.AddSingleton<IWindowsFirewallPolicyAdapter, WindowsFirewallPolicyAdapter>();
            serviceCollection.AddTransient<WindowsFirewallService>();
        }
    }
}
