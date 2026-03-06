using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class FinancialTipConfiguration : IEntityTypeConfiguration<FinancialTip>
{
    public void Configure(EntityTypeBuilder<FinancialTip> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.Category).HasMaxLength(50).IsRequired();
        builder.Property(t => t.Title).HasMaxLength(200).IsRequired();
        builder.Property(t => t.Content).HasMaxLength(1000).IsRequired();

        builder.HasIndex(t => t.IsShown);
        builder.HasIndex(t => t.ShownDate);

        // Composite index for GetRandomUnshownExcludingAsync (IsShown + Id filter)
        builder.HasIndex(t => new { t.IsShown, t.Id })
            .HasDatabaseName("IX_FinancialTip_IsShown_Id");
    }
}
