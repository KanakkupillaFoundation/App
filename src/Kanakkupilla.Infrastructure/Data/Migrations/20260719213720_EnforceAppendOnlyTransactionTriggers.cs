using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceAppendOnlyTransactionTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_Transactions_Immutable_Update"
                BEFORE UPDATE ON "Transactions"
                FOR EACH ROW
                WHEN OLD."IsOpeningBalance" = 0
                BEGIN
                    SELECT RAISE(ABORT, 'Recorded transactions are append-only');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_Transactions_Immutable_Delete"
                BEFORE DELETE ON "Transactions"
                FOR EACH ROW
                WHEN OLD."IsOpeningBalance" = 0 AND OLD."RecurringTransactionId" IS NULL
                BEGIN
                    SELECT RAISE(ABORT, 'Recorded transactions require reversal evidence');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_Transactions_Immutable_Update\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_Transactions_Immutable_Delete\";");
        }
    }
}
