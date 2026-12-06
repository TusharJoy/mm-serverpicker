using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Network
{
    public readonly record struct PingProbeResult(bool Success, long RoundtripTimeMs);

    public interface IPingProbeService
    {
        Task<PingProbeResult> SendPingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken = default);
    }

    public sealed class PingProbeService : IPingProbeService
    {
        public static PingProbeService Shared { get; } = new();

        public async Task<PingProbeResult> SendPingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            using var ping = new Ping();
            try
            {
                PingReply reply = await ping.SendPingAsync(address, timeout, options: new PingOptions(), cancellationToken: cancellationToken);
                return new PingProbeResult(
                    reply.Status == IPStatus.Success && reply.RoundtripTime >= 0,
                    reply.RoundtripTime);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (PingException)
            {
                return new PingProbeResult(false, -1);
            }
        }
    }
}
