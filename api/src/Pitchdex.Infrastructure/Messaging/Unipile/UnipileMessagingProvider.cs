using System.Globalization;
using System.Text.Json;
using Pitchdex.Application.Integrations;
using Pitchdex.Domain.Accounts;
using Pitchdex.Domain.Leads;
using Pitchdex.Domain.Messages;

namespace Pitchdex.Infrastructure.Messaging.Unipile;

/// <summary>Pitchdex's messaging interfaces, carried out through Unipile.</summary>
internal sealed class UnipileMessagingProvider(UnipileClient unipile, MessagingSettings settings, TimeProvider clock)
    : IAccountProvider, IEmailChannel, ILinkedInChannel, IInboxProvider
{
    /// <summary>Google and Microsoft sign-in only: no IMAP/SMTP mailboxes that founders set up by hand.</summary>
    private static readonly string[] EmailProviders = ["google", "outlook"];
    private static readonly string[] LinkedInProviders = ["linkedin"];

    /// <summary>How many pages one sync reads per account, so a huge backlog can't stall the others.</summary>
    private const int MaxPagesPerSync = 5;

    /// <summary>
    /// A safety stop for reading the account list, which is otherwise read to the end: 100,000
    /// accounts. Reaching it fails the read rather than returning part of the list, because an
    /// account missing from the list is marked Disconnected.
    /// </summary>
    private const int MaxAccountPages = 1000;

    public async Task<Uri> CreateConnectLinkAsync(AccountChannel channel, CancellationToken ct)
    {
        var providers = channel == AccountChannel.Email ? EmailProviders : LinkedInProviders;
        return new Uri(await unipile.CreateAuthLinkAsync(AuthLink(providers, accountId: null), ct));
    }

    public async Task<Uri> CreateReconnectLinkAsync(string accountExternalId, CancellationToken ct) =>
        new(await unipile.CreateAuthLinkAsync(AuthLink(providers: null, accountExternalId), ct));

    private AuthLinkRequest AuthLink(IReadOnlyList<string>? providers, string? accountId) =>
        new(
            providers,
            accountId,
            // Short-lived on purpose: the link is used right away.
            clock.GetUtcNow().AddHours(1).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            settings.AccountCallbackUrl);

    public async Task<IReadOnlyList<ProviderAccount>> ListAccountsAsync(CancellationToken ct)
    {
        var results = new List<ProviderAccount>();
        var offset = 0;

        for (var page = 0; page < MaxAccountPages; page++)
        {
            using var response = await unipile.ListAccountsAsync(offset, ct);
            var items = response.Items().ToList();
            results.AddRange(items.Select(ToAccount).OfType<ProviderAccount>());
            offset += items.Count;

            if (items.Count == 0 || !response.RootElement.Flag("has_more"))
            {
                return results;
            }
        }

        throw new ProviderException($"Unipile's account list is longer than {MaxAccountPages} pages, so it wasn't read to the end.");
    }

    public async Task<ProviderAccount?> GetAccountAsync(string externalId, CancellationToken ct)
    {
        using var response = await unipile.GetAccountAsync(externalId, ct);
        return ToAccount(response.RootElement);
    }

    public Task RemoveAccountAsync(string externalId, CancellationToken ct) =>
        unipile.DeleteAccountAsync(externalId, ct);

    /// <summary>Email and LinkedIn accounts become ProviderAccounts. Other kinds (WhatsApp, calendars) are skipped.</summary>
    private static ProviderAccount? ToAccount(JsonElement item)
    {
        var id = item.Str("id");
        var provider = item.Str("provider");
        if (id is null || provider is null)
        {
            return null;
        }

        var name = item.Str("name");
        var userId = item.Str("user_id");

        // Unipile has no address field. For a mailbox it's usually the name or the owner's id;
        // for LinkedIn, the owner's id is what stays the same across sign-ins.
        var (channel, address) = provider switch
        {
            "linkedin" => (AccountChannel.LinkedIn, userId),
            "google" or "outlook" => (AccountChannel.Email, new[] { name, userId }.FirstOrDefault(v => v?.Contains('@') == true)),
            _ => ((AccountChannel?)null, (string?)null),
        };

        if (channel is null)
        {
            return null;
        }

        return new ProviderAccount(
            id,
            channel.Value,
            provider,
            name ?? address ?? provider,
            address,
            ReadStatus(item),
            item.Str("metadata", "v1_account_id"));
    }

    /// <summary>
    /// Disconnected and errored accounts need the founder to sign in again. Partial and
    /// degraded ones are still working, at least in part, so they carry on.
    /// </summary>
    private static AccountStatus ReadStatus(JsonElement item) =>
        item.Str("status") is "disconnected" or "errored" ? AccountStatus.NeedsReconnect : AccountStatus.Connected;

    public async Task<SentItem> SendAsync(OutgoingEmail email, CancellationToken ct)
    {
        using var response = await unipile.SendEmailAsync(
            email.AccountExternalId, email.ToAddress, email.ToName, email.Subject, email.Body, email.IdempotencyKey, email.ReplyToExternalId, ct);

        // Unipile doesn't report the thread when sending. Replies are matched by address instead.
        return new SentItem(response.RootElement.Str("id"), ThreadId: null);
    }

    public async Task<LinkedInPerson> GetProfileAsync(string accountExternalId, string identifier, bool withBackground, CancellationToken ct)
    {
        using var response = await unipile.GetUserProfileAsync(accountExternalId, identifier, withBackground, ct);
        return ReadPerson(response.RootElement, withBackground);
    }

    /// <summary>Unipile looks without telling the person, so the view is reported separately, right after looking.</summary>
    public async Task<LinkedInPerson> ViewProfileAsync(string accountExternalId, string identifier, CancellationToken ct)
    {
        using var response = await unipile.GetUserProfileAsync(accountExternalId, identifier, withSections: false, ct);
        var person = ReadPerson(response.RootElement, withBackground: false);

        if (response.RootElement.Str("specifics", "notify_visit_token") is { } token)
        {
            await unipile.ReportProfileVisitAsync(accountExternalId, token, ct);
        }

        return person;
    }

    private static LinkedInPerson ReadPerson(JsonElement profile, bool withBackground)
    {
        var providerId = profile.Str("id")
            ?? throw new ProviderException("LinkedIn didn't return that profile. Check the lead's LinkedIn link.");

        return new LinkedInPerson(
            providerId,
            profile.Str("description"),
            profile.Str("location") ?? profile.Str("specifics", "location"),
            profile.Str("public_picture_url"),
            profile.Str("specifics", "network_distance") switch
            {
                "FIRST_DEGREE" => LinkedInDegree.First,
                "SECOND_DEGREE" => LinkedInDegree.Second,
                "THIRD_DEGREE" => LinkedInDegree.Third,
                "OUT_OF_NETWORK" => LinkedInDegree.OutOfNetwork,
                _ => null,
            },
            profile.Flag("specifics", "is_open_profile"),
            profile.Flag("specifics", "is_premium"),
            withBackground ? ReadBackground(profile) : null);
    }

    private static LinkedInBackground ReadBackground(JsonElement profile) =>
        new(
            profile.Str("bio") ?? profile.Str("specifics", "bio"),
            profile.Int("followers_count") ?? profile.Int("specifics", "followers_count"),
            profile.Int("relations_count") ?? profile.Int("specifics", "relations_count"),
            profile.Int("shared_relations_count") ?? profile.Int("specifics", "shared_relations_count"),
            profile.Array("specifics", "experience")
                .Select(role => (Role: role, Title: role.Str("job_title") ?? role.Str("title")))
                .Where(item => item.Title is not null)
                .Select(item => new LinkedInRole(
                    item.Title!,
                    item.Role.Str("company", "name"),
                    item.Role.Str("company", "picture_url"),
                    ProfileDate(item.Role.Str("started_on")),
                    ProfileDate(item.Role.Str("ended_on")),
                    item.Role.Str("description") is { Length: > 0 } description ? description : null))
                .ToList(),
            profile.Array("specifics", "education")
                .Where(school => school.Str("school", "name") is not null)
                .Select(school => new LinkedInSchool(
                    school.Str("school", "name")!,
                    school.Str("degree"),
                    school.Str("school", "picture_url"),
                    ProfileDate(school.Str("started_on")),
                    ProfileDate(school.Str("ended_on"))))
                .ToList());

    /// <summary>Unipile writes profile dates as month/day/year, such as 03/01/2022.</summary>
    private static DateOnly? ProfileDate(string? value) =>
        DateOnly.TryParseExact(value, "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    public Task SendInvitationAsync(string accountExternalId, string profileId, string? note, CancellationToken ct) =>
        unipile.SendInvitationAsync(accountExternalId, profileId, note, ct);

    public async Task<SentItem> SendMessageAsync(string accountExternalId, string profileId, string text, CancellationToken ct)
    {
        using var response = await unipile.StartChatAsync(accountExternalId, profileId, text, ct);
        var root = response.RootElement;
        return new SentItem(root.Str("message_id"), root.Str("chat_id"));
    }

    public async Task<IReadOnlyList<LinkedInConnection>> ListRecentConnectionsAsync(string accountExternalId, int max, CancellationToken ct)
    {
        var results = new Dictionary<string, LinkedInConnection>();
        ListPage? page = new ListPage();

        while (results.Count < max && page is { } current)
        {
            var before = results.Count;

            using var response = await unipile.ListRelationsAsync(accountExternalId, current, ct);
            foreach (var item in response.Items())
            {
                if ((item.Str("user", "id") ?? item.Str("id")) is { } id)
                {
                    results.TryAdd(id, new LinkedInConnection(id, item.Str("user", "public_identifier")));
                }
            }

            // A page with nobody new means LinkedIn is repeating itself. Every read costs a LinkedIn call.
            page = results.Count > before ? current.Next(response) : null;
        }

        return results.Values.Take(max).ToList();
    }

    public async Task<IReadOnlyList<ProviderMessage>> FetchSinceAsync(ConnectedAccount account, DateTimeOffset since, CancellationToken ct)
    {
        var results = account.Channel == AccountChannel.Email
            ? await FetchEmailsAsync(account, since, ct)
            : await FetchLinkedInMessagesAsync(account, since, ct);

        return results.DistinctBy(m => m.ExternalId).OrderBy(m => m.SentAt).ToList();
    }

    /// <summary>Mail is read by cursor only: Gmail refuses an offset, so a page without a cursor is the last.</summary>
    private async Task<List<ProviderMessage>> FetchEmailsAsync(ConnectedAccount account, DateTimeOffset since, CancellationToken ct)
    {
        var results = new List<ProviderMessage>();
        ListPage? page = new ListPage();

        for (var read = 0; read < MaxPagesPerSync && page is { } current; read++)
        {
            using var response = await unipile.ListEmailsAsync(account.ExternalId, since, current, ct);
            results.AddRange(response.Items().Select(item => ToEmail(item, account.Address)).OfType<ProviderMessage>());
            page = response.Cursor() is { } cursor ? new ListPage(cursor) : null;
        }

        return results;
    }

    /// <summary>
    /// Unipile has no list of an account's messages, only per chat. Chats come newest first, so
    /// reading stops at the first one with nothing new.
    /// </summary>
    private async Task<List<ProviderMessage>> FetchLinkedInMessagesAsync(ConnectedAccount account, DateTimeOffset since, CancellationToken ct)
    {
        var results = new List<ProviderMessage>();
        ListPage? page = new ListPage();

        for (var read = 0; read < MaxPagesPerSync && page is { } current; read++)
        {
            using var chats = await unipile.ListChatsAsync(account.ExternalId, current, ct);

            foreach (var chat in chats.Items())
            {
                if (chat.Date("last_message_timestamp") is { } latest && latest <= since)
                {
                    return results;
                }

                if (chat.Str("id") is not { } chatId)
                {
                    continue;
                }

                using var messages = await unipile.ListChatMessagesAsync(account.ExternalId, chatId, since, ct);
                results.AddRange(messages.Items().Select(ToLinkedInMessage).OfType<ProviderMessage>());
            }

            page = current.Next(chats);
        }

        return results;
    }

    /// <summary>An email from Unipile, as its list or its webhook gives it.</summary>
    /// <param name="accountAddress">The mailbox's own address, which marks mail the founder sent. The webhook doesn't know it.</param>
    internal static ProviderMessage? ToEmail(JsonElement item, string? accountAddress)
    {
        var id = item.Str("id");
        if (id is null)
        {
            return null;
        }

        var from = item.Array("from").Select(sender => sender.Str("email")).FirstOrDefault();
        return new ProviderMessage(
            id,
            item.Str("thread_id"),
            MessageKind.Email,
            SentByAccount: from is not null && string.Equals(from, accountAddress, StringComparison.OrdinalIgnoreCase),
            item.Str("subject"),
            item.Str("body_plain") is { Length: > 0 } plain ? plain : item.Str("body") ?? "",
            from,
            item.Date("date") ?? DateTimeOffset.UtcNow);
    }

    /// <summary>LinkedIn's own notices, such as a reaction, also come through as messages. They aren't replies.</summary>
    internal static ProviderMessage? ToLinkedInMessage(JsonElement item)
    {
        var id = item.Str("id");
        if (id is null || item.Flag("is_event") || item.Flag("is_deleted"))
        {
            return null;
        }

        return new ProviderMessage(
            id,
            item.Str("chat_id"),
            MessageKind.LinkedInMessage,
            SentByAccount: item.Flag("is_sender"),
            Subject: null,
            item.Str("text") ?? "",
            item.Str("sender_id"),
            item.Date("timestamp") ?? DateTimeOffset.UtcNow);
    }
}
