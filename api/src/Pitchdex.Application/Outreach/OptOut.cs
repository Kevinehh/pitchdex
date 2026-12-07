using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pitchdex.Application.Common;
using Pitchdex.Domain.Campaigns;
using Pitchdex.Domain.Leads;
using Pitchdex.Domain.Outreach;

namespace Pitchdex.Application.Outreach;

/// <param name="Email">The address the link was sent to.</param>
/// <param name="OptedOut">Whether the address is already on the do-not-contact list.</param>
public sealed record OptOutState(string Email, bool OptedOut);

/// <summary>
/// The opt-out link in campaign emails. Opening it only asks; confirming puts the address on the
/// do-not-contact list, so no founder can email it through Pitchdex again, marks the lead as
/// opted out and stops every sequence the founder had running to them. Confirming twice is fine.
/// Asking first matters: mail scanners open links in emails, and that must not opt anyone out.
/// </summary>
public sealed class OptOutHandler(
    IAppDbContext db,
    IOptOutLinks links,
    WorkspaceContext workspace,
    TimeProvider clock,
    ILogger<OptOutHandler> logger)
{
    /// <summary>Who the link is for, or empty when it isn't a link Pitchdex made.</summary>
    public async Task<OptOutState?> PreviewAsync(string token, CancellationToken ct)
    {
        var ticket = await links.ReadAsync(token, ct);
        return ticket is null
            ? null
            : new OptOutState(ticket.Email, await db.DoNotContacts.AnyAsync(d => d.Email == ticket.Email, ct));
    }

    public async Task<OptOutState?> ConfirmAsync(string token, CancellationToken ct)
    {
        var ticket = await links.ReadAsync(token, ct);
        if (ticket is null)
        {
            return null;
        }

        // The link isn't signed in, so the lead is found across workspaces, then its own
        // workspace is used for the rest, like a founder's request would.
        var lead = await db.Leads.IgnoreQueryFilters().FirstOrDefaultAsync(l => l.Id == ticket.LeadId, ct);

        if (!await db.DoNotContacts.AnyAsync(d => d.Email == ticket.Email, ct))
        {
            db.DoNotContacts.Add(new DoNotContact
            {
                Email = ticket.Email,
                Reason = DoNotContactReason.Unsubscribed,
                SourceWorkspaceId = lead?.WorkspaceId,
                CreatedAt = clock.GetUtcNow(),
            });
        }

        if (lead is not null)
        {
            workspace.Id = lead.WorkspaceId;
            lead.Status = LeadStatus.OptedOut;

            var running = await db.Enrollments
                .Where(e => e.LeadId == lead.Id && e.Status == EnrollmentStatus.Active)
                .ToListAsync(ct);
            foreach (var enrollment in running)
            {
                enrollment.Finish(EnrollmentStatus.OptedOut, "Opted out with the link in your email.");
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Lead {LeadId} opted out of campaign email", ticket.LeadId);

        return new OptOutState(ticket.Email, OptedOut: true);
    }
}
