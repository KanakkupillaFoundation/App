using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class TransactionSplitConfiguration : IEntityTypeConfiguration<TransactionSplit>
{
    public void Configure(EntityTypeBuilder<TransactionSplit> builder)
    {
        builder.HasKey(split => split.Id);
        builder.Property(split => split.Id).ValueGeneratedNever();
        builder.Property(split => split.Category).HasMaxLength(50).IsRequired();
        builder.Property(split => split.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(split => split.SortOrder).IsRequired();
        builder.Property(split => split.CreatedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_TransactionSplits_Amount_Positive",
                "\"Amount\" > 0 AND \"Amount\" = round(\"Amount\", 2)");
            table.HasCheckConstraint(
                "CK_TransactionSplits_Category",
                "length(trim(\"Category\")) > 0 AND \"Category\" NOT IN ('split', 'transfer', 'opening-balance')");
            table.HasCheckConstraint(
                "CK_TransactionSplits_SortOrder",
                "\"SortOrder\" >= 0 AND \"SortOrder\" < 20");
        });

        builder.HasIndex(split => new { split.TransactionId, split.SortOrder })
            .IsUnique()
            .HasDatabaseName("UX_TransactionSplits_Transaction_SortOrder");
        builder.HasIndex(split => new { split.TransactionId, split.Category })
            .IsUnique()
            .HasDatabaseName("UX_TransactionSplits_Transaction_Category");
        builder.HasIndex(split => split.Category);

        builder.HasOne(split => split.Transaction)
            .WithMany(transaction => transaction.Splits)
            .HasForeignKey(split => split.TransactionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
