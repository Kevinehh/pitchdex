using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pitchdex.Application.Accounts;
using Pitchdex.Application.Common;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;
using Pitchdex.Infrastructure.Messaging;

namespace Pitchdex.Api.Controllers;

/// <summary>
/// Where Unipile's sign-in page sends the founder's browser. It's the founder's own session
/// that says which workspace the account joins, so nobody can add one to a workspace they
/// aren't in. Open to everyone only so an expired session lands on a page, not on an error.
/// </summary>
[ApiController]
[Route("api/integrations/unipile")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class UnipileCallbackController(
    MessagingSettings settings,
    ILogger<UnipileCallbackController> logger) : ControllerBase
{
    [HttpGet("connected")]
    public async Task<IActionResult> Connected(
        [FromQuery(Name = "account_id")] string? accountId,
        [FromQuery] string? provider,
        [FromQuery(Name = "error_type")] string? errorType,
        [FromServices] AddConnectedAccountHandler addAccount,
        [FromServices] WorkspaceContext workspace,
        CancellationToken ct)
    {
        if (!settings.UsesUnipile)
        {
            return NotFound();
        }

        AccountChannel? channel = provider switch
        {
            "google" or "outlook" => AccountChannel.Email,
            "linkedin" => AccountChannel.LinkedIn,
            _ => null,
        };

        if (errorType is not null || string.IsNullOrWhiteSpace(accountId) || workspace.Id is not { } workspaceId)
        {
            logger.LogWarning(
                "Unipile sign-in didn't finish: error {ErrorType}, account {AccountId}, signed in {SignedIn}",
                errorType,
                accountId,
                workspace.Id is not null);
            return Redirect(settings.FailedRedirectUrl(channel));
        }

        try
        {
            await addAccount.Handle(workspaceId, accountId, ct);
        }
        catch (Exception ex) when (ex is ProviderException or NotFoundException)
        {
            logger.LogWarning(ex, "Couldn't add Unipile account {AccountId}", accountId);
            return Redirect(settings.FailedRedirectUrl(channel));
        }

        return Redirect(settings.ConnectedRedirectUrl(channel));
    }
}
