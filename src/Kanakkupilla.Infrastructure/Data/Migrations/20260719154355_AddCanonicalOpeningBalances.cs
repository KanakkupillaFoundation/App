using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCanonicalOpeningBalances : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsOpeningBalance",
                table: "Transactions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(
                """
                CREATE TEMP TABLE "__OpeningBalanceBackfill" (
                    "AccountId" TEXT NOT NULL PRIMARY KEY,
                    "TransactionId" TEXT NOT NULL,
                    "LedgerEntryId" TEXT NOT NULL
                );

                INSERT INTO "__OpeningBalanceBackfill" ("AccountId", "TransactionId", "LedgerEntryId")
                SELECT
                    "Id",
                    lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-' ||
                        lower(hex(randomblob(2))) || '-' || lower(hex(randomblob(2))) || '-' ||
                        lower(hex(randomblob(6))),
                    lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-' ||
                        lower(hex(randomblob(2))) || '-' || lower(hex(randomblob(2))) || '-' ||
                        lower(hex(randomblob(6)))
                FROM "Accounts"
                WHERE "InitialBalance" <> 0;

                INSERT INTO "Transactions" (
                    "Id",
                    "AccountId",
                    "Amount",
                    "Currency",
                    "TransactionType",
                    "Category",
                    "Note",
                    "TransactionDate",
                    "CreatedAtUtc",
                    "LastModifiedAtUtc",
                    "TransferToAccountId",
                    "RecurringTransactionId",
                    "IsOpeningBalance")
                SELECT
                    mapping."TransactionId",
                    account."Id",
                    abs(account."InitialBalance"),
                    account."Currency",
                    CASE WHEN account."InitialBalance" > 0 THEN 'Income' ELSE 'Expense' END,
                    'opening-balance',
                    'Opening balance migrated to the canonical ledger.',
                    coalesce(date(account."CreatedAtUtc"), date('now')),
                    account."CreatedAtUtc",
                    NULL,
                    NULL,
                    NULL,
                    1
                FROM "Accounts" AS account
                INNER JOIN "__OpeningBalanceBackfill" AS mapping
                    ON mapping."AccountId" = account."Id";

                INSERT INTO "LedgerEntries" (
                    "Id",
                    "TransactionId",
                    "AccountId",
                    "Direction",
                    "Amount",
                    "Currency",
                    "CreatedAtUtc")
                SELECT
                    mapping."LedgerEntryId",
                    mapping."TransactionId",
                    account."Id",
                    CASE WHEN account."InitialBalance" > 0 THEN 'Credit' ELSE 'Debit' END,
                    abs(account."InitialBalance"),
                    account."Currency",
                    account."CreatedAtUtc"
                FROM "Accounts" AS account
                INNER JOIN "__OpeningBalanceBackfill" AS mapping
                    ON mapping."AccountId" = account."Id";

                DROP TABLE "__OpeningBalanceBackfill";
                """);

            migrationBuilder.CreateIndex(
                name: "UX_Transactions_OpeningBalance_Account",
                table: "Transactions",
                columns: new[] { "AccountId", "IsOpeningBalance" },
                unique: true,
                filter: "\"IsOpeningBalance\" = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_OpeningBalance_Shape",
                table: "Transactions",
                sql: "\"IsOpeningBalance\" = 0 OR (\"TransactionType\" IN ('Income', 'Expense') AND \"TransferToAccountId\" IS NULL AND \"RecurringTransactionId\" IS NULL AND \"Category\" = 'opening-balance')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "LedgerEntries"
                WHERE "TransactionId" IN (
                    SELECT "Id" FROM "Transactions" WHERE "IsOpeningBalance" = 1
                );
                DELETE FROM "Transactions" WHERE "IsOpeningBalance" = 1;
                """);

            migrationBuilder.DropIndex(
                name: "UX_Transactions_OpeningBalance_Account",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_OpeningBalance_Shape",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "IsOpeningBalance",
                table: "Transactions");
        }
    }
}
