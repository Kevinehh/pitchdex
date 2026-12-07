using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Domain.Outreach;

namespace Pitchdex.Application.Outreach;

/// <param name="Entry">An email address, a LinkedIn profile link, or a LinkedIn id.</param>
/// <param name="Note">Why, for the next admin: "asked by email", "spam complaint".</param>
public sealed record AddToDoNotContactCommand(string Entry, string? Note);

/// <param name="Added">False when the entry was already on the list.</param>
public sealed record AddToDoNotContactResult(string Entry, bool Added);

/// <summary>
/// An admin puts someone on the do-not-contact list, such as after a complaint. Runs as a
/// one-off command, not from the web app: founders can't add to or remove from the list.
/// Their running sequences stop at the next step, which checks the list.
/// </summary>
public sealed class AddToDoNotContactHandler(IAppDbContext db, TimeProvider clock)
{
    public async Task<AddToDoNotContactResult> Handle(AddToDoNotContactCommand command, CancellationToken ct)
    {
        var raw = command.Entry.Trim();
        if (raw.Length == 0)
        {
            throw new UseCaseException("Give an email address or a LinkedIn profile link.");
        }

        string? email = null, linkedInId = null;
        if (raw.Contains('@', StringComparison.Ordinal))
        {
            email = DoNotContact.NormalizeEmail(raw);
        }
        else
        {
            linkedInId = DoNotContact.NormalizeLinkedInId(LinkedInProfile.PublicIdentifier(raw) ?? raw);
        }

        var entry = email ?? linkedInId!;
        if (await db.DoNotContacts.AnyAsync(d => d.Email == email && d.LinkedInId == linkedInId, ct))
        {
            return new AddToDoNotContactResult(entry, Added: false);
        }

        db.DoNotContacts.Add(new DoNotContact
        {
            Email = email,
            LinkedInId = linkedInId,
            Reason = DoNotContactReason.AddedByAdmin,
            Note = string.IsNullOrWhiteSpace(command.Note) ? null : command.Note.Trim(),
            CreatedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);

        return new AddToDoNotContactResult(entry, Added: true);
    }
}
