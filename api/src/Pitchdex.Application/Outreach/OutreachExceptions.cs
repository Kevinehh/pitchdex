using Pitchdex.Application.Common;

namespace Pitchdex.Application.Outreach;

/// <summary>The lead is on Pitchdex's do-not-contact list, so nothing may be sent to them.</summary>
public sealed class DoNotContactException(string message) : UseCaseException(message);

/// <summary>
/// The shared investor has heard from as many workspaces this week as the limit allows. Only
/// campaign sends are held back; <see cref="RetryAt"/> is when the next place frees up.
/// </summary>
public sealed class InvestorBusyException(DateTimeOffset retryAt, string message) : Exception(message)
{
    public DateTimeOffset RetryAt { get; } = retryAt;
}
