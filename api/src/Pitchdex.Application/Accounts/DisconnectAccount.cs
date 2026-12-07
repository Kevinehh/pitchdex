using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;

namespace Pitchdex.Application.Accounts;

/// <summary>
/// Disconnects one of the workspace's accounts: unlinks it at the provider, so it stops syncing
/// and stops being billed, then removes it from Pitchdex. The database takes its messages and
/// profile views with it, and campaigns that sent from it are left without a sender, so their
/// steps wait until the founder chooses another account.
/// </summary>
public sealed class DisconnectAccountHandler(IAppDbContext db, IAccountProvider provider)
{
    public async Task Handle(Guid accountId, CancellationToken ct)
    {
        var account = await db.ConnectedAccounts.FirstOrDefaultAsync(a => a.Id == accountId, ct)
            ?? throw new NotFoundException("That account isn't connected.");

        // The provider first: if it fails, the account stays in Pitchdex and the founder can try again.
        await UnlinkAsync(provider, account, ct);

        db.ConnectedAccounts.Remove(account);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Unlinks the account at the provider. One marked Disconnected is already gone there,
    /// so the provider isn't asked.
    /// </summary>
    internal static Task UnlinkAsync(IAccountProvider provider, ConnectedAccount account, CancellationToken ct) =>
        account.Status == AccountStatus.Disconnected
            ? Task.CompletedTask
            : provider.RemoveAccountAsync(account.ExternalId, ct);
}
