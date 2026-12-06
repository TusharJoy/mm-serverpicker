using MsBox.Avalonia.Enums;
using ServerPickerX.Helpers;
using ServerPickerX.Models;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.SystemFirewalls
{
    public class WindowsFirewallService : ISystemFirewallService
    {
        private readonly ILoggerService _loggerService;
        private readonly ILocalizationService _localizationService;
        private readonly IMessageBoxService _messageBoxService;
        private readonly IWindowsFirewallPolicyAdapter _policyAdapter;
        private readonly IFirewallOwnershipService _ownershipService;
        private readonly SemaphoreSlim _operationLock = new(1, 1);

        public WindowsFirewallService(
            ILoggerService loggerService,
            ILocalizationService localizationService,
            IMessageBoxService messageBoxService,
            IWindowsFirewallPolicyAdapter policyAdapter,
            IFirewallOwnershipService ownershipService)
        {
            _loggerService = loggerService;
            _localizationService = localizationService;
            _messageBoxService = messageBoxService;
            _policyAdapter = policyAdapter;
            _ownershipService = ownershipService;
        }

        public async Task BlockServersAsync(ObservableCollection<ServerModel> serverModels)
        {
            FirewallOperationResult result = await BlockServersAsync("default", "Default", serverModels.ToList());
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "One or more servers failed to block."
                    : result.ErrorMessage);
            }
        }

        public async Task UnblockServersAsync(ObservableCollection<ServerModel> serverModels)
        {
            FirewallOperationResult result = await UnblockServersAsync("default", "Default", serverModels.ToList());
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorMessage)
                    ? "One or more servers failed to unblock."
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
                    return new FirewallOperationResult { Succeeded = true, AttemptedCount = 0, SucceededCount = 0, StateVerified = true };
                }

                if (!_policyAdapter.IsFirewallAvailable())
                {
                    string msg = $"Block servers failed: Windows Firewall COM interface is unavailable (elevation or firewall service may be disabled). See log: {AppPaths.GetLogFilePath()}";
                    await _loggerService.LogErrorAsync("Block servers aborted", msg);
                    return new FirewallOperationResult
                    {
                        Succeeded = false,
                        AttemptedCount = servers.Count,
                        StateVerified = false,
                        ErrorMessage = msg
                    };
                }

                Dictionary<string, WindowsFirewallRuleEntry> existingByName = _policyAdapter.GetAllRules()
                    .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                var failedItems = new List<FirewallItemError>();
                var attemptedRuleNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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

                    string ruleName = _ownershipService.BuildRuleName(gameId, serverKey);

                    // Fail closed if a colliding rule exists with non-owned/unverifiable or manually disabled state
                    if (existingByName.TryGetValue(ruleName, out WindowsFirewallRuleEntry? existingEntry))
                    {
                        bool isOwned = _ownershipService.TryParseOwnedRule(
                            existingEntry.Name,
                            existingEntry.Grouping,
                            existingEntry.Description,
                            SplitAddresses(existingEntry.RemoteAddresses),
                            existingEntry.Enabled,
                            existingEntry.IsOutboundBlock,
                            out FirewallOwnershipRule? existingOwned);

                        if (!isOwned || existingOwned == null)
                        {
                            string conflictMsg = "Existing firewall rule with matching name failed ownership verification and was preserved.";
                            await _loggerService.LogWarningAsync($"Preserving colliding non-owned rule '{ruleName}' while blocking '{serverKey}'.");
                            failedItems.Add(new FirewallItemError(serverKey, conflictMsg));
                            continue;
                        }

                        if (!existingOwned.IsEnabled)
                        {
                            string disabledMsg = "Existing ServerPicker+ rule is manually disabled in Windows Firewall and was preserved.";
                            await _loggerService.LogWarningAsync($"Preserving disabled owned rule '{ruleName}' while blocking '{serverKey}'.");
                            failedItems.Add(new FirewallItemError(serverKey, disabledMsg));
                            continue;
                        }
                    }

                    string groupName = _ownershipService.BuildRuleGroup();
                    string description = _ownershipService.BuildRuleDescription(gameId, gameMode, serverKey);

                    try
                    {
                        _policyAdapter.AddOrReplaceOutboundBlockRule(new WindowsFirewallRuleEntry
                        {
                            Name = ruleName,
                            Grouping = groupName,
                            Description = description,
                            RemoteAddresses = string.Join(",", validIps),
                            Enabled = true,
                            IsOutboundBlock = true
                        });

                        attemptedRuleNames[serverKey] = ruleName;
                    }
                    catch (Exception ex)
                    {
                        string detail = FormatExceptionDetail(ex);
                        await _loggerService.LogErrorAsync($"Failed to add firewall rule for '{serverKey}' ({ruleName})", detail);
                        failedItems.Add(new FirewallItemError(serverKey, detail));
                    }
                }

                // Re-inspect rules to confirm newly applied rules are actually present and enabled
                bool stateVerified = false;
                int succeededCount = attemptedRuleNames.Count;
                try
                {
                    HashSet<string> verifiedActive = InspectOwnedRulesInternal(includeLegacy: false)
                        .Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled)
                        .Select(r => r.RuleName)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    stateVerified = true;
                    succeededCount = 0;
                    foreach ((string serverKey, string ruleName) in attemptedRuleNames)
                    {
                        if (verifiedActive.Contains(ruleName))
                        {
                            succeededCount++;
                        }
                        else
                        {
                            failedItems.Add(new FirewallItemError(serverKey, "Rule was not found during post-write verification."));
                        }
                    }
                }
                catch (Exception ex)
                {
                    await _loggerService.LogWarningAsync($"Post-block verification could not re-read firewall state: {FormatExceptionDetail(ex)}");
                }

                bool allSucceeded = failedItems.Count == 0 && stateVerified;
                return new FirewallOperationResult
                {
                    Succeeded = allSucceeded,
                    AttemptedCount = servers.Count,
                    SucceededCount = succeededCount,
                    StateVerified = stateVerified,
                    FailedItems = failedItems,
                    ErrorMessage = allSucceeded
                        ? string.Empty
                        : FormatOperationError("Block servers", servers.Count, succeededCount, failedItems, stateVerified)
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string detail = FormatExceptionDetail(ex);
                await _loggerService.LogErrorAsync("Failed to block servers in Windows Firewall", detail);
                return new FirewallOperationResult
                {
                    Succeeded = false,
                    AttemptedCount = servers.Count,
                    StateVerified = false,
                    FailedItems = [new FirewallItemError(gameMode, detail)],
                    ErrorMessage = $"Block servers failed: {detail} Log: {AppPaths.GetLogFilePath()}"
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
                    return new FirewallOperationResult { Succeeded = true, AttemptedCount = 0, SucceededCount = 0, StateVerified = true };
                }

                if (!_policyAdapter.IsFirewallAvailable())
                {
                    string msg = $"Unblock servers failed: Windows Firewall COM interface is unavailable. See log: {AppPaths.GetLogFilePath()}";
                    await _loggerService.LogErrorAsync("Unblock servers aborted", msg);
                    return new FirewallOperationResult
                    {
                        Succeeded = false,
                        AttemptedCount = servers.Count,
                        StateVerified = false,
                        ErrorMessage = msg
                    };
                }

                // Only target rules verified as ServerPicker+-owned and enabled; preserve disabled or unrelated rules
                IReadOnlyList<FirewallOwnershipRule> verifiedOwned = InspectOwnedRulesInternal(includeLegacy: false)
                    .Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled)
                    .ToList();

                var ownedByName = verifiedOwned.ToDictionary(rule => rule.RuleName, rule => rule, StringComparer.OrdinalIgnoreCase);

                var failedItems = new List<FirewallItemError>();
                var removedTargets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

                foreach (ServerModel server in servers)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string serverKey = GetServerKey(server);
                    string canonicalRuleName = _ownershipService.BuildRuleName(gameId, serverKey);

                    try
                    {
                        var namesToRemove = new List<string>();
                        if (ownedByName.ContainsKey(canonicalRuleName))
                        {
                            namesToRemove.Add(canonicalRuleName);
                        }
                        else
                        {
                            foreach (FirewallOwnershipRule candidate in verifiedOwned.Where(r =>
                                         r.GameId.Equals(gameId, StringComparison.OrdinalIgnoreCase) &&
                                         r.ServerKey.Equals(serverKey, StringComparison.OrdinalIgnoreCase)))
                            {
                                namesToRemove.Add(candidate.RuleName);
                            }
                        }

                        var actuallyRemoved = new List<string>();
                        foreach (string name in namesToRemove.Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            _policyAdapter.RemoveRuleByName(name);
                            actuallyRemoved.Add(name);
                        }

                        removedTargets[serverKey] = actuallyRemoved;
                    }
                    catch (Exception ex)
                    {
                        string detail = FormatExceptionDetail(ex);
                        await _loggerService.LogErrorAsync($"Failed to remove firewall rule for '{serverKey}'", detail);
                        failedItems.Add(new FirewallItemError(serverKey, detail));
                    }
                }

                // Verify removed rules no longer exist
                bool stateVerified = false;
                int succeededCount = removedTargets.Count;
                try
                {
                    HashSet<string> remainingActive = InspectOwnedRulesInternal(includeLegacy: false)
                        .Where(r => r.Origin == FirewallRuleOrigin.ServerPickerPlus && r.IsEnabled)
                        .Select(r => r.RuleName)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    stateVerified = true;
                    succeededCount = 0;
                    foreach ((string serverKey, List<string> targetNames) in removedTargets)
                    {
                        if (targetNames.Any(remainingActive.Contains))
                        {
                            failedItems.Add(new FirewallItemError(serverKey, "Rule remained present in Windows Firewall after removal attempt."));
                        }
                        else
                        {
                            succeededCount++;
                        }
                    }
                }
                catch (Exception ex)
                {
                    await _loggerService.LogWarningAsync($"Post-unblock verification could not re-read firewall state: {FormatExceptionDetail(ex)}");
                }

                bool allUnblocked = failedItems.Count == 0 && stateVerified;
                return new FirewallOperationResult
                {
                    Succeeded = allUnblocked,
                    AttemptedCount = servers.Count,
                    SucceededCount = succeededCount,
                    StateVerified = stateVerified,
                    FailedItems = failedItems,
                    ErrorMessage = allUnblocked
                        ? string.Empty
                        : FormatOperationError("Unblock servers", servers.Count, succeededCount, failedItems, stateVerified)
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string detail = FormatExceptionDetail(ex);
                await _loggerService.LogErrorAsync("Failed to unblock servers in Windows Firewall", detail);
                return new FirewallOperationResult
                {
                    Succeeded = false,
                    AttemptedCount = servers.Count,
                    StateVerified = false,
                    FailedItems = [new FirewallItemError(gameMode, detail)],
                    ErrorMessage = $"Unblock servers failed: {detail} Log: {AppPaths.GetLogFilePath()}"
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
                if (!_policyAdapter.IsFirewallAvailable())
                {
                    return new FirewallInspectionResult
                    {
                        Succeeded = false,
                        IsFirewallAvailable = false,
                        ErrorMessage = "Windows Firewall COM interface is unavailable."
                    };
                }

                List<FirewallOwnershipRule> rules = InspectOwnedRulesInternal(includeLegacy);
                return new FirewallInspectionResult
                {
                    Succeeded = true,
                    IsFirewallAvailable = true,
                    Rules = rules
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string detail = FormatExceptionDetail(ex);
                await _loggerService.LogErrorAsync("Failed to inspect Windows Firewall owned rules", detail);
                return new FirewallInspectionResult
                {
                    Succeeded = false,
                    IsFirewallAvailable = true,
                    ErrorMessage = detail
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
                if (!_policyAdapter.IsFirewallAvailable())
                {
                    return new FirewallCleanupResult
                    {
                        Succeeded = false,
                        Errors = [new FirewallItemError("Firewall", "Windows Firewall COM interface is unavailable.")]
                    };
                }

                IReadOnlyList<FirewallOwnershipRule> detected = InspectOwnedRulesInternal(includeLegacy: true);
                var targets = new List<FirewallOwnershipRule>();
                var ambiguousLegacy = new List<FirewallOwnershipRule>();

                foreach (FirewallOwnershipRule rule in detected)
                {
                    if (rule.Origin == FirewallRuleOrigin.ServerPickerPlus)
                    {
                        // Preserve manually disabled owned rules cleanly
                        if (rule.IsEnabled)
                        {
                            targets.Add(rule);
                        }
                    }
                    else if (rule.Origin == FirewallRuleOrigin.LegacyServerPickerX)
                    {
                        if (includeLegacy && rule.IsEnabled && rule.PlatformIdentifier == "LegacyVerified")
                        {
                            targets.Add(rule);
                        }
                        else
                        {
                            ambiguousLegacy.Add(rule);
                        }
                    }
                }

                if (targets.Count == 0)
                {
                    return new FirewallCleanupResult
                    {
                        Succeeded = true,
                        AlreadyAbsentCount = 1,
                        AmbiguousLegacyRules = ambiguousLegacy
                    };
                }

                var removed = new List<string>();
                var errors = new List<FirewallItemError>();

                foreach (FirewallOwnershipRule target in targets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (_policyAdapter.RemoveRuleByName(target.RuleName))
                        {
                            removed.Add(target.RuleName);
                        }
                    }
                    catch (Exception ex)
                    {
                        string detail = FormatExceptionDetail(ex);
                        await _loggerService.LogErrorAsync($"Failed to remove owned rule '{target.RuleName}'", detail);
                        errors.Add(new FirewallItemError(target.RuleName, detail));
                    }
                }

                // Verify removal by inspecting remaining rules
                HashSet<string> stillPresent = InspectOwnedRulesInternal(includeLegacy)
                    .Where(r => r.IsEnabled)
                    .Select(r => r.RuleName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (string name in removed.Where(stillPresent.Contains))
                {
                    errors.Add(new FirewallItemError(name, "Rule remained present after removal attempt."));
                }

                return new FirewallCleanupResult
                {
                    Succeeded = errors.Count == 0,
                    RemovedCount = removed.Count(name => !stillPresent.Contains(name)),
                    FailedCount = errors.Count,
                    RemovedRuleNames = removed.Where(name => !stillPresent.Contains(name)).ToList(),
                    AmbiguousLegacyRules = ambiguousLegacy,
                    Errors = errors
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string detail = FormatExceptionDetail(ex);
                await _loggerService.LogErrorAsync("Failed during application-scoped Windows Firewall cleanup", detail);
                return new FirewallCleanupResult
                {
                    Succeeded = false,
                    Errors = [new FirewallItemError("Cleanup", detail)]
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
                if (ruleNames.Count == 0)
                {
                    return new FirewallCleanupResult { Succeeded = true, AlreadyAbsentCount = 0 };
                }

                if (!_policyAdapter.IsFirewallAvailable())
                {
                    return new FirewallCleanupResult
                    {
                        Succeeded = false,
                        Errors = [new FirewallItemError("Firewall", "Windows Firewall COM interface is unavailable.")]
                    };
                }

                // Only permit removing rules verified as enabled ServerPicker+ rules or verified enabled legacy rules
                HashSet<string> allowedNames = InspectOwnedRulesInternal(includeLegacy: true)
                    .Where(r => r.IsEnabled &&
                                (r.Origin == FirewallRuleOrigin.ServerPickerPlus ||
                                 (r.Origin == FirewallRuleOrigin.LegacyServerPickerX && r.PlatformIdentifier == "LegacyVerified")))
                    .Select(r => r.RuleName)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var removed = new List<string>();
                int alreadyAbsent = 0;
                var errors = new List<FirewallItemError>();

                foreach (string ruleName in ruleNames.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!allowedNames.Contains(ruleName))
                    {
                        alreadyAbsent++;
                        continue;
                    }

                    try
                    {
                        if (_policyAdapter.RemoveRuleByName(ruleName))
                        {
                            removed.Add(ruleName);
                        }
                        else
                        {
                            alreadyAbsent++;
                        }
                    }
                    catch (Exception ex)
                    {
                        string detail = FormatExceptionDetail(ex);
                        await _loggerService.LogErrorAsync($"Failed to remove verified rule '{ruleName}'", detail);
                        errors.Add(new FirewallItemError(ruleName, detail));
                    }
                }

                return new FirewallCleanupResult
                {
                    Succeeded = errors.Count == 0,
                    RemovedCount = removed.Count,
                    AlreadyAbsentCount = alreadyAbsent,
                    FailedCount = errors.Count,
                    RemovedRuleNames = removed,
                    Errors = errors
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string detail = FormatExceptionDetail(ex);
                await _loggerService.LogErrorAsync("Failed during targeted Windows Firewall rule removal", detail);
                return new FirewallCleanupResult
                {
                    Succeeded = false,
                    Errors = [new FirewallItemError("RemoveRulesByNames", detail)]
                };
            }
            finally
            {
                _operationLock.Release();
            }
        }

        public Task<bool> IsFirewallAvailableAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_policyAdapter.IsFirewallAvailable());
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
                    ? "Failed to remove all application-owned firewall rules."
                    : detail);
            }

            await _loggerService.LogInfoAsync($"Application-scoped firewall cleanup removed {cleanup.RemovedCount} rule(s).");

            await _messageBoxService.ShowMessageBoxAsync(
                _localizationService.GetLocaleValue("MessageBoxInfoTitle"),
                _localizationService.GetLocaleValue("FirewallResetSuccessDialogue"),
                Icon.Success);
        }

        private List<FirewallOwnershipRule> InspectOwnedRulesInternal(bool includeLegacy)
        {
            var results = new List<FirewallOwnershipRule>();
            foreach (WindowsFirewallRuleEntry entry in _policyAdapter.GetAllRules())
            {
                IReadOnlyList<string> addresses = SplitAddresses(entry.RemoteAddresses);
                if (_ownershipService.TryParseOwnedRule(
                        entry.Name,
                        entry.Grouping,
                        entry.Description,
                        addresses,
                        entry.Enabled,
                        entry.IsOutboundBlock,
                        out FirewallOwnershipRule? ownedRule) && ownedRule != null)
                {
                    results.Add(ownedRule);
                    continue;
                }

                if (includeLegacy &&
                    _ownershipService.IsKnownLegacyRule(
                        entry.Name,
                        entry.Grouping,
                        entry.Description,
                        addresses,
                        entry.Enabled,
                        entry.IsOutboundBlock,
                        out FirewallOwnershipRule? legacyRule) && legacyRule != null)
                {
                    results.Add(legacyRule);
                }
            }

            return results;
        }

        private static string FormatExceptionDetail(Exception ex)
        {
            string msg = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message.Trim();
            return ex.HResult is not 0 and not -2146233088 and not -2147024809
                ? $"{msg} (0x{ex.HResult:X8})"
                : msg;
        }

        private static string FormatOperationError(
            string operationName,
            int attemptedCount,
            int succeededCount,
            IReadOnlyList<FirewallItemError> failedItems,
            bool stateVerified)
        {
            string progress = succeededCount > 0 && failedItems.Count > 0
                ? $"Partially completed ({succeededCount} of {attemptedCount} succeeded; {failedItems.Count} failed)."
                : $"{failedItems.Count} of {attemptedCount} failed.";

            string sample = failedItems.Count > 0
                ? string.Join("; ", failedItems.Take(2).Select(f => $"{f.ItemKey}: {f.Message}"))
                : string.Empty;
            if (failedItems.Count > 2)
            {
                sample += $"; +{failedItems.Count - 2} more";
            }

            string verifyNote = stateVerified
                ? "Firewall state verified."
                : "Resulting firewall state could not be verified.";

            string detailsPart = string.IsNullOrWhiteSpace(sample) ? verifyNote : $"{sample} ({verifyNote})";
            return $"{operationName}: {progress} {detailsPart} Log: {AppPaths.GetLogFilePath()}";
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

        private static IReadOnlyList<string> SplitAddresses(string? remoteAddresses)
        {
            if (string.IsNullOrWhiteSpace(remoteAddresses))
            {
                return [];
            }

            return remoteAddresses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
    }
}
