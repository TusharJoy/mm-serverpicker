using ServerPickerX.Models;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.SystemFirewalls
{
    public interface ISystemFirewallService
    {
        Task BlockServersAsync(ObservableCollection<ServerModel> serverModels);
        Task UnblockServersAsync(ObservableCollection<ServerModel> serverModels);
        Task ResetFirewallAsync();

        Task<FirewallOperationResult> BlockServersAsync(
            string gameId,
            string gameMode,
            IReadOnlyList<ServerModel> servers,
            CancellationToken cancellationToken = default);

        Task<FirewallOperationResult> UnblockServersAsync(
            string gameId,
            string gameMode,
            IReadOnlyList<ServerModel> servers,
            CancellationToken cancellationToken = default);

        Task<FirewallInspectionResult> InspectOwnedRulesAsync(
            bool includeLegacy = true,
            CancellationToken cancellationToken = default);

        Task<IReadOnlyList<FirewallOwnershipRule>> GetOwnedRulesAsync(
            bool includeLegacy = true,
            CancellationToken cancellationToken = default);

        Task<FirewallCleanupResult> RemoveAllOwnedRulesAsync(
            bool includeLegacy = false,
            CancellationToken cancellationToken = default);

        Task<FirewallCleanupResult> RemoveRulesByNamesAsync(
            IReadOnlyList<string> ruleNames,
            CancellationToken cancellationToken = default);

        Task<bool> IsFirewallAvailableAsync(CancellationToken cancellationToken = default);
    }
}
