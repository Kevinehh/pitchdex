using Pitchdex.Application.Accounts;
using Pitchdex.Application.Common;
using Pitchdex.Application.Inbox;
using Pitchdex.Application.Leads;
using Pitchdex.Application.Meetings;
using Pitchdex.Infrastructure.Messaging;

namespace Pitchdex.Api.Workers;

/// <summary>
/// Keeps accounts, replies, connection requests, Calendly bookings and LinkedIn profiles up to
/// date. Each kind of work runs on its own timer, so a slow one never holds up the others,
/// and visits only the workspaces that have that work due, several at once, with each
/// workspace locked across every container.
/// <para>
/// With Unipile's webhook on, new messages and account changes arrive as they happen, and the
/// checks here become a slow safety net for anything a webhook call missed. Without it (practice
/// mode, or before the webhook is registered), they're how replies arrive, every few minutes.
/// </para>
/// </summary>
public sealed class MessagingSyncWorker(
    IServiceScopeFactory scopes,
    MessagingSettings messaging,
    WorkerSettings settings,
    ILogger<MessagingSyncWorker> logger)
    : BackgroundService
{
    /// <summary>How often each timer looks for due work. What's due is decided per account or workspace.</summary>
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Webhooks on: mailboxes every 30 minutes and LinkedIn every 2 hours, as a safety net.
    /// Off: mailboxes every 2 minutes, LinkedIn every 20, since Unipile refused the LinkedIn chat
    /// list after 100 requests in a day and founders pressing Check for replies need room too.
    /// </summary>
    private static readonly InboxSchedule WithWebhooks = new(Email: TimeSpan.FromMinutes(30), LinkedIn: TimeSpan.FromHours(2));
    private static readonly InboxSchedule WithoutWebhooks = new(Email: TimeSpan.FromMinutes(2), LinkedIn: TimeSpan.FromMinutes(20));

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var webhooks = messaging.UsesWebhooks;
        var inbox = webhooks ? WithWebhooks : WithoutWebhooks;
        var parallelism = settings.SyncParallelism;
        logger.LogInformation(
            webhooks
                ? "Replies arrive by Unipile webhook; checking mailboxes every {Email} and LinkedIn every {LinkedIn} as a safety net"
                : "Checking mailboxes for replies every {Email} and LinkedIn every {LinkedIn}",
            inbox.Email,
            inbox.LinkedIn);

        return Task.WhenAll(
            // Every account's status in one provider call for all workspaces.
            WorkspaceScopes.RunGloballyEveryAsync(
                webhooks ? TimeSpan.FromMinutes(30) : Tick,
                BackgroundJob.Accounts,
                scopes,
                logger,
                async (services, ct) => await services.GetRequiredService<SyncAccountsHandler>().Handle(ct),
                stoppingToken),

            WorkspaceScopes.RunEveryAsync(
                Tick,
                BackgroundJob.Inbox,
                parallelism,
                scopes,
                logger,
                (db, now, ct) => DueWorkspaces.WithInboxDueAsync(db, inbox, now, ct),
                async (services, ct) =>
                {
                    var result = await services.GetRequiredService<SyncInboxHandler>().HandleDue(inbox, ct);
                    if (result.NewReplies > 0)
                    {
                        logger.LogInformation("Inbox sync stored {Count} new replies", result.NewReplies);
                    }
                },
                stoppingToken),

            // Costs LinkedIn calls, so each account is read at most every ten minutes, and only with requests pending.
            WorkspaceScopes.RunEveryAsync(
                Tick,
                BackgroundJob.Invitations,
                parallelism,
                scopes,
                logger,
                DueWorkspaces.WithInvitationsDueAsync,
                async (services, ct) =>
                {
                    var result = await services.GetRequiredService<SyncInvitationsHandler>().HandleDue(ct);
                    if (result.Accepted > 0)
                    {
                        logger.LogInformation("{Count} connection requests were accepted", result.Accepted);
                    }
                },
                stoppingToken),

            WorkspaceScopes.RunEveryAsync(
                Tick,
                BackgroundJob.Calendly,
                parallelism,
                scopes,
                logger,
                DueWorkspaces.WithCalendlyDueAsync,
                async (services, ct) =>
                {
                    var result = await services.GetRequiredService<SyncCalendlyMeetingsHandler>().Handle(force: false, ct);
                    if (result.Booked + result.Canceled > 0)
                    {
                        logger.LogInformation("Calendly: {Booked} meetings booked, {Canceled} canceled", result.Booked, result.Canceled);
                    }
                },
                stoppingToken),

            // Every tick, so a newly added lead shows their profile within a couple of minutes.
            WorkspaceScopes.RunEveryAsync(
                Tick,
                BackgroundJob.Profiles,
                parallelism,
                scopes,
                logger,
                (db, _, ct) => DueWorkspaces.WithLinkedInAsync(db, ct),
                async (services, ct) =>
                {
                    var result = await services.GetRequiredService<RefreshLinkedInProfilesHandler>().Handle(ct);
                    if (result.Refreshed + result.Failed > 0)
                    {
                        logger.LogInformation("Looked up {Refreshed} LinkedIn profiles ({Failed} failed)", result.Refreshed, result.Failed);
                    }
                },
                stoppingToken));
    }
}
