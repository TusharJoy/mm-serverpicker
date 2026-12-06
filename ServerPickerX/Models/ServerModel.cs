using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using ServerPickerX.Services.Network;
using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Models
{
    public partial class ServerModel : ObservableObject
    {
        public string Flag { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PingDisplay))]
        private string? ping;

        [ObservableProperty]
        private string? status;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PacketLossDisplay))]
        private string? packetLoss;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ReachabilityText))]
        [NotifyPropertyChangedFor(nameof(PingDisplay))]
        [NotifyPropertyChangedFor(nameof(PacketLossDisplay))]
        private ServerReachability reachability = ServerReachability.Unknown;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsFirewallBlocked))]
        [NotifyPropertyChangedFor(nameof(FirewallStatusText))]
        private ServerFirewallState firewallState = ServerFirewallState.Unknown;

        [ObservableProperty]
        private bool isSelected;

        [ObservableProperty]
        private bool isPinned;

        [ObservableProperty]
        private bool isRecommendedLowPing;

        [ObservableProperty]
        private long? lastRttMs;

        [ObservableProperty]
        private DateTime? lastPingTimestampUtc;

        [ObservableProperty]
        private double? lastLossPercent;

        [ObservableProperty]
        private IReadOnlyList<long> pingHistory = [];

        public string PingDisplay =>
            !string.IsNullOrWhiteSpace(Ping)
                ? Ping
                : (Reachability == ServerReachability.Probing ? "Probing..." : "—");

        public string PacketLossDisplay =>
            !string.IsNullOrWhiteSpace(PacketLoss)
                ? PacketLoss
                : (Reachability == ServerReachability.Probing ? "Probing" : "—");

        [ObservableProperty]
        private bool hasOverlappingRelays;

        [ObservableProperty]
        private string overlappingGamesSummary = string.Empty;

        public bool IsFirewallBlocked => FirewallState is ServerFirewallState.Blocked or ServerFirewallState.Partial;

        public string FirewallStatusText => FirewallState switch
        {
            ServerFirewallState.Blocked => "Blocked",
            ServerFirewallState.Unblocked => "Unblocked",
            ServerFirewallState.Partial => "Partial Block",
            ServerFirewallState.OperationInProgress => "Updating...",
            _ => "Unknown"
        };

        public string FirewallStatusTooltip => FirewallState switch
        {
            ServerFirewallState.Blocked => "ServerPicker+ has an active outbound/inbound block rule for this server.",
            ServerFirewallState.Unblocked => "No ServerPicker+-managed block is active. Other OS, router, or VPN policies may still affect connectivity.",
            ServerFirewallState.Partial => "One or more relay IPs for this server are blocked via another game's active ServerPicker+ rule.",
            ServerFirewallState.OperationInProgress => "Firewall rule update in progress...",
            _ => "Firewall rule state has not been verified yet."
        };

        public string ReachabilityText => Reachability switch
        {
            ServerReachability.Reachable => "Reachable",
            ServerReachability.Unreachable => "Unreachable",
            ServerReachability.Probing => "Probing...",
            _ => "Not Tested"
        };

        public List<RelayModel> RelayModels { get; set; } = [];

        private readonly Queue<long> _rttHistoryBuffer = new();
        private CancellationTokenSource? _cancelTokenSource;
        private long _pingGeneration;

        public void PingServer()
        {
            _ = PingServerAsync();
        }

        public async Task PingServerAsync(
            IPingProbeService? probeService = null,
            CancellationToken externalToken = default)
        {
            IPingProbeService activeProbe = probeService ?? PingProbeService.Shared;
            long generation = Interlocked.Increment(ref _pingGeneration);

            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            CancellationTokenSource? previousCts = Interlocked.Exchange(ref _cancelTokenSource, linkedCts);
            if (previousCts != null)
            {
                try
                {
                    previousCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    previousCts.Dispose();
                }
            }

            CancellationToken cancelToken = linkedCts.Token;

            if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
            {
                return;
            }

            List<RelayModel> relaysSnapshot = [.. RelayModels];

            ApplyState(generation, cancelToken, () =>
            {
                Ping = "Pinging server";
                Reachability = ServerReachability.Probing;
            });

            RelayModel? bestRelay = null;
            long bestRtt = long.MaxValue;

            // Phase 1: Find the best relay (lowest RTT)
            foreach (RelayModel relay in relaysSnapshot)
            {
                if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
                {
                    return;
                }

                if (!IPAddress.TryParse(relay.IPv4, out IPAddress? ipAddress))
                {
                    continue;
                }

                try
                {
                    PingProbeResult res = await activeProbe.SendPingAsync(
                        ipAddress,
                        TimeSpan.FromMilliseconds(800),
                        cancelToken);

                    if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
                    {
                        return;
                    }

                    if (res.Success && res.RoundtripTimeMs >= 0 && res.RoundtripTimeMs < bestRtt)
                    {
                        bestRtt = res.RoundtripTimeMs;
                        bestRelay = relay;
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
            {
                return;
            }

            if (bestRelay != null && IPAddress.TryParse(bestRelay.IPv4, out IPAddress? bestIp))
            {
                ApplyState(generation, cancelToken, () => PacketLoss = "Probing");

                // Phase 2: Probe the best relay 4 times
                int successCount = 0;
                long finalBestRtt = long.MaxValue;
                const int probeCount = 4;

                for (int i = 0; i < probeCount; i++)
                {
                    if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
                    {
                        return;
                    }

                    try
                    {
                        PingProbeResult res = await activeProbe.SendPingAsync(
                            bestIp,
                            TimeSpan.FromMilliseconds(2000),
                            cancelToken);

                        if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
                        {
                            return;
                        }

                        if (res.Success && res.RoundtripTimeMs >= 0)
                        {
                            successCount++;
                            finalBestRtt = Math.Min(finalBestRtt, res.RoundtripTimeMs);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }

                if (cancelToken.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
                {
                    return;
                }

                double lossPercent = (1 - ((double)successCount / probeCount)) * 100;
                ApplyState(generation, cancelToken, () =>
                {
                    if (successCount > 0)
                    {
                        LastRttMs = finalBestRtt;
                        _rttHistoryBuffer.Enqueue(finalBestRtt);
                        while (_rttHistoryBuffer.Count > 8)
                        {
                            _rttHistoryBuffer.Dequeue();
                        }

                        PingHistory = _rttHistoryBuffer.ToArray();
                    }
                    else
                    {
                        LastRttMs = null;
                    }

                    LastPingTimestampUtc = DateTime.UtcNow;
                    LastLossPercent = lossPercent;
                    Ping = successCount > 0 ? finalBestRtt + "ms" : string.Empty;
                    Status = successCount > 0 ? "✅" : "❌";
                    Reachability = successCount > 0 ? ServerReachability.Reachable : ServerReachability.Unreachable;
                    PacketLoss = $"{lossPercent:F0}%";
                });
            }
            else
            {
                ApplyState(generation, cancelToken, () =>
                {
                    LastRttMs = null;
                    LastPingTimestampUtc = DateTime.UtcNow;
                    LastLossPercent = 100.0;
                    Ping = string.Empty;
                    PacketLoss = string.Empty;
                    Status = "❌";
                    Reachability = ServerReachability.Unreachable;
                });
            }
        }

        public void CancelPendingPing()
        {
            Interlocked.Increment(ref _pingGeneration);
            CancellationTokenSource? cts = Interlocked.Exchange(ref _cancelTokenSource, null);
            if (cts == null)
            {
                return;
            }

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                cts.Dispose();
            }
        }

        private void ApplyState(long generation, CancellationToken token, Action update)
        {
            if (token.IsCancellationRequested || generation != Volatile.Read(ref _pingGeneration))
            {
                return;
            }

            if (Application.Current != null && !Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!token.IsCancellationRequested && generation == Volatile.Read(ref _pingGeneration))
                    {
                        update();
                    }
                });
                return;
            }

            update();
        }
    }
}
