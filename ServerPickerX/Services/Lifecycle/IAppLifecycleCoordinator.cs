using ServerPickerX.Models;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.SystemFirewalls;
using ServerPickerX.Settings;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Lifecycle
{
    public enum ExitPromptChoice
    {
        UnblockAndExit,
        KeepBlocksAndExit,
        Cancel
    }

    public sealed record ExitPromptOutcome(ExitPromptChoice Choice, bool DoNotShowAgain);

    public enum ShutdownDecision
    {
        MinimizeToTray,
        Cancelled,
        ExitedCleanly,
        ExitedWithRemainingRules,
        CleanupFailed
    }

    public sealed record ShutdownResult(
        ShutdownDecision Decision,
        string Message = "",
        int RemainingRuleCount = 0);

    public interface IAppLifecycleCoordinator
    {
        bool IsElevated();
        bool TryAcquireSingleInstance();
        void SignalPrimaryInstanceToActivate();
        void StartActivationListener(Action onActivateRequested);
        Task<IReadOnlyList<FirewallOwnershipRule>> InspectStartupActiveRulesAsync(CancellationToken cancellationToken = default);
        Task<ShutdownResult> RequestCloseAsync(
            bool forceExit,
            Func<int, Task<ExitPromptOutcome>> promptExitWithBlocksAsync,
            CancellationToken cancellationToken = default);
        void ReleaseSingleInstance();
    }

    public sealed class AppLifecycleCoordinator : IAppLifecycleCoordinator, IDisposable
    {
        private const string MutexName = @"Local\ServerPickerPlus_SingleInstance_Mutex";
        private const string PipeName = "ServerPickerPlus_SingleInstance_Activate";

        private readonly ISystemFirewallService _firewallService;
        private readonly JsonSetting _jsonSetting;
        private readonly ILoggerService _logger;
        private readonly SemaphoreSlim _exitGate = new(1, 1);

        private Mutex? _instanceMutex;
        private bool _ownsMutex;
        private CancellationTokenSource? _pipeCts;
        private bool _isExiting;

        public AppLifecycleCoordinator(
            ISystemFirewallService firewallService,
            JsonSetting jsonSetting,
            ILoggerService logger)
        {
            _firewallService = firewallService;
            _jsonSetting = jsonSetting;
            _logger = logger;
        }

        public bool IsElevated()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }

                return Environment.IsPrivilegedProcess;
            }
            catch
            {
                return false;
            }
        }

        public bool TryAcquireSingleInstance()
        {
            try
            {
                _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
                _ownsMutex = createdNew;
                return createdNew;
            }
            catch
            {
                // If named mutex fails on restricted environment, allow running rather than crashing
                return true;
            }
        }

        public void SignalPrimaryInstanceToActivate()
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                client.Connect(800);
                using var writer = new StreamWriter(client);
                writer.WriteLine("ACTIVATE");
                writer.Flush();
            }
            catch
            {
            }
        }

        public void StartActivationListener(Action onActivateRequested)
        {
            _pipeCts?.Cancel();
            _pipeCts = new CancellationTokenSource();
            CancellationToken token = _pipeCts.Token;

            _ = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        await using var server = new NamedPipeServerStream(
                            PipeName,
                            PipeDirection.In,
                            1,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous);

                        await server.WaitForConnectionAsync(token);
                        using var reader = new StreamReader(server);
                        string? line = await reader.ReadLineAsync(token);
                        if (string.Equals(line, "ACTIVATE", StringComparison.OrdinalIgnoreCase))
                        {
                            onActivateRequested();
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        await Task.Delay(200, token);
                    }
                }
            }, token);
        }

        public async Task<IReadOnlyList<FirewallOwnershipRule>> InspectStartupActiveRulesAsync(CancellationToken cancellationToken = default)
        {
            FirewallInspectionResult inspection = await _firewallService.InspectOwnedRulesAsync(includeLegacy: true, cancellationToken);
            if (!inspection.Succeeded)
            {
                await _logger.LogWarningAsync($"Startup firewall rule inspection failed: {inspection.ErrorMessage}");
                return [];
            }

            IReadOnlyList<FirewallOwnershipRule> active = inspection.Rules.Where(r => r.IsEnabled).ToList();
            if (active.Count > 0)
            {
                await _logger.LogInfoAsync($"Detected {active.Count} active application-managed or legacy firewall rule(s) on startup.");
            }

            return active;
        }

        public async Task<ShutdownResult> RequestCloseAsync(
            bool forceExit,
            Func<int, Task<ExitPromptOutcome>> promptExitWithBlocksAsync,
            CancellationToken cancellationToken = default)
        {
            if (!await _exitGate.WaitAsync(0, cancellationToken))
            {
                return new ShutdownResult(ShutdownDecision.Cancelled, "Shutdown already in progress.");
            }

            try
            {
                if (_isExiting)
                {
                    return new ShutdownResult(ShutdownDecision.Cancelled);
                }

                // Minimize to tray when user closes main window and close_behavior == MinimizeToTray
                if (!forceExit && string.Equals(_jsonSetting.close_behavior, "MinimizeToTray", StringComparison.OrdinalIgnoreCase))
                {
                    return new ShutdownResult(ShutdownDecision.MinimizeToTray);
                }

                FirewallInspectionResult inspection = await _firewallService.InspectOwnedRulesAsync(includeLegacy: false, cancellationToken);
                IReadOnlyList<FirewallOwnershipRule> activeRules = inspection.Succeeded
                    ? inspection.Rules.Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled).ToList()
                    : [];
                if (activeRules.Count == 0)
                {
                    _isExiting = true;
                    _jsonSetting.last_session_had_active_blocks = false;
                    await _jsonSetting.SaveSettingsAsync();
                    return new ShutdownResult(ShutdownDecision.ExitedCleanly);
                }

                bool shouldUnblock = _jsonSetting.unblock_on_exit;

                if (_jsonSetting.warn_before_exit_with_blocked_servers)
                {
                    ExitPromptOutcome promptOutcome = await promptExitWithBlocksAsync(activeRules.Count);

                    if (promptOutcome.Choice == ExitPromptChoice.Cancel)
                    {
                        return new ShutdownResult(ShutdownDecision.Cancelled);
                    }

                    shouldUnblock = promptOutcome.Choice == ExitPromptChoice.UnblockAndExit;

                    if (promptOutcome.DoNotShowAgain)
                    {
                        _jsonSetting.warn_before_exit_with_blocked_servers = false;
                        _jsonSetting.unblock_on_exit = shouldUnblock;
                        await _jsonSetting.SaveSettingsAsync();
                    }
                }

                if (!shouldUnblock)
                {
                    _isExiting = true;
                    _jsonSetting.last_session_had_active_blocks = true;
                    await _jsonSetting.SaveSettingsAsync();
                    return new ShutdownResult(
                        ShutdownDecision.ExitedWithRemainingRules,
                        $"Exited with {activeRules.Count} active server block rule(s) preserved.",
                        activeRules.Count);
                }

                FirewallCleanupResult cleanup = await _firewallService.RemoveAllOwnedRulesAsync(includeLegacy: false, cancellationToken);
                if (!cleanup.Succeeded)
                {
                    string err = string.Join("; ", cleanup.Errors.Select(e => e.Message));
                    await _logger.LogErrorAsync("Exit cleanup failed to remove all ServerPicker+ firewall rules", err);
                    return new ShutdownResult(
                        ShutdownDecision.CleanupFailed,
                        string.IsNullOrWhiteSpace(err) ? "Failed to unblock all application-managed servers." : err,
                        activeRules.Count);
                }

                _isExiting = true;
                _jsonSetting.last_session_had_active_blocks = false;
                await _jsonSetting.SaveSettingsAsync();
                return new ShutdownResult(
                    ShutdownDecision.ExitedCleanly,
                    $"Removed {cleanup.RemovedCount} application-managed rule(s) before exit.");
            }
            finally
            {
                _exitGate.Release();
            }
        }

        public void ReleaseSingleInstance()
        {
            _pipeCts?.Cancel();
            if (_ownsMutex && _instanceMutex != null)
            {
                try
                {
                    _instanceMutex.ReleaseMutex();
                }
                catch
                {
                }
            }

            _instanceMutex?.Dispose();
            _instanceMutex = null;
            _ownsMutex = false;
        }

        public void Dispose()
        {
            ReleaseSingleInstance();
            _pipeCts?.Dispose();
            _exitGate.Dispose();
        }
    }
}
