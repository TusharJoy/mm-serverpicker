using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.Processes;
using ServerPickerX.Services.SystemFirewalls;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Network
{
    public sealed record NetworkRepairActionResult(bool Succeeded, string Message);

    public interface INetworkRepairService
    {
        Task<NetworkRepairActionResult> FlushDnsCacheAsync(CancellationToken cancellationToken = default);
        Task<NetworkRepairActionResult> RepairManagedFirewallStateAsync(CancellationToken cancellationToken = default);
        Task<NetworkRepairActionResult> OpenNetworkAdapterSettingsAsync();
        Task<NetworkRepairActionResult> OpenOsNetworkTroubleshooterAsync();
        Task<NetworkRepairActionResult> OpenOsFullNetworkResetUiAsync();
    }

    public sealed class NetworkRepairService : INetworkRepairService
    {
        private readonly IProcessService _processService;
        private readonly ISystemFirewallService _firewallService;
        private readonly ILoggerService _logger;

        public NetworkRepairService(
            IProcessService processService,
            ISystemFirewallService firewallService,
            ILoggerService logger)
        {
            _processService = processService;
            _firewallService = firewallService;
            _logger = logger;
        }

        public async Task<NetworkRepairActionResult> FlushDnsCacheAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                string fileName;
                string[] args;

                if (OperatingSystem.IsWindows())
                {
                    fileName = "ipconfig.exe";
                    args = ["/flushdns"];
                }
                else if (OperatingSystem.IsLinux())
                {
                    fileName = "resolvectl";
                    args = ["flush-caches"];
                }
                else if (OperatingSystem.IsMacOS())
                {
                    fileName = "/usr/bin/dscacheutil";
                    args = ["-flushcache"];
                }
                else
                {
                    return new NetworkRepairActionResult(false, "DNS cache flush is only supported on Windows, Linux and macOS.");
                }

                using Process process = _processService.CreateProcess(fileName);
                foreach (string arg in args)
                {
                    process.StartInfo.ArgumentList.Add(arg);
                }

                process.Start();
                string stdOut = await process.StandardOutput.ReadToEndAsync(cancellationToken);
                string stdErr = await process.StandardError.ReadToEndAsync(cancellationToken);
                await process.WaitForExitAsync(cancellationToken);

                if (process.ExitCode == 0)
                {
                    await _logger.LogInfoAsync("DNS resolver cache flushed.");
                    return new NetworkRepairActionResult(true, "DNS resolver cache flushed successfully.");
                }

                string detail = string.IsNullOrWhiteSpace(stdErr) ? stdOut : stdErr;
                await _logger.LogWarningAsync($"DNS flush exited with {process.ExitCode}: {detail}");
                return new NetworkRepairActionResult(false, $"DNS flush returned exit code {process.ExitCode}: {detail}".Trim());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _logger.LogErrorAsync("Failed to flush DNS cache", ex.Message);
                return new NetworkRepairActionResult(false, $"Failed to flush DNS cache: {ex.Message}");
            }
        }

        public async Task<NetworkRepairActionResult> RepairManagedFirewallStateAsync(CancellationToken cancellationToken = default)
        {
            var result = await _firewallService.RemoveAllOwnedRulesAsync(includeLegacy: false, cancellationToken);
            return result.Succeeded
                ? new NetworkRepairActionResult(true, $"Verified cleanup complete. Removed {result.RemovedCount} ServerPicker+ rule(s).")
                : new NetworkRepairActionResult(false, $"Partial cleanup failure: {result.FailedCount} rule(s) could not be removed.");
        }

        public async Task<NetworkRepairActionResult> OpenNetworkAdapterSettingsAsync()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    await _processService.OpenUrl("ms-settings:network-status");
                    return new NetworkRepairActionResult(true, "Opened Windows Network & Internet settings.");
                }

                if (OperatingSystem.IsLinux())
                {
                    LaunchDetached("nm-connection-editor");
                    return new NetworkRepairActionResult(true, "Launched Linux Network Connections editor.");
                }

                if (OperatingSystem.IsMacOS())
                {
                    using var open = new Process();
                    open.StartInfo.FileName = "/usr/bin/open";
                    open.StartInfo.ArgumentList.Add("x-apple.systempreferences:com.apple.Network-Settings.extension");
                    open.StartInfo.UseShellExecute = false;
                    open.Start();
                    return new NetworkRepairActionResult(true, "Opened macOS Network settings.");
                }

                return new NetworkRepairActionResult(false, "Unsupported platform.");
            }
            catch (Exception ex)
            {
                return new NetworkRepairActionResult(false, $"Unable to open network settings: {ex.Message}");
            }
        }

        public async Task<NetworkRepairActionResult> OpenOsNetworkTroubleshooterAsync()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    await _processService.OpenUrl("ms-settings:network-troubleshoot");
                    return new NetworkRepairActionResult(true, "Opened Windows Network Troubleshooter.");
                }

                return new NetworkRepairActionResult(false, "Built-in OS troubleshooter launcher is Windows-specific.");
            }
            catch (Exception ex)
            {
                return new NetworkRepairActionResult(false, $"Unable to open troubleshooter: {ex.Message}");
            }
        }

        public async Task<NetworkRepairActionResult> OpenOsFullNetworkResetUiAsync()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    await _processService.OpenUrl("ms-settings:network-reset");
                    return new NetworkRepairActionResult(true, "Opened official Windows Network Reset settings page.");
                }

                return new NetworkRepairActionResult(false, "Windows Network Reset UI is only available on Windows 10/11.");
            }
            catch (Exception ex)
            {
                return new NetworkRepairActionResult(false, $"Unable to open Windows Network Reset settings: {ex.Message}");
            }
        }

        private static void LaunchDetached(string executable)
        {
            using var process = new Process();
            process.StartInfo.FileName = executable;
            process.StartInfo.UseShellExecute = true;
            process.Start();
        }
    }

    public sealed class MockNetworkRepairService : INetworkRepairService
    {
        private readonly ISystemFirewallService _firewallService;

        public MockNetworkRepairService(ISystemFirewallService firewallService)
        {
            _firewallService = firewallService;
        }

        public Task<NetworkRepairActionResult> FlushDnsCacheAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new NetworkRepairActionResult(true, "Simulated: DNS resolver cache flushed (no host changes)."));

        public async Task<NetworkRepairActionResult> RepairManagedFirewallStateAsync(CancellationToken cancellationToken = default)
        {
            var res = await _firewallService.RemoveAllOwnedRulesAsync(false, cancellationToken);
            return new NetworkRepairActionResult(res.Succeeded, $"Simulated: Removed {res.RemovedCount} owned rule(s).");
        }

        public Task<NetworkRepairActionResult> OpenNetworkAdapterSettingsAsync()
            => Task.FromResult(new NetworkRepairActionResult(true, "Simulated: Would open OS Network Adapter settings."));

        public Task<NetworkRepairActionResult> OpenOsNetworkTroubleshooterAsync()
            => Task.FromResult(new NetworkRepairActionResult(true, "Simulated: Would open Windows Network Troubleshooter."));

        public Task<NetworkRepairActionResult> OpenOsFullNetworkResetUiAsync()
            => Task.FromResult(new NetworkRepairActionResult(true, "Simulated: Would open official Windows Network Reset settings."));
    }
}
