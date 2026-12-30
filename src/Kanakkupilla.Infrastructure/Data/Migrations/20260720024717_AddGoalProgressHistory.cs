using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGoalProgressHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Goals_Users_UserId",
                table: "Goals");

            migrationBuilder.AddColumn<decimal>(
                name: "ManualSavedAmount",
                table: "Goals",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "StartDate",
                table: "Goals",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.CreateTable(
                name: "GoalRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    GoalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    RevisionKind = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    TargetAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ManualSavedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    TargetDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    IconKey = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    EffectiveFromDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalRevisions", x => x.Id);
                    table.CheckConstraint("CK_GoalRevisions_Amounts", "\"TargetAmount\" > 0 AND \"ManualSavedAmount\" >= 0");
                    table.CheckConstraint("CK_GoalRevisions_DateRange", "\"TargetDate\" IS NULL OR \"TargetDate\" >= \"StartDate\"");
                    table.CheckConstraint("CK_GoalRevisions_Name", "length(trim(\"Name\")) > 0");
                    table.CheckConstraint("CK_GoalRevisions_Sequence", "\"Sequence\" > 0");
                    table.ForeignKey(
                        name: "FK_GoalRevisions_Goals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "Goals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GoalRevisions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Goals_UserId_IsArchived_IsCompleted_TargetDate",
                table: "Goals",
                columns: new[] { "UserId", "IsArchived", "IsCompleted", "TargetDate" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Goals_Amounts",
                table: "Goals",
                sql: "\"TargetAmount\" > 0 AND \"SavedAmount\" >= 0 AND \"ManualSavedAmount\" >= 0 AND \"SavedAmount\" >= \"ManualSavedAmount\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Goals_Completion",
                table: "Goals",
                sql: "(\"SavedAmount\" >= \"TargetAmount\" AND \"IsCompleted\" = 1) OR (\"SavedAmount\" < \"TargetAmount\" AND \"IsCompleted\" = 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Goals_DateRange",
                table: "Goals",
                sql: "\"TargetDate\" IS NULL OR \"TargetDate\" >= \"StartDate\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Goals_Name",
                table: "Goals",
                sql: "length(trim(\"Name\")) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_GoalRevisions_GoalId_Sequence",
                table: "GoalRevisions",
                columns: new[] { "GoalId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GoalRevisions_UserId_RecordedAtUtc",
                table: "GoalRevisions",
                columns: new[] { "UserId", "RecordedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_Goals_Users_UserId",
                table: "Goals",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Goals_Users_UserId",
                table: "Goals");

            migrationBuilder.DropTable(
                name: "GoalRevisions");

            migrationBuilder.DropIndex(
                name: "IX_Goals_UserId_IsArchived_IsCompleted_TargetDate",
                table: "Goals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Goals_Amounts",
                table: "Goals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Goals_Completion",
                table: "Goals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Goals_DateRange",
                table: "Goals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Goals_Name",
                table: "Goals");

            migrationBuilder.DropColumn(
                name: "ManualSavedAmount",
                table: "Goals");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "Goals");

            migrationBuilder.AddForeignKey(
                name: "FK_Goals_Users_UserId",
                table: "Goals",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
