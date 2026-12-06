using ServerPickerX.Models;
using System.Collections.Generic;

namespace ServerPickerX.Services.SystemFirewalls
{
    public interface IFirewallOwnershipService
    {
        string BuildRuleName(string gameId, string serverKey);
        string BuildRuleGroup();
        string BuildRuleDescription(string gameId, string gameMode, string serverKey);
        string BuildLinuxComment(string gameId, string serverKey);

        bool TryParseOwnedRule(
            string ruleName,
            string? ruleGroup,
            string? description,
            IReadOnlyList<string> remoteAddresses,
            bool isEnabled,
            bool isOutboundBlock,
            out FirewallOwnershipRule? parsedRule);

        bool IsKnownLegacyRule(
            string ruleName,
            string? ruleGroup,
            string? description,
            IReadOnlyList<string> remoteAddresses,
            bool isEnabled,
            bool isOutboundBlock,
            out FirewallOwnershipRule? parsedRule);

        IReadOnlyList<string> ValidateAndNormalizeIpv4Addresses(IEnumerable<string> rawAddresses);
    }
}
