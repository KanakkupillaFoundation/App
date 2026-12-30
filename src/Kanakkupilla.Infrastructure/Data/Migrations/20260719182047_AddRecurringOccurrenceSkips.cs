using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations;

/// <inheritdoc />
public partial class AddRecurringOccurrenceSkips : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RecurringOccurrenceSkips",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                OccurrenceDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                SkippedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                LoanEmiId = table.Column<Guid>(type: "TEXT", nullable: true),
                SubscriptionId = table.Column<Guid>(type: "TEXT", nullable: true),
                RecurringExpenseId = table.Column<Guid>(type: "TEXT", nullable: true),
                RecurringInvestmentId = table.Column<Guid>(type: "TEXT", nullable: true),
                RecurringSavingId = table.Column<Guid>(type: "TEXT", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecurringOccurrenceSkips", x => x.Id);
                table.CheckConstraint(
                    "CK_RecurringOccurrenceSkips_ScheduleShape",
                    "(LoanEmiId IS NOT NULL) + (SubscriptionId IS NOT NULL) + " +
                    "(RecurringExpenseId IS NOT NULL) + (RecurringInvestmentId IS NOT NULL) + " +
                    "(RecurringSavingId IS NOT NULL) = 1");
                table.ForeignKey(
                    name: "FK_RecurringOccurrenceSkips_LoanEmis_LoanEmiId",
                    column: x => x.LoanEmiId,
                    principalTable: "LoanEmis",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringOccurrenceSkips_RecurringExpenses_RecurringExpenseId",
                    column: x => x.RecurringExpenseId,
                    principalTable: "RecurringExpenses",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringOccurrenceSkips_RecurringInvestments_RecurringInvestmentId",
                    column: x => x.RecurringInvestmentId,
                    principalTable: "RecurringInvestments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringOccurrenceSkips_RecurringSavings_RecurringSavingId",
                    column: x => x.RecurringSavingId,
                    principalTable: "RecurringSavings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringOccurrenceSkips_Subscriptions_SubscriptionId",
                    column: x => x.SubscriptionId,
                    principalTable: "Subscriptions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecurringOccurrenceSkips_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RecurringOccurrenceSkips_UserId_OccurrenceDate",
            table: "RecurringOccurrenceSkips",
            columns: new[] { "UserId", "OccurrenceDate" });
        migrationBuilder.CreateIndex(
            name: "UX_RecurringOccurrenceSkips_Expense_Date",
            table: "RecurringOccurrenceSkips",
            columns: new[] { "RecurringExpenseId", "OccurrenceDate" },
            unique: true,
            filter: "RecurringExpenseId IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "UX_RecurringOccurrenceSkips_Investment_Date",
            table: "RecurringOccurrenceSkips",
            columns: new[] { "RecurringInvestmentId", "OccurrenceDate" },
            unique: true,
            filter: "RecurringInvestmentId IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "UX_RecurringOccurrenceSkips_LoanEmi_Date",
            table: "RecurringOccurrenceSkips",
            columns: new[] { "LoanEmiId", "OccurrenceDate" },
            unique: true,
            filter: "LoanEmiId IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "UX_RecurringOccurrenceSkips_Saving_Date",
            table: "RecurringOccurrenceSkips",
            columns: new[] { "RecurringSavingId", "OccurrenceDate" },
            unique: true,
            filter: "RecurringSavingId IS NOT NULL");
        migrationBuilder.CreateIndex(
            name: "UX_RecurringOccurrenceSkips_Subscription_Date",
            table: "RecurringOccurrenceSkips",
            columns: new[] { "SubscriptionId", "OccurrenceDate" },
            unique: true,
            filter: "SubscriptionId IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
        => migrationBuilder.DropTable(name: "RecurringOccurrenceSkips");
}
