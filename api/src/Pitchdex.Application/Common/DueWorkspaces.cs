using Microsoft.EntityFrameworkCore;
using Pitchdex.Application.Inbox;
using Pitchdex.Application.Meetings;
using Pitchdex.Domain.Accounts;
using Pitchdex.Domain.Campaigns;

namespace Pitchdex.Application.Common;

/// <summary>
/// Which workspaces have background work waiting, each found with one query across every
/// workspace, so the workers visit only those instead of every workspace every time. The
/// handlers check again inside the workspace, so a workspace found here that another container
/// has just done is a cheap no-op.
/// </summary>
public static class DueWorkspaces
{
    /// <summary>Workspaces with campaign steps due, the longest-waiting first.</summary>
    public static Task<List<Guid>> WithStepsDueAsync(IAppDbContext db, DateTimeOffset now, int max, CancellationToken ct) =>
        db.Enrollments
            .IgnoreQueryFilters()
            .Where(e => e.Status == EnrollmentStatus.Active && e.NextRunAt != null && e.NextRunAt <= now)
            .Where(e => db.Campaigns.IgnoreQueryFilters().Any(c => c.Id == e.CampaignId && c.Status == CampaignStatus.Active))
            .GroupBy(e => e.WorkspaceId)
            .Select(g => new { WorkspaceId = g.Key, Oldest = g.Min(e => e.NextRunAt) })
            .OrderBy(g => g.Oldest)
            .Take(max)
            .Select(g => g.WorkspaceId)
            .ToListAsync(ct);

    /// <summary>Workspaces with an account not checked for new messages within its channel's interval.</summary>
    public static Task<List<Guid>> WithInboxDueAsync(IAppDbContext db, InboxSchedule schedule, DateTimeOffset now, CancellationToken ct) =>
        db.ConnectedAccounts
            .IgnoreQueryFilters()
            .Where(schedule.DueAt(now))
            .Select(a => a.WorkspaceId)
            .Distinct()
            .ToListAsync(ct);

    /// <summary>Workspaces with a LinkedIn account that has connection requests pending and wasn't checked lately.</summary>
    public static Task<List<Guid>> WithInvitationsDueAsync(IAppDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var checkedBefore = now - SyncInvitationsHandler.Interval;
        var pending = db.Messages.IgnoreQueryFilters().Where(SyncInvitationsHandler.Pending(now));
        return db.ConnectedAccounts
            .IgnoreQueryFilters()
            .Where(a => a.Channel == AccountChannel.LinkedIn && a.Status == AccountStatus.Connected)
            .Where(a => a.InvitationsCheckedAt == null || a.InvitationsCheckedAt < checkedBefore)
            .Where(a => pending.Any(m => m.AccountId == a.Id))
            .Select(a => a.WorkspaceId)
            .Distinct()
            .ToListAsync(ct);
    }

    /// <summary>Workspaces with Calendly connected and not checked within its interval.</summary>
    public static Task<List<Guid>> WithCalendlyDueAsync(IAppDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var checkedBefore = now - SyncCalendlyMeetingsHandler.Interval;
        return db.Workspaces
            .Where(w => w.Calendly != null && (w.Calendly.SyncedAt == null || w.Calendly.SyncedAt < checkedBefore))
            .Select(w => w.Id)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Workspaces with a working LinkedIn account, which leads' profiles are looked up through.
    /// The handler stops at once when there's nothing to look up or the day's lookups are used.
    /// </summary>
    public static Task<List<Guid>> WithLinkedInAsync(IAppDbContext db, CancellationToken ct) =>
        db.ConnectedAccounts
            .IgnoreQueryFilters()
            .Where(a => a.Channel == AccountChannel.LinkedIn && a.Status == AccountStatus.Connected)
            .Select(a => a.WorkspaceId)
            .Distinct()
            .ToListAsync(ct);
}
