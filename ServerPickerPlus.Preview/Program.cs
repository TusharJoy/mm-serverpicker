using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using ServerPickerX;
using ServerPickerX.Controls;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Audio;
using ServerPickerX.Services.DependencyInjection;
using ServerPickerX.Services.Network;
using ServerPickerX.Services.SystemFirewalls;
using ServerPickerX.Settings;
using ServerPickerX.ViewModels;
using ServerPickerX.Views;
using System.Net;

namespace ServerPickerPlus.Preview
{
    internal sealed class FakePreviewPingService : IPingProbeService
    {
        public Task<PingProbeResult> SendPingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            string ip = address.ToString();
            if (ip is "155.133.244.30" or "155.133.238.12")
            {
                return Task.FromResult(new PingProbeResult(false, -1));
            }

            byte lastOctet = address.GetAddressBytes().LastOrDefault();
            long rtt = 14 + (lastOctet % 85);
            return Task.FromResult(new PingProbeResult(true, rtt));
        }
    }

    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"ServerPickerPlus_Preview_{Environment.ProcessId}");
            Directory.CreateDirectory(tempDir);
            AppPaths.SetOverrideDataDirectory(tempDir);
            App.IsPreviewMode = true;

            string? captureDir = GetArgValue(args, "--capture-all");
            string? initialScreen = GetArgValue(args, "--screen");
            string? initialGame = GetArgValue(args, "--game");

            MainWindow.InitialPreviewScreen = initialScreen;
            MainWindow.InitialPreviewGameId = initialGame;

            App.ConfigureTestOrPreviewServices = services =>
            {
                var ownership = new FirewallOwnershipService();
                var mockFirewall = new MockFirewallService(ownership);

                mockFirewall.SeedRule(new FirewallOwnershipRule
                {
                    RuleName = ownership.BuildRuleName("cs2", "sto"),
                    RuleGroup = ownership.BuildRuleGroup(),
                    Description = ownership.BuildRuleDescription("cs2", "Counter Strike 2", "sto"),
                    Origin = FirewallRuleOrigin.ServerPickerPlus,
                    GameId = "cs2",
                    GameMode = "Counter Strike 2",
                    ServerKey = "sto",
                    RemoteAddresses = ["155.133.252.40"],
                    IsEnabled = true
                });
                mockFirewall.SeedRule(new FirewallOwnershipRule
                {
                    RuleName = ownership.BuildRuleName("deadlock", "lax"),
                    RuleGroup = ownership.BuildRuleGroup(),
                    Description = ownership.BuildRuleDescription("deadlock", "Deadlock", "lax"),
                    Origin = FirewallRuleOrigin.ServerPickerPlus,
                    GameId = "deadlock",
                    GameMode = "Deadlock",
                    ServerKey = "lax",
                    RemoteAddresses = ["162.254.195.72"],
                    IsEnabled = true
                });
                mockFirewall.SeedRule(new FirewallOwnershipRule
                {
                    RuleName = "server_picker_x_Vienna(Austria)",
                    Description = "Vienna (Austria)",
                    Origin = FirewallRuleOrigin.LegacyServerPickerX,
                    ServerKey = "Vienna (Austria)",
                    RemoteAddresses = ["155.133.242.18"],
                    IsEnabled = true,
                    PlatformIdentifier = "LegacyVerified"
                });

                services.AddSingleton<ISystemFirewallService>(mockFirewall);
                services.AddSingleton<IPingProbeService, FakePreviewPingService>();
                services.AddSingleton<INetworkDiagnosticsService>(_ => new MockNetworkDiagnosticsService(mockFirewall));
                services.AddSingleton<INetworkRepairService>(_ => new MockNetworkRepairService(mockFirewall));
                // Keep real interactive audio playback in preview; silence only unattended screenshot capture
                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    services.AddSingleton<IAudioFeedbackService, NoOpAudioFeedbackService>();
                }
            };

            try
            {
                if (!string.IsNullOrWhiteSpace(captureDir))
                {
                    Directory.CreateDirectory(captureDir);
                    AppBuilder builder = BuildAvaloniaApp();
                    var lifetime = new ClassicDesktopStyleApplicationLifetime
                    {
                        Args = args,
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };
                    lifetime.Startup += (_, _) => _ = RunCaptureAllAsync(lifetime, captureDir);
                    builder.SetupWithLifetime(lifetime);
                    lifetime.Start(args);
                    return;
                }

                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, recursive: true);
                    }
                }
                catch
                {
                }
            }
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
        }

        private static async Task RunCaptureAllAsync(ClassicDesktopStyleApplicationLifetime lifetime, string outputDir)
        {
            try
            {
                await Task.Delay(700);

                var window = MainWindow.Instance;
                if (window?.DataContext is not MainShellViewModel vm)
                {
                    return;
                }

                JsonSetting settings = ServiceLocator.GetRequiredService<JsonSetting>();
                settings.has_seen_first_launch_notice = true;
                await settings.AddOrUpdatePresetAsync(new PresetModel
                {
                    Name = "EU Core Low Ping",
                    GameMode = "Counter Strike 2",
                    IsClustered = false,
                    IsAllowList = true,
                    BlockedServerKeys = ["iad", "ord", "lax", "sgp", "tyo", "syd"]
                });
                await settings.AddOrUpdatePresetAsync(new PresetModel
                {
                    Name = "EU Low Latency",
                    GameMode = "THE FINALS",
                    IsClustered = false,
                    IsAllowList = true,
                    BlockedServerKeys = ["iad", "atl", "sea", "tyo", "jnb"]
                });

                async Task CaptureAsync(string filename, int delayMs = 200)
                {
                    await Task.Delay(delayMs);
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var size = new Size(1120, 720);
                        window.Measure(size);
                        window.Arrange(new Rect(size));
                        window.UpdateLayout();

                        var pixelSize = new PixelSize(1120, 720);
                        using var rtb = new RenderTargetBitmap(pixelSize, new Vector(96, 96));
                        rtb.Render(window);
                        rtb.Save(Path.Combine(outputDir, filename));
                    }, DispatcherPriority.Render);
                }

                // 1. First-Launch Notice (checkbox unchecked by default)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    vm.FirstLaunchDontShowAgain = false;
                    vm.ShowFirstLaunchNotice = true;
                });
                await CaptureAsync("01_first_launch.png");
                await Dispatcher.UIThread.InvokeAsync(() => vm.ShowFirstLaunchNotice = false);

                // 2. Game Picker WITHOUT warning banner (balanced centering)
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    vm.HasStartupRuleWarning = false;
                    vm.CurrentSection = ShellSection.GamePicker;
                    foreach (SpotlightBorder b in window.GetVisualDescendants().OfType<SpotlightBorder>())
                    {
                        b.SetSimulatedHoverState(false);
                    }
                });
                await CaptureAsync("02_game_picker_clean.png");

                // 3. Game Picker WITH active cursor spotlight hover
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    SpotlightBorder? firstCard = window.GetVisualDescendants().OfType<SpotlightBorder>().FirstOrDefault();
                    firstCard?.SetSimulatedHoverState(true, new Point(115, 16));
                });
                await CaptureAsync("03_game_picker_hovered.png", 120);

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    foreach (SpotlightBorder b in window.GetVisualDescendants().OfType<SpotlightBorder>())
                    {
                        b.SetSimulatedHoverState(false);
                    }
                });

                // 4. CS2 Main Dashboard (pinned region + synchronized multi-selection + toast)
                GameCardModel cs2 = vm.PrimaryGames.First(g => g.Id == "cs2");
                await vm.SelectGameCommand.ExecuteAsync(cs2);
                await Task.Delay(250);
                await CaptureAsync("04_dashboard_cs2.png");

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (vm.FilteredServers.Count >= 3)
                    {
                        vm.FilteredServers[0].IsPinned = true;
                        vm.FilteredServers[0].IsSelected = true;
                        vm.FilteredServers[1].IsSelected = true;
                        vm.FilteredServers[2].IsSelected = true;
                    }
                    vm.AddToast("Preset Synced", "Firewall state synchronized for Counter-Strike 2.", ToastSeverity.Info);
                });
                await CaptureAsync("05_dashboard_multi_selected.png");

                await Dispatcher.UIThread.InvokeAsync(() => vm.Toasts.Clear());

                // 5. Partial-Block & Unreachable State (Marathon / THE FINALS)
                GameCardModel marathon = vm.PrimaryGames.First(g => g.Id == "marathon");
                await vm.SelectGameCommand.ExecuteAsync(marathon);
                await Task.Delay(250);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    // Simulate partial block on London to show both Partial Block and Unreachable (Hong Kong)
                    ServerModel? lhr = vm.FilteredServers.FirstOrDefault(s => s.Name == "lhr");
                    if (lhr != null)
                    {
                        lhr.HasOverlappingRelays = true;
                        lhr.OverlappingGamesSummary = "Shares relay IPs with active blocks in: cs2";
                        lhr.FirewallState = ServerFirewallState.Partial;
                    }
                });
                await CaptureAsync("06_dashboard_partial_and_unreachable.png");

                // 6. Presets View (THE FINALS)
                GameCardModel finals = vm.PrimaryGames.First(g => g.Id == "the_finals");
                await vm.SelectGameCommand.ExecuteAsync(finals);
                await Task.Delay(250);
                await vm.NavigateToSectionCommand.ExecuteAsync(ShellSection.Presets);
                await CaptureAsync("07_presets_view.png");

                // 7. Settings: Appearance & Audio
                await vm.NavigateToSectionCommand.ExecuteAsync(ShellSection.Settings);
                await vm.SelectSettingsCategoryCommand.ExecuteAsync(SettingsCategory.Appearance);
                await CaptureAsync("08_settings_appearance.png");

                await vm.SelectSettingsCategoryCommand.ExecuteAsync(SettingsCategory.Audio);
                await CaptureAsync("09_settings_audio.png");

                // 8. Network Diagnostics
                await vm.SelectSettingsCategoryCommand.ExecuteAsync(SettingsCategory.Diagnostics);
                await Task.Delay(250);
                await CaptureAsync("10_network_diagnostics.png");

                // 9. Recovery + Activity Log + About
                await vm.SelectSettingsCategoryCommand.ExecuteAsync(SettingsCategory.Recovery);
                await Task.Delay(200);
                await CaptureAsync("11_recovery.png");

                await vm.SelectSettingsCategoryCommand.ExecuteAsync(SettingsCategory.About);
                await Task.Delay(150);
                await CaptureAsync("15_settings_about.png");

                // 10. Exit Warning Dialog
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    vm.ExitWarningBlockedCount = 2;
                    vm.ShowExitWarningDialog = true;
                });
                await CaptureAsync("12_exit_warning_dialog.png");
                await Dispatcher.UIThread.InvokeAsync(() => vm.ShowExitWarningDialog = false);

                // 11. Error & Loading States
                await vm.NavigateToSectionCommand.ExecuteAsync(ShellSection.Servers);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    vm.ServersLoadError = "Simulated Steam SDR API timeout while fetching relay definitions. Check your network connection or retry.";
                    vm.IsLoadingServers = false;
                });
                await CaptureAsync("13_dashboard_error_state.png");

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    vm.ServersLoadError = string.Empty;
                    vm.IsLoadingServers = true;
                });
                await CaptureAsync("14_dashboard_loading_state.png");
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(Path.Combine(outputDir, "capture_error.txt"), ex.ToString());
            }
            finally
            {
                await Dispatcher.UIThread.InvokeAsync(() => lifetime.Shutdown(0));
            }
        }

        private static string? GetArgValue(string[] args, string key)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    return arg[(key.Length + 1)..];
                }

                if (string.Equals(arg, key, StringComparison.OrdinalIgnoreCase) &&
                    i + 1 < args.Length &&
                    !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }
    }
}
