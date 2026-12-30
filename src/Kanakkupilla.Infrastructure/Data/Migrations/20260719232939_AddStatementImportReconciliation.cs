using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStatementImportReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StatementImports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceFileName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ContentSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SchemaVersion = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    PeriodEnd = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ClosingBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    StatementCredits = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    StatementDebits = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ImportedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatementImports", x => x.Id);
                    table.CheckConstraint("CK_StatementImports_Hash", "length(\"ContentSha256\") = 64");
                    table.CheckConstraint("CK_StatementImports_Movement", "\"StatementCredits\" >= 0 AND \"StatementDebits\" >= 0 AND \"OpeningBalance\" + \"StatementCredits\" - \"StatementDebits\" = \"ClosingBalance\"");
                    table.CheckConstraint("CK_StatementImports_Period", "\"PeriodStart\" <= \"PeriodEnd\"");
                    table.ForeignKey(
                        name: "FK_StatementImports_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementImports_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StatementImportRows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StatementImportId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RowNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceReference = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    ReferenceKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    DeduplicationKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TransactionDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    TransactionType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Tags = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    RunningBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    Resolution = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatementImportRows", x => x.Id);
                    table.CheckConstraint("CK_StatementImportRows_Amount", "\"Amount\" > 0 AND \"Amount\" = round(\"Amount\", 2)");
                    table.CheckConstraint("CK_StatementImportRows_Hashes", "length(\"ReferenceKey\") = 64 AND length(\"DeduplicationKey\") = 64");
                    table.CheckConstraint("CK_StatementImportRows_Resolution", "\"Resolution\" IN ('Imported', 'MatchedExisting', 'SkippedDuplicate')");
                    table.CheckConstraint("CK_StatementImportRows_RowNumber", "\"RowNumber\" >= 2");
                    table.CheckConstraint("CK_StatementImportRows_Type", "\"TransactionType\" IN ('Income', 'Expense')");
                    table.ForeignKey(
                        name: "FK_StatementImportRows_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementImportRows_StatementImports_StatementImportId",
                        column: x => x.StatementImportId,
                        principalTable: "StatementImports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StatementImportRows_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StatementImportRows_AccountId_DeduplicationKey",
                table: "StatementImportRows",
                columns: new[] { "AccountId", "DeduplicationKey" });

            migrationBuilder.CreateIndex(
                name: "IX_StatementImportRows_AccountId_ReferenceKey",
                table: "StatementImportRows",
                columns: new[] { "AccountId", "ReferenceKey" });

            migrationBuilder.CreateIndex(
                name: "IX_StatementImportRows_TransactionId",
                table: "StatementImportRows",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "UX_StatementImportRows_Import_RowNumber",
                table: "StatementImportRows",
                columns: new[] { "StatementImportId", "RowNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_StatementImportRows_Import_Reference",
                table: "StatementImportRows",
                columns: new[] { "StatementImportId", "ReferenceKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StatementImports_AccountId_PeriodStart_PeriodEnd",
                table: "StatementImports",
                columns: new[] { "AccountId", "PeriodStart", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_StatementImports_UserId",
                table: "StatementImports",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_StatementImports_Account_ContentHash",
                table: "StatementImports",
                columns: new[] { "AccountId", "ContentSha256" },
                unique: true);

            migrationBuilder.Sql("""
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
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementImportRows_Validate_Insert"
                BEFORE INSERT ON "StatementImportRows"
                FOR EACH ROW
                WHEN NOT EXISTS (
                    SELECT 1
                    FROM "StatementImports" AS statement_row
                    JOIN "Transactions" AS transaction_row
                      ON transaction_row."Id" = NEW."TransactionId"
                    WHERE statement_row."Id" = NEW."StatementImportId"
                      AND statement_row."AccountId" = NEW."AccountId"
                      AND statement_row."Currency" = NEW."Currency"
                      AND NEW."TransactionDate" >= statement_row."PeriodStart"
                      AND NEW."TransactionDate" <= statement_row."PeriodEnd"
                      AND transaction_row."AccountId" = NEW."AccountId"
                      AND transaction_row."TransactionDate" = NEW."TransactionDate"
                      AND transaction_row."TransactionType" = NEW."TransactionType"
                      AND transaction_row."Amount" = NEW."Amount"
                      AND transaction_row."Currency" = NEW."Currency"
                      AND lower(transaction_row."Category") = lower(NEW."Category")
                      AND coalesce(transaction_row."Note", '') = coalesce(NEW."Note", '')
                      AND transaction_row."IsOpeningBalance" = 0
                      AND transaction_row."RecurringTransactionId" IS NULL
                      AND transaction_row."ReversalOfTransactionId" IS NULL
                ) OR (
                    NEW."Resolution" = 'SkippedDuplicate' AND NOT EXISTS (
                        SELECT 1
                        FROM "StatementImportRows" AS prior_row
                        WHERE prior_row."AccountId" = NEW."AccountId"
                          AND prior_row."ReferenceKey" = NEW."ReferenceKey"
                          AND prior_row."DeduplicationKey" = NEW."DeduplicationKey"
                          AND prior_row."TransactionId" = NEW."TransactionId"
                    )
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid statement import row reconciliation');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementImports_Immutable_Update"
                BEFORE UPDATE ON "StatementImports"
                BEGIN
                    SELECT RAISE(ABORT, 'Statement imports are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementImports_Immutable_Delete"
                BEFORE DELETE ON "StatementImports"
                BEGIN
                    SELECT RAISE(ABORT, 'Statement imports are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementImportRows_Immutable_Update"
                BEFORE UPDATE ON "StatementImportRows"
                BEGIN
                    SELECT RAISE(ABORT, 'Statement import rows are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementImportRows_Immutable_Delete"
                BEFORE DELETE ON "StatementImportRows"
                BEGIN
                    SELECT RAISE(ABORT, 'Statement import rows are append-only');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImportRows_Immutable_Delete\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImportRows_Immutable_Update\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImports_Immutable_Delete\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImports_Immutable_Update\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImportRows_Validate_Insert\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_StatementImports_Validate_Insert\";");

            migrationBuilder.DropTable(
                name: "StatementImportRows");

            migrationBuilder.DropTable(
                name: "StatementImports");
        }
    }
}
