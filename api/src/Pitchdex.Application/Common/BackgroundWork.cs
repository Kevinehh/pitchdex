namespace Pitchdex.Application.Common;

/// <summary>The kinds of background work. Each is locked separately, so one never waits for another.</summary>
public enum BackgroundJob
{
    Sequences = 1,
    Inbox = 2,
    Invitations = 3,
    Calendly = 4,
    Profiles = 5,

    /// <summary>Every account's status at once, for all workspaces.</summary>
    Accounts = 6,
}

/// <summary>
/// Locks shared by every API and worker container, so each workspace's work of one kind runs
/// in one place at a time, however many containers are running it. That keeps an account's
/// pacing and daily limits exact. The database releases a lock by itself if its container stops.
/// </summary>
public interface IWorkLocks
{
    /// <param name="workspaceId">Empty for work that covers every workspace at once.</param>
    /// <returns>The lock, held until disposed; or empty when another container holds it.</returns>
    Task<IAsyncDisposable?> TryTakeAsync(BackgroundJob job, Guid workspaceId, CancellationToken ct);
}

/// <summary>Hands each due campaign step to exactly one run of the sequence engine.</summary>
public interface IEnrollmentClaims
{
    /// <summary>
    /// Takes up to <paramref name="max"/> of the workspace's active enrollments due by
    /// <paramref name="now"/> in active campaigns, most overdue first, skipping any that another
    /// run is taking at the same moment. Each one's next run moves to <paramref name="holdUntil"/>,
    /// so no other run picks it up meanwhile; the step's outcome then sets the real next time.
    /// If the run stops part-way, the rest simply come due again at holdUntil.
    /// </summary>
    /// <returns>The claimed enrollments' ids, most overdue first.</returns>
    Task<IReadOnlyList<Guid>> ClaimDueAsync(Guid workspaceId, DateTimeOffset now, DateTimeOffset holdUntil, int max, CancellationToken ct);
}
