using Microsoft.AspNetCore.Identity;
using Pitchdex.Application.Workspaces;
using Pitchdex.Infrastructure.Persistence;

namespace Pitchdex.Infrastructure.Identity;

/// <summary>
/// Deletes a founder's login for good, for "Delete my account" and privacy requests. Their
/// workspace goes too unless teammates share it (see <see cref="LeaveWorkspacesHandler"/>),
/// and the database removes the login's claims, logins and tokens with it.
/// </summary>
public sealed class UserDeletion(UserManager<AppUser> users, AppDbContext db, LeaveWorkspacesHandler workspaces)
{
    public async Task DeleteAsync(AppUser user, CancellationToken ct)
    {
        // Outside the transaction: it calls the provider, and a failure there leaves everything in place.
        await workspaces.UnlinkAccountsAsync(user.Id, ct);

        // The workspace and the login go together, or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await workspaces.LeaveAsync(user.Id, ct);

        var deleted = await users.DeleteAsync(user);
        if (!deleted.Succeeded)
        {
            throw new InvalidOperationException(
                $"Couldn't delete user {user.Id}: {string.Join(" ", deleted.Errors.Select(e => e.Description))}");
        }

        await transaction.CommitAsync(ct);
    }
}
