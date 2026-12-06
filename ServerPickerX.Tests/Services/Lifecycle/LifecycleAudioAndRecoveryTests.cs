using Moq;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Audio;
using ServerPickerX.Services.Lifecycle;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.Network;
using ServerPickerX.Services.Recovery;
using ServerPickerX.Services.SystemFirewalls;
using ServerPickerX.Settings;
using Xunit;

namespace ServerPickerX.Tests.Services.Lifecycle
{
    [Collection("AppPaths")]
    public class LifecycleAudioAndRecoveryTests : IDisposable
    {
        private readonly string _tempDir;

        public LifecycleAudioAndRecoveryTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"spplus-lifecycle-tests-{Guid.NewGuid():N}");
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

        [Fact]
        public async Task LifecycleCoordinator_MinimizeToTray_PreservesFirewallRules()
        {
            var fw = new MockFirewallService();
            await fw.BlockServersAsync("cs2", "Counter Strike 2", [
                new ServerModel { Name = "fra", Description = "Frankfurt", RelayModels = [new RelayModel { IPv4 = "192.0.2.10" }] }
            ]);

            var settings = new JsonSetting(Path.Combine(_tempDir, "settings.json"))
            {
                close_behavior = "MinimizeToTray"
            };
            var coordinator = new AppLifecycleCoordinator(fw, settings, new Mock<ILoggerService>().Object);

            ShutdownResult res = await coordinator.RequestCloseAsync(
                forceExit: false,
                _ => Task.FromResult(new ExitPromptOutcome(ExitPromptChoice.UnblockAndExit, false)));

            Assert.Equal(ShutdownDecision.MinimizeToTray, res.Decision);
            Assert.Single(await fw.GetOwnedRulesAsync());
        }

        [Fact]
        public async Task LifecycleCoordinator_ExitWithBlocks_RespectsPromptChoiceAndDoNotShowAgain()
        {
            var fw = new MockFirewallService();
            await fw.BlockServersAsync("deadlock", "Deadlock", [
                new ServerModel { Name = "ams", Description = "Amsterdam", RelayModels = [new RelayModel { IPv4 = "192.0.2.20" }] }
            ]);

            var settings = new JsonSetting(Path.Combine(_tempDir, "settings.json"))
            {
                close_behavior = "Exit",
                warn_before_exit_with_blocked_servers = true,
                unblock_on_exit = true
            };
            var coordinator = new AppLifecycleCoordinator(fw, settings, new Mock<ILoggerService>().Object);

            ShutdownResult res = await coordinator.RequestCloseAsync(
                forceExit: false,
                _ => Task.FromResult(new ExitPromptOutcome(ExitPromptChoice.KeepBlocksAndExit, DoNotShowAgain: true)));

            Assert.Equal(ShutdownDecision.ExitedWithRemainingRules, res.Decision);
            Assert.False(settings.warn_before_exit_with_blocked_servers);
            Assert.False(settings.unblock_on_exit);
            Assert.Single(await fw.GetOwnedRulesAsync());
        }

        [Fact]
        public async Task LifecycleCoordinator_CleanupFailure_ReportsFailureWithoutFalseSuccess()
        {
            var fwMock = new Mock<ISystemFirewallService>();
            fwMock.Setup(f => f.InspectOwnedRulesAsync(false, It.IsAny<CancellationToken>()))
                  .ReturnsAsync(new FirewallInspectionResult
                  {
                      Succeeded = true,
                      IsFirewallAvailable = true,
                      Rules = [new FirewallOwnershipRule { RuleName = "ServerPickerPlus_cs2_fra_1234", Origin = FirewallRuleOrigin.ServerPickerPlus, IsEnabled = true }]
                  });
            fwMock.Setup(f => f.RemoveAllOwnedRulesAsync(false, It.IsAny<CancellationToken>()))
                  .ReturnsAsync(new FirewallCleanupResult
                  {
                      Succeeded = false,
                      FailedCount = 1,
                      Errors = [new FirewallItemError("ServerPickerPlus_cs2_fra_1234", "Access denied")]
                  });

            var settings = new JsonSetting(Path.Combine(_tempDir, "settings.json"))
            {
                warn_before_exit_with_blocked_servers = false,
                unblock_on_exit = true
            };
            var coordinator = new AppLifecycleCoordinator(fwMock.Object, settings, new Mock<ILoggerService>().Object);

            ShutdownResult res = await coordinator.RequestCloseAsync(
                forceExit: false,
                _ => Task.FromResult(new ExitPromptOutcome(ExitPromptChoice.Cancel, false)));

            Assert.Equal(ShutdownDecision.CleanupFailed, res.Decision);
            Assert.Contains("Access denied", res.Message);
        }

        [Fact]
        public async Task ApplicationResetService_PreservesPresetsByDefaultAndIsIdempotent()
        {
            var fw = new MockFirewallService();
            await fw.BlockServersAsync("marathon", "Marathon", [
                new ServerModel { Name = "lhr", Description = "London", RelayModels = [new RelayModel { IPv4 = "192.0.2.30" }] }
            ]);

            string settingsPath = Path.Combine(_tempDir, "settings.json");
            var settings = new JsonSetting(settingsPath);
            settings.server_revisions["3065800"] = "123";
            settings.server_presets.Add(new PresetModel { Name = "KeepMe", GameMode = "Marathon", BlockedServerKeys = ["lhr"] });
            await settings.SaveSettingsAsync();

            var resetSvc = new ApplicationResetService(
                fw,
                settings,
                new Mock<ILoggerService>().Object,
                Path.Combine(_tempDir, "ServerDefinitions.json"),
                AppPaths.GetLogsDirectory(),
                AppPaths.GetBackupsDirectory());

            ResetImpactPreview preview = await resetSvc.PreviewResetImpactAsync();
            Assert.Equal(1, preview.OwnedFirewallRuleCount);
            Assert.Equal(1, preview.CustomPresetCount);

            ApplicationResetResult first = await resetSvc.ExecuteResetAsync(new ApplicationResetOptions());
            Assert.True(first.Succeeded);
            Assert.True(first.RequiresGamePickerRedirect);
            Assert.Empty(await fw.GetOwnedRulesAsync());
            Assert.Single(settings.server_presets); // Preserved by default!
            Assert.Empty(settings.server_revisions);

            // Second run is idempotent -> AlreadyAbsent for firewall rules
            ApplicationResetResult second = await resetSvc.ExecuteResetAsync(new ApplicationResetOptions());
            Assert.True(second.Succeeded);
            Assert.Contains(second.Outcomes, o => o.CategoryName == "Application-Owned Firewall Rules" && o.Status == CleanupCategoryStatus.AlreadyAbsent);
        }

        [Fact]
        public void AudioFeedbackService_SynthesizesValidWavHeader_ForAllCues_AndScalesAmplitude()
        {
            foreach (TactileSoundKind kind in Enum.GetValues<TactileSoundKind>())
            {
                byte[] wav = AudioFeedbackService.SynthesizeWav(kind, 0.30);
                Assert.True(wav.Length > 44);
                Assert.True(AudioFeedbackService.TryParsePcmWav(wav, out short ch, out int rate, out short bits, out int offset, out int len));
                Assert.Equal((short)1, ch);
                Assert.Equal(44100, rate);
                Assert.Equal((short)16, bits);
                Assert.Equal(44, offset);
                Assert.True(len > 0);
            }

            static short MaxPeak(byte[] wav)
            {
                short peak = 0;
                for (int i = 44; i + 1 < wav.Length; i += 2)
                {
                    short sample = Math.Abs(BitConverter.ToInt16(wav, i));
                    if (sample > peak) peak = sample;
                }

                return peak;
            }

            short zeroPeak = MaxPeak(AudioFeedbackService.SynthesizeWav(TactileSoundKind.Confirm, 0.0));
            short quietPeak = MaxPeak(AudioFeedbackService.SynthesizeWav(TactileSoundKind.Confirm, 0.15));
            short defaultPeak = MaxPeak(AudioFeedbackService.SynthesizeWav(TactileSoundKind.Confirm, 0.30));
            short loudPeak = MaxPeak(AudioFeedbackService.SynthesizeWav(TactileSoundKind.Confirm, 0.90));
            short clampedPeak = MaxPeak(AudioFeedbackService.SynthesizeWav(TactileSoundKind.Confirm, 4.0));
            short maxScalePeak = MaxPeak(AudioFeedbackService.SynthesizeWav(TactileSoundKind.Confirm, 1.0));

            Assert.Equal(0, zeroPeak);
            Assert.True(quietPeak > 500);
            Assert.True(defaultPeak > quietPeak);
            Assert.True(loudPeak > defaultPeak);
            Assert.Equal(maxScalePeak, clampedPeak);
        }

        [Fact]
        public async Task AudioFeedbackService_BackendInvocation_RateLimit_Mute_FailureLogging_AndLifetime()
        {
            var settings = new JsonSetting(Path.Combine(_tempDir, "audio-settings.json"));
            Assert.True(settings.audio_feedback_enabled);
            Assert.Equal(0.30, settings.audio_volume, 3);

            var logger = new Mock<ILoggerService>();
            var backend = new Mock<IAudioPlaybackBackend>();
            string diag = string.Empty;
            backend.Setup(b => b.IsAvailable(out diag)).Returns(true);
            backend.Setup(b => b.PlayWavAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new AudioPlaybackResult(AudioPlaybackStatus.Played));

            var service = new AudioFeedbackService(settings, logger.Object, backend.Object);
            Assert.True(service.IsAudioAvailable);

            // Rapid burst of same sound is rate-limited
            service.Play(TactileSoundKind.ButtonClick);
            service.Play(TactileSoundKind.ButtonClick);
            service.Play(TactileSoundKind.ButtonClick);
            await Task.Delay(50);
            backend.Verify(b => b.PlayWavAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()), Times.Once);

            // Preview plays when enabled and volume > 0
            AudioPlaybackResult previewOk = await service.PlayPreviewAsync();
            Assert.True(previewOk.Succeeded);

            // Zero volume suppresses both Play and Preview cleanly
            settings.audio_volume = 0.0;
            AudioPlaybackResult zeroRes = await service.PlayPreviewAsync();
            Assert.Equal(AudioPlaybackStatus.ZeroVolume, zeroRes.Status);
            service.Play(TactileSoundKind.Confirm);
            await Task.Delay(30);
            backend.Verify(b => b.PlayWavAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

            // Disabled suppresses both Play and Preview cleanly
            settings.audio_volume = 0.30;
            settings.audio_feedback_enabled = false;
            AudioPlaybackResult mutedRes = await service.PlayPreviewAsync();
            Assert.Equal(AudioPlaybackStatus.MutedOrDisabled, mutedRes.Status);
            service.Play(TactileSoundKind.Confirm);
            await Task.Delay(30);
            backend.Verify(b => b.PlayWavAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

            // Backend unavailability / failure logs without flooding & reports honest status
            settings.audio_feedback_enabled = true;
            string unavailMsg = "No audio endpoint";
            backend.Setup(b => b.IsAvailable(out unavailMsg)).Returns(false);
            AudioPlaybackResult fail1 = await service.PlayPreviewAsync();
            AudioPlaybackResult fail2 = await service.PlayPreviewAsync();
            Assert.Equal(AudioPlaybackStatus.Unavailable, fail1.Status);
            Assert.Equal(AudioPlaybackStatus.Unavailable, fail2.Status);
            Assert.Equal(unavailMsg, service.LastDiagnosticMessage);
            logger.Verify(l => l.LogWarningAsync(It.Is<string>(m => m.Contains(unavailMsg))), Times.Once);

            // Stop and Dispose propagate to backend cleanly
            service.Stop();
            backend.Verify(b => b.Stop(), Times.Once);
            service.Dispose();
            backend.Verify(b => b.Dispose(), Times.Once);
        }

        [Fact]
        public async Task AudioPreferences_PersistAcrossReload_AndPreserveExplicitUserValues()
        {
            string settingsPath = Path.Combine(_tempDir, "audio-persist.json");
            var settings1 = new JsonSetting(settingsPath)
            {
                audio_feedback_enabled = false,
                audio_volume = 0.0
            };
            await settings1.SaveSettingsAsync();

            var settings2 = new JsonSetting(settingsPath);
            await settings2.LoadSettingsAsync();

            Assert.False(settings2.audio_feedback_enabled);
            Assert.Equal(0.0, settings2.audio_volume, 4);

            settings2.ResetToDefaults();
            Assert.True(settings2.audio_feedback_enabled);
            Assert.Equal(0.30, settings2.audio_volume, 3);
        }

        [Fact]
        public async Task MockDiagnosticsAndRepair_ProduceReportWithoutMutatingHost()
        {
            var fw = new MockFirewallService();
            var diag = new MockNetworkDiagnosticsService(fw);
            var repair = new MockNetworkRepairService(fw);

            NetworkDiagnosticsReport report = await diag.RunDiagnosticsAsync();
            string formatted = diag.FormatReportText(report);
            NetworkRepairActionResult dnsRes = await repair.FlushDnsCacheAsync();

            Assert.True(report.IsPreviewSimulated);
            Assert.Contains("ServerPicker+ Network Diagnostics Report", formatted);
            Assert.True(dnsRes.Succeeded);
        }
    }
}
