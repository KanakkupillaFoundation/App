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

        // Query indexes: most queries filter by account + date range
        builder.HasIndex(t => t.AccountId);
        builder.HasIndex(t => t.TransactionDate);
        builder.HasIndex(t => new { t.AccountId, t.TransactionDate })
            .HasDatabaseName("IX_Transaction_AccountId_TransactionDate");
        builder.HasIndex(t => t.Category);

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
    }
}
