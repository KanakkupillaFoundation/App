using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class MerchantAliasConfiguration : IEntityTypeConfiguration<MerchantAlias>
{
    public void Configure(EntityTypeBuilder<MerchantAlias> builder)
    {
        builder.ToTable("MerchantAliases", table =>
        {
            table.HasCheckConstraint(
                "CK_MerchantAliases_Type",
                "\"TransactionType\" IN ('Income', 'Expense')");
            table.HasCheckConstraint(
                "CK_MerchantAliases_Text",
                "length(trim(\"AliasText\")) > 0 AND length(trim(\"NormalizedAlias\")) > 0");
            table.HasCheckConstraint(
                "CK_MerchantAliases_Category",
                "length(trim(\"Category\")) > 0");
        });

        builder.HasKey(alias => alias.Id);
        builder.Property(alias => alias.Id).ValueGeneratedNever();
        builder.Property(alias => alias.TransactionType).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(alias => alias.AliasText).HasMaxLength(120).IsRequired();
        builder.Property(alias => alias.NormalizedAlias).HasMaxLength(120).IsRequired();
        builder.Property(alias => alias.Category).HasMaxLength(50).IsRequired();
        builder.Property(alias => alias.Labels).HasMaxLength(500).IsRequired();
        builder.Property(alias => alias.IsActive).IsRequired();
        builder.Property(alias => alias.CreatedAtUtc).IsRequired();
        builder.Property(alias => alias.UpdatedAtUtc).IsRequired();

        builder.HasIndex(alias => new { alias.UserId, alias.TransactionType, alias.NormalizedAlias })
            .IsUnique()
            .HasDatabaseName("UX_MerchantAliases_User_Type_Normalized");
        builder.HasIndex(alias => new { alias.UserId, alias.IsActive });

        builder.HasOne(alias => alias.User)
            .WithMany(user => user.MerchantAliases)
            .HasForeignKey(alias => alias.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
