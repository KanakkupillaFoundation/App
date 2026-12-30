using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class TransactionCaptureTemplateConfiguration
    : IEntityTypeConfiguration<TransactionCaptureTemplate>
{
    public void Configure(EntityTypeBuilder<TransactionCaptureTemplate> builder)
    {
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Name).HasMaxLength(80).UseCollation("NOCASE").IsRequired();
        builder.Property(item => item.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(item => item.TransactionType)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(item => item.Category).HasMaxLength(50).IsRequired();
        builder.Property(item => item.CreatedAtUtc).IsRequired();
        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_TransactionCaptureTemplates_Amount_Positive",
                "\"Amount\" > 0");
            table.HasCheckConstraint(
                "CK_TransactionCaptureTemplates_Shape",
                "(\"TransactionType\" = 'Transfer' AND \"Category\" = 'transfer' " +
                "AND \"TransferToAccountId\" IS NOT NULL AND \"AccountId\" <> \"TransferToAccountId\") OR " +
                "(\"TransactionType\" IN ('Expense', 'Income') AND \"TransferToAccountId\" IS NULL)");
        });

        builder.HasIndex(item => new { item.UserId, item.Name })
            .IsUnique()
            .HasDatabaseName("UX_TransactionCaptureTemplates_User_Name");
        builder.HasIndex(item => new { item.UserId, item.CreatedAtUtc });

        builder.HasOne(item => item.User)
            .WithMany(user => user.TransactionCaptureTemplates)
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
