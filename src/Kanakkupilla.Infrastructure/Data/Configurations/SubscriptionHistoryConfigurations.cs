using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class SubscriptionPriceChangeConfiguration : IEntityTypeConfiguration<SubscriptionPriceChange>
{
    public void Configure(EntityTypeBuilder<SubscriptionPriceChange> builder)
    {
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.PreviousAmount).HasColumnType("decimal(18,2)");
        builder.Property(item => item.PreviousCurrency).HasConversion<string>().HasMaxLength(10);
        builder.Property(item => item.NewAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(item => item.NewCurrency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(item => item.EffectiveDate).IsRequired();
        builder.Property(item => item.Reason).HasMaxLength(300).IsRequired();
        builder.Property(item => item.RecordedAtUtc).IsRequired();
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_SubscriptionPriceChanges_NewAmount", "NewAmount > 0");
            table.HasCheckConstraint(
                "CK_SubscriptionPriceChanges_PreviousShape",
                "(IsInitial = 1 AND PreviousAmount IS NULL AND PreviousCurrency IS NULL) OR " +
                "(IsInitial = 0 AND PreviousAmount > 0 AND PreviousCurrency IS NOT NULL)");
        });

        builder.HasIndex(item => new { item.UserId, item.EffectiveDate });
        builder.HasIndex(item => new { item.SubscriptionId, item.RecordedAtUtc });
        builder.HasIndex(item => item.SubscriptionId)
            .IsUnique()
            .HasFilter("IsInitial = 1")
            .HasDatabaseName("UX_SubscriptionPriceChanges_Initial");
        builder.HasOne(item => item.User)
            .WithMany()
            .HasForeignKey(item => item.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.Subscription)
            .WithMany(subscription => subscription.PriceHistory)
            .HasForeignKey(item => item.SubscriptionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SubscriptionLifecycleEventConfiguration : IEntityTypeConfiguration<SubscriptionLifecycleEvent>
{
    public void Configure(EntityTypeBuilder<SubscriptionLifecycleEvent> builder)
    {
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.EventType).HasConversion<string>().HasMaxLength(40).IsRequired();
        builder.Property(item => item.EffectiveDate).IsRequired();
        builder.Property(item => item.Note).HasMaxLength(300).IsRequired();
        builder.Property(item => item.RecordedAtUtc).IsRequired();
        builder.HasIndex(item => new { item.UserId, item.RecordedAtUtc });
        builder.HasIndex(item => new { item.SubscriptionId, item.RecordedAtUtc });
        builder.HasOne(item => item.User)
            .WithMany()
            .HasForeignKey(item => item.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.Subscription)
            .WithMany(subscription => subscription.LifecycleEvents)
            .HasForeignKey(item => item.SubscriptionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
