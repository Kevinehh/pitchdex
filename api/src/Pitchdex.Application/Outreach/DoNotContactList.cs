using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Domain.Leads;
using Pitchdex.Domain.Outreach;

namespace Pitchdex.Application.Outreach;

/// <summary>Looks leads up on the platform-wide do-not-contact list, by email address and LinkedIn id.</summary>
public static class DoNotContactList
{
    /// <summary>When the lead was last put on the list, or empty if they aren't on it. One indexed lookup.</summary>
    public static Task<DateTimeOffset?> ListedAtAsync(IAppDbContext db, Lead lead, CancellationToken ct)
    {
        var email = EmailOf(lead);
        var linkedInIds = LinkedInIdsOf(lead);
        return db.DoNotContacts
            .Where(d => (email != null && d.Email == email) || (d.LinkedInId != null && linkedInIds.Contains(d.LinkedInId)))
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => (DateTimeOffset?)d.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>The ids of those of <paramref name="leads"/> on the list, in one query.</summary>
    public static async Task<HashSet<Guid>> FindAsync(IAppDbContext db, IReadOnlyCollection<Lead> leads, CancellationToken ct)
    {
        var emails = leads.Select(EmailOf).OfType<string>().Distinct().ToList();
        var linkedInIds = leads.SelectMany(LinkedInIdsOf).Distinct().ToList();
        if (emails.Count == 0 && linkedInIds.Count == 0)
        {
            return [];
        }

        var entries = await db.DoNotContacts
            .Where(d => (d.Email != null && emails.Contains(d.Email)) || (d.LinkedInId != null && linkedInIds.Contains(d.LinkedInId)))
            .Select(d => new { d.Email, d.LinkedInId })
            .ToListAsync(ct);

        var listed = entries.SelectMany(e => new[] { e.Email, e.LinkedInId }).OfType<string>().ToHashSet();
        return leads
            .Where(l => (EmailOf(l) is { } email && listed.Contains(email)) || LinkedInIdsOf(l).Any(listed.Contains))
            .Select(l => l.Id)
            .ToHashSet();
    }

    private static string? EmailOf(Lead lead) =>
        string.IsNullOrWhiteSpace(lead.Email) ? null : DoNotContact.NormalizeEmail(lead.Email);

    /// <summary>The lead's provider id and the name in their profile link, whichever are known.</summary>
    private static List<string> LinkedInIdsOf(Lead lead) =>
        new[] { lead.LinkedInProviderId, LinkedInProfile.PublicIdentifier(lead.LinkedInUrl) }
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => DoNotContact.NormalizeLinkedInId(id!))
            .Distinct()
            .ToList();
}
