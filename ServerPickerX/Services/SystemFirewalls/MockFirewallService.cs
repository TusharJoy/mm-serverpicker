using ServerPickerX.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.SystemFirewalls
{
    public sealed class MockFirewallService : ISystemFirewallService
    {
        private readonly IFirewallOwnershipService _ownershipService;
        private readonly ConcurrentDictionary<string, FirewallOwnershipRule> _rules = new(StringComparer.OrdinalIgnoreCase);

        public bool IsAvailable { get; set; } = true;
        public HashSet<string> FailingServerKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public MockFirewallService(IFirewallOwnershipService? ownershipService = null)
        {
            _ownershipService = ownershipService ?? new FirewallOwnershipService();
        }

        public void SeedRule(FirewallOwnershipRule rule)
        {
            _rules[rule.RuleName] = rule;
        }

        public Task BlockServersAsync(ObservableCollection<ServerModel> serverModels)
            => BlockServersAsync("default", "Default", serverModels.ToList());

        public Task UnblockServersAsync(ObservableCollection<ServerModel> serverModels)
            => UnblockServersAsync("default", "Default", serverModels.ToList());

        public async Task ResetFirewallAsync()
        {
            await RemoveAllOwnedRulesAsync(includeLegacy: false);
        }

        public Task<FirewallOperationResult> BlockServersAsync(
            string gameId,
            string gameMode,
            IReadOnlyList<ServerModel> servers,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsAvailable)
            {
                return Task.FromResult(new FirewallOperationResult
                {
                    Succeeded = false,
                    AttemptedCount = servers.Count,
                    ErrorMessage = "Simulated firewall unavailable."
                });
            }

            var failed = new List<FirewallItemError>();
            int succeeded = 0;

            foreach (ServerModel server in servers)
            {
                string key = GetKey(server);
                if (FailingServerKeys.Contains(key))
                {
                    failed.Add(new FirewallItemError(key, "Simulated failure."));
                    continue;
                }

                IReadOnlyList<string> ips = _ownershipService.ValidateAndNormalizeIpv4Addresses(server.RelayModels.Select(r => r.IPv4));
                if (ips.Count == 0)
                {
                    failed.Add(new FirewallItemError(key, "No valid IPv4 addresses."));
                    continue;
                }

                string ruleName = _ownershipService.BuildRuleName(gameId, key);
                _rules[ruleName] = new FirewallOwnershipRule
                {
                    RuleName = ruleName,
                    RuleGroup = _ownershipService.BuildRuleGroup(),
                    Description = _ownershipService.BuildRuleDescription(gameId, gameMode, key),
                    Origin = FirewallRuleOrigin.ServerPickerPlus,
                    GameId = gameId,
                    GameMode = gameMode,
                    ServerKey = key,
                    RemoteAddresses = ips,
                    IsEnabled = true,
                    PlatformIdentifier = "Mock"
                };
                succeeded++;
            }

            return Task.FromResult(new FirewallOperationResult
            {
                Succeeded = failed.Count == 0,
                AttemptedCount = servers.Count,
                SucceededCount = succeeded,
                FailedItems = failed,
                ErrorMessage = failed.Count == 0 ? string.Empty : $"{failed.Count} server(s) failed."
            });
        }

        public Task<FirewallOperationResult> UnblockServersAsync(
            string gameId,
            string gameMode,
            IReadOnlyList<ServerModel> servers,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var failed = new List<FirewallItemError>();
            int succeeded = 0;

            foreach (ServerModel server in servers)
            {
                string key = GetKey(server);
                if (FailingServerKeys.Contains(key))
                {
                    failed.Add(new FirewallItemError(key, "Simulated failure."));
                    continue;
                }

                string ruleName = _ownershipService.BuildRuleName(gameId, key);
                _rules.TryRemove(ruleName, out _);
                succeeded++;
            }

            return Task.FromResult(new FirewallOperationResult
            {
                Succeeded = failed.Count == 0,
                AttemptedCount = servers.Count,
                SucceededCount = succeeded,
                FailedItems = failed
            });
        }

        public Task<FirewallInspectionResult> InspectOwnedRulesAsync(
            bool includeLegacy = true,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsAvailable)
            {
                return Task.FromResult(new FirewallInspectionResult
                {
                    Succeeded = false,
                    IsFirewallAvailable = false,
                    ErrorMessage = "Simulated firewall unavailable."
                });
            }

            IReadOnlyList<FirewallOwnershipRule> result = _rules.Values
                .Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus ||
                            (includeLegacy && r.Origin == FirewallRuleOrigin.LegacyServerPickerX))
                .ToList();
            return Task.FromResult(new FirewallInspectionResult
            {
                Succeeded = true,
                IsFirewallAvailable = true,
                Rules = result
            });
        }

        public async Task<IReadOnlyList<FirewallOwnershipRule>> GetOwnedRulesAsync(
            bool includeLegacy = true,
            CancellationToken cancellationToken = default)
        {
            FirewallInspectionResult res = await InspectOwnedRulesAsync(includeLegacy, cancellationToken);
            return res.Rules;
        }

        public Task<FirewallCleanupResult> RemoveAllOwnedRulesAsync(
            bool includeLegacy = false,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var toRemove = _rules.Values
                .Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus ||
                            (includeLegacy && r.Origin == FirewallRuleOrigin.LegacyServerPickerX && r.PlatformIdentifier != "LegacyAmbiguous"))
                .ToList();

            var ambiguous = _rules.Values
                .Where(r => r.Origin == FirewallRuleOrigin.LegacyServerPickerX && (!includeLegacy || r.PlatformIdentifier == "LegacyAmbiguous"))
                .ToList();

            var removedNames = new List<string>();
            foreach (FirewallOwnershipRule rule in toRemove)
            {
                if (_rules.TryRemove(rule.RuleName, out _))
                {
                    removedNames.Add(rule.RuleName);
                }
            }

            return Task.FromResult(new FirewallCleanupResult
            {
                Succeeded = true,
                RemovedCount = removedNames.Count,
                AlreadyAbsentCount = removedNames.Count == 0 ? 1 : 0,
                RemovedRuleNames = removedNames,
                AmbiguousLegacyRules = ambiguous
            });
        }

        public Task<FirewallCleanupResult> RemoveRulesByNamesAsync(
            IReadOnlyList<string> ruleNames,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var removed = new List<string>();
            int absent = 0;

            foreach (string name in ruleNames)
            {
                if (_rules.TryGetValue(name, out FirewallOwnershipRule? existing) &&
                    existing.Origin != FirewallRuleOrigin.ThirdParty &&
                    _rules.TryRemove(name, out _))
                {
                    removed.Add(name);
                }
                else
                {
                    absent++;
                }
            }

            return Task.FromResult(new FirewallCleanupResult
            {
                Succeeded = true,
                RemovedCount = removed.Count,
                AlreadyAbsentCount = absent,
                RemovedRuleNames = removed
            });
        }

        public Task<bool> IsFirewallAvailableAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(IsAvailable);

        private static string GetKey(ServerModel server)
        {
            if (server.Name.Equals("cluster", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(server.Description))
            {
                return server.Description;
            }

            return !string.IsNullOrWhiteSpace(server.Name) ? server.Name : server.Description;
        }
    }
}
