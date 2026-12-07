using Pitchdex.Application.Campaigns;
using Pitchdex.Application.Common;

namespace Pitchdex.Api.Workers;

/// <summary>
/// Runs the sequence engine every minute. One query finds the workspaces with steps due,
/// across all of them, and only those are visited, several at once. Safe with more than one
/// worker container: each workspace is locked while it runs, and each due enrollment is
/// claimed before its step is done, so no step is ever sent twice.
/// </summary>
public sealed class SequenceWorker(IServiceScopeFactory scopes, WorkerSettings settings, ILogger<SequenceWorker> logger) : BackgroundService
{
    /// <summary>
    /// The engine paces each account at one step per run, so this is also the fastest an
    /// account sends. Daily limits keep the real pace far slower.
    /// </summary>
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>Workspaces taken per pass, the longest-waiting first. The rest go in the next pass.</summary>
    private const int MaxWorkspacesPerPass = 10_000;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        WorkspaceScopes.RunEveryAsync(
            Interval,
            BackgroundJob.Sequences,
            settings.SequenceParallelism,
            scopes,
            logger,
            (db, now, ct) => DueWorkspaces.WithStepsDueAsync(db, now, MaxWorkspacesPerPass, ct),
            async (services, ct) => await services.GetRequiredService<RunDueStepsHandler>().Handle(ct),
            stoppingToken);
}
