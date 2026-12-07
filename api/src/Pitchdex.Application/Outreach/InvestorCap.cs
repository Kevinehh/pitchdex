using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Common;
using Pitchdex.Domain.Outreach;

namespace Pitchdex.Application.Outreach;

/// <summary>
/// How many workspaces have written to a shared investor lately, across all founders. See
/// <see cref="InvestorOutreach"/> for why.
/// </summary>
public static class InvestorCap
{
    /// <summary>
    /// Empty when the workspace may write to the investor now: it already has, or fewer than
    /// <paramref name="cap"/> workspaces have in the last week. Otherwise, when the next place
    /// frees up. One query, on the investor's own rows only.
    /// </summary>
    public static async Task<DateTimeOffset?> FullUntilAsync(
        IAppDbContext db,
        Guid investorId,
        Guid workspaceId,
        int cap,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (cap <= 0)
        {
            return null;
        }

        var since = now - InvestorOutreach.Window;

        // Every workspace's rows, so the filter that keeps workspaces apart is lifted here, and
        // only dates come back. This workspace's own row sorts first when there is one.
        var recent = await db.InvestorContacts
            .IgnoreQueryFilters()
            .Where(c => c.InvestorId == investorId && (c.WorkspaceId == workspaceId || c.LastContactedAt >= since))
            .OrderByDescending(c => c.WorkspaceId == workspaceId)
            .ThenByDescending(c => c.LastContactedAt)
            .Select(c => new { Mine = c.WorkspaceId == workspaceId, c.LastContactedAt })
            .Take(cap)
            .ToListAsync(ct);

        if (recent.Count < cap || recent[0].Mine)
        {
            return null;
        }

        // The cap-th most recent workspace drops out of the window first.
        return recent[cap - 1].LastContactedAt + InvestorOutreach.Window;
    }

    public static string BusyMessage(string firstName, int cap) =>
        $"Postponed: {firstName} has heard from {cap} {(cap == 1 ? "founder" : "founders")} on Pitchdex this week, the most we allow " +
        "so investors keep reading. This step goes out when a place frees up.";
}
