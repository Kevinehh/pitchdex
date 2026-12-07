using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Outreach;
using Pitchdex.Infrastructure.Persistence;

namespace Pitchdex.Infrastructure.Outreach;

/// <summary>Writes the investor contact record in one statement, so two sends at once can't clash.</summary>
internal sealed class InvestorContacts(AppDbContext db) : IInvestorContacts
{
    public async Task RecordAsync(Guid investorId, Guid workspaceId, DateTimeOffset at, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO investor_contacts (investor_id, workspace_id, first_contacted_at, last_contacted_at)
            VALUES ({investorId}, {workspaceId}, {at}, {at})
            ON CONFLICT (investor_id, workspace_id)
            DO UPDATE SET last_contacted_at = GREATEST(investor_contacts.last_contacted_at, excluded.last_contacted_at)
            """,
            ct);
}
