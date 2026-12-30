using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAppendOnlyTransactionCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CorrectionReason",
                table: "Transactions",
                type: "TEXT",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CorrectionRecordedAtUtc",
                table: "Transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalOfTransactionId",
                table: "Transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SupersedesTransactionId",
                table: "Transactions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "UX_Transactions_ReversalOf",
                table: "Transactions",
                column: "ReversalOfTransactionId",
                unique: true,
                filter: "\"ReversalOfTransactionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Transactions_Supersedes",
                table: "Transactions",
                column: "SupersedesTransactionId",
                unique: true,
                filter: "\"SupersedesTransactionId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_Correction_Shape",
                table: "Transactions",
                sql: "(\"ReversalOfTransactionId\" IS NULL AND \"SupersedesTransactionId\" IS NULL AND \"CorrectionReason\" IS NULL AND \"CorrectionRecordedAtUtc\" IS NULL) OR ((\"ReversalOfTransactionId\" IS NOT NULL) <> (\"SupersedesTransactionId\" IS NOT NULL) AND \"CorrectionReason\" IS NOT NULL AND length(trim(\"CorrectionReason\")) > 0 AND \"CorrectionRecordedAtUtc\" IS NOT NULL AND coalesce(\"ReversalOfTransactionId\", \"SupersedesTransactionId\") <> \"Id\")");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Transactions_ReversalOfTransactionId",
                table: "Transactions",
                column: "ReversalOfTransactionId",
                principalTable: "Transactions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Transactions_SupersedesTransactionId",
                table: "Transactions",
                column: "SupersedesTransactionId",
                principalTable: "Transactions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Transactions_ReversalOfTransactionId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Transactions_SupersedesTransactionId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "UX_Transactions_ReversalOf",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "UX_Transactions_Supersedes",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_Correction_Shape",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CorrectionReason",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CorrectionRecordedAtUtc",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ReversalOfTransactionId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "SupersedesTransactionId",
                table: "Transactions");
        }

    }
}
