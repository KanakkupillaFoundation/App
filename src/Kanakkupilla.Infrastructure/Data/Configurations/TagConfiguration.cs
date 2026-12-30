using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class TagConfiguration : IEntityTypeConfiguration<Tag>
{
    public void Configure(EntityTypeBuilder<Tag> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();

        builder.Property(t => t.Name).HasMaxLength(50).UseCollation("NOCASE").IsRequired();
        builder.Property(t => t.ColorHex).HasMaxLength(9); // #AARRGGBB
        builder.Property(t => t.CreatedAtUtc).IsRequired();

        // Tag names should be unique
        builder.HasIndex(t => t.Name).IsUnique();
    }
}
