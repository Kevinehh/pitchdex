using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;
using Pitchdex.Domain.Campaigns;
using Pitchdex.Domain.Leads;
using Pitchdex.Domain.Messages;

namespace Pitchdex.Application.Inbox;

/// <summary>
/// Stores incoming messages from leads, however they reached Pitchdex: the provider's webhook,
/// the background check, or the founder pressing Check for replies. Everything else in a
/// founder's mailbox is ignored and never stored. A reply moves the lead to Replied and stops
/// every sequence they're in. A message already stored is skipped, so a reply that arrives
/// both by webhook and by a check is kept once. The caller saves the changes.
/// </summary>
public sealed class ReplyRecorder(IAppDbContext db)
{
    /// <returns>How many new replies were stored.</returns>
    public async Task<int> RecordAsync(ConnectedAccount account, IReadOnlyList<ProviderMessage> messages, CancellationToken ct)
    {
        // Messages the founder sent are recorded when Pitchdex sends them, so only incoming ones are needed.
        var incoming = messages.Where(m => !m.SentByAccount && !IsFromAccount(m, account)).ToList();
        if (incoming.Count == 0)
        {
            return 0;
        }

        var externalIds = incoming.Select(m => m.ExternalId).ToList();
        var alreadyStored = (await db.Messages
                .Where(m => m.AccountId == account.Id && m.ExternalId != null && externalIds.Contains(m.ExternalId))
                .Select(m => m.ExternalId!)
                .ToListAsync(ct))
            .ToHashSet();

        var stored = 0;
        foreach (var item in incoming.Where(m => !alreadyStored.Contains(m.ExternalId)))
        {
            var lead = await FindLeadAsync(item, ct);
            if (lead is null)
            {
                continue;
            }

            db.Messages.Add(new Message
            {
                AccountId = account.Id,
                LeadId = lead.Id,
                Kind = item.Kind,
                Direction = MessageDirection.Inbound,
                ExternalId = item.ExternalId,
                ThreadId = item.ThreadId,
                Subject = item.Subject,
                Body = item.Body,
                CounterpartIdentifier = item.CounterpartIdentifier,
                SentAt = item.SentAt,
            });

            if (lead.Status is LeadStatus.New or LeadStatus.Contacted)
            {
                lead.Status = LeadStatus.Replied;
            }

            // A new reply brings an archived conversation back to the Inbox.
            lead.ArchivedAt = null;

            // A reply on any channel stops every sequence the lead is in, in every campaign.
            var running = await db.Enrollments
                .Where(e => e.LeadId == lead.Id && e.Status == EnrollmentStatus.Active)
                .ToListAsync(ct);
            foreach (var enrollment in running)
            {
                enrollment.Finish(
                    EnrollmentStatus.Replied,
                    item.Kind == MessageKind.Email ? "Replied by email." : "Replied on LinkedIn.");
            }

            stored++;
        }

        return stored;
    }

    /// <summary>
    /// The provider doesn't always say who sent a message (a webhook's email doesn't), so one
    /// from the account's own address or LinkedIn id is the founder's, not a reply.
    /// </summary>
    private static bool IsFromAccount(ProviderMessage message, ConnectedAccount account) =>
        account.Address is { Length: > 0 } address &&
        string.Equals(message.CounterpartIdentifier?.Trim(), address, StringComparison.OrdinalIgnoreCase);

    /// <summary>The lead behind a message: same thread as an earlier message, or same email or LinkedIn profile.</summary>
    private async Task<Lead?> FindLeadAsync(ProviderMessage item, CancellationToken ct)
    {
        if (item.ThreadId is not null)
        {
            var leadId = await db.Messages
                .Where(m => m.ThreadId == item.ThreadId && m.LeadId != null)
                .Select(m => m.LeadId)
                .FirstOrDefaultAsync(ct);

            if (leadId is not null)
            {
                return await db.Leads.FirstOrDefaultAsync(l => l.Id == leadId, ct);
            }
        }

        if (string.IsNullOrWhiteSpace(item.CounterpartIdentifier))
        {
            return null;
        }

        var identifier = item.CounterpartIdentifier.Trim();
        return item.Kind == MessageKind.Email
            ? await db.Leads.FirstOrDefaultAsync(l => l.Email.ToLower() == identifier.ToLower(), ct)
            : await db.Leads.FirstOrDefaultAsync(l => l.LinkedInProviderId == identifier, ct);
    }
}
