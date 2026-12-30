using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations;

/// <inheritdoc />
public partial class AddRecurringContributions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "ExpectedAnnualReturnPercent",
            table: "RecurringSavings",
            type: "decimal(9,4)",
            nullable: true);
        migrationBuilder.AddColumn<Guid>(
            name: "GoalId",
            table: "RecurringSavings",
            type: "TEXT",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "InstrumentType",
            table: "RecurringSavings",
            type: "TEXT",
            maxLength: 40,
            nullable: false,
            defaultValue: "SavingsAccount");
        migrationBuilder.AddColumn<Guid>(
            name: "SourceAccountId",
            table: "RecurringSavings",
            type: "TEXT",
            nullable: true);
        migrationBuilder.AddColumn<Guid>(
            name: "AssetId",
            table: "RecurringInvestments",
            type: "TEXT",
            nullable: true);
        migrationBuilder.AddColumn<decimal>(
            name: "ExpectedAnnualReturnPercent",
            table: "RecurringInvestments",
            type: "decimal(9,4)",
            nullable: true);
        migrationBuilder.AddColumn<Guid>(
            name: "GoalId",
            table: "RecurringInvestments",
            type: "TEXT",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "InstrumentName",
            table: "RecurringInvestments",
            type: "TEXT",
            maxLength: 100,
            nullable: false,
            defaultValue: "");
        migrationBuilder.AddColumn<string>(
            name: "InstrumentType",
            table: "RecurringInvestments",
            type: "TEXT",
            maxLength: 40,
            nullable: false,
            defaultValue: "Other");

        migrationBuilder.Sql("UPDATE RecurringInvestments SET InstrumentName = Name WHERE InstrumentName = '';");

        migrationBuilder.CreateTable(
            name: "RecurringContributions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                RecurringInvestmentId = table.Column<Guid>(type: "TEXT", nullable: true),
                RecurringSavingId = table.Column<Guid>(type: "TEXT", nullable: true),
                TransactionId = table.Column<Guid>(type: "TEXT", nullable: false),
                OccurrenceDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                GoalId = table.Column<Guid>(type: "TEXT", nullable: true),
                GoalName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                GoalAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                GoalCurrency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true),
                SourceRateToInr = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                GoalRateToInr = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecurringContributions", x => x.Id);
                table.CheckConstraint("CK_RecurringContributions_Amount_Positive", "Amount > 0");
                table.CheckConstraint(
                    "CK_RecurringContributions_GoalShape",
                    "(GoalId IS NULL AND GoalName IS NULL AND GoalAmount IS NULL AND GoalCurrency IS NULL " +
                    "AND SourceRateToInr IS NULL AND GoalRateToInr IS NULL) OR " +
                    "(GoalName IS NOT NULL AND GoalAmount > 0 AND GoalCurrency IS NOT NULL " +
                    "AND ((SourceRateToInr IS NULL AND GoalRateToInr IS NULL) " +
                    "OR (SourceRateToInr > 0 AND GoalRateToInr > 0)))");
                table.CheckConstraint(
                    "CK_RecurringContributions_ScheduleShape",
                    "(RecurringInvestmentId IS NOT NULL AND RecurringSavingId IS NULL) OR " +
                    "(RecurringInvestmentId IS NULL AND RecurringSavingId IS NOT NULL)");
                table.ForeignKey(
                    name: "FK_RecurringContributions_Goals_GoalId",
                    column: x => x.GoalId,
                    principalTable: "Goals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_RecurringContributions_RecurringInvestments_RecurringInvestmentId",
                    column: x => x.RecurringInvestmentId,
                    principalTable: "RecurringInvestments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringContributions_RecurringSavings_RecurringSavingId",
                    column: x => x.RecurringSavingId,
                    principalTable: "RecurringSavings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringContributions_Transactions_TransactionId",
                    column: x => x.TransactionId,
                    principalTable: "Transactions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringContributions_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_RecurringSavings_DistinctAccounts",
            table: "RecurringSavings",
            sql: "SourceAccountId IS NULL OR BankAccountId IS NULL OR SourceAccountId <> BankAccountId");
        migrationBuilder.AddCheckConstraint(
            name: "CK_RecurringSavings_ExpectedReturn",
            table: "RecurringSavings",
            sql: "ExpectedAnnualReturnPercent IS NULL OR (ExpectedAnnualReturnPercent >= 0 AND ExpectedAnnualReturnPercent <= 100)");
        migrationBuilder.AddCheckConstraint(
            name: "CK_RecurringInvestments_ExpectedReturn",
            table: "RecurringInvestments",
            sql: "ExpectedAnnualReturnPercent IS NULL OR (ExpectedAnnualReturnPercent >= 0 AND ExpectedAnnualReturnPercent <= 100)");

        migrationBuilder.CreateIndex(name: "IX_RecurringSavings_GoalId", table: "RecurringSavings", column: "GoalId");
        migrationBuilder.CreateIndex(name: "IX_RecurringSavings_SourceAccountId", table: "RecurringSavings", column: "SourceAccountId");
        migrationBuilder.CreateIndex(name: "IX_RecurringInvestments_AssetId", table: "RecurringInvestments", column: "AssetId");
        migrationBuilder.CreateIndex(name: "IX_RecurringInvestments_GoalId", table: "RecurringInvestments", column: "GoalId");
        migrationBuilder.CreateIndex(name: "IX_RecurringContributions_GoalId", table: "RecurringContributions", column: "GoalId");
        migrationBuilder.CreateIndex(name: "IX_RecurringContributions_TransactionId", table: "RecurringContributions", column: "TransactionId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_RecurringContributions_UserId", table: "RecurringContributions", column: "UserId");
        migrationBuilder.CreateIndex(
            name: "UX_RecurringContributions_Investment_Date",
            table: "RecurringContributions",
            columns: new[] { "RecurringInvestmentId", "OccurrenceDate" },
            unique: true,
            filter: "RecurringInvestmentId IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "UX_RecurringContributions_Saving_Date",
            table: "RecurringContributions",
            columns: new[] { "RecurringSavingId", "OccurrenceDate" },
            unique: true,
            filter: "RecurringSavingId IS NOT NULL");

        migrationBuilder.AddForeignKey(
            name: "FK_RecurringInvestments_Assets_AssetId",
            table: "RecurringInvestments",
            column: "AssetId",
            principalTable: "Assets",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
        migrationBuilder.AddForeignKey(
            name: "FK_RecurringInvestments_Goals_GoalId",
            table: "RecurringInvestments",
            column: "GoalId",
            principalTable: "Goals",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
        migrationBuilder.AddForeignKey(
            name: "FK_RecurringSavings_Accounts_SourceAccountId",
            table: "RecurringSavings",
            column: "SourceAccountId",
            principalTable: "Accounts",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
        migrationBuilder.AddForeignKey(
            name: "FK_RecurringSavings_Goals_GoalId",
            table: "RecurringSavings",
            column: "GoalId",
            principalTable: "Goals",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "RecurringContributions");
        migrationBuilder.DropForeignKey(name: "FK_RecurringInvestments_Assets_AssetId", table: "RecurringInvestments");
        migrationBuilder.DropForeignKey(name: "FK_RecurringInvestments_Goals_GoalId", table: "RecurringInvestments");
        migrationBuilder.DropForeignKey(name: "FK_RecurringSavings_Accounts_SourceAccountId", table: "RecurringSavings");
        migrationBuilder.DropForeignKey(name: "FK_RecurringSavings_Goals_GoalId", table: "RecurringSavings");
        migrationBuilder.DropIndex(name: "IX_RecurringInvestments_AssetId", table: "RecurringInvestments");
        migrationBuilder.DropIndex(name: "IX_RecurringInvestments_GoalId", table: "RecurringInvestments");
        migrationBuilder.DropIndex(name: "IX_RecurringSavings_GoalId", table: "RecurringSavings");
        migrationBuilder.DropIndex(name: "IX_RecurringSavings_SourceAccountId", table: "RecurringSavings");
        migrationBuilder.DropCheckConstraint(name: "CK_RecurringInvestments_ExpectedReturn", table: "RecurringInvestments");
        migrationBuilder.DropCheckConstraint(name: "CK_RecurringSavings_DistinctAccounts", table: "RecurringSavings");
        migrationBuilder.DropCheckConstraint(name: "CK_RecurringSavings_ExpectedReturn", table: "RecurringSavings");
        migrationBuilder.DropColumn(name: "AssetId", table: "RecurringInvestments");
        migrationBuilder.DropColumn(name: "ExpectedAnnualReturnPercent", table: "RecurringInvestments");
        migrationBuilder.DropColumn(name: "GoalId", table: "RecurringInvestments");
        migrationBuilder.DropColumn(name: "InstrumentName", table: "RecurringInvestments");
        migrationBuilder.DropColumn(name: "InstrumentType", table: "RecurringInvestments");
        migrationBuilder.DropColumn(name: "ExpectedAnnualReturnPercent", table: "RecurringSavings");
        migrationBuilder.DropColumn(name: "GoalId", table: "RecurringSavings");
        migrationBuilder.DropColumn(name: "InstrumentType", table: "RecurringSavings");
        migrationBuilder.DropColumn(name: "SourceAccountId", table: "RecurringSavings");
    }
}
