using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceGoalProgressTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Goals"
                SET "StartDate" = CASE
                    WHEN "TargetDate" IS NOT NULL AND "TargetDate" <
                        COALESCE(date(substr("CreatedAtUtc", 1, 10)), "TargetDate", date('now'))
                        THEN "TargetDate"
                    ELSE COALESCE(date(substr("CreatedAtUtc", 1, 10)), "TargetDate", date('now'))
                END;
                """);
            migrationBuilder.Sql("""
                UPDATE "Goals"
                SET "ManualSavedAmount" = MAX(
                    0,
                    "SavedAmount" - COALESCE((
                        SELECT SUM("GoalAmount")
                        FROM "RecurringContributions" AS contribution
                        WHERE contribution."GoalId" = "Goals"."Id"
                    ), 0));
                """);
            migrationBuilder.Sql("""
                UPDATE "Goals"
                SET "SavedAmount" = "ManualSavedAmount" + COALESCE((
                        SELECT SUM("GoalAmount")
                        FROM "RecurringContributions" AS contribution
                        WHERE contribution."GoalId" = "Goals"."Id"
                    ), 0),
                    "IsCompleted" = CASE
                        WHEN "ManualSavedAmount" + COALESCE((
                            SELECT SUM("GoalAmount")
                            FROM "RecurringContributions" AS contribution
                            WHERE contribution."GoalId" = "Goals"."Id"
                        ), 0) >= "TargetAmount" THEN 1
                        ELSE 0
                    END;
                """);
            migrationBuilder.Sql("""
                INSERT INTO "GoalRevisions" (
                    "Id", "GoalId", "UserId", "Sequence", "RevisionKind",
                    "Name", "TargetAmount", "ManualSavedAmount", "Currency",
                    "StartDate", "TargetDate", "IconKey", "IsArchived",
                    "EffectiveFromDate", "RecordedAtUtc")
                SELECT
                    "Id", "Id", "UserId", 1, 'MigratedSnapshot',
                    "Name", "TargetAmount", "ManualSavedAmount", "Currency",
                    "StartDate", "TargetDate", "IconKey", "IsArchived",
                    "StartDate", "CreatedAtUtc"
                FROM "Goals" AS goal
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM "GoalRevisions" AS revision
                    WHERE revision."GoalId" = goal."Id");
                """);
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
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_Goals_Validate_Progress_Update"
                BEFORE UPDATE OF "SavedAmount", "ManualSavedAmount", "TargetAmount", "IsCompleted" ON "Goals"
                FOR EACH ROW
                WHEN NEW."SavedAmount" IS NOT (
                        NEW."ManualSavedAmount" + COALESCE((
                            SELECT SUM("GoalAmount")
                            FROM "RecurringContributions" AS contribution
                            WHERE contribution."GoalId" = NEW."Id"
                        ), 0)
                    )
                  OR NEW."IsCompleted" IS NOT CASE
                        WHEN NEW."SavedAmount" >= NEW."TargetAmount" THEN 1
                        ELSE 0
                    END
                BEGIN
                    SELECT RAISE(ABORT, 'Goal progress must match manual and linked contribution evidence');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_GoalRevisions_Immutable_Update"
                BEFORE UPDATE ON "GoalRevisions"
                BEGIN
                    SELECT RAISE(ABORT, 'Goal revisions are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_GoalRevisions_Immutable_Delete"
                BEFORE DELETE ON "GoalRevisions"
                BEGIN
                    SELECT RAISE(ABORT, 'Goal revisions are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_RecurringContributions_Validate_Goal_Insert"
                BEFORE INSERT ON "RecurringContributions"
                FOR EACH ROW
                WHEN NEW."GoalId" IS NOT NULL AND NOT EXISTS (
                    SELECT 1
                    FROM "Goals" AS goal
                    WHERE goal."Id" = NEW."GoalId"
                      AND goal."UserId" = NEW."UserId"
                      AND goal."Currency" = NEW."GoalCurrency"
                      AND goal."IsArchived" = 0
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Goal contribution owner, currency, or lifecycle is invalid');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_RecurringContributions_Immutable_Update"
                BEFORE UPDATE ON "RecurringContributions"
                BEGIN
                    SELECT RAISE(ABORT, 'Recurring contributions are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_RecurringContributions_Immutable_Delete"
                BEFORE DELETE ON "RecurringContributions"
                BEGIN
                    SELECT RAISE(ABORT, 'Recurring contributions are append-only');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_Goals_Immutable_Identity_Update\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_Goals_Validate_Progress_Update\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_GoalRevisions_Immutable_Update\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_GoalRevisions_Immutable_Delete\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_RecurringContributions_Validate_Goal_Insert\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_RecurringContributions_Immutable_Update\";");
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_RecurringContributions_Immutable_Delete\";");
        }
    }
}
