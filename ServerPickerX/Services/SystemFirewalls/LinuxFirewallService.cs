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
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.SystemFirewalls
{
    public partial class LinuxFirewallService : ISystemFirewallService
    {
        private readonly ILoggerService _loggerService;
        private readonly ILocalizationService _localizationService;
        private readonly IMessageBoxService _messageBoxService;
        private readonly IProcessService _processService;
        private readonly IFirewallOwnershipService _ownershipService;
        private readonly Func<IReadOnlyList<string>, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? _commandRunnerOverride;
        private readonly SemaphoreSlim _operationLock = new(1, 1);

        [GeneratedRegex(@"--comment\s+""?(?<comment>[^""\s]+)""?", RegexOptions.Compiled)]
        private static partial Regex CommentRegex();

        [GeneratedRegex(@"-s\s+(?<src>[0-9\.,/]+)", RegexOptions.Compiled)]
        private static partial Regex SourceIpRegex();

        public LinuxFirewallService(
            ILoggerService loggerService,
            ILocalizationService localizationService,
            IMessageBoxService messageBoxService,
            IProcessService processService,
            IFirewallOwnershipService ownershipService)
            : this(loggerService, localizationService, messageBoxService, processService, ownershipService, commandRunnerOverride: null)
        {
        }

        internal LinuxFirewallService(
            ILoggerService loggerService,
            ILocalizationService localizationService,
            IMessageBoxService messageBoxService,
            IProcessService processService,
            IFirewallOwnershipService ownershipService,
            Func<IReadOnlyList<string>, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? commandRunnerOverride)
        {
            _loggerService = loggerService;
            _localizationService = localizationService;
            _messageBoxService = messageBoxService;
            _processService = processService;
            _ownershipService = ownershipService;
            _commandRunnerOverride = commandRunnerOverride;
        }

        public async Task BlockServersAsync(ObservableCollection<ServerModel> serverModels)
        {
            FirewallOperationResult result = await BlockServersAsync("default", "Default", serverModels.ToList());
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "One or more servers failed to block on Linux."
                    : result.ErrorMessage);
            }
        }

        public async Task UnblockServersAsync(ObservableCollection<ServerModel> serverModels)
        {
            FirewallOperationResult result = await UnblockServersAsync("default", "Default", serverModels.ToList());
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "One or more servers failed to unblock on Linux."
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
                    return new FirewallOperationResult { Succeeded = true, AttemptedCount = 0, SucceededCount = 0 };
                }

                if (!await EnsureOwnedChainAsync(cancellationToken))
                {
                    return new FirewallOperationResult
                    {
                        Succeeded = false,
                        AttemptedCount = servers.Count,
                        ErrorMessage = "Failed to initialize ServerPicker+ iptables chain. Ensure iptables and sudo permissions are available."
                    };
                }

                var failedItems = new List<FirewallItemError>();
                int succeededCount = 0;

                foreach (ServerModel server in servers)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string serverKey = GetServerKey(server);
                    IReadOnlyList<string> validIps = _ownershipService.ValidateAndNormalizeIpv4Addresses(
                        server.RelayModels.Select(r => r.IPv4));

                    if (validIps.Count == 0)
                    {
                        failedItems.Add(new FirewallItemError(serverKey, "No valid IPv4 relay addresses were provided."));
                        continue;
                    }

                    string comment = _ownershipService.BuildLinuxComment(gameId, serverKey);
                    await RemoveRulesMatchingCommentAsync(comment, cancellationToken);

                    string ipCsv = string.Join(",", validIps);
                    (int exitCode, _, string stdErr) = await RunIptablesAsync(
                        ["-A", FirewallOwnershipService.LinuxChainName, "-s", ipCsv, "-m", "comment", "--comment", comment, "-j", "DROP"],
                        cancellationToken);

                    if (exitCode == 0)
                    {
                        succeededCount++;
                    }
                    else
                    {
                        await _loggerService.LogWarningAsync($"iptables block failed for '{serverKey}': {stdErr}");
                        failedItems.Add(new FirewallItemError(serverKey, string.IsNullOrWhiteSpace(stdErr) ? $"iptables exited with {exitCode}" : stdErr));
                    }
                }

                return new FirewallOperationResult
                {
                    Succeeded = failedItems.Count == 0,
                    AttemptedCount = servers.Count,
                    SucceededCount = succeededCount,
                    FailedItems = failedItems,
                    ErrorMessage = failedItems.Count == 0 ? string.Empty : $"{failedItems.Count} of {servers.Count} Linux firewall rules failed."
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed to block servers via iptables", ex.Message);
                return new FirewallOperationResult
                {
                    Succeeded = false,
                    AttemptedCount = servers.Count,
                    ErrorMessage = ex.Message
                };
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
                    return new FirewallOperationResult { Succeeded = true, AttemptedCount = 0, SucceededCount = 0 };
                }

                var failedItems = new List<FirewallItemError>();
                int succeededCount = 0;

                foreach (ServerModel server in servers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string serverKey = GetServerKey(server);
                    string comment = _ownershipService.BuildLinuxComment(gameId, serverKey);

                    if (!await RemoveRulesMatchingCommentAsync(comment, cancellationToken))
                    {
                        (int listExit, string _, string err) = await InspectChainOutputAsync(cancellationToken);
                        if (listExit != 0 && !IsMissingChainError(err))
                        {
                            string msg = string.IsNullOrWhiteSpace(err) ? $"iptables exited with {listExit}" : err;
                            await _loggerService.LogWarningAsync($"iptables inspect failed during unblock for '{serverKey}': {msg}");
                            failedItems.Add(new FirewallItemError(serverKey, msg));
                            continue;
                        }
                    }

                    // Unsafe fallback deleting direct INPUT rules by IP was removed: IP alone does not prove ownership.
                    succeededCount++;
                }

                bool allSucceeded = failedItems.Count == 0;
                return new FirewallOperationResult
                {
                    Succeeded = allSucceeded,
                    AttemptedCount = servers.Count,
                    SucceededCount = succeededCount,
                    StateVerified = allSucceeded,
                    FailedItems = failedItems,
                    ErrorMessage = allSucceeded
                        ? string.Empty
                        : $"Unblock servers: {failedItems.Count} of {servers.Count} Linux firewall rules failed ({string.Join("; ", failedItems.Take(2).Select(f => $"{f.ItemKey}: {f.Message}"))}). Log: {AppPaths.GetLogFilePath()}"
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed to unblock servers via iptables", ex.Message);
                return new FirewallOperationResult
                {
                    Succeeded = false,
                    AttemptedCount = servers.Count,
                    ErrorMessage = ex.Message
                };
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
                return await InspectOwnedChainWithStatusAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed to inspect Linux iptables rules", ex.Message);
                return new FirewallInspectionResult
                {
                    Succeeded = false,
                    IsFirewallAvailable = false,
                    ErrorMessage = ex.Message
                };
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
                FirewallInspectionResult inspection = await InspectOwnedChainWithStatusAsync(cancellationToken);
                if (!inspection.Succeeded)
                {
                    return new FirewallCleanupResult
                    {
                        Succeeded = false,
                        Errors = [new FirewallItemError(FirewallOwnershipService.LinuxChainName, inspection.ErrorMessage)]
                    };
                }

                IReadOnlyList<FirewallOwnershipRule> existing = inspection.Rules;
                var removedNames = new List<string>();
                var errors = new List<FirewallItemError>();

                // Remove ONLY rules carrying our verified spplus:v1: comment prefix (never flush unknown rules)
                foreach (string comment in existing.Select(r => r.RuleName).Distinct(StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (await RemoveRulesMatchingCommentAsync(comment, cancellationToken))
                    {
                        removedNames.Add(comment);
                    }
                    else
                    {
                        errors.Add(new FirewallItemError(comment, "Rule could not be deleted from SERVERPICKER_PLUS chain."));
                    }
                }

                // Detach and delete SERVERPICKER_PLUS ONLY if zero rules remain inside the chain
                (int postExit, string postStdOut, string postErr) = await InspectChainOutputAsync(cancellationToken);
                if (postExit == 0)
                {
                    bool hasAnyRemainingRules = postStdOut
                        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Any(l => l.StartsWith($"-A {FirewallOwnershipService.LinuxChainName}", StringComparison.Ordinal));

                    if (!hasAnyRemainingRules)
                    {
                        await DetachAndDeleteChainAsync(cancellationToken);
                    }
                    else
                    {
                        errors.Add(new FirewallItemError(
                            FirewallOwnershipService.LinuxChainName,
                            "Chain contains non-ServerPicker+ rules and was preserved instead of flushed."));
                    }
                }
                else if (!IsMissingChainError(postErr))
                {
                    errors.Add(new FirewallItemError(FirewallOwnershipService.LinuxChainName, postErr));
                }

                return new FirewallCleanupResult
                {
                    Succeeded = errors.Count == 0,
                    RemovedCount = removedNames.Count,
                    AlreadyAbsentCount = existing.Count == 0 && errors.Count == 0 ? 1 : 0,
                    FailedCount = errors.Count,
                    RemovedRuleNames = removedNames,
                    Errors = errors
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _loggerService.LogErrorAsync("Failed during application-scoped Linux firewall cleanup", ex.Message);
                return new FirewallCleanupResult
                {
                    Succeeded = false,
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
                int removedCount = 0;
                int alreadyAbsent = 0;
                var removedNames = new List<string>();
                var errors = new List<FirewallItemError>();

                foreach (string name in ruleNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!name.StartsWith(FirewallOwnershipService.LinuxCommentPrefix, StringComparison.Ordinal))
                    {
                        alreadyAbsent++;
                        continue;
                    }

                    bool removed = await RemoveRulesMatchingCommentAsync(name, cancellationToken);
                    if (removed)
                    {
                        removedCount++;
                        removedNames.Add(name);
                    }
                    else
                    {
                        alreadyAbsent++;
                    }
                }

                return new FirewallCleanupResult
                {
                    Succeeded = errors.Count == 0,
                    RemovedCount = removedCount,
                    AlreadyAbsentCount = alreadyAbsent,
                    RemovedRuleNames = removedNames,
                    Errors = errors
                };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public async Task<bool> IsFirewallAvailableAsync(CancellationToken cancellationToken = default)
        {
            (int exitCode, _, _) = await RunIptablesAsync(["--version"], cancellationToken);
            return exitCode == 0;
        }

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
                    ? "Failed to remove all ServerPicker+ iptables rules."
                    : detail);
            }

            await _loggerService.LogInfoAsync($"Application-scoped iptables cleanup removed {cleanup.RemovedCount} rule(s).");

            await _messageBoxService.ShowMessageBoxAsync(
                _localizationService.GetLocaleValue("MessageBoxInfoTitle"),
                _localizationService.GetLocaleValue("FirewallResetSuccessDialogue"),
                Icon.Success);
        }

        private async Task<bool> EnsureOwnedChainAsync(CancellationToken cancellationToken)
        {
            // Check if chain exists
            (int listExit, _, _) = await RunIptablesAsync(["-L", FirewallOwnershipService.LinuxChainName, "-n"], cancellationToken);
            if (listExit != 0)
            {
                (int newExit, _, string err) = await RunIptablesAsync(["-N", FirewallOwnershipService.LinuxChainName], cancellationToken);
                if (newExit != 0)
                {
                    await _loggerService.LogWarningAsync($"Unable to create iptables chain {FirewallOwnershipService.LinuxChainName}: {err}");
                    return false;
                }
            }

            // Ensure INPUT jumps to SERVERPICKER_PLUS
            (int checkJumpExit, _, _) = await RunIptablesAsync(["-C", "INPUT", "-j", FirewallOwnershipService.LinuxChainName], cancellationToken);
            if (checkJumpExit != 0)
            {
                (int addJumpExit, _, string err) = await RunIptablesAsync(["-I", "INPUT", "1", "-j", FirewallOwnershipService.LinuxChainName], cancellationToken);
                if (addJumpExit != 0)
                {
                    await _loggerService.LogWarningAsync($"Unable to hook iptables chain {FirewallOwnershipService.LinuxChainName} into INPUT: {err}");
                    return false;
                }
            }

            return true;
        }

        private async Task DetachAndDeleteChainAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                (int checkExit, _, _) = await RunIptablesAsync(["-C", "INPUT", "-j", FirewallOwnershipService.LinuxChainName], cancellationToken);
                if (checkExit != 0)
                {
                    break;
                }

                (int delExit, _, _) = await RunIptablesAsync(["-D", "INPUT", "-j", FirewallOwnershipService.LinuxChainName], cancellationToken);
                if (delExit != 0)
                {
                    break;
                }
            }

            await RunIptablesAsync(["-X", FirewallOwnershipService.LinuxChainName], cancellationToken);
        }

        private Task<(int ExitCode, string StdOut, string StdErr)> InspectChainOutputAsync(CancellationToken cancellationToken)
            => RunIptablesAsync(["-S", FirewallOwnershipService.LinuxChainName], cancellationToken);

        private static bool IsMissingChainError(string stdErr)
            => !string.IsNullOrWhiteSpace(stdErr) &&
               (stdErr.Contains("No chain/target/match by that name", StringComparison.OrdinalIgnoreCase) ||
                stdErr.Contains("does not exist", StringComparison.OrdinalIgnoreCase));

        private async Task<FirewallInspectionResult> InspectOwnedChainWithStatusAsync(CancellationToken cancellationToken)
        {
            (int exitCode, string stdOut, string stdErr) = await InspectChainOutputAsync(cancellationToken);
            if (exitCode != 0)
            {
                if (IsMissingChainError(stdErr))
                {
                    (int inputCheckExit, _, string inputErr) = await RunIptablesAsync(["-L", "INPUT", "-n"], cancellationToken);
                    if (inputCheckExit == 0)
                    {
                        return new FirewallInspectionResult
                        {
                            Succeeded = true,
                            IsFirewallAvailable = true,
                            Rules = []
                        };
                    }

                    return new FirewallInspectionResult
                    {
                        Succeeded = false,
                        IsFirewallAvailable = false,
                        ErrorMessage = string.IsNullOrWhiteSpace(inputErr) ? $"iptables exited with {inputCheckExit}." : inputErr
                    };
                }

                return new FirewallInspectionResult
                {
                    Succeeded = false,
                    IsFirewallAvailable = false,
                    ErrorMessage = string.IsNullOrWhiteSpace(stdErr) ? $"iptables exited with {exitCode}." : stdErr
                };
            }

            if (string.IsNullOrWhiteSpace(stdOut))
            {
                return new FirewallInspectionResult { Succeeded = true, IsFirewallAvailable = true, Rules = [] };
            }

            var rules = new List<FirewallOwnershipRule>();
            foreach (string line in stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!line.StartsWith($"-A {FirewallOwnershipService.LinuxChainName}", StringComparison.Ordinal) ||
                    !line.Contains("-j DROP", StringComparison.Ordinal))
                {
                    continue;
                }

                Match commentMatch = CommentRegex().Match(line);
                if (!commentMatch.Success)
                {
                    continue;
                }

                string comment = commentMatch.Groups["comment"].Value;
                if (!comment.StartsWith(FirewallOwnershipService.LinuxCommentPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                string[] parts = comment[FirewallOwnershipService.LinuxCommentPrefix.Length..].Split(':');
                if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
                {
                    continue;
                }

                string gameId = parts[0];
                string serverKey = parts[1];
                if (!string.Equals(comment, _ownershipService.BuildLinuxComment(gameId, serverKey), StringComparison.Ordinal))
                {
                    continue;
                }

                Match ipMatch = SourceIpRegex().Match(line);
                IReadOnlyList<string> ips = ipMatch.Success
                    ? _ownershipService.ValidateAndNormalizeIpv4Addresses(ipMatch.Groups["src"].Value.Split(','))
                    : [];

                if (ips.Count == 0)
                {
                    continue;
                }

                rules.Add(new FirewallOwnershipRule
                {
                    RuleName = comment,
                    RuleGroup = FirewallOwnershipService.RuleGroupName,
                    Description = line,
                    Origin = FirewallRuleOrigin.ServerPickerPlus,
                    GameId = gameId,
                    ServerKey = serverKey,
                    RemoteAddresses = ips,
                    IsEnabled = true,
                    PlatformIdentifier = "iptables"
                });
            }

            return new FirewallInspectionResult
            {
                Succeeded = true,
                IsFirewallAvailable = true,
                Rules = rules
            };
        }

        private async Task<bool> RemoveRulesMatchingCommentAsync(string comment, CancellationToken cancellationToken)
        {
            (int exitCode, string stdOut, _) = await InspectChainOutputAsync(cancellationToken);
            if (exitCode != 0 || string.IsNullOrWhiteSpace(stdOut))
            {
                return false;
            }

            bool removedAny = false;
            foreach (string line in stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!line.StartsWith($"-A {FirewallOwnershipService.LinuxChainName}", StringComparison.Ordinal))
                {
                    continue;
                }

                Match commentMatch = CommentRegex().Match(line);
                if (!commentMatch.Success || !string.Equals(commentMatch.Groups["comment"].Value, comment, StringComparison.Ordinal))
                {
                    continue;
                }

                Match ipMatch = SourceIpRegex().Match(line);
                if (!ipMatch.Success)
                {
                    continue;
                }

                (int delExit, _, _) = await RunIptablesAsync(
                    ["-D", FirewallOwnershipService.LinuxChainName, "-s", ipMatch.Groups["src"].Value, "-m", "comment", "--comment", comment, "-j", "DROP"],
                    cancellationToken);
                if (delExit == 0)
                {
                    removedAny = true;
                }
            }

            return removedAny;
        }

        private async Task<(int ExitCode, string StdOut, string StdErr)> RunIptablesAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken)
        {
            if (_commandRunnerOverride != null)
            {
                return await _commandRunnerOverride(args, cancellationToken);
            }

            using Process process = _processService.CreateProcess("sudo");
            process.StartInfo.ArgumentList.Add("iptables");
            foreach (string arg in args)
            {
                process.StartInfo.ArgumentList.Add(arg);
            }

            process.Start();
            Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            string stdOut = (await stdOutTask).Trim();
            string stdErr = (await stdErrTask).Trim();
            return (process.ExitCode, stdOut, stdErr);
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
