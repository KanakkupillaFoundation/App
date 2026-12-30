using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class StatementImportConfiguration : IEntityTypeConfiguration<StatementImport>
{
    public void Configure(EntityTypeBuilder<StatementImport> builder)
    {
        builder.HasKey(statement => statement.Id);
        builder.Property(statement => statement.Id).ValueGeneratedNever();
        builder.Property(statement => statement.SourceFileName).HasMaxLength(200).IsRequired();
        builder.Property(statement => statement.ContentSha256).HasMaxLength(64).IsRequired();
        builder.Property(statement => statement.SchemaVersion).HasMaxLength(50).IsRequired();
        builder.Property(statement => statement.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(statement => statement.OpeningBalance).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(statement => statement.ClosingBalance).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(statement => statement.StatementCredits).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(statement => statement.StatementDebits).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(statement => statement.ImportedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_StatementImports_Period",
                "\"PeriodStart\" <= \"PeriodEnd\"");
            table.HasCheckConstraint(
                "CK_StatementImports_Hash",
                "length(\"ContentSha256\") = 64");
            table.HasCheckConstraint(
                "CK_StatementImports_Movement",
                "\"StatementCredits\" >= 0 AND \"StatementDebits\" >= 0 AND " +
                "\"OpeningBalance\" + \"StatementCredits\" - \"StatementDebits\" = \"ClosingBalance\"");
        });

        builder.HasIndex(statement => new { statement.AccountId, statement.ContentSha256 })
            .IsUnique()
            .HasDatabaseName("UX_StatementImports_Account_ContentHash");
        builder.HasIndex(statement => new { statement.AccountId, statement.PeriodStart, statement.PeriodEnd });

        builder.HasOne(statement => statement.User)
            .WithMany(user => user.StatementImports)
            .HasForeignKey(statement => statement.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(statement => statement.Account)
            .WithMany(account => account.StatementImports)
            .HasForeignKey(statement => statement.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
