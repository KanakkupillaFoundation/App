using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Direction)
            .HasConversion<string>()
            .HasMaxLength(10)
            .IsRequired();
        builder.Property(entry => entry.Amount)
            .HasColumnType("decimal(18,2)")
            .IsRequired();
        builder.Property(entry => entry.Currency)
            .HasConversion<string>()
            .HasMaxLength(10)
            .IsRequired();
        builder.Property(entry => entry.CreatedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_LedgerEntries_Amount_Positive",
                "\"Amount\" > 0");
            table.HasCheckConstraint(
                "CK_LedgerEntries_Direction",
                "\"Direction\" IN ('Debit', 'Credit')");
        });

        builder.HasIndex(entry => entry.AccountId);
        builder.HasIndex(entry => entry.TransactionId);
        builder.HasIndex(entry => new { entry.TransactionId, entry.Direction })
            .IsUnique()
            .HasDatabaseName("UX_LedgerEntries_Transaction_Direction");

        builder.HasOne(entry => entry.Transaction)
            .WithMany(transaction => transaction.LedgerEntries)
            .HasForeignKey(entry => entry.TransactionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(entry => entry.Account)
            .WithMany(account => account.LedgerEntries)
            .HasForeignKey(entry => entry.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
