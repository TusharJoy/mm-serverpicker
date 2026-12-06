using System.Collections.Generic;

namespace ServerPickerX.Services.SystemFirewalls
{
    public sealed record WindowsFirewallRuleEntry
    {
        public string Name { get; init; } = string.Empty;
        public string Grouping { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string RemoteAddresses { get; init; } = string.Empty;
        public bool Enabled { get; init; }
        public bool IsOutboundBlock { get; init; }
    }

    public interface IWindowsFirewallPolicyAdapter
    {
        bool IsFirewallAvailable();
        IReadOnlyList<WindowsFirewallRuleEntry> GetAllRules();
        void AddOrReplaceOutboundBlockRule(WindowsFirewallRuleEntry rule);
        bool RemoveRuleByName(string ruleName);
    }
}
