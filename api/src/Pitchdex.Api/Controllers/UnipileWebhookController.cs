using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pitchdex.Application.Inbox;
using Pitchdex.Infrastructure.Messaging.Unipile;

namespace Pitchdex.Api.Controllers;

/// <summary>
/// Where Unipile reports new messages, new emails and account status changes as they happen,
/// for every connected account. Open to everyone because Unipile has no session; each call is
/// checked against Unipile's signature instead, and refused without it.
/// <para>
/// Unipile waits 5 seconds for an answer, then retries twice, and may deliver an event more
/// than once. The work here is a few database queries, and a message already stored is
/// skipped, so a repeat is harmless. Anything a call misses, the background check finds later.
/// </para>
/// </summary>
[ApiController]
[Route(UnipileWebhook.Path)]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class UnipileWebhookController(UnipileWebhook webhook, ILogger<UnipileWebhookController> logger) : ControllerBase
{
    /// <summary>Emails come with their full body, so this leaves room for long ones.</summary>
    private const long MaxBodyBytes = 10 * 1024 * 1024;

    [HttpPost]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IActionResult> Receive([FromServices] ReceiveProviderEventHandler handler, CancellationToken ct)
    {
        if (!webhook.IsEnabled)
        {
            return NotFound();
        }

        byte[] body;
        using (var buffer = new MemoryStream())
        {
            await Request.Body.CopyToAsync(buffer, ct);
            body = buffer.ToArray();
        }

        if (!webhook.IsAuthentic(body, Request.Headers[UnipileWebhook.SignatureHeader]))
        {
            logger.LogWarning("Refused a Unipile webhook call with a missing, wrong or old signature");
            return Unauthorized();
        }

        Application.Integrations.ProviderEvent? received;
        try
        {
            received = webhook.Read(body);
        }
        catch (JsonException ex)
        {
            // Sending it again won't make it readable, so it's acknowledged and dropped.
            logger.LogWarning(ex, "Unipile's webhook sent a body that isn't JSON");
            return Ok();
        }

        if (received is not null)
        {
            // A failure here answers 500, so Unipile tries again.
            var stored = await handler.Handle(received, ct);
            if (stored > 0)
            {
                logger.LogInformation("Webhook stored {Count} new replies for account {AccountId}", stored, received.AccountExternalId);
            }
        }

        return Ok();
    }
}
