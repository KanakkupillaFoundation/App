using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMerchantReviewQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MerchantAliases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    AliasText = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    NormalizedAlias = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Labels = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MerchantAliases", x => x.Id);
                    table.CheckConstraint("CK_MerchantAliases_Category", "length(trim(\"Category\")) > 0");
                    table.CheckConstraint("CK_MerchantAliases_Text", "length(trim(\"AliasText\")) > 0 AND length(trim(\"NormalizedAlias\")) > 0");
                    table.CheckConstraint("CK_MerchantAliases_Type", "\"TransactionType\" IN ('Income', 'Expense')");
                    table.ForeignKey(
                        name: "FK_MerchantAliases_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StatementReviewDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    StatementImportRowId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Action = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    MerchantAliasId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ReversesDecisionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PreviousCategory = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    PreviousLabels = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    SelectedCategory = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SelectedLabels = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    MatchReason = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatementReviewDecisions", x => x.Id);
                    table.CheckConstraint("CK_StatementReviewDecisions_Action", "\"Action\" IN ('Applied', 'Dismissed', 'Undone')");
                    table.CheckConstraint("CK_StatementReviewDecisions_Categories", "length(trim(\"PreviousCategory\")) > 0 AND length(trim(\"SelectedCategory\")) > 0");
                    table.CheckConstraint("CK_StatementReviewDecisions_Reason", "length(trim(\"MatchReason\")) > 0");
                    table.CheckConstraint("CK_StatementReviewDecisions_UndoShape", "(\"Action\" = 'Undone' AND \"ReversesDecisionId\" IS NOT NULL) OR (\"Action\" <> 'Undone' AND \"ReversesDecisionId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_StatementReviewDecisions_MerchantAliases_MerchantAliasId",
                        column: x => x.MerchantAliasId,
                        principalTable: "MerchantAliases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementReviewDecisions_StatementImportRows_StatementImportRowId",
                        column: x => x.StatementImportRowId,
                        principalTable: "StatementImportRows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementReviewDecisions_StatementReviewDecisions_ReversesDecisionId",
                        column: x => x.ReversesDecisionId,
                        principalTable: "StatementReviewDecisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementReviewDecisions_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StatementReviewDecisions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MerchantAliases_UserId_IsActive",
                table: "MerchantAliases",
                columns: new[] { "UserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "UX_MerchantAliases_User_Type_Normalized",
                table: "MerchantAliases",
                columns: new[] { "UserId", "TransactionType", "NormalizedAlias" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StatementReviewDecisions_MerchantAliasId",
                table: "StatementReviewDecisions",
                column: "MerchantAliasId");

            migrationBuilder.CreateIndex(
                name: "IX_StatementReviewDecisions_StatementImportRowId_RecordedAtUtc",
                table: "StatementReviewDecisions",
                columns: new[] { "StatementImportRowId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_StatementReviewDecisions_TransactionId",
                table: "StatementReviewDecisions",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_StatementReviewDecisions_UserId_RecordedAtUtc",
                table: "StatementReviewDecisions",
                columns: new[] { "UserId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_StatementReviewDecisions_Reverses",
                table: "StatementReviewDecisions",
                column: "ReversesDecisionId",
                unique: true,
                filter: "\"ReversesDecisionId\" IS NOT NULL");

            migrationBuilder.Sql("""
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
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementReviewDecisions_Immutable_Update"
                BEFORE UPDATE ON "StatementReviewDecisions"
                BEGIN
                    SELECT RAISE(ABORT, 'Statement review decisions are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_StatementReviewDecisions_Immutable_Delete"
                BEFORE DELETE ON "StatementReviewDecisions"
                BEGIN
                    SELECT RAISE(ABORT, 'Statement review decisions are append-only');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StatementReviewDecisions");

            migrationBuilder.DropTable(
                name: "MerchantAliases");
        }
    }
}
