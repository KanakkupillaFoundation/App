using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class HardenPinCredentials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedPinAttempts",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastFailedPinAttemptUtc",
                table: "Users",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PinLockedUntilUtc",
                table: "Users",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedPinAttempts",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LastFailedPinAttemptUtc",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PinLockedUntilUtc",
                table: "Users");
        }
    }
}
