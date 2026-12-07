namespace Pitchdex.Domain.Outreach;

/// <summary>
/// Someone nobody on Pitchdex may send anything to, from any workspace: an email address,
/// a LinkedIn profile, or both. Investors land here by using the opt-out link in a campaign
/// email; an admin can add anyone else. Every send checks this list first.
/// </summary>
public sealed class DoNotContact
{
    public Guid Id { get; private init; } = Guid.CreateVersion7();

    /// <summary>Lowercase, as <see cref="NormalizeEmail"/> leaves it. Empty for a LinkedIn-only entry.</summary>
    public string? Email { get; set; }

    /// <summary>
    /// The person's LinkedIn id: either the part of their profile link after /in/, or the
    /// messaging provider's id for them. Empty for an email-only entry.
    /// </summary>
    public string? LinkedInId { get; set; }

    public DoNotContactReason Reason { get; set; }

    /// <summary>The workspace whose email they opted out of. Empty for admin entries, or once that workspace is deleted.</summary>
    public Guid? SourceWorkspaceId { get; set; }

    /// <summary>Why an admin added them, for the next admin.</summary>
    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>How addresses are stored and compared: trimmed and lowercase.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>LinkedIn ids are compared the same way: trimmed, lowercase, no trailing slash.</summary>
    public static string NormalizeLinkedInId(string id) => id.Trim().TrimEnd('/').ToLowerInvariant();
}

public enum DoNotContactReason
{
    /// <summary>They used the opt-out link in a campaign email.</summary>
    Unsubscribed,

    /// <summary>An admin added them, such as after a complaint.</summary>
    AddedByAdmin,
}
