using MsBox.Avalonia.Enums;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Services.Processes;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.SystemFirewalls
{
    /// <summary>
    /// macOS firewall backend built on the packet filter (pf).
    ///
    /// All ServerPicker+ rules live in ONE pf anchor (<see cref="AnchorName"/>). The anchor sits under
    /// "com.apple/", which macOS' stock /etc/pf.conf already evaluates ("anchor "com.apple/*""), so the main
    /// ruleset never has to be edited. Every change rewrites the whole anchor in a single privileged
    /// `pfctl -a ... -f` call, so one block/unblock action = at most one admin prompt, and the anchor is
    /// never left half-applied. Nothing outside the anchor is ever touched.
    /// </summary>
    public sealed partial class MacFirewallService : ISystemFirewallService
    {
        public const string AnchorName = "com.apple/serverpicker.plus";
        public const string LabelPrefix = "spplus:v1:";
        private const string PfctlPath = "/sbin/pfctl";

        private readonly ILoggerService _loggerService;
        private readonly ILocalizationService _localizationService;
        private readonly IMessageBoxService _messageBoxService;
        private readonly IProcessService _processService;
        private readonly IFirewallOwnershipService _ownershipService;
        private readonly Func<string, bool, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? _scriptRunnerOverride;
        private readonly string? _stateFileOverride;
        private readonly SemaphoreSlim _operationLock = new(1, 1);

        [GeneratedRegex("label \"(?<label>spplus:v1:[0-9a-f]{12})\"", RegexOptions.Compiled)]
        private static partial Regex LabelRegex();

        [GeneratedRegex(@"from (?<src>\S+) to (?<dst>\S+)", RegexOptions.Compiled)]
        private static partial Regex FromToRegex();

        private sealed record OwnedEntry(string Label, string GameId, string ServerKey, IReadOnlyList<string> Ips);

        public MacFirewallService(
            ILoggerService loggerService,
            ILocalizationService localizationService,
            IMessageBoxService messageBoxService,
            IProcessService processService,
            IFirewallOwnershipService ownershipService)
            : this(loggerService, localizationService, messageBoxService, processService, ownershipService, null, null)
        {
        }

        internal MacFirewallService(
            ILoggerService loggerService,
            ILocalizationService localizationService,
            IMessageBoxService messageBoxService,
            IProcessService processService,
            IFirewallOwnershipService ownershipService,
            Func<string, bool, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? scriptRunnerOverride,
            string? stateFileOverride)
        {
            _loggerService = loggerService;
            _localizationService = localizationService;
            _messageBoxService = messageBoxService;
            _processService = processService;
            _ownershipService = ownershipService;
            _scriptRunnerOverride = scriptRunnerOverride;
            _stateFileOverride = stateFileOverride;
        }

        // ---------- Public API ----------

        public async Task BlockServersAsync(ObservableCollection<ServerModel> serverModels)
        {
            FirewallOperationResult result = await BlockServersAsync("default", "Default", serverModels.ToList());
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "One or more servers failed to block on macOS."
                    : result.ErrorMessage);
            }
        }

        public async Task UnblockServersAsync(ObservableCollection<ServerModel> serverModels)
        {
            FirewallOperationResult result = await UnblockServersAsync("default", "Default", serverModels.ToList());
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "One or more servers failed to unblock on macOS."
                    : result.ErrorMessage);
            }
        }

        public async Task<FirewallOperationResult> BlockServersAsync(
            string gameId,
            string gameMode,
            IReadOnlyList<ServerModel> servers,
            CancellationToken cancellationToken = default)
        {
            await _operationLock.WaitAsync(cancellationToken);
            try
            {
                if (servers.Count == 0)
                {
                    return new FirewallOperationResult { Succeeded = true };
                }

                Dictionary<string, OwnedEntry> entries = await LoadCurrentEntriesAsync(allowPrompt: false, cancellationToken);
                var failed = new List<FirewallItemError>();
                int ok = 0;

                foreach (ServerModel server in servers)
                {
                    string serverKey = GetServerKey(server);
                    IReadOnlyList<string> ips = _ownershipService.ValidateAndNormalizeIpv4Addresses(
                        server.RelayModels.Select(r => r.IPv4));
                    if (ips.Count == 0)
                    {
                        failed.Add(new FirewallItemError(serverKey, "No valid IPv4 relay addresses were provided."));
                        continue;
                    }

                    string label = BuildLabel(gameId, serverKey);
                    entries[label] = new OwnedEntry(label, gameId, serverKey, ips);
                    ok++;
                }

                if (ok == 0)
                {
                    return new FirewallOperationResult
                    {
                        Succeeded = false,
                        AttemptedCount = servers.Count,
                        FailedItems = failed,
                        ErrorMessage = "No server had valid relay addresses to block."
                    };
                }

                (bool applied, string error) = await ApplyEntriesAsync(entries, cancellationToken);
                if (!applied)
                {
                    return new FirewallOperationResult
                    {
                        Succeeded = false,
                        AttemptedCount = servers.Count,
                        FailedItems = servers.Select(s => new FirewallItemError(GetServerKey(s), error)).ToList(),
                        ErrorMessage = error
                    };
                }

                return new FirewallOperationResult
                {
                    Succeeded = failed.Count == 0,
                    AttemptedCount = servers.Count,
                    SucceededCount = ok,
                    FailedItems = failed,
                    ErrorMessage = failed.Count == 0 ? string.Empty : $"{failed.Count} of {servers.Count} macOS firewall rules failed."
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed to block servers via pf", ex.Message);
                return new FirewallOperationResult { Succeeded = false, AttemptedCount = servers.Count, ErrorMessage = ex.Message };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public async Task<FirewallOperationResult> UnblockServersAsync(
            string gameId,
            string gameMode,
            IReadOnlyList<ServerModel> servers,
            CancellationToken cancellationToken = default)
        {
            await _operationLock.WaitAsync(cancellationToken);
            try
            {
                if (servers.Count == 0)
                {
                    return new FirewallOperationResult { Succeeded = true };
                }

                Dictionary<string, OwnedEntry> entries = await LoadCurrentEntriesAsync(allowPrompt: false, cancellationToken);
                bool changed = false;
                foreach (ServerModel server in servers)
                {
                    changed |= entries.Remove(BuildLabel(gameId, GetServerKey(server)));
                }

                if (changed)
                {
                    (bool applied, string error) = await ApplyEntriesAsync(entries, cancellationToken);
                    if (!applied)
                    {
                        return new FirewallOperationResult
                        {
                            Succeeded = false,
                            AttemptedCount = servers.Count,
                            FailedItems = servers.Select(s => new FirewallItemError(GetServerKey(s), error)).ToList(),
                            ErrorMessage = error
                        };
                    }
                }

                return new FirewallOperationResult
                {
                    Succeeded = true,
                    AttemptedCount = servers.Count,
                    SucceededCount = servers.Count,
                    StateVerified = true
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed to unblock servers via pf", ex.Message);
                return new FirewallOperationResult { Succeeded = false, AttemptedCount = servers.Count, ErrorMessage = ex.Message };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public async Task<FirewallInspectionResult> InspectOwnedRulesAsync(
            bool includeLegacy = true,
            CancellationToken cancellationToken = default)
        {
            await _operationLock.WaitAsync(cancellationToken);
            try
            {
                if (!IsPfctlPresent())
                {
                    return new FirewallInspectionResult { Succeeded = false, IsFirewallAvailable = false, ErrorMessage = "pfctl was not found on this Mac." };
                }

                Dictionary<string, OwnedEntry> entries = await LoadCurrentEntriesAsync(allowPrompt: false, cancellationToken);
                return new FirewallInspectionResult
                {
                    Succeeded = true,
                    IsFirewallAvailable = true,
                    Rules = entries.Values.Select(ToOwnershipRule).ToList()
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed to inspect macOS pf rules", ex.Message);
                return new FirewallInspectionResult { Succeeded = false, IsFirewallAvailable = false, ErrorMessage = ex.Message };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public async Task<IReadOnlyList<FirewallOwnershipRule>> GetOwnedRulesAsync(
            bool includeLegacy = true,
            CancellationToken cancellationToken = default)
        {
            FirewallInspectionResult result = await InspectOwnedRulesAsync(includeLegacy, cancellationToken);
            return result.Rules;
        }

        public async Task<FirewallCleanupResult> RemoveAllOwnedRulesAsync(
            bool includeLegacy = false,
            CancellationToken cancellationToken = default)
        {
            await _operationLock.WaitAsync(cancellationToken);
            try
            {
                Dictionary<string, OwnedEntry> existing = await LoadCurrentEntriesAsync(allowPrompt: false, cancellationToken);
                (bool applied, string error) = await ApplyEntriesAsync(new Dictionary<string, OwnedEntry>(), cancellationToken);
                if (!applied)
                {
                    return new FirewallCleanupResult
                    {
                        Succeeded = false,
                        FailedCount = Math.Max(1, existing.Count),
                        Errors = [new FirewallItemError(AnchorName, error)]
                    };
                }

                return new FirewallCleanupResult
                {
                    Succeeded = true,
                    RemovedCount = existing.Count,
                    AlreadyAbsentCount = existing.Count == 0 ? 1 : 0,
                    RemovedRuleNames = existing.Keys.ToList()
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed during macOS firewall cleanup", ex.Message);
                return new FirewallCleanupResult
                {
                    Succeeded = false,
                    FailedCount = 1,
                    Errors = [new FirewallItemError("Cleanup", ex.Message)]
                };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public async Task<FirewallCleanupResult> RemoveRulesByNamesAsync(
            IReadOnlyList<string> ruleNames,
            CancellationToken cancellationToken = default)
        {
            await _operationLock.WaitAsync(cancellationToken);
            try
            {
                Dictionary<string, OwnedEntry> entries = await LoadCurrentEntriesAsync(allowPrompt: false, cancellationToken);
                var removed = new List<string>();
                int absent = 0;
                foreach (string name in ruleNames.Distinct(StringComparer.Ordinal))
                {
                    if (name.StartsWith(LabelPrefix, StringComparison.Ordinal) && entries.Remove(name))
                    {
                        removed.Add(name);
                    }
                    else
                    {
                        absent++;
                    }
                }

                if (removed.Count > 0)
                {
                    (bool applied, string error) = await ApplyEntriesAsync(entries, cancellationToken);
                    if (!applied)
                    {
                        return new FirewallCleanupResult
                        {
                            Succeeded = false,
                            FailedCount = removed.Count,
                            Errors = [new FirewallItemError(AnchorName, error)]
                        };
                    }
                }

                return new FirewallCleanupResult
                {
                    Succeeded = true,
                    RemovedCount = removed.Count,
                    AlreadyAbsentCount = absent,
                    RemovedRuleNames = removed
                };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public Task<bool> IsFirewallAvailableAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_scriptRunnerOverride != null || IsPfctlPresent());

        public async Task ResetFirewallAsync()
        {
            bool confirmed = await _messageBoxService.ShowMessageBoxConfirmationAsync(
                _localizationService.GetLocaleValue("MessageBoxInfoTitle"),
                _localizationService.GetLocaleValue("FirewallResetConfirmDialogue"),
                Icon.Warning);

            if (!confirmed)
            {
                return;
            }

            FirewallCleanupResult cleanup = await RemoveAllOwnedRulesAsync(includeLegacy: false);
            if (!cleanup.Succeeded)
            {
                string detail = string.Join("; ", cleanup.Errors.Select(e => e.Message));
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(detail)
                    ? "Failed to remove all ServerPicker+ pf rules."
                    : detail);
            }

            await _loggerService.LogInfoAsync($"Application-scoped pf cleanup removed {cleanup.RemovedCount} rule(s).");

            await _messageBoxService.ShowMessageBoxAsync(
                _localizationService.GetLocaleValue("MessageBoxInfoTitle"),
                _localizationService.GetLocaleValue("FirewallResetSuccessDialogue"),
                Icon.Success);
        }

        // ---------- Rule generation / parsing (internal for tests) ----------

        internal static string BuildLabel(string gameId, string serverKey)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{gameId.Trim().ToLowerInvariant()}|{serverKey.Trim().ToLowerInvariant()}"));
            return LabelPrefix + Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
        }

        /// <summary>Renders the full anchor ruleset. Blocks both directions so state-tracked replies cannot slip through.</summary>
        internal static string BuildAnchorRules(IEnumerable<(string Label, IReadOnlyList<string> Ips)> entries)
        {
            var sb = new StringBuilder();
            foreach ((string label, IReadOnlyList<string> ips) in entries.OrderBy(e => e.Label, StringComparer.Ordinal))
            {
                string list = "{ " + string.Join(", ", ips) + " }";
                sb.Append("block drop quick inet from ").Append(list).Append(" to any label \"").Append(label).AppendLine("\"");
                sb.Append("block drop quick inet from any to ").Append(list).Append(" label \"").Append(label).AppendLine("\"");
            }

            return sb.ToString();
        }

        /// <summary>Parses `pfctl -a ANCHOR -sr` output into label -> IPs.</summary>
        internal static Dictionary<string, List<string>> ParsePfctlRules(string output)
        {
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!line.StartsWith("block ", StringComparison.Ordinal))
                {
                    continue;
                }

                Match label = LabelRegex().Match(line);
                Match ft = FromToRegex().Match(line);
                if (!label.Success || !ft.Success)
                {
                    continue;
                }

                string src = ft.Groups["src"].Value;
                string dst = ft.Groups["dst"].Value;
                string ip = src == "any" ? dst : src;
                int slash = ip.IndexOf('/');
                if (slash > 0 && ip[(slash + 1)..] == "32")
                {
                    ip = ip[..slash];
                }

                string key = label.Groups["label"].Value;
                if (!result.TryGetValue(key, out List<string>? list))
                {
                    list = [];
                    result[key] = list;
                }

                if (!list.Contains(ip))
                {
                    list.Add(ip);
                }
            }

            return result;
        }

        // ---------- State handling ----------

        private async Task<Dictionary<string, OwnedEntry>> LoadCurrentEntriesAsync(bool allowPrompt, CancellationToken ct)
        {
            Dictionary<string, OwnedEntry> cached = ReadState();

            // Try an unprompted read of the real kernel state (works if sudo is already authorised).
            (int exit, string stdOut, _) = await RunPrivilegedAsync($"{PfctlPath} -a '{AnchorName}' -sr", allowPrompt, ct);
            if (exit != 0)
            {
                return cached;
            }

            var live = new Dictionary<string, OwnedEntry>(StringComparer.Ordinal);
            foreach ((string label, List<string> ips) in ParsePfctlRules(stdOut))
            {
                cached.TryGetValue(label, out OwnedEntry? known);
                live[label] = new OwnedEntry(label, known?.GameId ?? "unknown", known?.ServerKey ?? label, ips);
            }

            return live;
        }

        private async Task<(bool Applied, string Error)> ApplyEntriesAsync(Dictionary<string, OwnedEntry> entries, CancellationToken ct)
        {
            string script;
            string? rulesFile = null;
            try
            {
                if (entries.Count == 0)
                {
                    script = $"{PfctlPath} -a '{AnchorName}' -F rules";
                }
                else
                {
                    string rulesDir = Path.GetTempPath();
                    if (_scriptRunnerOverride == null && !Environment.IsPrivilegedProcess)
                    {
                        // Make sure the privileged session helper is up (one admin prompt) so the rules file can live in its private directory.
                        (int probeExit, _, string probeErr) = await RunPrivilegedAsync($"{PfctlPath} -a '{AnchorName}' -sr", allowPrompt: true, ct);
                        if (probeExit != 0 && !MacPrivilegedHelper.IsRunning)
                        {
                            string probeMessage = probeErr.Contains("User canceled", StringComparison.OrdinalIgnoreCase) || probeErr.Contains("(-128)", StringComparison.Ordinal)
                                ? "Administrator permission was not granted."
                                : (string.IsNullOrWhiteSpace(probeErr) ? $"pfctl exited with {probeExit}" : probeErr);
                            await _loggerService.LogWarningAsync($"pf update failed: {probeMessage}");
                            return (false, probeMessage);
                        }

                        rulesDir = MacPrivilegedHelper.RulesDirectory ?? rulesDir;
                    }

                    rulesFile = Path.Combine(rulesDir, $"spplus_{Guid.NewGuid():N}.pf");
                    await File.WriteAllTextAsync(rulesFile, BuildAnchorRules(entries.Values.Select(e => (e.Label, e.Ips))), ct);
                    // -f loads the anchor atomically; -e enables pf if it is off (a no-op error if already on).
                    script = $"{PfctlPath} -a '{AnchorName}' -f '{rulesFile}' && ({PfctlPath} -e 2>/dev/null || true)";
                }

                (int exit, _, string stdErr) = await RunPrivilegedAsync(script, allowPrompt: true, ct);
                if (exit != 0)
                {
                    string message = string.IsNullOrWhiteSpace(stdErr) ? $"pfctl exited with {exit}" : stdErr;
                    if (message.Contains("User canceled", StringComparison.OrdinalIgnoreCase) || message.Contains("(-128)", StringComparison.Ordinal))
                    {
                        message = "Administrator permission was not granted.";
                    }

                    await _loggerService.LogWarningAsync($"pf update failed: {message}");
                    return (false, message);
                }

                WriteState(entries);
                return (true, string.Empty);
            }
            finally
            {
                if (rulesFile != null)
                {
                    try { File.Delete(rulesFile); } catch { }
                }
            }
        }

        private string StatePath => _stateFileOverride ?? Path.Combine(AppPaths.GetUserDataDirectory(), "macos-pf-state.txt");

        private static string CurrentBootId()
        {
            try
            {
                using var p = new Process();
                p.StartInfo.FileName = "/usr/sbin/sysctl";
                p.StartInfo.ArgumentList.Add("-n");
                p.StartInfo.ArgumentList.Add("kern.boottime");
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.UseShellExecute = false;
                p.Start();
                string o = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(2000);
                return o;
            }
            catch
            {
                return string.Empty;
            }
        }

        // pf rules vanish on reboot, so the cached state is only valid for the boot it was written in.
        private Dictionary<string, OwnedEntry> ReadState()
        {
            var result = new Dictionary<string, OwnedEntry>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(StatePath))
                {
                    return result;
                }

                string[] lines = File.ReadAllLines(StatePath);
                if (lines.Length == 0 || lines[0] != "boot=" + CurrentBootId())
                {
                    return result;
                }

                foreach (string line in lines.Skip(1))
                {
                    string[] parts = line.Split('\t');
                    if (parts.Length != 4 || !parts[0].StartsWith(LabelPrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    IReadOnlyList<string> ips = _ownershipService.ValidateAndNormalizeIpv4Addresses(parts[3].Split(','));
                    if (ips.Count > 0)
                    {
                        result[parts[0]] = new OwnedEntry(parts[0], parts[1], parts[2], ips);
                    }
                }
            }
            catch (IOException)
            {
            }

            return result;
        }

        private void WriteState(Dictionary<string, OwnedEntry> entries)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("boot=" + CurrentBootId());
                foreach (OwnedEntry e in entries.Values)
                {
                    sb.Append(e.Label).Append('\t').Append(Clean(e.GameId)).Append('\t').Append(Clean(e.ServerKey)).Append('\t')
                      .AppendLine(string.Join(",", e.Ips));
                }

                File.WriteAllText(StatePath, sb.ToString());
            }
            catch (IOException)
            {
            }
        }

        private static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

        private static FirewallOwnershipRule ToOwnershipRule(OwnedEntry e) => new()
        {
            RuleName = e.Label,
            RuleGroup = FirewallOwnershipService.RuleGroupName,
            Description = $"pf anchor {AnchorName}",
            Origin = FirewallRuleOrigin.ServerPickerPlus,
            GameId = e.GameId,
            ServerKey = e.ServerKey,
            RemoteAddresses = e.Ips,
            IsEnabled = true,
            PlatformIdentifier = "pf"
        };

        // ---------- Privilege handling ----------

        private static bool IsPfctlPresent() => File.Exists(PfctlPath);

        /// <summary>
        /// Runs a shell snippet as root. Tries `sudo -n` first (silent when sudo is already authorised); if allowed
        /// to prompt, falls back to the standard macOS admin password / Touch ID dialog via osascript.
        /// </summary>
        private async Task<(int ExitCode, string StdOut, string StdErr)> RunPrivilegedAsync(
            string shellScript,
            bool allowPrompt,
            CancellationToken ct)
        {
            if (_scriptRunnerOverride != null)
            {
                return await _scriptRunnerOverride(shellScript, allowPrompt, ct);
            }

            if (Environment.IsPrivilegedProcess)
            {
                return await RunAsync("/bin/sh", ["-c", shellScript], ct);
            }

            // Once the session helper is up, every later change goes through it with no further prompt.
            bool mapped = MacPrivilegedHelper.TryMapScript(shellScript, out string helperCommand, out string? helperArgument);
            if (mapped && MacPrivilegedHelper.IsRunning)
            {
                var viaHelper = await MacPrivilegedHelper.RunAsync(helperCommand, helperArgument, allowPrompt: false, RunAsync, ct);
                if (viaHelper != null)
                {
                    return viaHelper.Value;
                }
            }

            (int exit, string stdOut, string stdErr) = await RunAsync("/usr/bin/sudo", ["-n", "/bin/sh", "-c", shellScript], ct);
            if (exit == 0 || !allowPrompt)
            {
                return (exit, stdOut, stdErr);
            }

            if (mapped)
            {
                // First privileged action of the session: one admin prompt starts the helper, then it serves every later request.
                var started = await MacPrivilegedHelper.RunAsync(helperCommand, helperArgument, allowPrompt: true, RunAsync, ct);
                if (started != null)
                {
                    return started.Value;
                }
            }

            string escaped = shellScript.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string appleScript =
                $"do shell script \"{escaped}\" with prompt \"ServerPicker+ needs permission to change firewall rules.\" with administrator privileges";
            return await RunAsync("/usr/bin/osascript", ["-e", appleScript], ct);
        }

        private async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
            string fileName,
            IReadOnlyList<string> args,
            CancellationToken ct)
        {
            using Process process = _processService.CreateProcess(fileName);
            foreach (string arg in args)
            {
                process.StartInfo.ArgumentList.Add(arg);
            }

            process.Start();
            Task<string> outTask = process.StandardOutput.ReadToEndAsync(ct);
            Task<string> errTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return (process.ExitCode, (await outTask).Trim(), (await errTask).Trim());
        }

        private static string GetServerKey(ServerModel server)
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
