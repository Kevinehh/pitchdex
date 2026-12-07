using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Pitchdex.Application.Outreach;
using Pitchdex.Domain.Outreach;
using Pitchdex.Infrastructure.Messaging;
using Pitchdex.Infrastructure.Security;

namespace Pitchdex.Infrastructure.Outreach;

/// <summary>
/// Opt-out links like https://www.pitchdex.ai/api/u/AQx…, short enough to read in a plain-text
/// email. The token holds the lead's id and the address, signed with HMAC-SHA256, so it can't be
/// changed to opt out anyone else. It lives under /api because only that path reaches the API
/// from outside (CloudFront sends the rest of the site to the web app).
/// </summary>
internal sealed class OptOutLinks(MessagingSettings messaging, SigningKeys keys) : IOptOutLinks
{
    private const string KeyName = "opt-out-links";
    private const byte Version = 1;

    /// <summary>96 bits: far more guesses than anyone can send before finding a valid link.</summary>
    private const int MacLength = 12;

    private const int GuidLength = 16;
    private const int HeaderLength = 1 + MacLength + GuidLength;

    public async Task<string> CreateAsync(Guid leadId, string email, CancellationToken ct)
    {
        var address = Encoding.UTF8.GetBytes(DoNotContact.NormalizeEmail(email));
        var token = new byte[HeaderLength + address.Length];
        token[0] = Version;
        leadId.TryWriteBytes(token.AsSpan(1 + MacLength, GuidLength));
        address.CopyTo(token.AsSpan(HeaderLength));
        Sign(token, await keys.GetAsync(KeyName, ct)).CopyTo(token.AsSpan(1, MacLength));

        return $"{messaging.FrontendUrl.TrimEnd('/')}/api/u/{Base64Url.EncodeToString(token)}";
    }

    public async Task<OptOutTicket?> ReadAsync(string token, CancellationToken ct)
    {
        if (token.Length is 0 or > 600)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(token);
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length <= HeaderLength || bytes[0] != Version)
        {
            return null;
        }

        var expected = Sign(bytes, await keys.GetAsync(KeyName, ct));
        if (!CryptographicOperations.FixedTimeEquals(expected, bytes.AsSpan(1, MacLength)))
        {
            return null;
        }

        var leadId = new Guid(bytes.AsSpan(1 + MacLength, GuidLength));
        var email = Encoding.UTF8.GetString(bytes.AsSpan(HeaderLength));
        return new OptOutTicket(leadId, email);
    }

    /// <summary>The MAC over everything but itself: the version, the lead id and the address.</summary>
    private static byte[] Sign(byte[] token, byte[] key)
    {
        var signed = new byte[token.Length - MacLength];
        signed[0] = token[0];
        token.AsSpan(1 + MacLength).CopyTo(signed.AsSpan(1));
        return HMACSHA256.HashData(key, signed)[..MacLength];
    }
}
