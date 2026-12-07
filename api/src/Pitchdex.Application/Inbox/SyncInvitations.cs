using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;
using Pitchdex.Domain.Campaigns;
using Pitchdex.Domain.Messages;

namespace Pitchdex.Application.Inbox;

public sealed record InvitationSyncResult(int AccountsChecked, int Accepted);

/// <summary>
/// Finds out which connection requests leads have accepted. LinkedIn doesn't announce it
/// promptly, so each LinkedIn account with requests still pending has its newest connections
/// read, and any pending lead found among them is marked accepted.
/// </summary>
public sealed class SyncInvitationsHandler(
    IAppDbContext db,
    ILinkedInChannel linkedIn,
    TimeProvider clock,
    ILogger<SyncInvitationsHandler> logger)
{
    /// <summary>How often the background check reads an account's connections. Each read costs LinkedIn calls.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Connections read per account. Recent acceptances are near the top, and reading more
    /// costs LinkedIn calls, so this stays modest.
    /// </summary>
    private const int ConnectionsChecked = 300;

    /// <summary>
    /// Connection requests still waiting for an answer. Requests older than the acceptance
    /// window no longer hold up a sequence, so they aren't checked.
    /// </summary>
    public static Expression<Func<Message, bool>> Pending(DateTimeOffset now)
    {
        var since = now - SendingLimits.InvitationAcceptanceWindow - TimeSpan.FromDays(7);
        return m => m.Kind == MessageKind.LinkedInInvitation &&
            m.Direction == MessageDirection.Outbound &&
            m.AcceptedAt == null &&
            m.LeadId != null &&
            m.SentAt > since;
    }

    /// <summary>Every account with requests pending: the founder asked to check now.</summary>
    public Task<InvitationSyncResult> Handle(CancellationToken ct) => CheckAsync(checkedBefore: null, ct);

    /// <summary>The background check: only accounts not checked within <see cref="Interval"/>.</summary>
    public Task<InvitationSyncResult> HandleDue(CancellationToken ct) => CheckAsync(clock.GetUtcNow() - Interval, ct);

    private async Task<InvitationSyncResult> CheckAsync(DateTimeOffset? checkedBefore, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var pending = await db.Messages
            .Where(Pending(now))
            .Join(db.Leads, m => m.LeadId, l => l.Id, (m, l) => new { Message = m, l.LinkedInProviderId, l.LinkedInUrl })
            .ToListAsync(ct);

        if (pending.Count == 0)
        {
            return new InvitationSyncResult(0, 0);
        }

        var accountIds = pending.Select(p => p.Message.AccountId).Distinct().ToList();
        var accounts = await db.ConnectedAccounts
            .Where(a => accountIds.Contains(a.Id) && a.Status == AccountStatus.Connected)
            .Where(a => checkedBefore == null || a.InvitationsCheckedAt == null || a.InvitationsCheckedAt < checkedBefore)
            .ToListAsync(ct);

        var accepted = 0;
        foreach (var account in accounts)
        {
            IReadOnlyList<LinkedInConnection> connections;
            try
            {
                connections = await linkedIn.ListRecentConnectionsAsync(account.ExternalId, ConnectionsChecked, ct);
            }
            catch (ProviderException ex)
            {
                // One broken account shouldn't stop the others from being checked.
                logger.LogWarning(ex, "Invitation check failed for account {AccountId}", account.Id);
                continue;
            }

            account.InvitationsCheckedAt = now;

            var providerIds = connections.Select(c => c.ProviderId).ToHashSet(StringComparer.Ordinal);
            var publicIds = connections
                .Select(c => c.PublicIdentifier)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var invitation in pending.Where(p => p.Message.AccountId == account.Id))
            {
                var connected =
                    (invitation.LinkedInProviderId is { } providerId && providerIds.Contains(providerId)) ||
                    (LinkedInProfile.PublicIdentifier(invitation.LinkedInUrl) is { } publicId && publicIds.Contains(publicId));

                if (connected)
                {
                    // When it was noticed, not when it happened: LinkedIn doesn't say reliably.
                    invitation.Message.AcceptedAt = now;
                    accepted++;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        return new InvitationSyncResult(accounts.Count, accepted);
    }
}
