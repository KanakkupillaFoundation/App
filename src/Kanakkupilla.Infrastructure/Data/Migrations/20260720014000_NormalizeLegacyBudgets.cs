using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Normalizes legacy category keys before active-category uniqueness is introduced.
    /// When duplicates exist, the newest definition stays active and every older definition
    /// remains preserved as archived data.
    /// </summary>
    public partial class NormalizeLegacyBudgets : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Budgets"
                SET "Category" = lower(trim("Category"));

                UPDATE "Budgets" AS current_budget
                SET "IsActive" = 0,
                    "LastModifiedAtUtc" = CURRENT_TIMESTAMP
                WHERE current_budget."IsActive" = 1
                  AND EXISTS (
                      SELECT 1
                      FROM "Budgets" AS newer_budget
                      WHERE newer_budget."UserId" = current_budget."UserId"
                        AND newer_budget."Category" = current_budget."Category"
                        AND newer_budget."IsActive" = 1
                        AND (
                            newer_budget."CreatedAtUtc" > current_budget."CreatedAtUtc" OR
                            (newer_budget."CreatedAtUtc" = current_budget."CreatedAtUtc" AND
                             newer_budget."Id" > current_budget."Id")))
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Normalized keys and duplicate resolution cannot be reconstructed safely.
        }
    }
}
