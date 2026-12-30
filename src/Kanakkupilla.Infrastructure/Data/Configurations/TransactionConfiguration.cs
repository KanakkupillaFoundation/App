using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(t => t.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(t => t.TransactionType).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(t => t.Category).HasMaxLength(50).IsRequired();
        builder.Property(t => t.Note).HasMaxLength(500);
        builder.Property(t => t.TransactionDate).IsRequired();
        builder.Property(t => t.CreatedAtUtc).IsRequired();
        builder.Property(t => t.IsOpeningBalance).IsRequired();
        builder.Property(t => t.CorrectionReason).HasMaxLength(300);

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_Transactions_Amount_Positive",
                "\"Amount\" > 0");
            table.HasCheckConstraint(
                "CK_Transactions_Transfer_Shape",
                "(\"TransactionType\" = 'Transfer' AND \"TransferToAccountId\" IS NOT NULL " +
                "AND \"AccountId\" <> \"TransferToAccountId\") OR " +
                "(\"TransactionType\" <> 'Transfer' AND \"TransferToAccountId\" IS NULL)");
            table.HasCheckConstraint(
                "CK_Transactions_OpeningBalance_Shape",
                "\"IsOpeningBalance\" = 0 OR " +
                "(\"TransactionType\" IN ('Income', 'Expense') AND " +
                "\"TransferToAccountId\" IS NULL AND \"RecurringTransactionId\" IS NULL AND " +
                "\"Category\" = 'opening-balance')");
            table.HasCheckConstraint(
                "CK_Transactions_Correction_Shape",
                "(\"ReversalOfTransactionId\" IS NULL AND \"SupersedesTransactionId\" IS NULL " +
                "AND \"CorrectionReason\" IS NULL AND \"CorrectionRecordedAtUtc\" IS NULL) OR " +
                "((\"ReversalOfTransactionId\" IS NOT NULL) <> (\"SupersedesTransactionId\" IS NOT NULL) " +
                "AND \"CorrectionReason\" IS NOT NULL AND length(trim(\"CorrectionReason\")) > 0 " +
                "AND \"CorrectionRecordedAtUtc\" IS NOT NULL " +
                "AND coalesce(\"ReversalOfTransactionId\", \"SupersedesTransactionId\") <> \"Id\")");
        });

        // Query indexes: most queries filter by account + date range
        builder.HasIndex(t => t.AccountId);
        builder.HasIndex(t => t.TransactionDate);
        builder.HasIndex(t => new { t.AccountId, t.TransactionDate })
            .HasDatabaseName("IX_Transaction_AccountId_TransactionDate");
        builder.HasIndex(t => t.Category);
        builder.HasIndex(t => new { t.RecurringTransactionId, t.TransactionDate })
            .IsUnique()
            .HasFilter("\"RecurringTransactionId\" IS NOT NULL")
            .HasDatabaseName("UX_Transactions_RecurringRule_Date");
        builder.HasIndex(t => new { t.AccountId, t.IsOpeningBalance })
            .IsUnique()
            .HasFilter("\"IsOpeningBalance\" = 1")
            .HasDatabaseName("UX_Transactions_OpeningBalance_Account");
        builder.HasIndex(t => t.ReversalOfTransactionId)
            .IsUnique()
            .HasFilter("\"ReversalOfTransactionId\" IS NOT NULL")
            .HasDatabaseName("UX_Transactions_ReversalOf");
        builder.HasIndex(t => t.SupersedesTransactionId)
            .IsUnique()
            .HasFilter("\"SupersedesTransactionId\" IS NOT NULL")
            .HasDatabaseName("UX_Transactions_Supersedes");

        // Self-referencing FK for transfer destination
        builder.HasOne(t => t.TransferToAccount)
            .WithMany()
            .HasForeignKey(t => t.TransferToAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        // FK to recurring rule
        builder.HasOne(t => t.RecurringTransaction)
            .WithMany(r => r.GeneratedTransactions)
            .HasForeignKey(t => t.RecurringTransactionId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(t => t.ReversalOfTransaction)
            .WithOne(t => t.ReversalTransaction)
            .HasForeignKey<Transaction>(t => t.ReversalOfTransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(t => t.SupersededTransaction)
            .WithOne(t => t.ReplacementTransaction)
            .HasForeignKey<Transaction>(t => t.SupersedesTransactionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
