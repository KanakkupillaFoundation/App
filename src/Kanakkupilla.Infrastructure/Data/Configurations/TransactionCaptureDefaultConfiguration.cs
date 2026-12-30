using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class TransactionCaptureDefaultConfiguration
    : IEntityTypeConfiguration<TransactionCaptureDefault>
{
    public void Configure(EntityTypeBuilder<TransactionCaptureDefault> builder)
    {
        builder.HasKey(item => new { item.UserId, item.TransactionType });
        builder.Property(item => item.TransactionType)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(item => item.Category).HasMaxLength(50).IsRequired();
        builder.Property(item => item.UpdatedAtUtc).IsRequired();
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_TransactionCaptureDefaults_Shape",
            "(\"TransactionType\" = 'Transfer' AND \"Category\" = 'transfer' " +
            "AND \"TransferToAccountId\" IS NOT NULL AND \"AccountId\" <> \"TransferToAccountId\") OR " +
            "(\"TransactionType\" IN ('Expense', 'Income') AND \"TransferToAccountId\" IS NULL)"));

        builder.HasOne(item => item.User)
            .WithMany(user => user.TransactionCaptureDefaults)
            .HasForeignKey(item => item.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(item => item.Account)
            .WithMany()
            .HasForeignKey(item => item.AccountId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(item => item.TransferToAccount)
            .WithMany()
            .HasForeignKey(item => item.TransferToAccountId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
