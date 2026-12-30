using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCanonicalLedgerEntries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LedgerEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Direction = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerEntries", x => x.Id);
                    table.CheckConstraint("CK_LedgerEntries_Amount_Positive", "\"Amount\" > 0");
                    table.CheckConstraint("CK_LedgerEntries_Direction", "\"Direction\" IN ('Debit', 'Credit')");
                    table.ForeignKey(
                        name: "FK_LedgerEntries_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LedgerEntries_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO "LedgerEntries"
                    ("Id", "TransactionId", "AccountId", "Direction", "Amount", "Currency", "CreatedAtUtc")
                SELECT
                    "Id",
                    "Id",
                    "AccountId",
                    CASE WHEN "TransactionType" = 'Income' THEN 'Credit' ELSE 'Debit' END,
                    "Amount",
                    "Currency",
                    "CreatedAtUtc"
                FROM "Transactions";
                """);

            migrationBuilder.Sql(
                """
                INSERT INTO "LedgerEntries"
                    ("Id", "TransactionId", "AccountId", "Direction", "Amount", "Currency", "CreatedAtUtc")
                SELECT
                    lower(hex(randomblob(16))),
                    "Id",
                    "TransferToAccountId",
                    'Credit',
                    "Amount",
                    "Currency",
                    "CreatedAtUtc"
                FROM "Transactions"
                WHERE "TransactionType" = 'Transfer';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_AccountId",
                table: "LedgerEntries",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_TransactionId",
                table: "LedgerEntries",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "UX_LedgerEntries_Transaction_Direction",
                table: "LedgerEntries",
                columns: new[] { "TransactionId", "Direction" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "LedgerEntries");
        }
    }
}
