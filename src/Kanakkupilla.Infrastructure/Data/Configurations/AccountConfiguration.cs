using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("Accounts", table =>
        {
            table.HasCheckConstraint(
                "CK_Accounts_MinimumBalanceThreshold",
                "MinimumBalanceThreshold IS NULL OR (MinimumBalanceThreshold >= -999999999999999.99 AND MinimumBalanceThreshold <= 999999999999999.99)");
            table.HasCheckConstraint(
                "CK_Accounts_MaximumBalanceThreshold",
                "MaximumBalanceThreshold IS NULL OR (MaximumBalanceThreshold >= -999999999999999.99 AND MaximumBalanceThreshold <= 999999999999999.99)");
            table.HasCheckConstraint(
                "CK_Accounts_BalanceThresholdOrder",
                "MinimumBalanceThreshold IS NULL OR MaximumBalanceThreshold IS NULL OR MinimumBalanceThreshold < MaximumBalanceThreshold");
        });
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        builder.Property(a => a.Name).HasMaxLength(100).IsRequired();
        builder.Property(a => a.AccountType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(a => a.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(a => a.InitialBalance).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(a => a.IconKey).HasMaxLength(50);
        builder.Property(a => a.MinimumBalanceThreshold).HasColumnType("decimal(18,2)");
        builder.Property(a => a.MaximumBalanceThreshold).HasColumnType("decimal(18,2)");
        builder.Property(a => a.CreatedAtUtc).IsRequired();

        builder.HasIndex(a => a.UserId);
        builder.HasIndex(a => a.OwnerId);
        builder.HasIndex(a => a.IsArchived);

        builder.HasOne(a => a.Owner)
            .WithMany()
            .HasForeignKey(a => a.OwnerId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(a => a.Transactions)
            .WithOne(t => t.Account)
            .HasForeignKey(t => t.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
