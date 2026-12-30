using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceImmutableGoalCreationEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_Goals_Immutable_Identity_Update\";");
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_Goals_Immutable_Identity_Update"
                BEFORE UPDATE ON "Goals"
                FOR EACH ROW
                WHEN OLD."UserId" IS NOT NEW."UserId"
                  OR OLD."Name" IS NOT NEW."Name"
                  OR OLD."Currency" IS NOT NEW."Currency"
                  OR OLD."StartDate" IS NOT NEW."StartDate"
                  OR OLD."ManualSavedAmount" IS NOT NEW."ManualSavedAmount"
                  OR OLD."IconKey" IS NOT NEW."IconKey"
                BEGIN
                    SELECT RAISE(ABORT, 'Goal name, icon, owner, currency, start date, and manual baseline are immutable');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_Goals_Immutable_Identity_Update\";");
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_Goals_Immutable_Identity_Update"
                BEFORE UPDATE ON "Goals"
                FOR EACH ROW
                WHEN OLD."UserId" IS NOT NEW."UserId"
                  OR OLD."Currency" IS NOT NEW."Currency"
                  OR OLD."StartDate" IS NOT NEW."StartDate"
                BEGIN
                    SELECT RAISE(ABORT, 'Goal owner, currency, and start date are immutable');
                END;
                """);
        }
    }
}
