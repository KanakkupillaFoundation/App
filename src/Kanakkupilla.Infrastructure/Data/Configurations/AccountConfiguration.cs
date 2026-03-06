using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        builder.Property(a => a.Name).HasMaxLength(100).IsRequired();
        builder.Property(a => a.AccountType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(a => a.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(a => a.InitialBalance).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(a => a.IconKey).HasMaxLength(50);
        builder.Property(a => a.CreatedAtUtc).IsRequired();

        builder.HasIndex(a => a.UserId);
        builder.HasIndex(a => a.IsArchived);

        builder.HasMany(a => a.Transactions)
            .WithOne(t => t.Account)
            .HasForeignKey(t => t.AccountId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
