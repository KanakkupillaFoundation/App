using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class AssetConfiguration : IEntityTypeConfiguration<Asset>
{
    public void Configure(EntityTypeBuilder<Asset> builder)
    {
        builder.HasKey(asset => asset.Id);
        builder.Property(asset => asset.Id).ValueGeneratedNever();
        builder.Property(asset => asset.Name).HasMaxLength(100).IsRequired();
        builder.Property(asset => asset.Category).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(asset => asset.Notes).HasMaxLength(500);
        builder.Property(asset => asset.CreatedAtUtc).IsRequired();
        builder.HasIndex(asset => asset.UserId);
        builder.HasIndex(asset => new { asset.UserId, asset.IsArchived, asset.Category });
    }
}

public sealed class AssetOwnershipConfiguration : IEntityTypeConfiguration<AssetOwnership>
{
    public void Configure(EntityTypeBuilder<AssetOwnership> builder)
    {
        builder.HasKey(ownership => ownership.Id);
        builder.Property(ownership => ownership.Id).ValueGeneratedNever();
        builder.Property(ownership => ownership.SharePercentage).HasColumnType("decimal(7,4)").IsRequired();
        builder.Property(ownership => ownership.CreatedAtUtc).IsRequired();
        builder.HasIndex(ownership => ownership.AssetId);
        builder.HasIndex(ownership => ownership.HouseholdMemberId);
        builder.HasIndex(ownership => new { ownership.AssetId, ownership.HouseholdMemberId }).IsUnique();
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_AssetOwnerships_SharePercentage",
            "\"SharePercentage\" > 0 AND \"SharePercentage\" <= 100"));

        builder.HasOne(ownership => ownership.Asset)
            .WithMany(asset => asset.Ownerships)
            .HasForeignKey(ownership => ownership.AssetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(ownership => ownership.HouseholdMember)
            .WithMany()
            .HasForeignKey(ownership => ownership.HouseholdMemberId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class AssetValuationSnapshotConfiguration : IEntityTypeConfiguration<AssetValuationSnapshot>
{
    public void Configure(EntityTypeBuilder<AssetValuationSnapshot> builder)
    {
        builder.HasKey(value => value.Id);
        builder.Property(value => value.Id).ValueGeneratedNever();
        builder.Property(value => value.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(value => value.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(value => value.AsOfDate).IsRequired();
        builder.Property(value => value.Method).HasConversion<string>().HasMaxLength(40).IsRequired();
        builder.Property(value => value.Source).HasMaxLength(160).IsRequired();
        builder.Property(value => value.Confidence).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(value => value.Notes).HasMaxLength(500);
        builder.Property(value => value.CreatedAtUtc).IsRequired();
        builder.HasIndex(value => new { value.AssetId, value.AsOfDate });
        builder.HasIndex(value => value.SupersedesSnapshotId).IsUnique();
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_AssetValuationSnapshots_Amount",
            "\"Amount\" >= 0"));

        builder.HasOne(value => value.Asset)
            .WithMany(asset => asset.Valuations)
            .HasForeignKey(value => value.AssetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(value => value.SupersedesSnapshot)
            .WithMany()
            .HasForeignKey(value => value.SupersedesSnapshotId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class LiabilityConfiguration : IEntityTypeConfiguration<Liability>
{
    public void Configure(EntityTypeBuilder<Liability> builder)
    {
        builder.HasKey(liability => liability.Id);
        builder.Property(liability => liability.Id).ValueGeneratedNever();
        builder.Property(liability => liability.Name).HasMaxLength(100).IsRequired();
        builder.Property(liability => liability.Category).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(liability => liability.OutstandingAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(liability => liability.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(liability => liability.AnnualInterestRate).HasColumnType("decimal(9,4)").IsRequired();
        builder.Property(liability => liability.Notes).HasMaxLength(500);
        builder.Property(liability => liability.CreatedAtUtc).IsRequired();
        builder.HasIndex(liability => liability.UserId);
        builder.HasIndex(liability => new { liability.UserId, liability.IsArchived, liability.Category });
        builder.HasIndex(liability => liability.SecuredAssetId);
        builder.HasIndex(liability => liability.LoanEmiId).IsUnique();
        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_Liabilities_OutstandingAmount",
                "\"OutstandingAmount\" >= 0");
            table.HasCheckConstraint(
                "CK_Liabilities_AnnualInterestRate",
                "\"AnnualInterestRate\" >= 0 AND \"AnnualInterestRate\" <= 100");
        });

        builder.HasOne(liability => liability.SecuredAsset)
            .WithMany(asset => asset.SecuredLiabilities)
            .HasForeignKey(liability => liability.SecuredAssetId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(liability => liability.LoanEmi)
            .WithMany()
            .HasForeignKey(liability => liability.LoanEmiId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
