using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pitchdex.Domain.Investors;
using Pitchdex.Domain.Outreach;
using Pitchdex.Domain.Workspaces;

namespace Pitchdex.Infrastructure.Persistence.Configurations;

internal sealed class DoNotContactConfiguration : IEntityTypeConfiguration<DoNotContact>
{
    public void Configure(EntityTypeBuilder<DoNotContact> builder)
    {
        builder.ToTable("do_not_contacts");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.Property(d => d.Email).HasMaxLength(320);
        builder.Property(d => d.LinkedInId).HasColumnName("linkedin_id").HasMaxLength(200);
        builder.Property(d => d.Reason).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.Note).HasMaxLength(500);

        // Every send asks: is this address, or this LinkedIn id, on the list?
        builder.HasIndex(d => d.Email).IsUnique().HasFilter("email IS NOT NULL");
        builder.HasIndex(d => d.LinkedInId).IsUnique().HasFilter("linkedin_id IS NOT NULL");

        // The entry outlives the founder's workspace: the investor still opted out.
        builder.HasOne<Workspace>().WithMany().HasForeignKey(d => d.SourceWorkspaceId).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class InvestorContactConfiguration : IEntityTypeConfiguration<InvestorContact>
{
    public void Configure(EntityTypeBuilder<InvestorContact> builder)
    {
        // Named here because InvestorContacts.RecordAsync writes to it in SQL.
        builder.ToTable("investor_contacts");
        builder.HasKey(c => new { c.InvestorId, c.WorkspaceId });

        builder.HasOne<Investor>().WithMany().HasForeignKey(c => c.InvestorId).OnDelete(DeleteBehavior.Cascade);

        // The weekly limit asks: which workspaces wrote to this investor since last week?
        builder.HasIndex(c => new { c.InvestorId, c.LastContactedAt });
    }
}
