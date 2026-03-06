using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class GoalConfiguration : IEntityTypeConfiguration<Goal>
{
    public void Configure(EntityTypeBuilder<Goal> builder)
    {
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();

        builder.Property(g => g.Name).HasMaxLength(100).IsRequired();
        builder.Property(g => g.TargetAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(g => g.SavedAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(g => g.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(g => g.IconKey).HasMaxLength(50);
        builder.Property(g => g.CreatedAtUtc).IsRequired();

        builder.HasIndex(g => g.UserId);
        builder.HasIndex(g => g.IsCompleted);
    }
}
