using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Pitchdex.Application.Integrations;

namespace Pitchdex.Infrastructure.Messaging.Unipile;

/// <summary>
/// The raw Unipile V2 REST API (https://developer.unipile.com/v2.0). One method per endpoint
/// Pitchdex uses. Responses are read as JSON documents and picked apart by the classes
/// that use them, so a field Unipile adds or renames never breaks deserialization.
/// </summary>
internal sealed class UnipileClient(HttpClient http)
{
    private const int PageSize = 100;

    /// <summary>Accepts a public identifier as well as a system id, and has the profile sections Pitchdex reads.</summary>
    private const string LinkedInClassic = "variant=linkedin_classic";

    /// <summary>Where new LinkedIn chats start (https://developer.unipile.com/v2.0/docs/linkedin-send-messages).</summary>
    private const string LinkedInClassicInbox = "CLASSIC_PRIMARY";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<string> CreateAuthLinkAsync(AuthLinkRequest request, CancellationToken ct)
    {
        using var response = await SendAsync(Post("auth/link", request), ct);

        return response.RootElement.Str("link")
            ?? throw new ProviderException("Unipile didn't return a sign-in link.");
    }

    public Task<JsonDocument> ListAccountsAsync(int offset, CancellationToken ct) =>
        GetAsync($"accounts?limit={PageSize}&offset={offset}", ct);

    public Task<JsonDocument> GetAccountAsync(string accountId, CancellationToken ct) =>
        GetAsync($"accounts/{Esc(accountId)}", ct);

    public async Task DeleteAccountAsync(string accountId, CancellationToken ct)
    {
        using var _ = await SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"accounts/{Esc(accountId)}"), ct);
    }

    /// <summary>One page of the application's webhook endpoints, each with its signing secret.</summary>
    public Task<JsonDocument> ListWebhooksAsync(int offset, CancellationToken ct) =>
        GetAsync($"webhooks/endpoints/?offset={offset}", ct);

    /// <summary>A webhook endpoint for every account in the application, including ones connected later.</summary>
    public Task<JsonDocument> CreateWebhookAsync(CreateWebhookRequest request, CancellationToken ct) =>
        SendAsync(Post("webhooks/endpoints/", request), ct);

    /// <param name="idempotencyKey">Unipile's V2 documentation doesn't list this header, so a retry may not be protected by it.</param>
    public Task<JsonDocument> SendEmailAsync(
        string accountId,
        string toAddress,
        string? toName,
        string subject,
        string plainText,
        string idempotencyKey,
        string? replyToEmailId,
        CancellationToken ct)
    {
        var body = new SendEmailRequest([new EmailAttendee(toAddress, toName)], subject, plainText, replyToEmailId);
        var request = Post($"{Esc(accountId)}/emails/send", body);
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        return SendAsync(request, ct);
    }

    /// <summary>
    /// A LinkedIn profile, looked up by the part of the link after /in/ or by its provider id.
    /// With sections, it also has a preview of their experience, education and other sections.
    /// </summary>
    public Task<JsonDocument> GetUserProfileAsync(string accountId, string identifier, bool withSections, CancellationToken ct) =>
        GetAsync(
            $"{Esc(accountId)}/users/{Esc(identifier)}?{LinkedInClassic}" + (withSections ? "&with_sections=linkedin_*_preview" : ""),
            ct);

    /// <summary>Tells LinkedIn the profile was viewed, using the token from the profile just fetched.</summary>
    public async Task ReportProfileVisitAsync(string accountId, string token, CancellationToken ct)
    {
        using var _ = await SendAsync(
            new HttpRequestMessage(HttpMethod.Post, $"{Esc(accountId)}/users/visit-profile?token={Esc(token)}"),
            ct);
    }

    public async Task SendInvitationAsync(string accountId, string userId, string? note, CancellationToken ct)
    {
        using var _ = await SendAsync(Post($"{Esc(accountId)}/users/me/relation-requests", new RelationRequest(userId, note)), ct);
    }

    /// <summary>
    /// Messages a LinkedIn user, starting the chat if there isn't one yet. LinkedIn has several
    /// inboxes (classic, Sales Navigator, Recruiter), so Unipile refuses its plain chats/send and
    /// wants the inbox named. The classic primary inbox is the one ordinary messages start from.
    /// </summary>
    public Task<JsonDocument> StartChatAsync(string accountId, string userId, string text, CancellationToken ct) =>
        SendAsync(Post($"{Esc(accountId)}/inboxes/{LinkedInClassicInbox}/chats/send", new StartChatRequest(userId, text)), ct);

    public Task<JsonDocument> ListEmailsAsync(string accountId, DateTimeOffset after, ListPage page, CancellationToken ct) =>
        GetAsync($"{Esc(accountId)}/emails?{page.Query($"limit={PageSize}&after={Timestamp(after)}")}", ct);

    /// <summary>The account's chats, most recent message first.</summary>
    public Task<JsonDocument> ListChatsAsync(string accountId, ListPage page, CancellationToken ct) =>
        GetAsync($"{Esc(accountId)}/chats?{page.Query($"limit={PageSize}")}", ct);

    public Task<JsonDocument> ListChatMessagesAsync(string accountId, string chatId, DateTimeOffset after, CancellationToken ct) =>
        GetAsync($"{Esc(accountId)}/chats/{Esc(chatId)}/messages?limit={PageSize}&after={Timestamp(after)}", ct);

    /// <summary>One page of the account's connections.</summary>
    public Task<JsonDocument> ListRelationsAsync(string accountId, ListPage page, CancellationToken ct) =>
        GetAsync($"{Esc(accountId)}/users/me/relations?{page.Query($"limit={PageSize}")}", ct);

    private static string Esc(string value) => Uri.EscapeDataString(value);

    private static string Timestamp(DateTimeOffset value) =>
        Esc(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));

    private static HttpRequestMessage Post<T>(string path, T body) =>
        new(HttpMethod.Post, path) { Content = JsonContent.Create(body, options: Json) };

    private Task<JsonDocument> GetAsync(string path, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, path), ct);

    /// <summary>Sends a request and returns the JSON body, or throws a ProviderException with Unipile's reason.</summary>
    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using (request)
        {
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, ct);
            }
            catch (HttpRequestException ex)
            {
                throw new ProviderException("Couldn't reach Unipile. Try again in a minute.", ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                // The client's own time limit, not a shutdown: retried like any other failed request.
                throw new ProviderException("Unipile didn't answer in time. Try again in a minute.", ex);
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ProviderException($"Unipile refused the request: {ReadError(text, (int)response.StatusCode)}");
                }

                return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            }
        }
    }

    /// <summary>Unipile errors are problem-details JSON. Falls back to the status code.</summary>
    private static string ReadError(string body, int status)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            foreach (var field in new[] { "detail", "title", "message" })
            {
                if (json.RootElement.Str(field) is { Length: > 0 } message)
                {
                    return message;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON; use the status code below.
        }

        return $"HTTP {status}";
    }
}

/// <summary>
/// Where a page of a list starts. Unipile pages by cursor or by offset depending on the
/// provider, and shows which only by what it returns.
/// </summary>
internal readonly record struct ListPage(string? Cursor = null, int Offset = 0)
{
    /// <summary>Unipile asks for the cursor alone: it already carries the filters. An offset needs them repeated.</summary>
    public string Query(string filters)
    {
        if (Cursor is not null)
        {
            return $"cursor={Uri.EscapeDataString(Cursor)}";
        }

        return Offset > 0 ? $"{filters}&offset={Offset}" : filters;
    }

    /// <summary>
    /// The page after this response, or empty when it was the last. A list paged by cursor ends
    /// when the cursor stops coming. One paged by offset never sends a cursor, and ends with an
    /// empty page.
    /// </summary>
    public ListPage? Next(JsonDocument response)
    {
        if (response.Cursor() is { } cursor)
        {
            return new ListPage(cursor);
        }

        var count = response.Items().Count();
        return Cursor is not null || count == 0 ? null : new ListPage(Offset: Offset + count);
    }
}

/// <param name="Providers">For a new account. Leave empty when reconnecting.</param>
/// <param name="AccountId">For reconnecting. Leave empty for a new account.</param>
internal sealed record AuthLinkRequest(
    [property: JsonPropertyName("providers")] IReadOnlyList<string>? Providers,
    [property: JsonPropertyName("account_id")] string? AccountId,
    [property: JsonPropertyName("expires_on")] string ExpiresOn,
    [property: JsonPropertyName("redirect_uri")] string RedirectUri);

/// <param name="AccountIds">Empty means every account, and accounts connected later join automatically.</param>
internal sealed record CreateWebhookRequest(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("trigger_events")] IReadOnlyList<string> TriggerEvents,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("account_ids")] IReadOnlyList<string>? AccountIds = null);

internal sealed record EmailAttendee(
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("display_name")] string? DisplayName);

internal sealed record SendEmailRequest(
    [property: JsonPropertyName("to")] IReadOnlyList<EmailAttendee> To,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("plain_text")] string PlainText,
    [property: JsonPropertyName("reply_to_provider_id")] string? ReplyToProviderId);

internal sealed record RelationRequest(
    [property: JsonPropertyName("user_id")] string UserId,
    [property: JsonPropertyName("message")] string? Message);

internal sealed record StartChatRequest(
    [property: JsonPropertyName("users_ids")] string UsersIds,
    [property: JsonPropertyName("text")] string Text);
