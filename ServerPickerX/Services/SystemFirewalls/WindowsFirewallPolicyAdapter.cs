using NetFwTypeLib;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;

namespace ServerPickerX.Services.SystemFirewalls
{
    [SupportedOSPlatform("windows")]
    public sealed class WindowsFirewallPolicyAdapter : IWindowsFirewallPolicyAdapter
    {
        private const NET_FW_RULE_DIRECTION_ OutboundDirection = NET_FW_RULE_DIRECTION_.NET_FW_RULE_DIR_OUT;
        private const NET_FW_ACTION_ BlockAction = NET_FW_ACTION_.NET_FW_ACTION_BLOCK;
        private const int ProtocolAny = 256;
        private const int ProfilesAll = int.MaxValue;

        public bool IsFirewallAvailable()
        {
            try
            {
                _ = CreatePolicy();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public IReadOnlyList<WindowsFirewallRuleEntry> GetAllRules()
        {
            INetFwPolicy2 policy = CreatePolicy();
            var list = new List<WindowsFirewallRuleEntry>();

            foreach (object? item in policy.Rules)
            {
                if (item is not INetFwRule rule)
                {
                    continue;
                }

                list.Add(new WindowsFirewallRuleEntry
                {
                    Name = rule.Name ?? string.Empty,
                    Grouping = rule.Grouping ?? string.Empty,
                    Description = rule.Description ?? string.Empty,
                    RemoteAddresses = rule.RemoteAddresses ?? string.Empty,
                    Enabled = rule.Enabled,
                    IsOutboundBlock = rule.Direction == OutboundDirection && rule.Action == BlockAction
                });
            }

            return list;
        }

        public void AddOrReplaceOutboundBlockRule(WindowsFirewallRuleEntry entry)
        {
            ValidateRuleEntry(entry);

            INetFwPolicy2 policy = CreatePolicy();
            INetFwRules rules = policy.Rules;

            RemoveRuleFromCollection(rules, entry.Name);

            INetFwRule rule = CreateRule();
            rule.Name = entry.Name;
            rule.Grouping = entry.Grouping;
            rule.Description = entry.Description;
            rule.Direction = OutboundDirection;
            rule.Action = BlockAction;
            rule.Protocol = ProtocolAny;
            rule.RemoteAddresses = entry.RemoteAddresses;
            rule.Enabled = entry.Enabled;
            rule.Profiles = ProfilesAll;

            rules.Add(rule);
        }

        internal static void ValidateRuleEntry(WindowsFirewallRuleEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);

            if (string.IsNullOrWhiteSpace(entry.Name) ||
                string.Equals(entry.Name.Trim(), "All", StringComparison.OrdinalIgnoreCase) ||
                entry.Name.Contains('|'))
            {
                throw new ArgumentException("Windows Firewall rule Name must not be empty, 'All', or contain '|'.", nameof(entry));
            }

            if (entry.Grouping.Contains('|'))
            {
                throw new ArgumentException("Windows Firewall rule Grouping must not contain '|'.", nameof(entry));
            }

            if (entry.Description.Contains('|'))
            {
                throw new ArgumentException("Windows Firewall rule Description must not contain '|' (prohibited by INetFwRule::put_Description).", nameof(entry));
            }

            if (string.IsNullOrWhiteSpace(entry.RemoteAddresses))
            {
                throw new ArgumentException("Windows Firewall rule RemoteAddresses must not be empty.", nameof(entry));
            }
        }

        public bool RemoveRuleByName(string ruleName)
        {
            INetFwPolicy2 policy = CreatePolicy();
            return RemoveRuleFromCollection(policy.Rules, ruleName);
        }

        private static bool RemoveRuleFromCollection(INetFwRules rules, string ruleName)
        {
            bool removedAny = false;
            while (TryGetRule(rules, ruleName) != null)
            {
                rules.Remove(ruleName);
                removedAny = true;
            }

            return removedAny;
        }

        private static INetFwRule? TryGetRule(INetFwRules rules, string ruleName)
        {
            try
            {
                return rules.Item(ruleName);
            }
            catch
            {
                return null;
            }
        }

        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "COM activation via CLSID for INetFwPolicy2 with BuiltInComInteropSupport and EmbedInteropTypes.")]
        private static INetFwPolicy2 CreatePolicy()
        {
            Type? policyType = Type.GetTypeFromCLSID(new Guid("E2B3C97F-6AE1-41AC-817A-F6F92166D7DD"));
            if (policyType == null)
            {
                throw new PlatformNotSupportedException("Windows Firewall COM policy CLSID could not be resolved.");
            }

            return (INetFwPolicy2)Activator.CreateInstance(policyType)!;
        }

        [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "COM activation via CLSID for INetFwRule with BuiltInComInteropSupport and EmbedInteropTypes.")]
        private static INetFwRule CreateRule()
        {
            Type? ruleType = Type.GetTypeFromCLSID(new Guid("2C5BC43E-3369-4C33-AB0C-BE9469677AF4"));
            if (ruleType == null)
            {
                throw new PlatformNotSupportedException("Windows Firewall COM rule CLSID could not be resolved.");
            }

            return (INetFwRule)Activator.CreateInstance(ruleType)!;
        }
    }
}
