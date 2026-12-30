using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class RecurringTransactionConfiguration : IEntityTypeConfiguration<RecurringTransaction>
{
    public void Configure(EntityTypeBuilder<RecurringTransaction> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(r => r.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(r => r.TransactionType).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.Category).HasMaxLength(50).IsRequired();
        builder.Property(r => r.Note).HasMaxLength(500);
        builder.Property(r => r.Frequency).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.StartDate).IsRequired();
        builder.Property(r => r.CreatedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_RecurringTransactions_Amount_Positive",
                "\"Amount\" > 0");
            table.HasCheckConstraint(
                "CK_RecurringTransactions_DayOfMonth",
                "\"DayOfMonth\" IS NULL OR (\"DayOfMonth\" >= 1 AND \"DayOfMonth\" <= 28)");
            table.HasCheckConstraint(
                "CK_RecurringTransactions_DateRange",
                "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
            table.HasCheckConstraint(
                "CK_RecurringTransactions_NoTransfer",
                "\"TransactionType\" <> 'Transfer'");
        });

        builder.HasIndex(r => r.AccountId);
        builder.HasIndex(r => r.IsActive);

        builder.HasOne(r => r.Account)
            .WithMany()
            .HasForeignKey(r => r.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
