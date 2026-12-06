using Moq;
using ServerPickerX.Models;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Services.Processes;
using ServerPickerX.Services.SystemFirewalls;
using System.Text.RegularExpressions;
using Xunit;

namespace ServerPickerX.Tests.Services.SystemFirewalls
{
    public class MacFirewallServiceTests
    {
        /// <summary>Tiny pf simulator: remembers the anchor ruleset and prints it back expanded, like `pfctl -sr`.</summary>
        private sealed class FakePf
        {
            public string AnchorRules { get; private set; } = string.Empty;
            public int PromptedCalls { get; private set; }
            public bool CanSudoSilently { get; set; }

            public Task<(int, string, string)> Run(string script, bool allowPrompt, CancellationToken _)
            {
                if (script.Contains("-sr", StringComparison.Ordinal))
                {
                    if (!CanSudoSilently) return Task.FromResult((1, string.Empty, "sudo: a password is required"));
                    var lines = new List<string>();
                    foreach (string rule in AnchorRules.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        System.Text.RegularExpressions.Match m = Regex.Match(rule, @"from (?<s>\{ [^}]+ \}|any) to (?<d>\{ [^}]+ \}|any) label ""(?<l>[^""]+)""");
                        string list = m.Groups["s"].Value == "any" ? m.Groups["d"].Value : m.Groups["s"].Value;
                        foreach (string ip in list.Trim('{', '}', ' ').Split(',', StringSplitOptions.TrimEntries))
                        {
                            lines.Add(m.Groups["s"].Value == "any"
                                ? $"block drop quick inet from any to {ip} label \"{m.Groups["l"].Value}\""
                                : $"block drop quick inet from {ip} to any label \"{m.Groups["l"].Value}\"");
                        }
                    }
                    return Task.FromResult((0, string.Join("\n", lines), string.Empty));
                }

                if (allowPrompt) PromptedCalls++;
                if (script.Contains("-F rules", StringComparison.Ordinal))
                {
                    AnchorRules = string.Empty;
                }
                else
                {
                    System.Text.RegularExpressions.Match f = Regex.Match(script, @"-f '(?<path>[^']+)'");
                    AnchorRules = File.ReadAllText(f.Groups["path"].Value);
                }
                return Task.FromResult((0, string.Empty, string.Empty));
            }
        }

        private static (MacFirewallService Service, FakePf Pf) Create()
        {
            var pf = new FakePf();
            string state = Path.Combine(Path.GetTempPath(), $"spplus_test_{Guid.NewGuid():N}.txt");
            var service = new MacFirewallService(
                new Mock<ILoggerService>().Object,
                new Mock<ILocalizationService>().Object,
                new Mock<IMessageBoxService>().Object,
                new Mock<IProcessService>().Object,
                new FirewallOwnershipService(),
                pf.Run,
                state);
            return (service, pf);
        }

        private static ServerModel Server(string name, params string[] ips) => new()
        {
            Name = name,
            Description = name,
            RelayModels = ips.Select(ip => new RelayModel { IPv4 = ip }).ToList()
        };

        [Fact]
        public void BuildAnchorRules_BlocksBothDirectionsWithLabel()
        {
            string label = MacFirewallService.BuildLabel("cs2", "fra");
            string rules = MacFirewallService.BuildAnchorRules(new (string, IReadOnlyList<string>)[] { (label, new[] { "192.0.2.1", "192.0.2.2" }) });

            Assert.Contains($"block drop quick inet from {{ 192.0.2.1, 192.0.2.2 }} to any label \"{label}\"", rules);
            Assert.Contains($"block drop quick inet from any to {{ 192.0.2.1, 192.0.2.2 }} label \"{label}\"", rules);
            Assert.True(label.Length <= 63, "pf labels are limited to 63 characters");
        }

        [Fact]
        public void ParsePfctlRules_GroupsAddressesByLabel()
        {
            string label = MacFirewallService.BuildLabel("cs2", "fra");
            var parsed = MacFirewallService.ParsePfctlRules(
                $"block drop quick inet from 192.0.2.1 to any label \"{label}\"\n" +
                $"block drop quick inet from any to 192.0.2.1 label \"{label}\"\n" +
                "block drop quick inet from 198.51.100.7 to any label \"someone-else\"");

            Assert.Single(parsed);
            Assert.Equal(["192.0.2.1"], parsed[label]);
        }

        [Fact]
        public async Task Block_ThenUnblock_RoundTripsWithOnePromptEach()
        {
            (MacFirewallService svc, FakePf pf) = Create();

            FirewallOperationResult block = await svc.BlockServersAsync("cs2", "CS2", [Server("fra", "192.0.2.1"), Server("ams", "192.0.2.2")]);
            Assert.True(block.Succeeded);
            Assert.Equal(1, pf.PromptedCalls);
            Assert.Equal(2, (await svc.GetOwnedRulesAsync()).Count);

            FirewallOperationResult unblock = await svc.UnblockServersAsync("cs2", "CS2", [Server("fra", "192.0.2.1")]);
            Assert.True(unblock.Succeeded);
            IReadOnlyList<FirewallOwnershipRule> left = await svc.GetOwnedRulesAsync();
            Assert.Single(left);
            Assert.Equal("ams", left[0].ServerKey);
            Assert.DoesNotContain("192.0.2.1", pf.AnchorRules);
        }

        [Fact]
        public async Task Block_FailsWhenNoServerHasValidIps_AndNeverPrompts()
        {
            (MacFirewallService svc, FakePf pf) = Create();
            FirewallOperationResult res = await svc.BlockServersAsync("cs2", "CS2", [Server("none")]);
            Assert.False(res.Succeeded);
            Assert.Equal(0, pf.PromptedCalls);
        }

        [Fact]
        public async Task RemoveAll_FlushesOnlyOurAnchor()
        {
            (MacFirewallService svc, FakePf pf) = Create();
            await svc.BlockServersAsync("cs2", "CS2", [Server("fra", "192.0.2.1")]);

            FirewallCleanupResult cleanup = await svc.RemoveAllOwnedRulesAsync();
            Assert.True(cleanup.Succeeded);
            Assert.Equal(1, cleanup.RemovedCount);
            Assert.Equal(string.Empty, pf.AnchorRules);
            Assert.Empty(await svc.GetOwnedRulesAsync());
        }

        [Fact]
        public async Task Inspect_PrefersLivePfStateWhenSudoIsAuthorised()
        {
            (MacFirewallService svc, FakePf pf) = Create();
            await svc.BlockServersAsync("cs2", "CS2", [Server("fra", "192.0.2.1")]);
            pf.CanSudoSilently = true;

            FirewallInspectionResult inspection = await svc.InspectOwnedRulesAsync();
            Assert.True(inspection.Succeeded);
            Assert.Equal(["192.0.2.1"], inspection.Rules.Single().RemoteAddresses);
            Assert.Equal("fra", inspection.Rules.Single().ServerKey);
        }
    }
}
