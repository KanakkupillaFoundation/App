using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceBudgetHistoryTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "BudgetRevisions" (
                    "Id", "BudgetId", "UserId", "Sequence", "RevisionKind",
                    "Category", "LimitAmount", "Currency", "Frequency",
                    "StartDate", "EndDate", "IsActive", "EffectiveFromDate", "RecordedAtUtc")
                SELECT
                    "Id", "Id", "UserId", 1, 'MigratedSnapshot',
                    "Category", "LimitAmount", "Currency", "Frequency",
                    "StartDate", "EndDate", "IsActive", "StartDate", CURRENT_TIMESTAMP
                FROM "Budgets" AS budget
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM "BudgetRevisions" AS revision
                    WHERE revision."BudgetId" = budget."Id");
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_Budgets_Immutable_Identity_Update"
                BEFORE UPDATE ON "Budgets"
                FOR EACH ROW
                WHEN OLD."Category" IS NOT NEW."Category"
                  OR OLD."Currency" IS NOT NEW."Currency"
                  OR OLD."StartDate" IS NOT NEW."StartDate"
                BEGIN
                    SELECT RAISE(ABORT, 'Budget category, currency, and start date are immutable');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_BudgetRevisions_Immutable_Update"
                BEFORE UPDATE ON "BudgetRevisions"
                BEGIN
                    SELECT RAISE(ABORT, 'Budget revisions are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_BudgetRevisions_Immutable_Delete"
                BEFORE DELETE ON "BudgetRevisions"
                BEGIN
                    SELECT RAISE(ABORT, 'Budget revisions are append-only');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_Budgets_Immutable_Identity_Update\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_BudgetRevisions_Immutable_Update\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_BudgetRevisions_Immutable_Delete\";");
        }
    }
}
