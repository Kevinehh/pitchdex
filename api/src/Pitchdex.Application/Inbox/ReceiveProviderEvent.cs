using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;
using Pitchdex.Domain.Messages;

namespace Pitchdex.Application.Inbox;

/// <summary>
/// Applies what the provider's webhook reports. A new message is stored exactly like one the
/// inbox check finds, through <see cref="ReplyRecorder"/>, so a reply moves the lead to Replied
/// and stops their sequences within seconds. A status change updates the account. Nobody is
/// signed in: the account says which workspace the event belongs to.
/// </summary>
public sealed class ReceiveProviderEventHandler(IAppDbContext db, WorkspaceContext workspace, ReplyRecorder replies)
{
    /// <returns>How many new replies were stored.</returns>
    public async Task<int> Handle(ProviderEvent providerEvent, CancellationToken ct)
    {
        var account = await db.ConnectedAccounts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.ExternalId == providerEvent.AccountExternalId, ct);

        // An account no workspace has, such as a duplicate sign-in that's being unlinked, or another kind (WhatsApp).
        if (account is null)
        {
            return 0;
        }

        // From here on, queries and new rows belong to the account's workspace, as in its founder's own request.
        workspace.Id = account.WorkspaceId;

        var stored = 0;
        switch (providerEvent)
        {
            case MessageArrived arrived when ChannelOf(arrived.Message.Kind) == account.Channel:
                stored = await replies.RecordAsync(account, [arrived.Message], ct);
                break;

            case AccountStatusChanged changed:
                account.Status = changed.Status;
                break;
        }

        await db.SaveChangesAsync(ct);
        return stored;
    }

    private static AccountChannel ChannelOf(MessageKind kind) =>
        kind == MessageKind.Email ? AccountChannel.Email : AccountChannel.LinkedIn;
}
