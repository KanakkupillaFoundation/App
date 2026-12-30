using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionFastCapture : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransactionCaptureDefaults",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    TransferToAccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransactionCaptureDefaults", x => new { x.UserId, x.TransactionType });
                    table.CheckConstraint("CK_TransactionCaptureDefaults_Shape", "(\"TransactionType\" = 'Transfer' AND \"Category\" = 'transfer' AND \"TransferToAccountId\" IS NOT NULL AND \"AccountId\" <> \"TransferToAccountId\") OR (\"TransactionType\" IN ('Expense', 'Income') AND \"TransferToAccountId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_TransactionCaptureDefaults_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TransactionCaptureDefaults_Accounts_TransferToAccountId",
                        column: x => x.TransferToAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TransactionCaptureDefaults_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TransactionCaptureTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false, collation: "NOCASE"),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    TransactionType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    AccountId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    TransferToAccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransactionCaptureTemplates", x => x.Id);
                    table.CheckConstraint("CK_TransactionCaptureTemplates_Amount_Positive", "\"Amount\" > 0");
                    table.CheckConstraint("CK_TransactionCaptureTemplates_Shape", "(\"TransactionType\" = 'Transfer' AND \"Category\" = 'transfer' AND \"TransferToAccountId\" IS NOT NULL AND \"AccountId\" <> \"TransferToAccountId\") OR (\"TransactionType\" IN ('Expense', 'Income') AND \"TransferToAccountId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_TransactionCaptureTemplates_Accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TransactionCaptureTemplates_Accounts_TransferToAccountId",
                        column: x => x.TransferToAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TransactionCaptureTemplates_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TransactionCaptureDefaults_AccountId",
                table: "TransactionCaptureDefaults",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TransactionCaptureDefaults_TransferToAccountId",
                table: "TransactionCaptureDefaults",
                column: "TransferToAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TransactionCaptureTemplates_AccountId",
                table: "TransactionCaptureTemplates",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TransactionCaptureTemplates_TransferToAccountId",
                table: "TransactionCaptureTemplates",
                column: "TransferToAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_TransactionCaptureTemplates_UserId_CreatedAtUtc",
                table: "TransactionCaptureTemplates",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_TransactionCaptureTemplates_User_Name",
                table: "TransactionCaptureTemplates",
                columns: new[] { "UserId", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TransactionCaptureDefaults");

            migrationBuilder.DropTable(
                name: "TransactionCaptureTemplates");
        }
    }
}
