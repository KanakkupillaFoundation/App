using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class StatementImportRowConfiguration : IEntityTypeConfiguration<StatementImportRow>
{
    public void Configure(EntityTypeBuilder<StatementImportRow> builder)
    {
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.SourceReference).HasMaxLength(120).IsRequired();
        builder.Property(row => row.ReferenceKey).HasMaxLength(64).IsRequired();
        builder.Property(row => row.DeduplicationKey).HasMaxLength(64).IsRequired();
        builder.Property(row => row.TransactionType).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(row => row.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(row => row.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(row => row.Category).HasMaxLength(50).IsRequired();
        builder.Property(row => row.Note).HasMaxLength(500);
        builder.Property(row => row.Tags).HasMaxLength(500).IsRequired();
        builder.Property(row => row.RunningBalance).HasColumnType("decimal(18,2)");
        builder.Property(row => row.Resolution).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(row => row.CreatedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_StatementImportRows_RowNumber",
                "\"RowNumber\" >= 2");
            table.HasCheckConstraint(
                "CK_StatementImportRows_Hashes",
                "length(\"ReferenceKey\") = 64 AND length(\"DeduplicationKey\") = 64");
            table.HasCheckConstraint(
                "CK_StatementImportRows_Type",
                "\"TransactionType\" IN ('Income', 'Expense')");
            table.HasCheckConstraint(
                "CK_StatementImportRows_Amount",
                "\"Amount\" > 0 AND \"Amount\" = round(\"Amount\", 2)");
            table.HasCheckConstraint(
                "CK_StatementImportRows_Resolution",
                "\"Resolution\" IN ('Imported', 'MatchedExisting', 'SkippedDuplicate')");
        });

        builder.HasIndex(row => new { row.StatementImportId, row.RowNumber })
            .IsUnique()
            .HasDatabaseName("UX_StatementImportRows_Import_RowNumber");
        builder.HasIndex(row => new { row.StatementImportId, row.ReferenceKey })
            .IsUnique()
            .HasDatabaseName("UX_StatementImportRows_Import_Reference");
        builder.HasIndex(row => new { row.AccountId, row.ReferenceKey });
        builder.HasIndex(row => new { row.AccountId, row.DeduplicationKey });
        builder.HasIndex(row => row.TransactionId);

        builder.HasOne(row => row.StatementImport)
            .WithMany(statement => statement.Rows)
            .HasForeignKey(row => row.StatementImportId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(row => row.Account)
            .WithMany(account => account.StatementImportRows)
            .HasForeignKey(row => row.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(row => row.Transaction)
            .WithMany(transaction => transaction.StatementImportRows)
            .HasForeignKey(row => row.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
