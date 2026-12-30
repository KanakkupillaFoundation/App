using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class BudgetConfiguration : IEntityTypeConfiguration<Budget>
{
    public void Configure(EntityTypeBuilder<Budget> builder)
    {
        builder.ToTable("Budgets", table =>
        {
            table.HasCheckConstraint("CK_Budgets_LimitAmount", "\"LimitAmount\" > 0");
            table.HasCheckConstraint("CK_Budgets_Category", "length(trim(\"Category\")) > 0");
            table.HasCheckConstraint(
                "CK_Budgets_DateRange",
                "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
        });
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id).ValueGeneratedNever();

        builder.Property(b => b.Category).HasMaxLength(50).IsRequired();
        builder.Property(b => b.LimitAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(b => b.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(b => b.Frequency).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(b => b.StartDate).IsRequired();
        builder.Property(b => b.CreatedAtUtc).IsRequired();

        builder.HasIndex(b => b.UserId);
        builder.HasIndex(b => b.IsActive);
        builder.HasIndex(b => new { b.UserId, b.Category })
            .HasDatabaseName("IX_Budget_UserId_Category");
        builder.HasIndex(b => new { b.UserId, b.Category })
            .IsUnique()
            .HasFilter("\"IsActive\" = 1")
            .HasDatabaseName("UX_Budget_UserId_Category_Active");
    }
}
