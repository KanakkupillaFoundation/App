using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class CategoryPresentationPreferenceConfiguration
    : IEntityTypeConfiguration<CategoryPresentationPreference>
{
    public void Configure(EntityTypeBuilder<CategoryPresentationPreference> builder)
    {
        builder.ToTable("CategoryPresentationPreferences", table =>
        {
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_TransactionType",
                "\"TransactionType\" IN ('Expense', 'Income', 'Transfer')");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_Group",
                "(\"TransactionType\" = 'Expense' AND \"GroupKey\" IN " +
                "('essentials', 'lifestyle', 'financial-commitments', 'wealth-and-giving')) OR " +
                "(\"TransactionType\" = 'Income' AND \"GroupKey\" IN " +
                "('earned-income', 'investment-income', 'adjustments')) OR " +
                "(\"TransactionType\" = 'Transfer' AND \"GroupKey\" = 'movement')");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_Nature",
                "\"Nature\" = 'Unspecified' OR " +
                "(\"TransactionType\" = 'Expense' AND \"Nature\" IN ('Must', 'Need', 'Want'))");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_Color",
                "length(\"ColorHex\") = 7 AND \"ColorHex\" GLOB " +
                "'#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]'");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_Aliases",
                "json_valid(\"SearchAliasesJson\") AND json_type(\"SearchAliasesJson\") = 'array'");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_Text",
                "length(trim(\"CanonicalCategoryKey\")) > 0 AND " +
                "length(trim(\"IconKey\")) > 0 AND " +
                "(\"DisplayNameOverride\" IS NULL OR " +
                "(length(trim(\"DisplayNameOverride\")) > 0 AND " +
                "\"DisplayNameOverride\" = trim(\"DisplayNameOverride\")))");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_SortOrder",
                "\"SortOrder\" BETWEEN 0 AND 999");
            table.HasCheckConstraint(
                "CK_CategoryPresentationPreferences_Timestamps",
                "\"CreatedAtUtc\" <> '0001-01-01 00:00:00' AND " +
                "\"UpdatedAtUtc\" >= \"CreatedAtUtc\"");
        });

        builder.HasKey(preference => preference.Id);
        builder.Property(preference => preference.Id).ValueGeneratedNever();
        builder.Property(preference => preference.TransactionType)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(preference => preference.CanonicalCategoryKey)
            .HasMaxLength(50)
            .IsRequired();
        builder.Property(preference => preference.DisplayNameOverride)
            .HasMaxLength(60);
        builder.Property(preference => preference.GroupKey)
            .HasMaxLength(40)
            .IsRequired();
        builder.Property(preference => preference.IconKey)
            .HasMaxLength(60)
            .IsRequired();
        builder.Property(preference => preference.ColorHex)
            .HasMaxLength(7)
            .IsRequired();
        builder.Property(preference => preference.Nature)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(preference => preference.SearchAliasesJson)
            .HasMaxLength(1024)
            .IsRequired();
        builder.Property(preference => preference.CreatedAtUtc).IsRequired();
        builder.Property(preference => preference.UpdatedAtUtc).IsRequired();

        builder.HasIndex(preference => new
        {
            preference.UserId,
            preference.TransactionType,
            preference.CanonicalCategoryKey,
        })
            .IsUnique();
        builder.HasIndex(preference => new
        {
            preference.UserId,
            preference.TransactionType,
            preference.IsVisible,
            preference.SortOrder,
        });

        builder.HasOne(preference => preference.User)
            .WithMany(user => user.CategoryPresentationPreferences)
            .HasForeignKey(preference => preference.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
