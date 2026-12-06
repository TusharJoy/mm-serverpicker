using Moq;
using ServerPickerX.Models;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Services.Processes;
using ServerPickerX.Services.SystemFirewalls;
using System.Runtime.InteropServices;
using Xunit;

namespace ServerPickerX.Tests.Services.SystemFirewalls
{
    public class FirewallOwnershipTests
    {
        private sealed class FakeWindowsFirewallPolicyAdapter : IWindowsFirewallPolicyAdapter
        {
            public Dictionary<string, WindowsFirewallRuleEntry> Rules { get; } = new(StringComparer.OrdinalIgnoreCase);
            public bool Available { get; set; } = true;
            public bool ThrowOnGetAllRules { get; set; }
            public HashSet<string> ThrowOnAddRuleNames { get; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> ThrowOnRemoveRuleNames { get; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> KeepAfterRemoveRuleNames { get; } = new(StringComparer.OrdinalIgnoreCase);

            public bool IsFirewallAvailable() => Available;

            public IReadOnlyList<WindowsFirewallRuleEntry> GetAllRules()
            {
                if (ThrowOnGetAllRules)
                {
                    throw new UnauthorizedAccessException("Simulated COM inspection failure.");
                }

                return Rules.Values.ToList();
            }

            public void AddOrReplaceOutboundBlockRule(WindowsFirewallRuleEntry rule)
            {
                // Enforce documented Windows INetFwRule COM constraints so invalid metadata cannot pass silently
                if (string.IsNullOrWhiteSpace(rule.Name) ||
                    string.Equals(rule.Name.Trim(), "All", StringComparison.OrdinalIgnoreCase) ||
                    rule.Name.Contains('|') ||
                    rule.Grouping.Contains('|') ||
                    rule.Description.Contains('|') ||
                    string.IsNullOrWhiteSpace(rule.RemoteAddresses))
                {
                    throw new ArgumentException("Value does not fall within the expected range.");
                }

                if (ThrowOnAddRuleNames.Contains(rule.Name))
                {
                    throw new COMException("Simulated COM error", unchecked((int)0x80070005));
                }

                Rules[rule.Name] = rule;
            }

            public bool RemoveRuleByName(string ruleName)
            {
                if (ThrowOnRemoveRuleNames.Contains(ruleName))
                {
                    throw new COMException("Simulated COM remove error", unchecked((int)0x80070005));
                }

                if (KeepAfterRemoveRuleNames.Contains(ruleName))
                {
                    return Rules.ContainsKey(ruleName);
                }

                return Rules.Remove(ruleName);
            }
        }

        private static WindowsFirewallService CreateWindowsService(
            FakeWindowsFirewallPolicyAdapter adapter,
            out FirewallOwnershipService ownership)
        {
            ownership = new FirewallOwnershipService();
            return new WindowsFirewallService(
                new Mock<ILoggerService>().Object,
                new Mock<ILocalizationService>().Object,
                new Mock<IMessageBoxService>().Object,
                adapter,
                ownership);
        }

        [Fact]
        public void ValidateAndNormalizeIpv4Addresses_FiltersInvalidAndNormalizesCidr()
        {
            var ownership = new FirewallOwnershipService();
            IReadOnlyList<string> normalized = ownership.ValidateAndNormalizeIpv4Addresses([
                "162.254.196.65/255.255.255.255",
                "162.254.196.66/32",
                "10.20.0.0/16",
                "not-an-ip",
                "2001:db8::1",
                "162.254.196.65"
            ]);

            Assert.Equal(["10.20.0.0/16", "162.254.196.65", "162.254.196.66"], normalized);
        }

        [Fact]
        public async Task RemoveAllOwnedRulesAsync_PreservesThirdPartyRulesAndAmbiguousLegacyRules()
        {
            var adapter = new FakeWindowsFirewallPolicyAdapter();
            WindowsFirewallService service = CreateWindowsService(adapter, out var ownership);

            // Unrelated system / third-party rule (even sharing an IP!)
            adapter.Rules["Corporate_VPN_Policy"] = new WindowsFirewallRuleEntry
            {
                Name = "Corporate_VPN_Policy",
                Grouping = "EnterpriseVPN",
                Description = "Allow VPN gateway",
                RemoteAddresses = "162.254.196.65",
                Enabled = true,
                IsOutboundBlock = true
            };

            // Verified legacy Server Picker X rule
            adapter.Rules["server_picker_x_Frankfurt(Germany)"] = new WindowsFirewallRuleEntry
            {
                Name = "server_picker_x_Frankfurt(Germany)",
                Description = "Frankfurt (Germany)",
                RemoteAddresses = "155.133.226.10",
                Enabled = true,
                IsOutboundBlock = true
            };

            // Ambiguous legacy-prefixed rule (description doesn't match)
            adapter.Rules["server_picker_x_CustomUserRule"] = new WindowsFirewallRuleEntry
            {
                Name = "server_picker_x_CustomUserRule",
                Description = "Manually edited rule",
                RemoteAddresses = "155.133.226.11",
                Enabled = true,
                IsOutboundBlock = true
            };

            // Block two servers under CS2
            await service.BlockServersAsync("cs2", "Counter Strike 2", [
                new ServerModel
                {
                    Name = "fra",
                    Description = "Frankfurt (Germany)",
                    RelayModels = [new RelayModel { IPv4 = "162.254.196.65" }]
                }
            ]);

            // Cleanup without legacy flag: removes only ServerPickerPlus rule, preserves third-party and both legacy rules
            FirewallCleanupResult cleanupOwnedOnly = await service.RemoveAllOwnedRulesAsync(includeLegacy: false);
            Assert.True(cleanupOwnedOnly.Succeeded);
            Assert.Equal(1, cleanupOwnedOnly.RemovedCount);
            Assert.True(adapter.Rules.ContainsKey("Corporate_VPN_Policy"));
            Assert.True(adapter.Rules.ContainsKey("server_picker_x_Frankfurt(Germany)"));
            Assert.True(adapter.Rules.ContainsKey("server_picker_x_CustomUserRule"));
            Assert.Equal(2, cleanupOwnedOnly.AmbiguousLegacyRules.Count);

            // Cleanup with includeLegacy=true: removes verified legacy rule, still preserves ambiguous legacy & third-party rule
            FirewallCleanupResult cleanupWithLegacy = await service.RemoveAllOwnedRulesAsync(includeLegacy: true);
            Assert.True(cleanupWithLegacy.Succeeded);
            Assert.Equal(1, cleanupWithLegacy.RemovedCount);
            Assert.True(adapter.Rules.ContainsKey("Corporate_VPN_Policy"));
            Assert.False(adapter.Rules.ContainsKey("server_picker_x_Frankfurt(Germany)"));
            Assert.True(adapter.Rules.ContainsKey("server_picker_x_CustomUserRule"));
            Assert.Single(cleanupWithLegacy.AmbiguousLegacyRules);
        }

        [Fact]
        public async Task BlockServersAsync_PartialFailure_ReportsFailedItemsAndContinues()
        {
            var adapter = new FakeWindowsFirewallPolicyAdapter();
            WindowsFirewallService service = CreateWindowsService(adapter, out var ownership);

            string badRuleName = ownership.BuildRuleName("deadlock", "bad");
            adapter.ThrowOnAddRuleNames.Add(badRuleName);

            FirewallOperationResult result = await service.BlockServersAsync("deadlock", "Deadlock", [
                new ServerModel { Name = "good", Description = "Good", RelayModels = [new RelayModel { IPv4 = "192.0.2.10" }] },
                new ServerModel { Name = "bad", Description = "Bad", RelayModels = [new RelayModel { IPv4 = "192.0.2.11" }] },
                new ServerModel { Name = "noip", Description = "NoIP", RelayModels = [] }
            ]);

            Assert.False(result.Succeeded);
            Assert.Equal(3, result.AttemptedCount);
            Assert.Equal(1, result.SucceededCount);
            Assert.Equal(2, result.FailedItems.Count);
            Assert.Contains(result.FailedItems, f => f.ItemKey == "bad");
            Assert.Contains(result.FailedItems, f => f.ItemKey == "noip");
        }

        [Fact]
        public async Task RemoveAllOwnedRulesAsync_WorksOfflineAcrossAllGames()
        {
            var adapter = new FakeWindowsFirewallPolicyAdapter();
            WindowsFirewallService service = CreateWindowsService(adapter, out _);

            await service.BlockServersAsync("cs2", "Counter Strike 2", [
                new ServerModel { Name = "fra", Description = "Frankfurt", RelayModels = [new RelayModel { IPv4 = "192.0.2.1" }] }
            ]);
            await service.BlockServersAsync("the_finals", "THE FINALS", [
                new ServerModel { Name = "sto", Description = "Stockholm", RelayModels = [new RelayModel { IPv4 = "192.0.2.2" }] }
            ]);

            IReadOnlyList<FirewallOwnershipRule> owned = await service.GetOwnedRulesAsync();
            Assert.Equal(2, owned.Count);

            FirewallCleanupResult cleanup = await service.RemoveAllOwnedRulesAsync();
            Assert.True(cleanup.Succeeded);
            Assert.Equal(2, cleanup.RemovedCount);
            Assert.Empty(await service.GetOwnedRulesAsync());
        }

        [Fact]
        public void BuildRuleDescription_CompliesWithWindowsPipeConstraint_AndRoundTripsSpecialChars()
        {
            var ownership = new FirewallOwnershipService();
            string desc = ownership.BuildRuleDescription("cs2", "Counter=Strike;2|EU%East", "eu|fra;1=test");

            Assert.DoesNotContain("|", desc);
            Assert.StartsWith(FirewallOwnershipService.DescriptionPrefix, desc, StringComparison.Ordinal);

            string ruleName = ownership.BuildRuleName("cs2", "eu|fra;1=test");
            Assert.DoesNotContain("|", ruleName);

            bool parsedOk = ownership.TryParseOwnedRule(
                ruleName,
                ownership.BuildRuleGroup(),
                desc,
                ["155.133.226.10"],
                isEnabled: true,
                isOutboundBlock: true,
                out FirewallOwnershipRule? parsed);

            Assert.True(parsedOk);
            Assert.NotNull(parsed);
            Assert.Equal("cs2", parsed!.GameId);
            Assert.Equal("eu|fra;1=test", parsed.ServerKey);
            Assert.Equal("Counter=Strike;2|EU%East", parsed.GameMode);
        }

        [Fact]
        public void TryParseOwnedRule_FailsClosed_WhenSignalsConflictOrMissingOrInboundOrEmptyIps()
        {
            var ownership = new FirewallOwnershipService();
            string canonicalName = ownership.BuildRuleName("cs2", "fra");
            string canonicalGroup = ownership.BuildRuleGroup();
            string canonicalDesc = ownership.BuildRuleDescription("cs2", "Counter Strike 2", "fra");
            string[] validIps = ["155.133.226.10"];

            // Valid rule succeeds
            Assert.True(ownership.TryParseOwnedRule(canonicalName, canonicalGroup, canonicalDesc, validIps, true, true, out _));

            // Prefix only with wrong group -> reject
            Assert.False(ownership.TryParseOwnedRule(canonicalName, "OtherGroup", canonicalDesc, validIps, true, true, out _));

            // Group only with unrelated rule name -> reject
            Assert.False(ownership.TryParseOwnedRule("Corporate_Rule", canonicalGroup, canonicalDesc, validIps, true, true, out _));

            // Name/description mismatch (tampered key/game) -> reject
            string spoofedDesc = ownership.BuildRuleDescription("cs2", "Counter Strike 2", "atl");
            Assert.False(ownership.TryParseOwnedRule(canonicalName, canonicalGroup, spoofedDesc, validIps, true, true, out _));

            // Pipe character inside description -> reject
            Assert.False(ownership.TryParseOwnedRule(canonicalName, canonicalGroup, "SP+|v1|game=cs2|key=fra", validIps, true, true, out _));

            // Inbound or Allow rule -> reject
            Assert.False(ownership.TryParseOwnedRule(canonicalName, canonicalGroup, canonicalDesc, validIps, true, false, out _));

            // No valid IPv4 addresses -> reject
            Assert.False(ownership.TryParseOwnedRule(canonicalName, canonicalGroup, canonicalDesc, [], true, true, out _));
        }

        [Fact]
        public async Task BlockAndCleanup_PreserveCollidingUnownedDisabledAndAmbiguousRules()
        {
            var adapter = new FakeWindowsFirewallPolicyAdapter();
            WindowsFirewallService service = CreateWindowsService(adapter, out var ownership);

            string atlRule = ownership.BuildRuleName("cs2", "atl");
            string dfwRule = ownership.BuildRuleName("cs2", "dfw");

            // Colliding name without valid ownership metadata -> must NOT be overwritten or deleted
            adapter.Rules[atlRule] = new WindowsFirewallRuleEntry
            {
                Name = atlRule,
                Grouping = "EnterpriseSecurity",
                Description = "Admin policy",
                RemoteAddresses = "192.0.2.5",
                Enabled = true,
                IsOutboundBlock = true
            };

            // Manually disabled ServerPicker+ rule -> must be preserved cleanly
            adapter.Rules[dfwRule] = new WindowsFirewallRuleEntry
            {
                Name = dfwRule,
                Grouping = ownership.BuildRuleGroup(),
                Description = ownership.BuildRuleDescription("cs2", "Counter Strike 2", "dfw"),
                RemoteAddresses = "192.0.2.6",
                Enabled = false,
                IsOutboundBlock = true
            };

            // Ambiguous legacy rule -> must NEVER be deleted even via RemoveRulesByNamesAsync
            adapter.Rules["server_picker_x_AmbiguousRule"] = new WindowsFirewallRuleEntry
            {
                Name = "server_picker_x_AmbiguousRule",
                Grouping = string.Empty,
                Description = "Manually edited description",
                RemoteAddresses = "192.0.2.7",
                Enabled = true,
                IsOutboundBlock = true
            };

            FirewallOperationResult blockResult = await service.BlockServersAsync("cs2", "Counter Strike 2", [
                new ServerModel { Name = "atl", Description = "Atlanta", RelayModels = [new RelayModel { IPv4 = "192.0.2.50" }] },
                new ServerModel { Name = "dfw", Description = "Dallas", RelayModels = [new RelayModel { IPv4 = "192.0.2.60" }] }
            ]);

            Assert.False(blockResult.Succeeded);
            Assert.Equal(0, blockResult.SucceededCount);
            Assert.Equal("EnterpriseSecurity", adapter.Rules[atlRule].Grouping);
            Assert.False(adapter.Rules[dfwRule].Enabled);
            Assert.Contains("server_picker_x_log.txt".Replace("_x_", "_plus_"), blockResult.ErrorMessage);

            FirewallCleanupResult targetedRemove = await service.RemoveRulesByNamesAsync([
                atlRule,
                dfwRule,
                "server_picker_x_AmbiguousRule"
            ]);
            Assert.True(targetedRemove.Succeeded);
            Assert.Equal(0, targetedRemove.RemovedCount);
            Assert.True(adapter.Rules.ContainsKey(atlRule));
            Assert.True(adapter.Rules.ContainsKey(dfwRule));
            Assert.True(adapter.Rules.ContainsKey("server_picker_x_AmbiguousRule"));
        }

        [Fact]
        public async Task InspectOwnedRulesAsync_And_CleanupVerification_HandleFailuresProperly()
        {
            var adapter = new FakeWindowsFirewallPolicyAdapter { Available = false };
            WindowsFirewallService service = CreateWindowsService(adapter, out var ownership);

            FirewallInspectionResult unavailable = await service.InspectOwnedRulesAsync();
            Assert.False(unavailable.Succeeded);
            Assert.False(unavailable.IsFirewallAvailable);

            adapter.Available = true;
            adapter.ThrowOnGetAllRules = true;
            FirewallInspectionResult failed = await service.InspectOwnedRulesAsync();
            Assert.False(failed.Succeeded);
            Assert.Contains("Simulated COM inspection failure", failed.ErrorMessage);

            // Simulate rule remaining present despite remove call
            adapter.ThrowOnGetAllRules = false;
            string stoRule = ownership.BuildRuleName("cs2", "sto");
            adapter.Rules[stoRule] = new WindowsFirewallRuleEntry
            {
                Name = stoRule,
                Grouping = ownership.BuildRuleGroup(),
                Description = ownership.BuildRuleDescription("cs2", "Counter Strike 2", "sto"),
                RemoteAddresses = "155.133.252.40",
                Enabled = true,
                IsOutboundBlock = true
            };
            adapter.KeepAfterRemoveRuleNames.Add(stoRule);

            FirewallCleanupResult failedCleanup = await service.RemoveAllOwnedRulesAsync();
            Assert.False(failedCleanup.Succeeded);
            Assert.Equal(1, failedCleanup.FailedCount);
            Assert.Contains(failedCleanup.Errors, e => e.ItemKey == stoRule);
        }

        [Fact]
        public async Task BlockServersAsync_FailureDiagnostics_IncludeOperationServerErrorVerificationAndLogPath()
        {
            var adapter = new FakeWindowsFirewallPolicyAdapter();
            WindowsFirewallService service = CreateWindowsService(adapter, out var ownership);

            string badRule = ownership.BuildRuleName("cs2", "atl");
            adapter.ThrowOnAddRuleNames.Add(badRule);

            FirewallOperationResult res = await service.BlockServersAsync("cs2", "Counter Strike 2", [
                new ServerModel { Name = "atl", Description = "Atlanta", RelayModels = [new RelayModel { IPv4 = "162.254.199.10" }] },
                new ServerModel { Name = "ord", Description = "Chicago", RelayModels = [new RelayModel { IPv4 = "162.254.193.10" }] }
            ]);

            Assert.False(res.Succeeded);
            Assert.Equal(2, res.AttemptedCount);
            Assert.Equal(1, res.SucceededCount);
            Assert.True(res.StateVerified);
            Assert.Contains("Block servers", res.ErrorMessage);
            Assert.Contains("1 of 2 succeeded", res.ErrorMessage);
            Assert.Contains("atl", res.ErrorMessage);
            Assert.Contains("Firewall state verified", res.ErrorMessage);
            Assert.Contains("server_picker_plus_log.txt", res.ErrorMessage);
        }

        [Fact]
        public async Task LinuxFirewallService_DoesNotTouchDirectInputOrFlushForeignRules()
        {
            var ownership = new FirewallOwnershipService();
            var recordedCommands = new List<string>();
            var chainRules = new List<string>
            {
                "-N SERVERPICKER_PLUS",
                "-A SERVERPICKER_PLUS -s 192.0.2.99/32 -j DROP" // Foreign rule without spplus:v1: comment
            };

            var linux = new LinuxFirewallService(
                new Mock<ILoggerService>().Object,
                new Mock<ILocalizationService>().Object,
                new Mock<IMessageBoxService>().Object,
                new Mock<IProcessService>().Object,
                ownership,
                (args, _) =>
                {
                    string cmd = string.Join(" ", args);
                    recordedCommands.Add(cmd);

                    if (args.Count == 2 && args[0] == "-S" && args[1] == FirewallOwnershipService.LinuxChainName)
                    {
                        return Task.FromResult((0, string.Join("\n", chainRules), string.Empty));
                    }

                    return Task.FromResult((0, string.Empty, string.Empty));
                });

            // Unblocking a server without an owned rule MUST NOT run "iptables -D INPUT -s ..."
            FirewallOperationResult unblockRes = await linux.UnblockServersAsync("cs2", "Counter Strike 2", [
                new ServerModel { Name = "fra", Description = "Frankfurt", RelayModels = [new RelayModel { IPv4 = "155.133.226.10" }] }
            ]);
            Assert.True(unblockRes.Succeeded);
            Assert.DoesNotContain(recordedCommands, c => c.Contains("-D INPUT -s", StringComparison.Ordinal));

            // RemoveAllOwnedRulesAsync MUST preserve foreign rule inside SERVERPICKER_PLUS and MUST NOT run "-F SERVERPICKER_PLUS"
            FirewallCleanupResult cleanup = await linux.RemoveAllOwnedRulesAsync();
            Assert.False(cleanup.Succeeded);
            Assert.DoesNotContain(recordedCommands, c => c.StartsWith("-F ", StringComparison.Ordinal));
            Assert.Contains(cleanup.Errors, e => e.Message.Contains("non-ServerPicker+ rules", StringComparison.Ordinal));
        }

        [Fact]
        public async Task LinuxFirewallService_InspectOwnedRulesAsync_FailsClosedWhenIptablesUnavailable()
        {
            var ownership = new FirewallOwnershipService();
            var linux = new LinuxFirewallService(
                new Mock<ILoggerService>().Object,
                new Mock<ILocalizationService>().Object,
                new Mock<IMessageBoxService>().Object,
                new Mock<IProcessService>().Object,
                ownership,
                (_, _) => Task.FromResult((1, string.Empty, "sudo: iptables permission denied")));

            FirewallInspectionResult inspection = await linux.InspectOwnedRulesAsync();
            Assert.False(inspection.Succeeded);
            Assert.False(inspection.IsFirewallAvailable);
            Assert.Contains("permission denied", inspection.ErrorMessage);
        }
    }
}
