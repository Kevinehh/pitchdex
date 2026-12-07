namespace Pitchdex.Application.Outreach;

/// <summary>Who an opt-out link was made for: the lead it went to, at the address it went to.</summary>
public sealed record OptOutTicket(Guid LeadId, string Email);

/// <summary>
/// Signed opt-out links for campaign emails. A link can't be made up or changed to opt out
/// someone else, and it keeps working after the lead is deleted, because it carries the address.
/// </summary>
public interface IOptOutLinks
{
    /// <summary>The full link to put in an email to <paramref name="email"/>.</summary>
    Task<string> CreateAsync(Guid leadId, string email, CancellationToken ct);

    /// <summary>Who the link was made for, or empty when the token isn't one Pitchdex signed.</summary>
    Task<OptOutTicket?> ReadAsync(string token, CancellationToken ct);
}

/// <summary>Keeps the record of which workspaces wrote to which shared investor.</summary>
public interface IInvestorContacts
{
    /// <summary>
    /// Notes that the workspace wrote to the investor at <paramref name="at"/>. Saved straight
    /// away, apart from the caller's other changes, and safe when two sends race.
    /// </summary>
    Task RecordAsync(Guid investorId, Guid workspaceId, DateTimeOffset at, CancellationToken ct);
}
