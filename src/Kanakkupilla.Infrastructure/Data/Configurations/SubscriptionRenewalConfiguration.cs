using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class SubscriptionRenewalConfiguration : IEntityTypeConfiguration<SubscriptionRenewal>
{
    public void Configure(EntityTypeBuilder<SubscriptionRenewal> builder)
    {
        builder.HasKey(renewal => renewal.Id);
        builder.Property(renewal => renewal.Id).ValueGeneratedNever();
        builder.Property(renewal => renewal.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(renewal => renewal.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(renewal => renewal.OccurrenceDate).IsRequired();
        builder.Property(renewal => renewal.RecordedAtUtc).IsRequired();

        builder.ToTable(table => table.HasCheckConstraint(
            "CK_SubscriptionRenewals_Amount_Positive",
            "Amount > 0"));

        builder.HasIndex(renewal => renewal.UserId);
        builder.HasIndex(renewal => renewal.TransactionId).IsUnique();
        builder.HasIndex(renewal => new { renewal.SubscriptionId, renewal.OccurrenceDate })
            .IsUnique()
            .HasDatabaseName("UX_SubscriptionRenewals_Subscription_Date");

        builder.HasOne(renewal => renewal.User)
            .WithMany()
            .HasForeignKey(renewal => renewal.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(renewal => renewal.Subscription)
            .WithMany(subscription => subscription.Renewals)
            .HasForeignKey(renewal => renewal.SubscriptionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(renewal => renewal.Transaction)
            .WithOne(transaction => transaction.SubscriptionRenewal)
            .HasForeignKey<SubscriptionRenewal>(renewal => renewal.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
