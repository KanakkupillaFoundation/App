using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations;

public partial class NormalizeLegacyGoals : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE "Goals"
            SET "Name" = CASE
                    WHEN length(trim("Name")) = 0 THEN 'Goal'
                    ELSE substr(trim("Name"), 1, 100)
                END,
                "IsCompleted" = CASE
                    WHEN "SavedAmount" >= "TargetAmount" THEN 1
                    ELSE 0
                END;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Whitespace normalization and derived completion repair are intentionally retained.
    }
}
