using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Accounts;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;

namespace Pitchdex.Application.Workspaces;

/// <summary>
/// The workspace side of deleting a founder's login. A workspace nobody else uses goes with
/// them: its accounts are unlinked at the provider, then the workspace is deleted and the
/// database removes everything in it (leads, accounts, messages, campaigns, enrollments,
/// meetings, profile views, members). A workspace shared with teammates stays theirs, accounts
/// included; only the founder's membership goes. The caller deletes the login itself.
/// <para>
/// This runs outside the signed-in workspace, by user, so it reads past the workspace filter.
/// </para>
/// </summary>
public sealed class LeaveWorkspacesHandler(IAppDbContext db, IAccountProvider provider)
{
    /// <summary>
    /// Unlinks, at the provider, every account in the workspaces only this founder uses, so none
    /// keeps syncing or being billed once they're gone. Runs before anything is deleted: if the
    /// provider fails, nothing is lost and the founder can try again. Accounts already unlinked
    /// count as done, so trying again is safe.
    /// </summary>
    public async Task UnlinkAccountsAsync(Guid userId, CancellationToken ct)
    {
        var (sole, _) = await WorkspacesAsync(userId, ct);
        var accounts = await db.ConnectedAccounts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => sole.Contains(a.WorkspaceId))
            .ToListAsync(ct);

        foreach (var account in accounts)
        {
            await DisconnectAccountHandler.UnlinkAsync(provider, account, ct);
        }
    }

    /// <summary>
    /// Deletes the workspaces only this founder uses, and their membership of shared ones.
    /// Straight to the database, so nothing is left tracked for deleting the login to trip over.
    /// </summary>
    public async Task LeaveAsync(Guid userId, CancellationToken ct)
    {
        var (sole, shared) = await WorkspacesAsync(userId, ct);

        await db.WorkspaceMembers
            .Where(m => m.UserId == userId && shared.Contains(m.WorkspaceId))
            .ExecuteDeleteAsync(ct);

        await db.Workspaces.Where(w => sole.Contains(w.Id)).ExecuteDeleteAsync(ct);
    }

    /// <summary>The founder's workspaces: the ones only they use, and the ones they share.</summary>
    private async Task<(List<Guid> Sole, List<Guid> Shared)> WorkspacesAsync(Guid userId, CancellationToken ct)
    {
        var workspaces = await db.WorkspaceMembers
            .Where(m => m.UserId == userId)
            .Select(m => new
            {
                m.WorkspaceId,
                Shared = db.WorkspaceMembers.Any(other => other.WorkspaceId == m.WorkspaceId && other.UserId != userId),
            })
            .ToListAsync(ct);

        return (
            workspaces.Where(w => !w.Shared).Select(w => w.WorkspaceId).ToList(),
            workspaces.Where(w => w.Shared).Select(w => w.WorkspaceId).ToList());
    }
}
