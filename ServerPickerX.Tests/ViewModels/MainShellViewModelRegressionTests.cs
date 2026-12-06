using Moq;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Audio;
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
using System.Net;
using System.Net.Http;
using Xunit;

namespace ServerPickerX.Tests.ViewModels
{
    [Collection("AppPaths")]
    public class MainShellViewModelRegressionTests : IDisposable
    {
        private readonly string _tempDir;

        public MainShellViewModelRegressionTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"spplus-shell-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            AppPaths.SetOverrideDataDirectory(_tempDir);
        }

        public void Dispose()
        {
            AppPaths.SetOverrideDataDirectory(null);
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

        private sealed class FakePing : IPingProbeService
        {
            public Task<PingProbeResult> SendPingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken = default)
                => Task.FromResult(new PingProbeResult(true, 18));
        }

        private (MainShellViewModel Vm, MockFirewallService Firewall, JsonSetting Settings, Mock<IAudioFeedbackService> Audio) CreateShell(
            bool rememberLastGame = false,
            bool restoreLastPreset = false)
        {
            var logger = new Mock<ILoggerService>();
            var msgBox = new Mock<IMessageBoxService>();
            var loc = new Mock<ILocalizationService>();
            loc.Setup(l => l.SetLanguage(It.IsAny<string>())).Returns(Task.CompletedTask);
            var process = new Mock<IProcessService>();
            var audio = new Mock<IAudioFeedbackService>();

            var settings = new JsonSetting(msgBox.Object, logger.Object, Path.Combine(_tempDir, "settings.json"))
            {
                remember_last_game = rememberLastGame,
                restore_last_preset_on_startup = restoreLastPreset
            };

            var defsPath = Path.Combine(_tempDir, "ServerDefinitions.json");
            var defProvider = new ServerDefinitionProvider(logger.Object, defsPath);
            var catalog = new GameCatalogService(defProvider);
            var dataFactory = new ServerDataServiceFactory(defProvider, logger.Object, msgBox.Object, new HttpClient(), useMockData: true);
            var ownership = new FirewallOwnershipService();
            var firewall = new MockFirewallService(ownership);
            var ping = new FakePing();
            var presetSvc = new PresetManagementService(settings, defProvider);
            var diagSvc = new MockNetworkDiagnosticsService(firewall);
            var repairSvc = new MockNetworkRepairService(firewall);
            var resetSvc = new ApplicationResetService(firewall, settings, logger.Object, defsPath, AppPaths.GetLogsDirectory(), AppPaths.GetBackupsDirectory());
            var lifecycle = new AppLifecycleCoordinator(firewall, settings, logger.Object);
            var versionSvc = new Mock<IVersionService>();
            versionSvc.Setup(v => v.CheckVersionAsync()).Returns(Task.CompletedTask);

            var vm = new MainShellViewModel(
                settings,
                catalog,
                dataFactory,
                firewall,
                ownership,
                ping,
                presetSvc,
                audio.Object,
                diagSvc,
                repairSvc,
                resetSvc,
                lifecycle,
                versionSvc.Object,
                loc.Object,
                process.Object,
                logger.Object,
                defProvider);

            return (vm, firewall, settings, audio);
        }

        [Fact]
        public async Task SelectionCount_SynchronizesOnDirectPropertyChange_SelectAll_Clear_And_Filter()
        {
            var (vm, _, _, _) = CreateShell();
            await vm.InitializeAsync();
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            Assert.Equal(0, vm.SelectedServerCount);

            // Direct IsSelected toggle (simulates CheckBox or code update) must immediately sync SelectedServerCount
            vm.FilteredServers[0].IsSelected = true;
            Assert.Equal(1, vm.SelectedServerCount);
            Assert.True(vm.HasSelectedServers);

            vm.StatusFilter = "Selected";
            Assert.Single(vm.FilteredServers);

            vm.StatusFilter = "All";
            vm.SelectAllServersCommand.Execute(null);
            Assert.Equal(vm.TotalServerCount, vm.SelectedServerCount);

            vm.ClearServerSelectionCommand.Execute(null);
            Assert.Equal(0, vm.SelectedServerCount);
            Assert.False(vm.HasSelectedServers);
        }

        [Fact]
        public async Task FirewallCounts_AreMutuallyExclusive_AndDoNotConflatePartialOrUnknown()
        {
            var (vm, firewall, _, _) = CreateShell();
            var ownership = new FirewallOwnershipService();

            // 1 CS2 blocked rule (sto), 1 Deadlock blocked rule sharing IP with CS2/Marathon (lhr? use fra IP 155.133.226.68)
            firewall.SeedRule(new FirewallOwnershipRule
            {
                RuleName = ownership.BuildRuleName("cs2", "sto"),
                RuleGroup = ownership.BuildRuleGroup(),
                Description = ownership.BuildRuleDescription("cs2", "Counter Strike 2", "sto"),
                Origin = FirewallRuleOrigin.ServerPickerPlus,
                GameId = "cs2",
                ServerKey = "sto",
                RemoteAddresses = ["155.133.252.40"],
                IsEnabled = true
            });
            firewall.SeedRule(new FirewallOwnershipRule
            {
                RuleName = ownership.BuildRuleName("deadlock", "fra"),
                RuleGroup = ownership.BuildRuleGroup(),
                Description = ownership.BuildRuleDescription("deadlock", "Deadlock", "fra"),
                Origin = FirewallRuleOrigin.ServerPickerPlus,
                GameId = "deadlock",
                ServerKey = "fra",
                RemoteAddresses = ["155.133.226.68"],
                IsEnabled = true
            });
            firewall.SeedRule(new FirewallOwnershipRule
            {
                RuleName = "server_picker_x_Vienna(Austria)",
                Description = "Vienna (Austria)",
                Origin = FirewallRuleOrigin.LegacyServerPickerX,
                ServerKey = "Vienna (Austria)",
                RemoteAddresses = ["155.133.242.18"],
                IsEnabled = true,
                PlatformIdentifier = "LegacyVerified"
            });

            await vm.InitializeAsync();
            // Ownership counts must match 2 ServerPicker+ owned and 1 legacy rule
            Assert.Equal(2, vm.TotalOwnedRulesAcrossAllGames);
            Assert.Equal(1, vm.LegacyRulesAcrossSystem);

            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            // sto = Blocked (1), fra = Partial (1), remaining 10 = Unblocked (10)
            Assert.Equal(12, vm.TotalServerCount);
            Assert.Equal(1, vm.BlockedServerCount);
            Assert.Equal(1, vm.PartiallyBlockedServerCount);
            Assert.Equal(10, vm.UnblockedServerCount);
            Assert.Equal(0, vm.UnknownFirewallCount);
            Assert.Equal(
                vm.TotalServerCount,
                vm.BlockedServerCount + vm.PartiallyBlockedServerCount + vm.UnblockedServerCount + vm.UnknownFirewallCount);
        }

        [Fact]
        public async Task RestoreLastPresetOnStartup_AppliesOnlyOnStartup_NeverOnMidSessionGameSwitch()
        {
            var (vm, firewall, settings, _) = CreateShell(rememberLastGame: true, restoreLastPreset: true);
            settings.game_mode = "Counter Strike 2";
            await settings.AddOrUpdatePresetAsync(new PresetModel
            {
                Name = "CS2 Startup Preset",
                GameMode = "Counter Strike 2",
                IsClustered = false,
                BlockedServerKeys = ["iad"]
            });
            settings.last_selected_preset_names["Counter Strike 2"] = "CS2 Startup Preset";

            await settings.AddOrUpdatePresetAsync(new PresetModel
            {
                Name = "Deadlock Preset",
                GameMode = "Deadlock",
                IsClustered = false,
                BlockedServerKeys = ["lax"]
            });
            settings.last_selected_preset_names["Deadlock"] = "Deadlock Preset";
            await settings.SaveSettingsAsync();

            // Startup should apply CS2's remembered preset
            await vm.InitializeAsync();
            IReadOnlyList<FirewallOwnershipRule> afterStartup = await firewall.GetOwnedRulesAsync(includeLegacy: false);
            Assert.Single(afterStartup);
            Assert.Equal("cs2", afterStartup[0].GameId);

            // Mid-session switch to Deadlock MUST NOT apply Deadlock's preset or touch firewall
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "deadlock"));
            IReadOnlyList<FirewallOwnershipRule> afterSwitch = await firewall.GetOwnedRulesAsync(includeLegacy: false);
            Assert.Single(afterSwitch);
            Assert.Equal("cs2", afterSwitch[0].GameId);
            Assert.DoesNotContain(afterSwitch, r => r.GameId == "deadlock");
        }

        [Fact]
        public async Task FirstLaunchDontShowAgain_DefaultsFalse_AndCancelDialogsDoNotPersist()
        {
            var (vm, _, settings, _) = CreateShell();
            await vm.InitializeAsync();

            Assert.True(vm.ShowFirstLaunchNotice);
            Assert.False(vm.FirstLaunchDontShowAgain);

            // Dismissing without checking leaves has_seen_first_launch_notice false
            await vm.DismissFirstLaunchNoticeCommand.ExecuteAsync(null);
            Assert.False(settings.has_seen_first_launch_notice);

            // Cancelling Save Preset does not add presets
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));
            vm.OpenSavePresetDialogCommand.Execute(null);
            vm.CancelSavePresetCommand.Execute(null);
            Assert.Empty(settings.server_presets);
        }

        [Fact]
        public async Task PinningAndDensity_PersistAndTriggerSingleAudioTick()
        {
            var (vm, _, settings, audio) = CreateShell();
            await vm.InitializeAsync();
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            audio.Invocations.Clear();
            ServerModel target = vm.FilteredServers[2];
            await vm.TogglePinServerCommand.ExecuteAsync(target);
            Assert.True(target.IsPinned);
            Assert.True(settings.IsServerPinned("Counter Strike 2", target.Name));
            audio.Verify(a => a.Play(TactileSoundKind.SelectionTick), Times.Once);

            vm.ToggleListDensityCommand.Execute(null);
            Assert.True(vm.IsCompactDensity);
            Assert.Equal("Compact", settings.list_density);
        }

        [Fact]
        public async Task FirewallActionCommands_EnforceSelectionBusyAndDashboardReadyGuards()
        {
            var (vm, _, _, _) = CreateShell();
            await vm.InitializeAsync();
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            Assert.True(vm.ShowDashboardCounters);
            Assert.False(vm.CanBlockSelected);
            Assert.False(vm.CanUnblockSelected);
            Assert.True(vm.CanUnblockAll);
            Assert.False(vm.BlockSelectedCommand.CanExecute(null));
            Assert.False(vm.UnblockSelectedCommand.CanExecute(null));
            Assert.True(vm.UnblockAllCommand.CanExecute(null));

            vm.FilteredServers[0].IsSelected = true;
            Assert.True(vm.CanBlockSelected);
            Assert.True(vm.CanUnblockSelected);
            Assert.True(vm.BlockSelectedCommand.CanExecute(null));
            Assert.True(vm.UnblockSelectedCommand.CanExecute(null));

            vm.IsBusyOperation = true;
            Assert.False(vm.CanBlockSelected);
            Assert.False(vm.CanUnblockSelected);
            Assert.False(vm.CanUnblockAll);
            Assert.False(vm.BlockSelectedCommand.CanExecute(null));

            vm.IsBusyOperation = false;
            vm.ServersLoadError = "Simulated fetch failure";
            Assert.False(vm.ShowDashboardCounters);
            Assert.False(vm.CanBlockSelected);
            Assert.False(vm.CanUnblockAll);
        }

        [Fact]
        public async Task UnsavedPresetEdits_CancelPreservesSavedPreset_DiscardAndSaveBehaveCorrectly()
        {
            var (vm, _, settings, _) = CreateShell();
            await vm.InitializeAsync();
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            await settings.AddOrUpdatePresetAsync(new PresetModel
            {
                Name = "Preset One",
                GameMode = "Counter Strike 2",
                IsClustered = false,
                BlockedServerKeys = ["iad"]
            });
            await settings.AddOrUpdatePresetAsync(new PresetModel
            {
                Name = "Preset Two",
                GameMode = "Counter Strike 2",
                IsClustered = false,
                BlockedServerKeys = ["lax"]
            });

            await vm.NavigateToSectionCommand.ExecuteAsync(ShellSection.Presets);
            PresetModel p1 = vm.Presets.First(p => p.Name == "Preset One");
            PresetModel p2 = vm.Presets.First(p => p.Name == "Preset Two");

            vm.SelectedPresetItem = p1;
            Assert.False(vm.HasUnsavedPresetEdits);

            PresetServerModel stoEntry = vm.EditingPresetServers.First(s => s.Key == "sto");
            stoEntry.IsBlocked = true;
            Assert.True(vm.HasUnsavedPresetEdits);

            // Attempt switching preset -> triggers prompt and keeps p1 + unsaved edit
            vm.SelectedPresetItem = p2;
            Assert.True(vm.ShowUnsavedPresetDialog);
            Assert.Equal(p1, vm.SelectedPresetItem);

            // Cancel keeps edits unsaved and does not mutate stored Preset One
            vm.CancelUnsavedPresetDialogCommand.Execute(null);
            Assert.False(vm.ShowUnsavedPresetDialog);
            Assert.True(vm.HasUnsavedPresetEdits);
            Assert.DoesNotContain("sto", settings.GetPresetByGameMode("Counter Strike 2", "Preset One")!.BlockedServerKeys);

            // Switching again and discarding reverts sto and switches to p2
            vm.SelectedPresetItem = p2;
            Assert.True(vm.ShowUnsavedPresetDialog);
            vm.DiscardAndProceedUnsavedPresetCommand.Execute(null);
            Assert.Equal(p2, vm.SelectedPresetItem);
            Assert.False(vm.HasUnsavedPresetEdits);
            Assert.DoesNotContain("sto", settings.GetPresetByGameMode("Counter Strike 2", "Preset One")!.BlockedServerKeys);

            // Edit p2, switch back to p1, and Save & Continue
            vm.EditingPresetServers.First(s => s.Key == "sto").IsBlocked = true;
            vm.SelectedPresetItem = p1;
            Assert.True(vm.ShowUnsavedPresetDialog);
            await vm.SaveAndProceedUnsavedPresetCommand.ExecuteAsync(null);
            Assert.Equal(p1, vm.SelectedPresetItem);
            Assert.False(vm.HasUnsavedPresetEdits);
            Assert.Contains("sto", settings.GetPresetByGameMode("Counter Strike 2", "Preset Two")!.BlockedServerKeys);
        }

        [Fact]
        public void LowPingRecommendations_AndUnavailableDisplay_FilterStaleLossyAndJitteryServers()
        {
            DateTime now = DateTime.UtcNow;

            var emptyServer = new ServerModel { Name = "empty", Ping = string.Empty, PacketLoss = string.Empty };
            Assert.Equal("—", emptyServer.PingDisplay);
            Assert.Equal("—", emptyServer.PacketLossDisplay);

            var staleFast = new ServerModel
            {
                Name = "stale",
                Reachability = ServerReachability.Reachable,
                LastRttMs = 10,
                LastPingTimestampUtc = now - TimeSpan.FromMinutes(25),
                LastLossPercent = 0,
                PingHistory = [10, 11, 10]
            };

            var lossyFast = new ServerModel
            {
                Name = "lossy",
                Reachability = ServerReachability.Reachable,
                LastRttMs = 12,
                LastPingTimestampUtc = now,
                LastLossPercent = 25,
                PingHistory = [12, 12, 12]
            };

            var jittery = new ServerModel
            {
                Name = "jitter",
                Reachability = ServerReachability.Reachable,
                LastRttMs = 20,
                LastPingTimestampUtc = now,
                LastLossPercent = 0,
                PingHistory = [20, 180, 20, 160]
            };

            var steadyGood = new ServerModel
            {
                Name = "steady",
                Reachability = ServerReachability.Reachable,
                LastRttMs = 28,
                LastPingTimestampUtc = now,
                LastLossPercent = 0,
                PingHistory = [27, 28, 29, 28]
            };

            IReadOnlyList<ServerModel> top = MainShellViewModel.ComputeRecommendedLowPingServers(
                [staleFast, lossyFast, jittery, steadyGood, emptyServer],
                now,
                maxCount: 2);

            Assert.Equal(2, top.Count);
            Assert.DoesNotContain(staleFast, top);
            Assert.DoesNotContain(lossyFast, top);
            Assert.DoesNotContain(emptyServer, top);
            Assert.Equal(steadyGood, top[0]);
            Assert.Equal(jittery, top[1]);
        }

        [Fact]
        public async Task InteractionAudio_CoversGameSelectNavigationTogglesAndBulkActions_WithoutStartupOrSliderChatter()
        {
            var (vm, _, settings, audio) = CreateShell(rememberLastGame: true, restoreLastPreset: false);
            settings.game_mode = "Counter Strike 2";
            await settings.SaveSettingsAsync();
            audio.Setup(a => a.IsAudioAvailable).Returns(true);
            audio.Setup(a => a.LastDiagnosticMessage).Returns(string.Empty);
            audio.Setup(a => a.PlayPreviewAsync()).ReturnsAsync(new AudioPlaybackResult(AudioPlaybackStatus.Played));

            // Startup auto-load suppresses audio chimes
            await vm.InitializeAsync();
            audio.Verify(a => a.Play(It.IsAny<TactileSoundKind>()), Times.Never);

            // Interactive game selection plays GameSelect once
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "deadlock"));
            audio.Verify(a => a.Play(TactileSoundKind.GameSelect), Times.Once);

            // Bulk select triggers single SelectionTick (not once per server)
            audio.Invocations.Clear();
            vm.SelectAllServersCommand.Execute(null);
            audio.Verify(a => a.Play(TactileSoundKind.SelectionTick), Times.Once);

            // Section navigation plays Navigation
            audio.Invocations.Clear();
            await vm.NavigateToSectionCommand.ExecuteAsync(ShellSection.Settings);
            audio.Verify(a => a.Play(TactileSoundKind.Navigation), Times.Once);

            // Volume slider change must not generate playback spam
            audio.Invocations.Clear();
            vm.AudioVolume = 0.45;
            vm.AudioVolume = 0.50;
            vm.AudioVolume = 0.55;
            audio.Verify(a => a.Play(It.IsAny<TactileSoundKind>()), Times.Never);

            // Disabling audio immediately calls Stop()
            vm.AudioFeedbackEnabled = false;
            audio.Verify(a => a.Stop(), Times.Once);

            // Re-enabling plays Toggle once
            audio.Invocations.Clear();
            vm.AudioFeedbackEnabled = true;
            audio.Verify(a => a.Play(TactileSoundKind.Toggle), Times.Once);

            // Unavailable preview surfaces warning toast & diagnostic status instead of false success
            audio.Setup(a => a.PlayPreviewAsync())
                .ReturnsAsync(new AudioPlaybackResult(AudioPlaybackStatus.Unavailable, "No output device"));
            await vm.PreviewAudioCommand.ExecuteAsync(null);
            Assert.Equal("No output device", vm.AudioStatusMessage);
            Assert.Contains(vm.Toasts, t => t.Title == "Audio Unavailable");
        }

        [Fact]
        public async Task FailedFirewallInspection_MarksServersUnknownInsteadOfUnblocked_AndDisabledRulesAreNotBlocked()
        {
            var (vm, firewall, _, _) = CreateShell();
            await vm.InitializeAsync();
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            // Disabled owned rule must not display as Blocked
            var ownership = new FirewallOwnershipService();
            ServerModel firstServer = vm.AllServers[0];
            firewall.SeedRule(new FirewallOwnershipRule
            {
                RuleName = ownership.BuildRuleName("cs2", firstServer.Name),
                RuleGroup = ownership.BuildRuleGroup(),
                Description = ownership.BuildRuleDescription("cs2", "Counter Strike 2", firstServer.Name),
                Origin = FirewallRuleOrigin.ServerPickerPlus,
                GameId = "cs2",
                ServerKey = firstServer.Name,
                RemoteAddresses = [firstServer.RelayModels[0].IPv4],
                IsEnabled = false
            });

            await vm.RefreshServerFirewallStatesAsync();
            Assert.Equal(ServerFirewallState.Unblocked, firstServer.FirewallState);
            Assert.Equal(0, vm.BlockedServerCount);

            // Failed firewall inspection must mark servers Unknown, never Unblocked
            firewall.IsAvailable = false;
            await vm.RefreshServerFirewallStatesAsync();
            Assert.All(vm.AllServers, s => Assert.Equal(ServerFirewallState.Unknown, s.FirewallState));
            Assert.Equal(0, vm.UnblockedServerCount);
            Assert.Equal(vm.TotalServerCount, vm.UnknownFirewallCount);
        }

        [Fact]
        public async Task ApplyPresetAsync_ReportsFailureWhenFirewallRejectsRule_InsteadOfClaimingSuccess()
        {
            var (vm, firewall, _, audio) = CreateShell();
            await vm.InitializeAsync();
            await vm.SelectGameAsync(vm.PrimaryGames.First(g => g.Id == "cs2"));

            ServerModel target = vm.AllServers[0];
            firewall.FailingServerKeys.Add(target.Name);

            var preset = new PresetModel
            {
                Name = "Fail Test Preset",
                GameMode = "Counter Strike 2",
                IsClustered = false,
                BlockedServerKeys = [target.Name]
            };

            vm.Toasts.Clear();
            await vm.ApplyPresetAsync(preset);

            Assert.Contains(vm.Toasts, t => t.Title == "Preset Apply Failed" && t.Severity == ToastSeverity.Error);
            Assert.DoesNotContain(vm.Toasts, t => t.Title == "Preset Applied");
            audio.Verify(a => a.Play(TactileSoundKind.Error), Times.Once);
        }
    }
}
