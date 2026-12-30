using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFourDecisionQuickStart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "QuickStartCompletedAtUtc",
                table: "SetupProgress",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuickStartCompletedSteps",
                table: "SetupProgress",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "QuickStartMethod",
                table: "SetupProgress",
                type: "TEXT",
                maxLength: 24,
                nullable: false,
                defaultValue: "NotSelected");

            migrationBuilder.AddColumn<DateTime>(
                name: "QuickStartStartedAtUtc",
                table: "SetupProgress",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "QuickStartState",
                table: "SetupProgress",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "NotStarted");

            migrationBuilder.Sql(
                """
                UPDATE SetupProgress
                SET SchemaVersion = 2,
                    QuickStartCompletedSteps = CASE
                        WHEN State = 'Completed'
                          OR EXISTS (
                              SELECT 1
                              FROM Users
                              WHERE Users.Id = SetupProgress.UserId
                                AND Users.HasCompletedSetup = 1)
                        THEN 15 ELSE 0 END,
                    QuickStartMethod = CASE
                        WHEN State = 'Completed'
                          OR EXISTS (
                              SELECT 1
                              FROM Users
                              WHERE Users.Id = SetupProgress.UserId
                                AND Users.HasCompletedSetup = 1)
                        THEN 'ExistingLocalData' ELSE 'NotSelected' END,
                    QuickStartState = CASE
                        WHEN State = 'Completed'
                          OR EXISTS (
                              SELECT 1
                              FROM Users
                              WHERE Users.Id = SetupProgress.UserId
                                AND Users.HasCompletedSetup = 1)
                        THEN 'Completed' ELSE 'NotStarted' END,
                    QuickStartStartedAtUtc = CASE
                        WHEN State = 'Completed'
                          OR EXISTS (
                              SELECT 1
                              FROM Users
                              WHERE Users.Id = SetupProgress.UserId
                                AND Users.HasCompletedSetup = 1)
                        THEN COALESCE(StartedAtUtc, LastModifiedAtUtc)
                        ELSE NULL END,
                    QuickStartCompletedAtUtc = CASE
                        WHEN State = 'Completed'
                          OR EXISTS (
                              SELECT 1
                              FROM Users
                              WHERE Users.Id = SetupProgress.UserId
                                AND Users.HasCompletedSetup = 1)
                        THEN COALESCE(CompletedAtUtc, LastModifiedAtUtc)
                        ELSE NULL END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE SetupProgress SET SchemaVersion = 1;");

            migrationBuilder.DropColumn(
                name: "QuickStartCompletedAtUtc",
                table: "SetupProgress");

            migrationBuilder.DropColumn(
                name: "QuickStartCompletedSteps",
                table: "SetupProgress");

            migrationBuilder.DropColumn(
                name: "QuickStartMethod",
                table: "SetupProgress");

            migrationBuilder.DropColumn(
                name: "QuickStartStartedAtUtc",
                table: "SetupProgress");

            migrationBuilder.DropColumn(
                name: "QuickStartState",
                table: "SetupProgress");
        }
    }
}
