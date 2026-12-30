using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountWorkspaceThresholds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MaximumBalanceThreshold",
                table: "Accounts",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinimumBalanceThreshold",
                table: "Accounts",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_Accounts_Validate_Thresholds_Insert"
                BEFORE INSERT ON "Accounts"
                FOR EACH ROW
                WHEN
                    (NEW."MinimumBalanceThreshold" IS NOT NULL AND
                     (NEW."MinimumBalanceThreshold" < -999999999999999.99 OR
                      NEW."MinimumBalanceThreshold" > 999999999999999.99)) OR
                    (NEW."MaximumBalanceThreshold" IS NOT NULL AND
                     (NEW."MaximumBalanceThreshold" < -999999999999999.99 OR
                      NEW."MaximumBalanceThreshold" > 999999999999999.99)) OR
                    (NEW."MinimumBalanceThreshold" IS NOT NULL AND
                     NEW."MaximumBalanceThreshold" IS NOT NULL AND
                     NEW."MinimumBalanceThreshold" >= NEW."MaximumBalanceThreshold")
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid account balance thresholds');
                END;
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_Accounts_Validate_Thresholds_Update"
                BEFORE UPDATE OF "MinimumBalanceThreshold", "MaximumBalanceThreshold" ON "Accounts"
                FOR EACH ROW
                WHEN
                    (NEW."MinimumBalanceThreshold" IS NOT NULL AND
                     (NEW."MinimumBalanceThreshold" < -999999999999999.99 OR
                      NEW."MinimumBalanceThreshold" > 999999999999999.99)) OR
                    (NEW."MaximumBalanceThreshold" IS NOT NULL AND
                     (NEW."MaximumBalanceThreshold" < -999999999999999.99 OR
                      NEW."MaximumBalanceThreshold" > 999999999999999.99)) OR
                    (NEW."MinimumBalanceThreshold" IS NOT NULL AND
                     NEW."MaximumBalanceThreshold" IS NOT NULL AND
                     NEW."MinimumBalanceThreshold" >= NEW."MaximumBalanceThreshold")
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid account balance thresholds');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_Accounts_Validate_Thresholds_Update\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_Accounts_Validate_Thresholds_Insert\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementReviewDecisions_Validate_Insert\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImports_Validate_Insert\";");

            // Direct DROP COLUMN preserves command order; EF's SQLite table-rebuild batching would
            // recreate the cross-table triggers before Accounts exists.
            migrationBuilder.Sql("ALTER TABLE \"Accounts\" DROP COLUMN \"MaximumBalanceThreshold\";");
            migrationBuilder.Sql("ALTER TABLE \"Accounts\" DROP COLUMN \"MinimumBalanceThreshold\";");

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_StatementImports_Validate_Insert"
                BEFORE INSERT ON "StatementImports"
                FOR EACH ROW
                WHEN NOT EXISTS (
                    SELECT 1
                    FROM "Accounts" AS account_row
                    WHERE account_row."Id" = NEW."AccountId"
                      AND account_row."UserId" = NEW."UserId"
                      AND account_row."Currency" = NEW."Currency"
                      AND account_row."IsArchived" = 0
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid statement import owner, account, or currency');
                END;
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_StatementReviewDecisions_Validate_Insert"
                BEFORE INSERT ON "StatementReviewDecisions"
                FOR EACH ROW
                WHEN NOT EXISTS (
                    SELECT 1
                    FROM "StatementImportRows" AS source_row
                    JOIN "StatementImports" AS statement_row
                      ON statement_row."Id" = source_row."StatementImportId"
                    JOIN "Transactions" AS transaction_row
                      ON transaction_row."Id" = NEW."TransactionId"
                    JOIN "Accounts" AS account_row
                      ON account_row."Id" = transaction_row."AccountId"
                    WHERE source_row."Id" = NEW."StatementImportRowId"
                      AND statement_row."UserId" = NEW."UserId"
                      AND source_row."AccountId" = transaction_row."AccountId"
                      AND source_row."TransactionType" = transaction_row."TransactionType"
                      AND account_row."UserId" = NEW."UserId"
                ) OR (
                    NEW."MerchantAliasId" IS NOT NULL AND NOT EXISTS (
                        SELECT 1
                        FROM "MerchantAliases" AS alias_row
                        JOIN "StatementImportRows" AS source_row
                          ON source_row."Id" = NEW."StatementImportRowId"
                        WHERE alias_row."Id" = NEW."MerchantAliasId"
                          AND alias_row."UserId" = NEW."UserId"
                          AND alias_row."TransactionType" = source_row."TransactionType"
                    )
                ) OR (
                    NEW."Action" = 'Applied' AND NOT EXISTS (
                        SELECT 1 FROM "Transactions" AS transaction_row
                        WHERE transaction_row."Id" = NEW."TransactionId"
                          AND transaction_row."SupersedesTransactionId" IS NOT NULL
                    )
                ) OR (
                    NEW."Action" = 'Dismissed' AND (
                        NEW."PreviousCategory" <> NEW."SelectedCategory" OR
                        NEW."PreviousLabels" <> NEW."SelectedLabels"
                    )
                ) OR (
                    NEW."Action" = 'Undone' AND NOT EXISTS (
                        SELECT 1 FROM "StatementReviewDecisions" AS prior_row
                        WHERE prior_row."Id" = NEW."ReversesDecisionId"
                          AND prior_row."UserId" = NEW."UserId"
                          AND prior_row."StatementImportRowId" = NEW."StatementImportRowId"
                          AND prior_row."Action" <> 'Undone'
                    )
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid statement review decision');
                END;
                """);
        }
    }
}
