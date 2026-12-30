using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRecurringLifecycleState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Subscriptions_IsActive",
                table: "Subscriptions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringSavings_IsActive",
                table: "RecurringSavings");

            migrationBuilder.DropIndex(
                name: "IX_RecurringInvestments_IsActive",
                table: "RecurringInvestments");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_IsActive",
                table: "RecurringExpenses");

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "Subscriptions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "RecurringSavings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "RecurringInvestments",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "RecurringExpenses",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // In older schemas inactive was the only removal state. Preserve it
            // as archive; this migration introduces inactive + not archived for pause.
            migrationBuilder.Sql("UPDATE Subscriptions SET IsArchived = 1 WHERE IsActive = 0;");
            migrationBuilder.Sql("UPDATE RecurringSavings SET IsArchived = 1 WHERE IsActive = 0;");
            migrationBuilder.Sql("UPDATE RecurringInvestments SET IsArchived = 1 WHERE IsActive = 0;");
            migrationBuilder.Sql("UPDATE RecurringExpenses SET IsArchived = 1 WHERE IsActive = 0;");

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_UserId_IsArchived_IsActive",
                table: "Subscriptions",
                columns: new[] { "UserId", "IsArchived", "IsActive" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Subscriptions_ArchivedInactive",
                table: "Subscriptions",
                sql: "NOT (IsArchived = 1 AND IsActive = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringSavings_UserId_IsArchived_IsActive",
                table: "RecurringSavings",
                columns: new[] { "UserId", "IsArchived", "IsActive" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringSavings_ArchivedInactive",
                table: "RecurringSavings",
                sql: "NOT (IsArchived = 1 AND IsActive = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvestments_UserId_IsArchived_IsActive",
                table: "RecurringInvestments",
                columns: new[] { "UserId", "IsArchived", "IsActive" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringInvestments_ArchivedInactive",
                table: "RecurringInvestments",
                sql: "NOT (IsArchived = 1 AND IsActive = 1)");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_UserId_IsArchived_IsActive",
                table: "RecurringExpenses",
                columns: new[] { "UserId", "IsArchived", "IsActive" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringExpenses_ArchivedInactive",
                table: "RecurringExpenses",
                sql: "NOT (IsArchived = 1 AND IsActive = 1)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Subscriptions_UserId_IsArchived_IsActive",
                table: "Subscriptions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Subscriptions_ArchivedInactive",
                table: "Subscriptions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringSavings_UserId_IsArchived_IsActive",
                table: "RecurringSavings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringSavings_ArchivedInactive",
                table: "RecurringSavings");

            migrationBuilder.DropIndex(
                name: "IX_RecurringInvestments_UserId_IsArchived_IsActive",
                table: "RecurringInvestments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringInvestments_ArchivedInactive",
                table: "RecurringInvestments");

            migrationBuilder.DropIndex(
                name: "IX_RecurringExpenses_UserId_IsArchived_IsActive",
                table: "RecurringExpenses");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringExpenses_ArchivedInactive",
                table: "RecurringExpenses");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "RecurringSavings");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "RecurringInvestments");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "RecurringExpenses");

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_IsActive",
                table: "Subscriptions",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringSavings_IsActive",
                table: "RecurringSavings",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringInvestments_IsActive",
                table: "RecurringInvestments",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringExpenses_IsActive",
                table: "RecurringExpenses",
                column: "IsActive");
        }
    }
}
