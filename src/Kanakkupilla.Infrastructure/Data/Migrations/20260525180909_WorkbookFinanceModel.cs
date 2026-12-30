using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class WorkbookFinanceModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BottomNavigationLayout",
                table: "Users",
                type: "TEXT",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "DebitAccountId",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EveryNMonths",
                table: "Subscriptions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EveryNMonths",
                table: "RecurringExpenses",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "DebitAccountId",
                table: "LoanEmis",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CreditAccountId",
                table: "IncomeSources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndDate",
                table: "IncomeSources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EveryNMonths",
                table: "IncomeSources",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "IncomeSources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "IncomeSources",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerId",
                table: "Accounts",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExchangeRates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    RateToInr = table.Column<decimal>(type: "decimal(18,6)", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExchangeRates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExchangeRates_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HouseholdMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HouseholdMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HouseholdMembers_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecurringInvestments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DebitAccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    AssetClass = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    EveryNMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    EndDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringInvestments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecurringInvestments_Accounts_DebitAccountId",
                        column: x => x.DebitAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RecurringInvestments_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RecurringSavings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    BankAccountId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    EveryNMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    EndDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringSavings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecurringSavings_Accounts_BankAccountId",
                        column: x => x.BankAccountId,
                        principalTable: "Accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RecurringSavings_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_DebitAccountId",
                table: "Subscriptions",
                column: "DebitAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanEmis_DebitAccountId",
                table: "LoanEmis",
                column: "DebitAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_IncomeSources_CreditAccountId",
                table: "IncomeSources",
                column: "CreditAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_IncomeSources_OwnerId",
                table: "IncomeSources",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OwnerId",
                table: "Accounts",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_UserId",
                table: "ExchangeRates",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExchangeRates_UserId_Currency",
                table: "ExchangeRates",
                columns: new[] { "UserId", "Currency" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdMembers_UserId",
                table: "HouseholdMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_HouseholdMembers_UserId_IsArchived_SortOrder",
                table: "HouseholdMembers",
                columns: new[] { "UserId", "IsArchived", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvestments_DebitAccountId",
                table: "RecurringInvestments",
                column: "DebitAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvestments_IsActive",
                table: "RecurringInvestments",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvestments_UserId",
                table: "RecurringInvestments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringSavings_BankAccountId",
                table: "RecurringSavings",
                column: "BankAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringSavings_IsActive",
                table: "RecurringSavings",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringSavings_UserId",
                table: "RecurringSavings",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Accounts_HouseholdMembers_OwnerId",
                table: "Accounts",
                column: "OwnerId",
                principalTable: "HouseholdMembers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_IncomeSources_Accounts_CreditAccountId",
                table: "IncomeSources",
                column: "CreditAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_IncomeSources_HouseholdMembers_OwnerId",
                table: "IncomeSources",
                column: "OwnerId",
                principalTable: "HouseholdMembers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_LoanEmis_Accounts_DebitAccountId",
                table: "LoanEmis",
                column: "DebitAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Subscriptions_Accounts_DebitAccountId",
                table: "Subscriptions",
                column: "DebitAccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Accounts_HouseholdMembers_OwnerId",
                table: "Accounts");

            migrationBuilder.DropForeignKey(
                name: "FK_IncomeSources_Accounts_CreditAccountId",
                table: "IncomeSources");

            migrationBuilder.DropForeignKey(
                name: "FK_IncomeSources_HouseholdMembers_OwnerId",
                table: "IncomeSources");

            migrationBuilder.DropForeignKey(
                name: "FK_LoanEmis_Accounts_DebitAccountId",
                table: "LoanEmis");

            migrationBuilder.DropForeignKey(
                name: "FK_Subscriptions_Accounts_DebitAccountId",
                table: "Subscriptions");

            migrationBuilder.DropTable(
                name: "ExchangeRates");

            migrationBuilder.DropTable(
                name: "HouseholdMembers");

            migrationBuilder.DropTable(
                name: "RecurringInvestments");

            migrationBuilder.DropTable(
                name: "RecurringSavings");

            migrationBuilder.DropIndex(
                name: "IX_Subscriptions_DebitAccountId",
                table: "Subscriptions");

            migrationBuilder.DropIndex(
                name: "IX_LoanEmis_DebitAccountId",
                table: "LoanEmis");

            migrationBuilder.DropIndex(
                name: "IX_IncomeSources_CreditAccountId",
                table: "IncomeSources");

            migrationBuilder.DropIndex(
                name: "IX_IncomeSources_OwnerId",
                table: "IncomeSources");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_OwnerId",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "BottomNavigationLayout",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DebitAccountId",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "EveryNMonths",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "EveryNMonths",
                table: "RecurringExpenses");

            migrationBuilder.DropColumn(
                name: "DebitAccountId",
                table: "LoanEmis");

            migrationBuilder.DropColumn(
                name: "CreditAccountId",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "EveryNMonths",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "Accounts");
        }
    }
}
