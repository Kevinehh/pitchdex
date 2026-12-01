using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;

namespace Pitchdex.Application.Accounts;

/// <summary>
/// Brings every known account up to date with the provider: name, address and status, and
/// Disconnected for ones the provider no longer has. It never adds accounts: a new account
/// joins a workspace only through <see cref="AddConnectedAccountHandler"/>, which knows whose
/// it is. Runs in the background for all workspaces, and when a founder presses Refresh.
/// </summary>
public sealed class SyncAccountsHandler(
    IAppDbContext db,
    IAccountProvider provider,
    WorkspaceContext workspace,
    TimeProvider clock)
{
    public async Task<IReadOnlyList<AccountDto>> Handle(CancellationToken ct)
    {
        var accounts = await provider.ListAccountsAsync(ct);
        var remote = accounts.ToDictionary(a => a.ExternalId);
        var moved = accounts
            .Where(a => a.PreviousExternalId is not null)
            .DistinctBy(a => a.PreviousExternalId)
            .ToDictionary(a => a.PreviousExternalId!);

        // Every workspace's accounts: the provider's list covers them all in one call.
        var known = await db.ConnectedAccounts.IgnoreQueryFilters().ToListAsync(ct);
        var knownIds = known.Select(a => a.ExternalId).ToHashSet();
        foreach (var account in known)
        {
            if (remote.TryGetValue(account.ExternalId, out var latest))
            {
                AddConnectedAccountHandler.Apply(account, latest);
            }
            else if (moved.TryGetValue(account.ExternalId, out var copy) && knownIds.Add(copy.ExternalId))
            {
                // The provider gave this account a new id, so it carries on with its limits and history.
                account.ExternalId = copy.ExternalId;
                AddConnectedAccountHandler.Apply(account, copy);
            }
            else
            {
                account.Status = AccountStatus.Disconnected;
            }
        }

        await db.SaveChangesAsync(ct);

        // What the founder who pressed Refresh sees: their own accounts only.
        var mine = known.Where(a => a.WorkspaceId == workspace.Id).ToList();
        return await AccountQueries.ToDtosAsync(db, mine, clock.GetUtcNow(), ct);
    }
}
