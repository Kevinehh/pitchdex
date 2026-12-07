using System.Text;

namespace Pitchdex.Application.Outreach;

/// <summary>
/// The lines Pitchdex adds to the end of every campaign email: the founder's postal address and
/// a link to opt out. Added when the email is sent, so founders can't edit them out of a step.
/// </summary>
public static class OptOutFooter
{
    /// <summary>The words before the link. Soft on purpose: it reads like the founder wrote it.</summary>
    public const string Prompt = "Not interested? Let me know here:";

    public static string Append(string body, string link, string? postalAddress)
    {
        var email = new StringBuilder(body.TrimEnd()).Append("\n\n");
        if (OneLine(postalAddress) is { Length: > 0 } address)
        {
            email.Append(address).Append('\n');
        }

        return email.Append(Prompt).Append(' ').Append(link).ToString();
    }

    /// <summary>A postal address typed over several lines, joined into one with commas.</summary>
    public static string OneLine(string? address) =>
        string.Join(", ", (address ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd(',')));
}
