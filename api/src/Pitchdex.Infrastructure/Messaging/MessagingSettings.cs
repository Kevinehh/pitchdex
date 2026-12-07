using Pitchdex.Domain.Accounts;

namespace Pitchdex.Infrastructure.Messaging;

/// <summary>
/// The "Messaging" section of the API's settings. Without a Unipile key the app runs in
/// practice mode, which simulates connected accounts and replies so everything can be
/// tried locally. Keep the key in user secrets, never in appsettings files.
/// </summary>
public sealed record MessagingSettings
{
    public const string Section = "Messaging";

    /// <summary>The web app's address. Founders come back here after signing in to an account.</summary>
    public string FrontendUrl { get; init; } = "http://localhost:5173";

    /// <summary>Unipile's API address. The default is the real one; only a test would change it.</summary>
    public string UnipileApiUrl { get; init; } = "https://api.unipile.com";

    /// <summary>A Service API Key from Unipile's V2 dashboard. Keep it in user secrets.</summary>
    public string? UnipileApiKey { get; init; }

    public bool UsesUnipile => !string.IsNullOrWhiteSpace(UnipileApiKey);

    /// <summary>
    /// The signing secret of the webhook Unipile calls with new messages and account changes,
    /// which the register-webhook command prints. Keep it with the key, never in appsettings.
    /// Without it the webhook is off, and replies arrive by checking every few minutes instead.
    /// </summary>
    public string? UnipileWebhookSecret { get; init; }

    public bool UsesWebhooks => UsesUnipile && !string.IsNullOrWhiteSpace(UnipileWebhookSecret);

    /// <summary>
    /// Where Unipile's sign-in page sends the founder's browser, which is how a new account
    /// reaches Pitchdex. Through the web app's address, so the sign-in cookie comes along.
    /// </summary>
    public string AccountCallbackUrl => $"{FrontendUrl.TrimEnd('/')}/api/integrations/unipile/connected";

    /// <summary>
    /// Where the provider sends the founder after signing in: the Account page, which then
    /// refreshes the accounts. Mailboxes land on its Email accounts tab. A reconnect doesn't
    /// know the channel, so it lands on the first tab.
    /// </summary>
    public string ConnectedRedirectUrl(AccountChannel? channel) => AccountPageUrl(connected: true, channel);

    public string FailedRedirectUrl(AccountChannel? channel) => AccountPageUrl(connected: false, channel);

    private string AccountPageUrl(bool connected, AccountChannel? channel) =>
        $"{FrontendUrl.TrimEnd('/')}/account?connected={(connected ? 1 : 0)}" +
        (channel == AccountChannel.Email ? "&tab=email" : "");
}
