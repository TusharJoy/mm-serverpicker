using ServerPickerX.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Servers
{
    /// <summary>
    /// Deterministic, offline server data service for tests and non-elevated preview rendering.
    /// Provides distinct regional pools, latencies, and reachability scenarios per game.
    /// </summary>
    public sealed class MockServerDataService : IServerDataService
    {
        private readonly ServerDefinition _definition;
        private readonly ServerData _serverData;

        public bool ShouldFailLoad { get; set; }

        public MockServerDataService(ServerDefinition definition)
        {
            _definition = definition;
            _serverData = BuildSampleData(definition);
        }

        public Task<bool> LoadServersAsync()
            => Task.FromResult(!ShouldFailLoad);

        public string GetFetchedRevision() => _serverData.Revision;

        public ServerData GetServerData() => _serverData;

        public List<string> GetClusterKeywords() => _definition.ClusterKeywords ?? [];

        private static ServerData BuildSampleData(ServerDefinition def)
        {
            List<ServerModel> unclustered = def.Id switch
            {
                "cs2_perfect_world" =>
                [
                    CreateServer("pekm", "Alibaba Cloud Beijing - Mobile (China)", "118.178.1.10", [22, 24, 21, 23], 0),
                    CreateServer("pvgt", "Alibaba Cloud Shanghai - Telecom (China)", "47.100.2.15", [18, 19, 18, 20], 0),
                    CreateServer("ctut", "Alibaba Cloud Chengdu - Telecom (China)", "47.108.3.20", [36, 38, 37, 39], 0),
                    CreateServer("tsnm", "Tianjin (China)", "111.30.4.25", [29, 31, 28, 30], 2)
                ],
                "deadlock" =>
                [
                    CreateServer("fra", "Frankfurt (Germany)", "155.133.226.68", [16, 17, 15, 16], 0),
                    CreateServer("ams", "Amsterdam (Netherlands)", "155.133.248.34", [21, 20, 22, 21], 0),
                    CreateServer("ord", "Chicago (Illinois)", "162.254.193.72", [94, 96, 95, 93], 0),
                    CreateServer("iad", "Sterling (Virginia)", "162.254.192.72", [84, 86, 83, 85], 0),
                    CreateServer("lax", "Los Angeles (California)", "162.254.195.72", [148, 146, 149, 151], 0),
                    CreateServer("tyo", "Tokyo Koto City (Japan)", "45.121.186.20", [188, 191, 187, 190], 0),
                    CreateServer("gru", "Sao Paulo (Brazil)", "205.185.194.10", [214, 216, 212, 219], 4),
                    CreateServer("syd", "Sydney (Australia)", "103.10.125.10", [242, 244, 240, 248], 8)
                ],
                "marathon" =>
                [
                    CreateServer("lhr", "London (England)", "162.254.196.65", [24, 25, 24, 26], 0),
                    CreateServer("fra", "Frankfurt (Germany)", "155.133.226.68", [19, 20, 19, 21], 0),
                    CreateServer("par", "Paris (France)", "155.133.240.22", [23, 24, 22, 25], 0),
                    CreateServer("iad", "Sterling (Virginia)", "162.254.192.72", [88, 90, 89, 92], 0),
                    CreateServer("dfw", "Dallas (Texas)", "162.254.194.20", [114, 118, 115, 116], 0),
                    CreateServer("sea", "Seattle (Washington)", "192.69.96.20", [144, 145, 143, 146], 0),
                    CreateServer("hkg", "Hong Kong", "155.133.244.30", null, 100), // Unreachable ICMP sample (NOT blocked!)
                    CreateServer("sgp", "Singapore", "45.121.184.50", [168, 170, 169, 174], 4)
                ],
                "the_finals" =>
                [
                    CreateServer("sto", "Stockholm - Kista (Sweden)", "155.133.252.40", [32, 33, 31, 34], 0),
                    CreateServer("fra", "Frankfurt (Germany)", "155.133.226.68", [14, 15, 14, 15], 0),
                    CreateServer("waw", "Warsaw (Poland)", "155.133.243.20", [26, 28, 27, 26], 0),
                    CreateServer("iad", "Sterling (Virginia)", "162.254.192.72", [82, 84, 83, 85], 0),
                    CreateServer("atl", "Atlanta (Georgia)", "162.254.199.20", [96, 98, 95, 97], 0),
                    CreateServer("sea", "Seattle (Washington)", "192.69.96.20", [138, 141, 139, 140], 0),
                    CreateServer("tyo", "Tokyo Koto City (Japan)", "45.121.186.20", [184, 188, 185, 186], 0),
                    CreateServer("jnb", "Johannesburg (South Africa)", "155.133.238.12", null, 100) // Unreachable ICMP sample
                ],
                _ => // CS2
                [
                    CreateServer("fra", "Frankfurt (Germany)", "155.133.226.68", [16, 17, 16, 18], 0),
                    CreateServer("ams", "Amsterdam (Netherlands)", "155.133.248.34", [21, 22, 20, 22], 0),
                    CreateServer("lhr", "London (England)", "162.254.196.65", [27, 29, 28, 27], 0),
                    CreateServer("sto", "Stockholm - Kista (Sweden)", "155.133.252.40", [35, 36, 35, 37], 0),
                    CreateServer("vie", "Vienna (Austria)", "155.133.242.18", [31, 32, 30, 31], 0),
                    CreateServer("mad", "Madrid (Spain)", "155.133.246.30", [43, 44, 42, 45], 0),
                    CreateServer("iad", "Sterling (Virginia)", "162.254.192.72", [94, 96, 95, 94], 0),
                    CreateServer("ord", "Chicago (Illinois)", "162.254.193.72", [108, 112, 110, 109], 0),
                    CreateServer("lax", "Los Angeles (California)", "162.254.195.72", [156, 158, 157, 160], 0),
                    CreateServer("sgp", "Singapore", "45.121.184.50", [172, 174, 173, 175], 4),
                    CreateServer("tyo", "Tokyo Koto City (Japan)", "45.121.186.20", [190, 192, 191, 194], 0),
                    CreateServer("syd", "Sydney (Australia)", "103.10.125.10", [235, 238, 236, 240], 12)
                ]
            };

            List<ServerModel> clustered = [.. unclustered];

            return new ServerData
            {
                Revision = "1794268433",
                UnclusteredServers = unclustered,
                ClusteredServers = clustered
            };
        }

        private static ServerModel CreateServer(string code, string desc, string ip, long[]? rttHistory, int lossPct)
        {
            bool reachable = rttHistory is { Length: > 0 };
            long latestRtt = reachable ? rttHistory![^1] : 0;

            return new ServerModel
            {
                Name = code,
                Description = desc,
                Flag = $"/Assets/flags/{desc} ({code}).png",
                Ping = reachable ? $"{latestRtt}ms" : string.Empty,
                LastRttMs = reachable ? latestRtt : null,
                PingHistory = rttHistory ?? [],
                PacketLoss = reachable ? $"{lossPct}%" : "100%",
                Status = reachable ? "✅" : "❌",
                Reachability = reachable ? ServerReachability.Reachable : ServerReachability.Unreachable,
                FirewallState = ServerFirewallState.Unblocked,
                RelayModels = [new RelayModel { IPv4 = ip }]
            };
        }
    }
}
