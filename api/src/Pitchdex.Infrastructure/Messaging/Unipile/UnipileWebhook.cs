using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;

namespace Pitchdex.Infrastructure.Messaging.Unipile;

/// <summary>
/// Reads the calls Unipile's webhook makes (https://developer.unipile.com/v2.0/docs/configure-a-webhook).
/// Unipile signs each one with the endpoint's secret: the unipile-signature header holds
/// <c>t=&lt;unix seconds&gt;,v0=&lt;hex HMAC-SHA256 of "t.body"&gt;</c>. A call without a valid,
/// recent signature is refused, so nobody else can post made-up replies or account changes.
/// </summary>
public sealed class UnipileWebhook(MessagingSettings settings, TimeProvider clock)
{
    public const string SignatureHeader = "unipile-signature";

    /// <summary>Where Unipile calls, under the API's public address.</summary>
    public const string Path = "/api/integrations/unipile/webhook";

    /// <summary>What the webhook is registered for. Anything else Unipile sends is ignored.</summary>
    public static readonly IReadOnlyList<string> Events =
    [
        "message.new",
        "email.new",
        "account.status.running",
        "account.status.degraded",
        "account.status.partial",
        "account.status.disconnected",
        "account.status.errored",
        "account.reconnect",
        "account.remove",
    ];

    /// <summary>
    /// Older signatures are refused, so a call someone captured can't be replayed later. Unipile
    /// retries a failed call after 2 and 12 seconds, well within this.
    /// </summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    public bool IsEnabled => settings.UsesWebhooks;

    /// <summary>True when the call carries Unipile's signature of exactly this body, made recently.</summary>
    public bool IsAuthentic(byte[] body, string? signature)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        string? timestamp = null;
        var candidates = new List<string>();
        foreach (var part in signature.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var (name, value) = part.IndexOf('=') is var at and > 0 ? (part[..at], part[(at + 1)..]) : (part, "");
            if (name == "t")
            {
                timestamp = value;
            }
            else if (name == "v0")
            {
                candidates.Add(value);
            }
        }

        if (!long.TryParse(timestamp, out var seconds) || candidates.Count == 0)
        {
            return false;
        }

        var age = clock.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (age > MaxAge || age < -MaxAge)
        {
            return false;
        }

        // Signed: the timestamp exactly as sent, a dot, then the raw body.
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(settings.UnipileWebhookSecret!));
        hmac.AppendData(Encoding.UTF8.GetBytes($"{timestamp}."));
        hmac.AppendData(body);
        var expected = hmac.GetHashAndReset();

        return candidates.Any(candidate => Matches(candidate, expected));
    }

    private static bool Matches(string hex, byte[] expected)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hex), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// The event in a call already found authentic. Empty for events Pitchdex doesn't use.
    /// Throws <see cref="JsonException"/> when the body isn't JSON.
    /// </summary>
    public ProviderEvent? Read(byte[] body)
    {
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var type = root.Str("type");
        var payload = root.At("payload") ?? default;
        var accountId = root.Str("account_id") ?? payload.Str("account", "id") ?? payload.Str("account_id");
        if (type is null || accountId is null)
        {
            return null;
        }

        return type switch
        {
            // The payload is the message itself; a wrapper is accepted too, in case Unipile adds one.
            "message.new" => UnipileMessagingProvider.ToLinkedInMessage(payload.At("message") ?? payload) is { } message
                ? new MessageArrived(accountId, message)
                : null,

            // Who sent it is checked against the account's address when it's stored.
            "email.new" => UnipileMessagingProvider.ToEmail(payload.At("email") ?? payload, accountAddress: null) is { } email
                ? new MessageArrived(accountId, email)
                : null,

            // Degraded and partial accounts still work, at least in part, so they carry on, as the account sync treats them.
            "account.status.running" or "account.status.degraded" or "account.status.partial" or "account.reconnect" =>
                new AccountStatusChanged(accountId, AccountStatus.Connected),
            "account.status.disconnected" or "account.status.errored" =>
                new AccountStatusChanged(accountId, AccountStatus.NeedsReconnect),
            "account.remove" => new AccountStatusChanged(accountId, AccountStatus.Disconnected),
            _ => null,
        };
    }
}

/// <summary>A webhook endpoint at Unipile.</summary>
/// <param name="Created">False when one was already registered for that address and was kept.</param>
/// <param name="MissingEvents">Events Pitchdex needs that a kept endpoint isn't registered for.</param>
public sealed record UnipileWebhookEndpoint(string Id, string Url, string Secret, bool Created, IReadOnlyList<string> MissingEvents);

/// <summary>
/// Registers Pitchdex's webhook at Unipile: one endpoint for every account in the application,
/// so accounts connected later are covered without registering again. Run once per
/// environment, from the register-webhook command.
/// </summary>
public sealed class UnipileWebhookRegistration
{
    private const int MaxPages = 50;

    private readonly UnipileClient unipile;

    internal UnipileWebhookRegistration(UnipileClient unipile) => this.unipile = unipile;

    public async Task<UnipileWebhookEndpoint> RegisterAsync(Uri url, CancellationToken ct)
    {
        // Two endpoints for one address would deliver every event twice, so an existing one is kept.
        if (await FindAsync(url, ct) is { } existing)
        {
            return existing;
        }

        using var response = await unipile.CreateWebhookAsync(
            new CreateWebhookRequest(url.ToString(), UnipileWebhook.Events, "Pitchdex: new messages and account status"),
            ct);
        return Read(response.RootElement, created: true)
            ?? throw new ProviderException("Unipile didn't return the new webhook's id and secret.");
    }

    private async Task<UnipileWebhookEndpoint?> FindAsync(Uri url, CancellationToken ct)
    {
        var offset = 0;
        for (var page = 0; page < MaxPages; page++)
        {
            using var response = await unipile.ListWebhooksAsync(offset, ct);
            var items = response.Items().ToList();
            var match = items.FirstOrDefault(item => string.Equals(item.Str("url")?.TrimEnd('/'), url.ToString().TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
            if (match.ValueKind == JsonValueKind.Object)
            {
                return Read(match, created: false);
            }

            offset += items.Count;
            if (items.Count == 0 || !response.RootElement.Flag("has_more"))
            {
                return null;
            }
        }

        return null;
    }

    private static UnipileWebhookEndpoint? Read(JsonElement item, bool created)
    {
        if (item.Str("id") is not { } id || item.Str("secret") is not { } secret)
        {
            return null;
        }

        var events = item.Array("trigger_events").Select(e => e.GetString()).OfType<string>().ToHashSet();
        return new UnipileWebhookEndpoint(id, item.Str("url") ?? "", secret, created, UnipileWebhook.Events.Where(e => !events.Contains(e)).ToList());
    }
}
