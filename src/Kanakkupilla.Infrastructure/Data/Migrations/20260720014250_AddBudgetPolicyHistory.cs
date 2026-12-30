using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBudgetPolicyHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Budget_UserId_Category",
                table: "Budgets");

            migrationBuilder.CreateTable(
                name: "BudgetRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    BudgetId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    RevisionKind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    LimitAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Frequency = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    EffectiveFromDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetRevisions", x => x.Id);
                    table.CheckConstraint("CK_BudgetRevisions_Category", "length(trim(\"Category\")) > 0");
                    table.CheckConstraint("CK_BudgetRevisions_DateRange", "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
                    table.CheckConstraint("CK_BudgetRevisions_LimitAmount", "\"LimitAmount\" > 0");
                    table.CheckConstraint("CK_BudgetRevisions_Sequence", "\"Sequence\" > 0");
                    table.ForeignKey(
                        name: "FK_BudgetRevisions_Budgets_BudgetId",
                        column: x => x.BudgetId,
                        principalTable: "Budgets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BudgetRevisions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "UX_Budget_UserId_Category_Active",
                table: "Budgets",
                columns: new[] { "UserId", "Category" },
                unique: true,
                filter: "\"IsActive\" = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Budgets_Category",
                table: "Budgets",
                sql: "length(trim(\"Category\")) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Budgets_DateRange",
                table: "Budgets",
                sql: "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Budgets_LimitAmount",
                table: "Budgets",
                sql: "\"LimitAmount\" > 0");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetRevisions_BudgetId_Sequence",
                table: "BudgetRevisions",
                columns: new[] { "BudgetId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetRevisions_UserId_RecordedAtUtc",
                table: "BudgetRevisions",
                columns: new[] { "UserId", "RecordedAtUtc" });

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BudgetRevisions");

            migrationBuilder.DropIndex(
                name: "UX_Budget_UserId_Category_Active",
                table: "Budgets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Budgets_Category",
                table: "Budgets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Budgets_DateRange",
                table: "Budgets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Budgets_LimitAmount",
                table: "Budgets");

            migrationBuilder.CreateIndex(
                name: "IX_Budget_UserId_Category",
                table: "Budgets",
                columns: new[] { "UserId", "Category" });
        }
    }
}
