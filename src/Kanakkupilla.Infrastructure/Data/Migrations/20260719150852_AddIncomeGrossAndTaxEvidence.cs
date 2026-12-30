using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIncomeGrossAndTaxEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "GrossAmount",
                table: "IncomeSources",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TaxWithheldAmount",
                table: "IncomeSources",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_IncomeSources_Amount_Positive",
                table: "IncomeSources",
                sql: "\"Amount\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_IncomeSources_GrossAmount",
                table: "IncomeSources",
                sql: "\"GrossAmount\" IS NULL OR (\"GrossAmount\" > 0 AND \"GrossAmount\" >= \"Amount\")");

            migrationBuilder.AddCheckConstraint(
                name: "CK_IncomeSources_TaxWithheldAmount",
                table: "IncomeSources",
                sql: "\"TaxWithheldAmount\" IS NULL OR (\"GrossAmount\" IS NOT NULL AND \"TaxWithheldAmount\" >= 0 AND \"Amount\" + \"TaxWithheldAmount\" <= \"GrossAmount\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_IncomeSources_Amount_Positive",
                table: "IncomeSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_IncomeSources_GrossAmount",
                table: "IncomeSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_IncomeSources_TaxWithheldAmount",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "GrossAmount",
                table: "IncomeSources");

            migrationBuilder.DropColumn(
                name: "TaxWithheldAmount",
                table: "IncomeSources");
        }
    }
}
