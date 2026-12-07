using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;

namespace Pitchdex.Application.Inbox;

/// <param name="FailedAccounts">The names of accounts that couldn't be checked, so "nothing new" isn't claimed for them.</param>
/// <param name="AcceptedInvitations">Filled in when the founder checks by hand, which also checks invitations.</param>
public sealed record InboxSyncResult(
    int AccountsChecked,
    int NewReplies,
    IReadOnlyList<string> FailedAccounts,
    int AcceptedInvitations = 0);

/// <summary>
/// How often the background check reads each kind of account. LinkedIn is read far less often:
/// its chat list allows only about 100 requests a day per account.
/// </summary>
public sealed record InboxSchedule(TimeSpan Email, TimeSpan LinkedIn)
{
    /// <summary>Connected accounts whose last check is older than their channel's interval.</summary>
    public Expression<Func<ConnectedAccount, bool>> DueAt(DateTimeOffset now)
    {
        var email = now - Email;
        var linkedIn = now - LinkedIn;
        return a => a.Status == AccountStatus.Connected &&
            (a.LastSyncedAt == null ||
                (a.Channel == AccountChannel.LinkedIn ? a.LastSyncedAt < linkedIn : a.LastSyncedAt < email));
    }
}

/// <summary>
/// Pulls new incoming messages from connected accounts and stores the ones from leads, through
/// <see cref="ReplyRecorder"/>. With Unipile's webhook on, replies arrive as they happen and this
/// is the safety net for anything a webhook call missed; without it, this is how replies arrive.
/// Runs in the background, and when the founder presses Check for replies.
/// </summary>
public sealed class SyncInboxHandler(
    IAppDbContext db,
    IInboxProvider inbox,
    ReplyRecorder replies,
    TimeProvider clock,
    ILogger<SyncInboxHandler> logger)
{
    /// <summary>How far back the first sync of a new account looks.</summary>
    private static readonly TimeSpan FirstSyncWindow = TimeSpan.FromDays(14);

    /// <summary>Every connected account in the workspace: the founder asked to check now.</summary>
    /// <param name="includeLinkedIn">False leaves out LinkedIn accounts, whose checks use up a much smaller request allowance.</param>
    public async Task<InboxSyncResult> Handle(bool includeLinkedIn, CancellationToken ct)
    {
        var accounts = await db.ConnectedAccounts
            .Where(a => a.Status == AccountStatus.Connected && (includeLinkedIn || a.Channel != AccountChannel.LinkedIn))
            .ToListAsync(ct);

        return await SyncAsync(accounts, ct);
    }

    /// <summary>
    /// The background check: only the workspace's accounts not read for a while. A check the
    /// founder just made by hand counts, so it isn't repeated straight away.
    /// </summary>
    public async Task<InboxSyncResult> HandleDue(InboxSchedule schedule, CancellationToken ct)
    {
        var accounts = await db.ConnectedAccounts.Where(schedule.DueAt(clock.GetUtcNow())).ToListAsync(ct);
        return await SyncAsync(accounts, ct);
    }

    private async Task<InboxSyncResult> SyncAsync(List<ConnectedAccount> accounts, CancellationToken ct)
    {
        var newReplies = 0;
        var failedAccounts = new List<string>();
        foreach (var account in accounts)
        {
            var startedAt = clock.GetUtcNow();
            IReadOnlyList<ProviderMessage> fetched;
            try
            {
                fetched = await inbox.FetchSinceAsync(account, account.LastSyncedAt ?? startedAt - FirstSyncWindow, ct);
            }
            catch (ProviderException ex)
            {
                // One broken account shouldn't stop the others from syncing.
                logger.LogWarning(ex, "Inbox sync failed for account {AccountId}", account.Id);
                failedAccounts.Add(account.DisplayName);
                continue;
            }

            newReplies += await replies.RecordAsync(account, fetched, ct);
            account.LastSyncedAt = startedAt;
            await db.SaveChangesAsync(ct);
        }

        return new InboxSyncResult(accounts.Count, newReplies, failedAccounts);
    }
}
