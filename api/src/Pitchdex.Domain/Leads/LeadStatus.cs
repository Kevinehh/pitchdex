namespace Pitchdex.Domain.Leads;

public enum LeadStatus
{
    New,
    Contacted,
    Replied,
    Meeting,
    Passed,

    /// <summary>Asked not to be contacted. Campaigns skip them and nothing more is sent.</summary>
    OptedOut,
}
