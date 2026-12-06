using System;
using System.Collections.Generic;

namespace ServerPickerX.Models
{
    public enum ServerReachability
    {
        Unknown,
        Probing,
        Reachable,
        Unreachable
    }

    public enum ServerFirewallState
    {
        Unknown,
        Unblocked,
        Blocked,
        Partial,
        OperationInProgress
    }

    public enum FirewallRuleOrigin
    {
        ServerPickerPlus,
        LegacyServerPickerX,
        ThirdParty
    }

    public sealed record FirewallOwnershipRule
    {
        public string RuleName { get; init; } = string.Empty;
        public string RuleGroup { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public FirewallRuleOrigin Origin { get; init; }
        public string GameId { get; init; } = string.Empty;
        public string GameMode { get; init; } = string.Empty;
        public string ServerKey { get; init; } = string.Empty;
        public IReadOnlyList<string> RemoteAddresses { get; init; } = [];
        public bool IsEnabled { get; init; }
        public string PlatformIdentifier { get; init; } = string.Empty;
    }

    public sealed record FirewallItemError(
        string ItemKey,
        string Message
    );

    public sealed record FirewallOperationResult
    {
        public bool Succeeded { get; init; }
        public int AttemptedCount { get; init; }
        public int SucceededCount { get; init; }
        public bool StateVerified { get; init; } = true;
        public IReadOnlyList<FirewallItemError> FailedItems { get; init; } = [];
        public IReadOnlyList<string> Warnings { get; init; } = [];
        public string ErrorMessage { get; init; } = string.Empty;
    }

    public sealed record FirewallInspectionResult
    {
        public bool Succeeded { get; init; }
        public bool IsFirewallAvailable { get; init; } = true;
        public IReadOnlyList<FirewallOwnershipRule> Rules { get; init; } = [];
        public string ErrorMessage { get; init; } = string.Empty;
    }

    public enum CleanupCategoryStatus
    {
        Removed,
        AlreadyAbsent,
        Skipped,
        Failed,
        RestartRequired
    }

    public sealed record FirewallCleanupResult
    {
        public bool Succeeded { get; init; }
        public int RemovedCount { get; init; }
        public int AlreadyAbsentCount { get; init; }
        public int FailedCount { get; init; }
        public IReadOnlyList<string> RemovedRuleNames { get; init; } = [];
        public IReadOnlyList<FirewallOwnershipRule> AmbiguousLegacyRules { get; init; } = [];
        public IReadOnlyList<FirewallItemError> Errors { get; init; } = [];
    }
}
