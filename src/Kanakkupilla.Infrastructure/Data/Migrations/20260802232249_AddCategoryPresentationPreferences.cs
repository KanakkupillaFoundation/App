using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCategoryPresentationPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CategoryPresentationPreferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionType = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    CanonicalCategoryKey = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    DisplayNameOverride = table.Column<string>(type: "TEXT", maxLength: 60, nullable: true),
                    GroupKey = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    IconKey = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    ColorHex = table.Column<string>(type: "TEXT", maxLength: 7, nullable: false),
                    IsVisible = table.Column<bool>(type: "INTEGER", nullable: false),
                    Nature = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    SearchAliasesJson = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoryPresentationPreferences", x => x.Id);
                    table.CheckConstraint("CK_CategoryPresentationPreferences_Aliases", "json_valid(\"SearchAliasesJson\") AND json_type(\"SearchAliasesJson\") = 'array'");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_Color", "length(\"ColorHex\") = 7 AND \"ColorHex\" GLOB '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]'");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_Group", "(\"TransactionType\" = 'Expense' AND \"GroupKey\" IN ('essentials', 'lifestyle', 'financial-commitments', 'wealth-and-giving')) OR (\"TransactionType\" = 'Income' AND \"GroupKey\" IN ('earned-income', 'investment-income', 'adjustments')) OR (\"TransactionType\" = 'Transfer' AND \"GroupKey\" = 'movement')");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_Nature", "\"Nature\" = 'Unspecified' OR (\"TransactionType\" = 'Expense' AND \"Nature\" IN ('Must', 'Need', 'Want'))");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_SortOrder", "\"SortOrder\" BETWEEN 0 AND 999");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_Text", "length(trim(\"CanonicalCategoryKey\")) > 0 AND length(trim(\"IconKey\")) > 0 AND (\"DisplayNameOverride\" IS NULL OR (length(trim(\"DisplayNameOverride\")) > 0 AND \"DisplayNameOverride\" = trim(\"DisplayNameOverride\")))");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_Timestamps", "\"CreatedAtUtc\" <> '0001-01-01 00:00:00' AND \"UpdatedAtUtc\" >= \"CreatedAtUtc\"");
                    table.CheckConstraint("CK_CategoryPresentationPreferences_TransactionType", "\"TransactionType\" IN ('Expense', 'Income', 'Transfer')");
                    table.ForeignKey(
                        name: "FK_CategoryPresentationPreferences_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CategoryPresentationPreferences_UserId_TransactionType_CanonicalCategoryKey",
                table: "CategoryPresentationPreferences",
                columns: new[] { "UserId", "TransactionType", "CanonicalCategoryKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CategoryPresentationPreferences_UserId_TransactionType_IsVisible_SortOrder",
                table: "CategoryPresentationPreferences",
                columns: new[] { "UserId", "TransactionType", "IsVisible", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CategoryPresentationPreferences");
        }
    }
}
