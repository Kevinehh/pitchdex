using Pitchdex.Application.Common;

namespace Pitchdex.Api.Workers;

/// <summary>
/// The "Workers" settings: whether this container runs background work, and how many
/// workspaces each kind of work handles at once. Each one in progress holds a database
/// connection, so the total stays well under the database's connection limit.
/// </summary>
public sealed record WorkerSettings
{
    public const string Section = "Workers";

    /// <summary>False on extra API containers when a separate worker container runs the work.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Workspaces the sequence engine sends for at once.</summary>
    public int SequenceParallelism { get; init; } = 8;

    /// <summary>Workspaces each kind of syncing (inbox, invitations, Calendly, profiles) works on at once.</summary>
    public int SyncParallelism { get; init; } = 4;
}

/// <summary>
/// Runs background work for the workspaces that have some due, several at once, each in its
/// own scope with that workspace set, so use cases see exactly that workspace's data, the same
/// as in a signed-in request. Each workspace's work of one kind is locked across every
/// container, so running more than one worker never does it twice at the same time. One
/// workspace failing doesn't stop the others.
/// </summary>
public static class WorkspaceScopes
{
    /// <summary>
    /// Every <paramref name="every"/> until the app stops: finds the due workspaces with one query,
    /// then works through them. A pass that runs long makes the next start straight after it.
    /// </summary>
    public static async Task RunEveryAsync(
        TimeSpan every,
        BackgroundJob job,
        int parallelism,
        IServiceScopeFactory scopes,
        ILogger logger,
        Func<IAppDbContext, DateTimeOffset, CancellationToken, Task<List<Guid>>> findDue,
        Func<IServiceProvider, CancellationToken, Task> work,
        CancellationToken ct)
    {
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                List<Guid> due;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var services = scope.ServiceProvider;
                    due = await findDue(services.GetRequiredService<IAppDbContext>(), services.GetRequiredService<TimeProvider>().GetUtcNow(), ct);
                }

                await ForEachAsync(scopes, logger, job, due, parallelism, work, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // A failed pass is retried on the next tick rather than stopping the worker.
                logger.LogWarning(ex, "Background {Job} pass failed", job);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    /// <summary>
    /// Work that covers every workspace at once, run by one container at a time. Its scope has
    /// no workspace set.
    /// </summary>
    public static async Task RunGloballyEveryAsync(
        TimeSpan every,
        BackgroundJob job,
        IServiceScopeFactory scopes,
        ILogger logger,
        Func<IServiceProvider, CancellationToken, Task> work,
        CancellationToken ct)
    {
        using var timer = new PeriodicTimer(every);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await using var held = await scope.ServiceProvider.GetRequiredService<IWorkLocks>().TryTakeAsync(job, Guid.Empty, ct);
                if (held is not null)
                {
                    await work(scope.ServiceProvider, ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Background {Job} pass failed", job);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    public static Task ForEachAsync(
        IServiceScopeFactory scopes,
        ILogger logger,
        BackgroundJob job,
        IReadOnlyCollection<Guid> workspaceIds,
        int parallelism,
        Func<IServiceProvider, CancellationToken, Task> work,
        CancellationToken ct) =>
        Parallel.ForEachAsync(
            workspaceIds,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = ct },
            async (workspaceId, token) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await using var held = await scope.ServiceProvider.GetRequiredService<IWorkLocks>().TryTakeAsync(job, workspaceId, token);
                    if (held is null)
                    {
                        // Another container is doing this workspace right now.
                        return;
                    }

                    scope.ServiceProvider.GetRequiredService<WorkspaceContext>().Id = workspaceId;
                    await work(scope.ServiceProvider, token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Background {Job} failed for workspace {WorkspaceId}", job, workspaceId);
                }
            });
}
