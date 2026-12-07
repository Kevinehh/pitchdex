using Pitchdex.Domain.Outreach;

namespace Pitchdex.Application.Outreach;

/// <summary>The "Outreach" section of the API's settings: limits that protect investors from too much email.</summary>
public sealed record OutreachSettings
{
    public const string Section = "Outreach";

    /// <summary>
    /// How many workspaces may write to one shared investor in a rolling week. Campaign steps
    /// past that wait for a place to free up. 0 turns the limit off.
    /// </summary>
    public int InvestorWorkspacesPerWeek { get; init; } = InvestorOutreach.DefaultWorkspacesPerWeek;
}
