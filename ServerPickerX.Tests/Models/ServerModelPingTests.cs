using ServerPickerX.Models;
using ServerPickerX.Services.Network;
using System.Net;
using Xunit;

namespace ServerPickerX.Tests.Models
{
    public class ServerModelPingTests
    {
        private sealed class FakePingProbeService : IPingProbeService
        {
            private readonly Func<IPAddress, CancellationToken, Task<PingProbeResult>> _handler;

            public FakePingProbeService(Func<IPAddress, CancellationToken, Task<PingProbeResult>> handler)
            {
                _handler = handler;
            }

            public Task<PingProbeResult> SendPingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken = default)
                => _handler(address, cancellationToken);
        }

        [Fact]
        public async Task PingServerAsync_CancelledMidProbe_DoesNotOverwriteState()
        {
            var probeStarted = new TaskCompletionSource();
            var allowFirstToComplete = new TaskCompletionSource();

            var fakeProbe = new FakePingProbeService(async (addr, ct) =>
            {
                probeStarted.TrySetResult();
                await allowFirstToComplete.Task;
                return new PingProbeResult(true, 42);
            });

            var server = new ServerModel
            {
                Name = "fra",
                Description = "Frankfurt",
                RelayModels = [new RelayModel { IPv4 = "192.0.2.10" }]
            };

            Task firstPing = server.PingServerAsync(fakeProbe);
            await probeStarted.Task;

            // Cancel via empty-relay second ping (mimics BlockAllAsync test scenario)
            server.RelayModels.Clear();
            Task secondPing = server.PingServerAsync(fakeProbe);
            await secondPing;

            // Release the stalled first ping and ensure it cannot overwrite the newer empty-relay result
            allowFirstToComplete.TrySetResult();
            await firstPing;

            Assert.Equal(string.Empty, server.Ping);
            Assert.Equal(string.Empty, server.PacketLoss);
            Assert.Equal("❌", server.Status);
            Assert.Equal(ServerReachability.Unreachable, server.Reachability);
        }

        [Fact]
        public async Task PingServerAsync_OverlappingRefreshes_LatestGenerationWins()
        {
            var firstStarted = new TaskCompletionSource();
            var releaseFirst = new TaskCompletionSource();
            int callIndex = 0;

            var fakeProbe = new FakePingProbeService(async (addr, ct) =>
            {
                int current = Interlocked.Increment(ref callIndex);
                if (current == 1)
                {
                    firstStarted.TrySetResult();
                    await releaseFirst.Task;
                    return new PingProbeResult(true, 150);
                }

                return new PingProbeResult(true, 18);
            });

            var server = new ServerModel
            {
                Name = "ams",
                Description = "Amsterdam",
                RelayModels = [new RelayModel { IPv4 = "198.51.100.1" }]
            };

            Task stalePing = server.PingServerAsync(fakeProbe);
            await firstStarted.Task;

            Task freshPing = server.PingServerAsync(fakeProbe);
            await freshPing;

            releaseFirst.TrySetResult();
            await stalePing;

            Assert.Equal("18ms", server.Ping);
            Assert.Equal("0%", server.PacketLoss);
            Assert.Equal("✅", server.Status);
            Assert.Equal(ServerReachability.Reachable, server.Reachability);
        }

        [Fact]
        public async Task PingServerAsync_ExternalCancellation_DoesNotCorruptCompletedState()
        {
            var server = new ServerModel
            {
                Name = "lhr",
                Description = "London",
                Ping = "25ms",
                PacketLoss = "0%",
                Status = "✅",
                Reachability = ServerReachability.Reachable,
                RelayModels = [new RelayModel { IPv4 = "203.0.113.5" }]
            };

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var fakeProbe = new FakePingProbeService((_, _) => Task.FromResult(new PingProbeResult(false, -1)));
            await server.PingServerAsync(fakeProbe, cts.Token);

            Assert.Equal("25ms", server.Ping);
            Assert.Equal("0%", server.PacketLoss);
            Assert.Equal("✅", server.Status);
            Assert.Equal(ServerReachability.Reachable, server.Reachability);
        }
    }
}
