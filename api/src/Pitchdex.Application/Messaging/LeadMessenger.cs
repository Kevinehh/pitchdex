using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Application.Leads;
using Pitchdex.Application.Outreach;
using Pitchdex.Domain.Accounts;
using Pitchdex.Domain.Campaigns;
using Pitchdex.Domain.Leads;
using Pitchdex.Domain.Messages;

namespace Pitchdex.Application.Messaging;

/// <summary>Which campaign step a send belongs to. Empty for a manual send.</summary>
public sealed record CampaignSource(Guid EnrollmentId, Guid StepId);

/// <summary>
/// The one path every email and LinkedIn step takes, whether a founder sends it by hand
/// or a campaign does: checks the do-not-contact list and the account's limits, sends through
/// the provider, records the message and moves the lead from New to Contacted. Campaign sends
/// also respect the weekly limit on founders per investor, and campaign emails get the opt-out
/// footer. The caller saves the changes.
/// </summary>
public sealed class LeadMessenger(
    IAppDbContext db,
    IEmailChannel email,
    ILinkedInChannel linkedIn,
    IOptOutLinks optOutLinks,
    IInvestorContacts investorContacts,
    OutreachSettings outreach,
    TimeProvider clock)
{
    private string? postalAddress;
    private bool postalAddressLoaded;

    /// <exception cref="DoNotContactException">The lead is on the do-not-contact list.</exception>
    /// <exception cref="InvestorBusyException">A campaign send to an investor who has heard from enough founders this week.</exception>
    public async Task<Message> SendEmailAsync(
        Lead lead,
        ConnectedAccount account,
        string subject,
        string body,
        CampaignSource? source,
        Message? replyTo,
        CancellationToken ct)
    {
        await CheckMayContactAsync(lead, source, ct);

        // Campaign emails can always be opted out of. Emails a founder writes by hand are a
        // conversation, so they go as written.
        if (source is not null)
        {
            body = await WithOptOutFooterAsync(lead, body, ct);
        }

        var message = await StartAsync(lead, account, MessageKind.Email, body, source, ct);
        message.Subject = subject;
        message.CounterpartIdentifier = lead.Email;

        var sent = await email.SendAsync(
            new OutgoingEmail(account.ExternalId, lead.Email, lead.FullName, subject, body, message.Id.ToString(), replyTo?.ExternalId),
            ct);

        // Stays in the thread it answers, even when the provider doesn't report one.
        return Finish(message, lead, sent with { ThreadId = sent.ThreadId ?? replyTo?.ThreadId });
    }

    public async Task<Message> SendLinkedInAsync(
        Lead lead,
        ConnectedAccount account,
        MessageKind kind,
        string text,
        CampaignSource? source,
        CancellationToken ct)
    {
        var publicIdentifier = LinkedInProfile.PublicIdentifier(lead.LinkedInUrl)
            ?? throw new UseCaseException($"Add a LinkedIn profile link to {lead.FullName} first.");

        await CheckMayContactAsync(lead, source, ct);
        var message = await StartAsync(lead, account, kind, text, source, ct);

        // Looked up once per lead, then reused for every later step. The lookup also brings
        // their picture and headline, so they're saved too.
        var profileId = lead.LinkedInProviderId;
        if (profileId is null)
        {
            var person = await linkedIn.GetProfileAsync(account.ExternalId, publicIdentifier, withBackground: false, ct);
            LinkedInProfiles.Apply(lead, person, clock.GetUtcNow());
            profileId = person.ProviderId;
        }

        message.CounterpartIdentifier = profileId;

        if (kind == MessageKind.LinkedInInvitation)
        {
            await linkedIn.SendInvitationAsync(account.ExternalId, profileId, text.Length > 0 ? text : null, ct);
            return Finish(message, lead, new SentItem(null, null));
        }

        var sent = await linkedIn.SendMessageAsync(account.ExternalId, profileId, text, ct);
        return Finish(message, lead, sent);
    }

    /// <summary>
    /// Views the lead's LinkedIn profile from the account, so LinkedIn tells them who looked, and
    /// keeps the view for the account's daily limit. Refreshes their picture and headline on the
    /// way. The caller saves the changes.
    /// </summary>
    public async Task ViewLinkedInProfileAsync(Lead lead, ConnectedAccount account, CampaignSource source, CancellationToken ct)
    {
        var identifier = lead.LinkedInProviderId
            ?? LinkedInProfile.PublicIdentifier(lead.LinkedInUrl)
            ?? throw new UseCaseException($"Add a LinkedIn profile link to {lead.FullName} first.");

        if (await DoNotContactList.ListedAtAsync(db, lead, ct) is not null)
        {
            throw new DoNotContactException(DoNotContactMessage(lead));
        }

        var now = clock.GetUtcNow();
        var person = await linkedIn.ViewProfileAsync(account.ExternalId, identifier, ct);
        LinkedInProfiles.Apply(lead, person, now);

        db.ProfileViews.Add(new ProfileView
        {
            LeadId = lead.Id,
            AccountId = account.Id,
            EnrollmentId = source.EnrollmentId,
            CampaignStepId = source.StepId,
            ViewedAt = now,
        });
    }

    private async Task<Message> StartAsync(
        Lead lead,
        ConnectedAccount account,
        MessageKind kind,
        string body,
        CampaignSource? source,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (!await SendingQuota.HasRoomAsync(db, account, kind, now, ct))
        {
            throw new UseCaseException(SendingQuota.LimitReachedMessage(account, kind));
        }

        // Counted before sending, so a send that fails still holds its place for a while.
        if (lead.InvestorId is { } investorId)
        {
            await investorContacts.RecordAsync(investorId, lead.WorkspaceId, now, ct);
        }

        return new Message
        {
            AccountId = account.Id,
            LeadId = lead.Id,
            EnrollmentId = source?.EnrollmentId,
            CampaignStepId = source?.StepId,
            Kind = kind,
            Direction = MessageDirection.Outbound,
            Body = body,
            SentAt = now,
        };
    }

    private Message Finish(Message message, Lead lead, SentItem sent)
    {
        message.ExternalId = sent.ExternalId;
        message.ThreadId = sent.ThreadId;

        if (lead.Status == LeadStatus.New)
        {
            lead.Status = LeadStatus.Contacted;
        }

        db.Messages.Add(message);
        return message;
    }

    /// <summary>
    /// Nothing goes to someone on the do-not-contact list, with one exception: a founder can
    /// answer by hand someone who wrote to them after opting out. Campaign sends also wait while
    /// a shared investor has heard from as many workspaces this week as the limit allows.
    /// </summary>
    private async Task CheckMayContactAsync(Lead lead, CampaignSource? source, CancellationToken ct)
    {
        if (await DoNotContactList.ListedAtAsync(db, lead, ct) is { } listedAt &&
            (source is not null || !await HasWrittenSinceAsync(lead, listedAt, ct)))
        {
            throw new DoNotContactException(DoNotContactMessage(lead));
        }

        var cap = outreach.InvestorWorkspacesPerWeek;
        if (source is not null &&
            lead.InvestorId is { } investorId &&
            await InvestorCap.FullUntilAsync(db, investorId, lead.WorkspaceId, cap, clock.GetUtcNow(), ct) is { } freeAt)
        {
            throw new InvestorBusyException(freeAt, InvestorCap.BusyMessage(FirstName(lead), cap));
        }
    }

    private Task<bool> HasWrittenSinceAsync(Lead lead, DateTimeOffset since, CancellationToken ct) =>
        db.Messages.AnyAsync(m => m.LeadId == lead.Id && m.Direction == MessageDirection.Inbound && m.SentAt > since, ct);

    private async Task<string> WithOptOutFooterAsync(Lead lead, string body, CancellationToken ct)
    {
        var link = await optOutLinks.CreateAsync(lead.Id, lead.Email, ct);

        // Read once per scope: a campaign run sends many emails from one workspace.
        if (!postalAddressLoaded)
        {
            postalAddress = await db.Workspaces
                .Where(w => w.Id == lead.WorkspaceId)
                .Select(w => w.PostalAddress)
                .FirstOrDefaultAsync(ct);
            postalAddressLoaded = true;
        }

        return OptOutFooter.Append(body, link, postalAddress);
    }

    private static string DoNotContactMessage(Lead lead) =>
        $"{lead.FullName} asked not to be contacted through Pitchdex, so nothing more can be sent to them.";

    private static string FirstName(Lead lead) =>
        lead.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? lead.FullName;
}
