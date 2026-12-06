using ServerPickerX.Constants;
using ServerPickerX.Models;
using ServerPickerX.Services.SystemFirewalls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Network
{
    public enum DiagnosticSeverity
    {
        Healthy,
        Warning,
        Error,
        Info
    }

    public sealed record DiagnosticCheckItem
    {
        public string Name { get; init; } = string.Empty;
        public DiagnosticSeverity Severity { get; init; }
        public string StatusText { get; init; } = string.Empty;
        public string Detail { get; init; } = string.Empty;
    }

    public sealed record NetworkDiagnosticsReport
    {
        public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
        public string Platform { get; init; } = Environment.OSVersion.ToString();
        public bool IsPreviewSimulated { get; init; }
        public IReadOnlyList<DiagnosticCheckItem> Checks { get; init; } = [];
        public IReadOnlyList<FirewallOwnershipRule> OwnedRules { get; init; } = [];
        public IReadOnlyList<string> DetectedConflicts { get; init; } = [];
    }

    public interface INetworkDiagnosticsService
    {
        Task<NetworkDiagnosticsReport> RunDiagnosticsAsync(CancellationToken cancellationToken = default);
        string FormatReportText(NetworkDiagnosticsReport report);
    }

    public sealed class NetworkDiagnosticsService : INetworkDiagnosticsService
    {
        private readonly HttpClient _httpClient;
        private readonly IPingProbeService _pingProbeService;
        private readonly ISystemFirewallService _firewallService;

        public NetworkDiagnosticsService(
            HttpClient httpClient,
            IPingProbeService pingProbeService,
            ISystemFirewallService firewallService)
        {
            _httpClient = httpClient;
            _pingProbeService = pingProbeService;
            _firewallService = firewallService;
        }

        public async Task<NetworkDiagnosticsReport> RunDiagnosticsAsync(CancellationToken cancellationToken = default)
        {
            var checks = new List<DiagnosticCheckItem>();
            var conflicts = new List<string>();

            // 1. Internet connectivity
            bool hasNetworkInterface = NetworkInterface.GetIsNetworkAvailable();
            checks.Add(new DiagnosticCheckItem
            {
                Name = "Network Adapter Status",
                Severity = hasNetworkInterface ? DiagnosticSeverity.Healthy : DiagnosticSeverity.Error,
                StatusText = hasNetworkInterface ? "Connected" : "No Active Network",
                Detail = hasNetworkInterface
                    ? "At least one operational network interface is up."
                    : "No operational non-loopback network adapter was detected."
            });

            // 2. DNS resolution
            try
            {
                IPAddress[] addresses = await Dns.GetHostAddressesAsync("api.steampowered.com", cancellationToken);
                checks.Add(new DiagnosticCheckItem
                {
                    Name = "DNS Resolution",
                    Severity = addresses.Length > 0 ? DiagnosticSeverity.Healthy : DiagnosticSeverity.Warning,
                    StatusText = addresses.Length > 0 ? "Resolved" : "Empty Response",
                    Detail = addresses.Length > 0
                        ? $"Resolved api.steampowered.com ({addresses.Length} record(s))."
                        : "DNS returned no IP records for api.steampowered.com."
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                checks.Add(new DiagnosticCheckItem
                {
                    Name = "DNS Resolution",
                    Severity = DiagnosticSeverity.Error,
                    StatusText = "Failed",
                    Detail = ex.Message
                });
            }

            // 3. Default gateway reachability
            IPAddress? gatewayIp = FindPrimaryGateway();
            if (gatewayIp != null)
            {
                try
                {
                    PingProbeResult gwPing = await _pingProbeService.SendPingAsync(gatewayIp, TimeSpan.FromMilliseconds(1200), cancellationToken);
                    checks.Add(new DiagnosticCheckItem
                    {
                        Name = "Default Gateway",
                        Severity = gwPing.Success ? DiagnosticSeverity.Healthy : DiagnosticSeverity.Warning,
                        StatusText = gwPing.Success ? $"Reachable ({gwPing.RoundtripTimeMs}ms)" : "No ICMP Reply",
                        Detail = gwPing.Success
                            ? "Default gateway responded to ICMP echo."
                            : "Gateway did not reply to ICMP echo (some routers disable ICMP)."
                    });
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    checks.Add(new DiagnosticCheckItem
                    {
                        Name = "Default Gateway",
                        Severity = DiagnosticSeverity.Warning,
                        StatusText = "Probe Failed",
                        Detail = ex.Message
                    });
                }
            }
            else
            {
                checks.Add(new DiagnosticCheckItem
                {
                    Name = "Default Gateway",
                    Severity = DiagnosticSeverity.Warning,
                    StatusText = "Not Detected",
                    Detail = "No IPv4 default gateway found on active adapters."
                });
            }

            // 4. Steam SDR API connectivity
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730");
                req.Headers.UserAgent.ParseAdd(AppMetadata.UserAgent);
                using HttpResponseMessage resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                checks.Add(new DiagnosticCheckItem
                {
                    Name = "Steam SDR API",
                    Severity = resp.IsSuccessStatusCode ? DiagnosticSeverity.Healthy : DiagnosticSeverity.Warning,
                    StatusText = resp.IsSuccessStatusCode ? "Reachable" : $"HTTP {(int)resp.StatusCode}",
                    Detail = resp.IsSuccessStatusCode
                        ? "Steam Datagram Relay configuration endpoint responded normally."
                        : $"Steam API returned status {(int)resp.StatusCode}."
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                checks.Add(new DiagnosticCheckItem
                {
                    Name = "Steam SDR API",
                    Severity = DiagnosticSeverity.Error,
                    StatusText = "Unreachable",
                    Detail = ex.Message
                });
            }

            // 5. Firewall availability & owned rules
            FirewallInspectionResult fwInspection = await _firewallService.InspectOwnedRulesAsync(includeLegacy: true, cancellationToken);
            bool fwAvailable = fwInspection.IsFirewallAvailable && fwInspection.Succeeded;
            IReadOnlyList<FirewallOwnershipRule> ownedRules = fwInspection.Rules;
            int spPlusCount = ownedRules.Count(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled);
            int legacyCount = ownedRules.Count(r => r.Origin == FirewallRuleOrigin.LegacyServerPickerX && r.IsEnabled);

            checks.Add(new DiagnosticCheckItem
            {
                Name = "System Firewall Service",
                Severity = fwAvailable ? DiagnosticSeverity.Healthy : DiagnosticSeverity.Warning,
                StatusText = fwAvailable ? "Available" : "Restricted / Unavailable",
                Detail = fwAvailable
                    ? $"Firewall interface accessible. {spPlusCount} active ServerPicker+-owned rule(s) · {legacyCount} legacy Server Picker X rule(s) detected."
                    : (string.IsNullOrWhiteSpace(fwInspection.ErrorMessage)
                        ? "Firewall interface could not be opened (elevation may be required on Windows/Linux)."
                        : $"Firewall inspection failed: {fwInspection.ErrorMessage}")
            });

            // 6. Read-only VPN / Virtual Adapter / Legacy Conflict Checks
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                string desc = $"{ni.Name} {ni.Description}".ToLowerInvariant();
                if (desc.Contains("wireguard") || desc.Contains("openvpn") || desc.Contains("tailscale") ||
                    desc.Contains("nord") || desc.Contains("proton") || desc.Contains("mullvad") ||
                    desc.Contains("wintun") || desc.Contains("tap-windows") || desc.Contains("vpn"))
                {
                    conflicts.Add($"Active VPN / Tunnel interface detected: '{ni.Name}' ({ni.Description}). VPN routing may bypass or alter Steam relay selection.");
                }
            }

            if (legacyCount > 0)
            {
                conflicts.Add($"{legacyCount} legacy Server Picker X rule(s) detected. Review or clean them up under Recovery to avoid stale blocks.");
            }

            return new NetworkDiagnosticsReport
            {
                GeneratedAtUtc = DateTime.UtcNow,
                Platform = Environment.OSVersion.ToString(),
                IsPreviewSimulated = false,
                Checks = checks,
                OwnedRules = ownedRules,
                DetectedConflicts = conflicts
            };
        }

        public string FormatReportText(NetworkDiagnosticsReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== {AppMetadata.AppName} Network Diagnostics Report ===");
            sb.AppendLine($"Generated (UTC): {report.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss}Z");
            sb.AppendLine($"Platform: {report.Platform}");
            sb.AppendLine($"Mode: {(report.IsPreviewSimulated ? "Preview (Simulated)" : "Live Read-Only Diagnostics")}");
            sb.AppendLine();
            sb.AppendLine("--- Connectivity & Firewall Checks ---");
            foreach (DiagnosticCheckItem item in report.Checks)
            {
                sb.AppendLine($"[{item.Severity}] {item.Name}: {item.StatusText} — {item.Detail}");
            }

            sb.AppendLine();
            sb.AppendLine($"--- Application-Owned Firewall Rules ({report.OwnedRules.Count}) ---");
            foreach (FirewallOwnershipRule rule in report.OwnedRules)
            {
                sb.AppendLine($"- {rule.RuleName} | Origin={rule.Origin} | Game={rule.GameId} | Server={rule.ServerKey} | IPs={rule.RemoteAddresses.Count}");
            }

            sb.AppendLine();
            sb.AppendLine("--- Potential Third-Party / Policy Conflicts ---");
            if (report.DetectedConflicts.Count == 0)
            {
                sb.AppendLine("None detected.");
            }
            else
            {
                foreach (string conflict in report.DetectedConflicts)
                {
                    sb.AppendLine($"- {conflict}");
                }
            }

            return sb.ToString();
        }

        private static IPAddress? FindPrimaryGateway()
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                IPInterfaceProperties props = ni.GetIPProperties();
                foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                {
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.Any.Equals(gw.Address))
                    {
                        return gw.Address;
                    }
                }
            }

            return null;
        }
    }

    public sealed class MockNetworkDiagnosticsService : INetworkDiagnosticsService
    {
        private readonly ISystemFirewallService _firewallService;

        public MockNetworkDiagnosticsService(ISystemFirewallService firewallService)
        {
            _firewallService = firewallService;
        }

        public async Task<NetworkDiagnosticsReport> RunDiagnosticsAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<FirewallOwnershipRule> owned = await _firewallService.GetOwnedRulesAsync(true, cancellationToken);
            int appOwnedCount = owned.Count(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus);
            int legacyCount = owned.Count(r => r.Origin == FirewallRuleOrigin.LegacyServerPickerX);
            return new NetworkDiagnosticsReport
            {
                GeneratedAtUtc = DateTime.UtcNow,
                Platform = $"{Environment.OSVersion} (Simulated Preview)",
                IsPreviewSimulated = true,
                Checks =
                [
                    new DiagnosticCheckItem { Name = "Network Adapter Status", Severity = DiagnosticSeverity.Healthy, StatusText = "Connected", Detail = "Simulated Ethernet adapter active." },
                    new DiagnosticCheckItem { Name = "DNS Resolution", Severity = DiagnosticSeverity.Healthy, StatusText = "Resolved", Detail = "Simulated DNS resolution for api.steampowered.com succeeded." },
                    new DiagnosticCheckItem { Name = "Default Gateway", Severity = DiagnosticSeverity.Healthy, StatusText = "Reachable (2ms)", Detail = "Simulated local gateway responded." },
                    new DiagnosticCheckItem { Name = "Steam SDR API", Severity = DiagnosticSeverity.Healthy, StatusText = "Reachable", Detail = "Simulated Steam SDR configuration endpoint available." },
                    new DiagnosticCheckItem
                    {
                        Name = "System Firewall Service",
                        Severity = DiagnosticSeverity.Healthy,
                        StatusText = "Simulated",
                        Detail = $"{appOwnedCount} ServerPicker+-owned rule(s) active · {legacyCount} legacy Server Picker X rule(s) detected (simulated)."
                    }
                ],
                OwnedRules = owned,
                DetectedConflicts = legacyCount > 0
                    ? [$"{legacyCount} legacy Server Picker X rule(s) detected (simulated for review)."]
                    : []
            };
        }

        public string FormatReportText(NetworkDiagnosticsReport report)
            => new NetworkDiagnosticsService(new HttpClient(), PingProbeService.Shared, _firewallService).FormatReportText(report);
    }
}
