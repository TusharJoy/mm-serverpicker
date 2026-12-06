using ServerPickerX.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ServerPickerX.Services.SystemFirewalls
{
    public sealed partial class FirewallOwnershipService : IFirewallOwnershipService
    {
        public const string RuleNamePrefix = "ServerPickerPlus_";
        public const string RuleGroupName = "ServerPickerPlus";
        public const string LegacyRulePrefix = "server_picker_x_";
        public const string LinuxChainName = "SERVERPICKER_PLUS";
        public const string LinuxCommentPrefix = "spplus:v1:";
        // Semicolon delimiter complies with Windows INetFwRule::put_Description (which prohibits '|')
        public const string DescriptionPrefix = "SP+;v1;";

        [GeneratedRegex(@"[^A-Za-z0-9_\-]", RegexOptions.Compiled)]
        private static partial Regex NonSafeRuleCharsRegex();

        public string BuildRuleName(string gameId, string serverKey)
        {
            string safeGame = gameId ?? string.Empty;
            string safeKey = serverKey ?? string.Empty;
            string normalizedGame = SanitizeSegment(string.IsNullOrWhiteSpace(safeGame) ? "unknown" : safeGame, 24);
            string normalizedKey = SanitizeSegment(string.IsNullOrWhiteSpace(safeKey) ? "server" : safeKey, 40);
            string shortHash = ComputeShortHash($"{safeGame.Trim().ToLowerInvariant()}|{safeKey.Trim().ToLowerInvariant()}");

            return $"{RuleNamePrefix}{normalizedGame}_{normalizedKey}_{shortHash}";
        }

        public string BuildRuleGroup() => RuleGroupName;

        public string BuildRuleDescription(string gameId, string gameMode, string serverKey)
        {
            string safeGameId = EscapeField(gameId);
            string safeMode = EscapeField(gameMode);
            string safeKey = EscapeField(serverKey);

            return $"{DescriptionPrefix}game={safeGameId};key={safeKey};mode={safeMode}";
        }

        public string BuildLinuxComment(string gameId, string serverKey)
        {
            string safeGame = gameId ?? string.Empty;
            string safeKey = serverKey ?? string.Empty;
            string normalizedGame = SanitizeSegment(string.IsNullOrWhiteSpace(safeGame) ? "unknown" : safeGame, 24);
            string normalizedKey = SanitizeSegment(string.IsNullOrWhiteSpace(safeKey) ? "server" : safeKey, 48);
            string shortHash = ComputeShortHash($"{safeGame.Trim().ToLowerInvariant()}|{safeKey.Trim().ToLowerInvariant()}");

            return $"{LinuxCommentPrefix}{normalizedGame}:{normalizedKey}:{shortHash}";
        }

        public bool TryParseOwnedRule(
            string ruleName,
            string? ruleGroup,
            string? description,
            IReadOnlyList<string> remoteAddresses,
            bool isEnabled,
            bool isOutboundBlock,
            out FirewallOwnershipRule? parsedRule)
        {
            parsedRule = null;
            if (string.IsNullOrWhiteSpace(ruleName) || !isOutboundBlock)
            {
                return false;
            }

            IReadOnlyList<string> validatedIps = ValidateAndNormalizeIpv4Addresses(remoteAddresses);
            if (validatedIps.Count == 0)
            {
                return false;
            }

            // Require ALL three independent ownership signals to agree (fail closed against partial/conflicting matches)
            bool hasOwnedPrefix = ruleName.StartsWith(RuleNamePrefix, StringComparison.Ordinal);
            bool hasOwnedGroup = string.Equals(ruleGroup, RuleGroupName, StringComparison.Ordinal);
            bool hasOwnedDesc = !string.IsNullOrWhiteSpace(description) &&
                                description.StartsWith(DescriptionPrefix, StringComparison.Ordinal) &&
                                !description.Contains('|');

            if (!hasOwnedPrefix || !hasOwnedGroup || !hasOwnedDesc)
            {
                return false;
            }

            Dictionary<string, string> meta = ParseDescriptionMetadata(description);
            meta.TryGetValue("game", out string? gameId);
            meta.TryGetValue("key", out string? serverKey);
            meta.TryGetValue("mode", out string? gameMode);

            if (string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(serverKey))
            {
                return false;
            }

            // Verify deterministic hash binding between Name and Description metadata
            string expectedRuleName = BuildRuleName(gameId, serverKey);
            if (!string.Equals(ruleName, expectedRuleName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            parsedRule = new FirewallOwnershipRule
            {
                RuleName = ruleName,
                RuleGroup = ruleGroup ?? string.Empty,
                Description = description ?? string.Empty,
                Origin = FirewallRuleOrigin.ServerPickerPlus,
                GameId = gameId,
                GameMode = gameMode ?? string.Empty,
                ServerKey = serverKey,
                RemoteAddresses = validatedIps,
                IsEnabled = isEnabled,
                PlatformIdentifier = "Outbound/Block"
            };

            return true;
        }

        public bool IsKnownLegacyRule(
            string ruleName,
            string? ruleGroup,
            string? description,
            IReadOnlyList<string> remoteAddresses,
            bool isEnabled,
            bool isOutboundBlock,
            out FirewallOwnershipRule? parsedRule)
        {
            parsedRule = null;
            if (string.IsNullOrWhiteSpace(ruleName) ||
                !ruleName.StartsWith(LegacyRulePrefix, StringComparison.Ordinal))
            {
                return false;
            }

            // Upstream Server Picker X created enabled Outbound/Block rules with empty Group
            IReadOnlyList<string> validatedIps = ValidateAndNormalizeIpv4Addresses(remoteAddresses);
            if (!isEnabled || !isOutboundBlock || validatedIps.Count == 0 || !string.IsNullOrWhiteSpace(ruleGroup))
            {
                return false;
            }

            // Verify the legacy rule looks like Server Picker X (rule suffix derived from description)
            string expectedSuffix = (description ?? string.Empty).Replace(" ", string.Empty);
            string actualSuffix = ruleName[LegacyRulePrefix.Length..];
            bool exactLegacyMatch = !string.IsNullOrWhiteSpace(expectedSuffix) &&
                                    !string.IsNullOrWhiteSpace(actualSuffix) &&
                                    string.Equals(expectedSuffix, actualSuffix, StringComparison.OrdinalIgnoreCase);

            parsedRule = new FirewallOwnershipRule
            {
                RuleName = ruleName,
                RuleGroup = ruleGroup ?? string.Empty,
                Description = description ?? string.Empty,
                Origin = FirewallRuleOrigin.LegacyServerPickerX,
                GameId = string.Empty,
                GameMode = string.Empty,
                ServerKey = !string.IsNullOrWhiteSpace(description) ? description : actualSuffix,
                RemoteAddresses = validatedIps,
                IsEnabled = isEnabled,
                PlatformIdentifier = exactLegacyMatch ? "LegacyVerified" : "LegacyAmbiguous"
            };

            return true;
        }

        public IReadOnlyList<string> ValidateAndNormalizeIpv4Addresses(IEnumerable<string> rawAddresses)
        {
            var valid = new HashSet<string>(StringComparer.Ordinal);
            foreach (string raw in rawAddresses)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string trimmed = raw.Trim();
                string ipPart = trimmed;
                string? prefixPart = null;

                int slashIdx = trimmed.IndexOf('/');
                if (slashIdx >= 0)
                {
                    ipPart = trimmed[..slashIdx];
                    prefixPart = trimmed[(slashIdx + 1)..];
                }

                if (!IPAddress.TryParse(ipPart, out IPAddress? ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                // Windows NetFw often normalizes single IPs with /255.255.255.255 or /32
                if (prefixPart != null)
                {
                    if (prefixPart == "255.255.255.255" || prefixPart == "32")
                    {
                        valid.Add(ip.ToString());
                        continue;
                    }

                    if (int.TryParse(prefixPart, out int cidr) && cidr is >= 8 and <= 32)
                    {
                        valid.Add($"{ip}/{cidr}");
                    }

                    continue;
                }

                valid.Add(ip.ToString());
            }

            return valid.OrderBy(ip => ip, StringComparer.Ordinal).ToList();
        }

        private static Dictionary<string, string> ParseDescriptionMetadata(string? description)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(description) || !description.StartsWith(DescriptionPrefix, StringComparison.Ordinal))
            {
                return result;
            }

            string payload = description[DescriptionPrefix.Length..];
            foreach (string segment in payload.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = segment.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string k = segment[..eq].Trim();
                string v = UnescapeField(segment[(eq + 1)..].Trim());
                result[k] = v;
            }

            return result;
        }

        private static string SanitizeSegment(string input, int maxLength)
        {
            string cleaned = NonSafeRuleCharsRegex().Replace(input.Trim(), "_");
            cleaned = cleaned.Trim('_');
            if (string.IsNullOrEmpty(cleaned))
            {
                cleaned = "item";
            }

            return cleaned.Length <= maxLength ? cleaned : cleaned[..maxLength];
        }

        private static string ComputeShortHash(string input)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes[..4]).ToLowerInvariant();
        }

        private static string EscapeField(string value)
        {
            return (value ?? string.Empty)
                .Replace("%", "%25", StringComparison.Ordinal)
                .Replace(";", "%3B", StringComparison.Ordinal)
                .Replace("=", "%3D", StringComparison.Ordinal)
                .Replace("|", "%7C", StringComparison.Ordinal);
        }

        private static string UnescapeField(string value)
        {
            return value
                .Replace("%7C", "|", StringComparison.Ordinal)
                .Replace("%3D", "=", StringComparison.Ordinal)
                .Replace("%3B", ";", StringComparison.Ordinal)
                .Replace("%25", "%", StringComparison.Ordinal);
        }
    }
}
