using Pitchdex.Domain.Common;

namespace Pitchdex.Domain.Outreach;

/// <summary>
/// That a workspace has written to one of the shared investors, and when it last did. One row
/// per investor and workspace, updated on every send, so "how many founders wrote to this
/// investor this week" is a count over a handful of rows. See <see cref="InvestorOutreach"/>.
/// </summary>
public sealed class InvestorContact : IWorkspaceOwned
{
    public Guid InvestorId { get; set; }

    public Guid WorkspaceId { get; set; }

    public DateTimeOffset FirstContactedAt { get; set; }

    public DateTimeOffset LastContactedAt { get; set; }
}

/// <summary>
/// Every founder searches the same investor list, so without a limit the best-known investors
/// would get hundreds of cold emails a week, start marking them as spam, and hurt every
/// founder's deliverability. Each investor hears from a limited number of new workspaces a
/// week; campaign steps past that wait for a free place. Workspaces already writing to the
/// investor carry on, so follow-ups aren't held back.
/// </summary>
public static class InvestorOutreach
{
    /// <summary>The rolling window workspaces are counted over.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>How many workspaces may write to one investor in <see cref="Window"/>, unless settings change it.</summary>
    public const int DefaultWorkspacesPerWeek = 20;
}
