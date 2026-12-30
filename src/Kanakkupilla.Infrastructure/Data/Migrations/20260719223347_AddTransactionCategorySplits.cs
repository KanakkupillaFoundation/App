using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionCategorySplits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransactionSplits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransactionSplits", x => x.Id);
                    table.CheckConstraint("CK_TransactionSplits_Amount_Positive", "\"Amount\" > 0 AND \"Amount\" = round(\"Amount\", 2)");
                    table.CheckConstraint("CK_TransactionSplits_Category", "length(trim(\"Category\")) > 0 AND \"Category\" NOT IN ('split', 'transfer', 'opening-balance')");
                    table.CheckConstraint("CK_TransactionSplits_SortOrder", "\"SortOrder\" >= 0 AND \"SortOrder\" < 20");
                    table.ForeignKey(
                        name: "FK_TransactionSplits_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransactionSplits_Category",
                table: "TransactionSplits",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "UX_TransactionSplits_Transaction_Category",
                table: "TransactionSplits",
                columns: new[] { "TransactionId", "Category" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_TransactionSplits_Transaction_SortOrder",
                table: "TransactionSplits",
                columns: new[] { "TransactionId", "SortOrder" },
                unique: true);

            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_Transactions_Validate_Split_Parent_Insert"
                BEFORE INSERT ON "Transactions"
                FOR EACH ROW
                WHEN NEW."Category" = 'split' AND (
                    NEW."TransactionType" <> 'Expense' OR
                    NEW."TransferToAccountId" IS NOT NULL OR
                    NEW."RecurringTransactionId" IS NOT NULL OR
                    NEW."IsOpeningBalance" <> 0
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid split transaction parent');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_TransactionSplits_Validate_Insert"
                BEFORE INSERT ON "TransactionSplits"
                FOR EACH ROW
                WHEN NOT EXISTS (
                    SELECT 1
                    FROM "Transactions" AS transaction_row
                    WHERE transaction_row."Id" = NEW."TransactionId"
                      AND transaction_row."Category" = 'split'
                      AND transaction_row."TransactionType" = 'Expense'
                      AND transaction_row."IsOpeningBalance" = 0
                      AND transaction_row."RecurringTransactionId" IS NULL
                ) OR (
                    SELECT coalesce(sum(existing."Amount"), 0) + NEW."Amount"
                    FROM "TransactionSplits" AS existing
                    WHERE existing."TransactionId" = NEW."TransactionId"
                ) > (
                    SELECT parent."Amount"
                    FROM "Transactions" AS parent
                    WHERE parent."Id" = NEW."TransactionId"
                )
                BEGIN
                    SELECT RAISE(ABORT, 'Invalid transaction split allocation');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_TransactionSplits_Immutable_Update"
                BEFORE UPDATE ON "TransactionSplits"
                BEGIN
                    SELECT RAISE(ABORT, 'Transaction split allocations are append-only');
                END;
                """);
            migrationBuilder.Sql("""
                CREATE TRIGGER "TRG_TransactionSplits_Immutable_Delete"
                BEFORE DELETE ON "TransactionSplits"
                BEGIN
                    SELECT RAISE(ABORT, 'Transaction split allocations are append-only');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TRIGGER IF EXISTS \"TRG_Transactions_Validate_Split_Parent_Insert\";");
            migrationBuilder.DropTable(
                name: "TransactionSplits");
        }
    }
}
