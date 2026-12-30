using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBalanceSheet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Assets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Assets_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AssetOwnerships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AssetId = table.Column<Guid>(type: "TEXT", nullable: false),
                    HouseholdMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SharePercentage = table.Column<decimal>(type: "decimal(7,4)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetOwnerships", x => x.Id);
                    table.CheckConstraint("CK_AssetOwnerships_SharePercentage", "\"SharePercentage\" > 0 AND \"SharePercentage\" <= 100");
                    table.ForeignKey(
                        name: "FK_AssetOwnerships_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AssetOwnerships_HouseholdMembers_HouseholdMemberId",
                        column: x => x.HouseholdMemberId,
                        principalTable: "HouseholdMembers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AssetValuationSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AssetId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    AsOfDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Method = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Confidence = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    SupersedesSnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetValuationSnapshots", x => x.Id);
                    table.CheckConstraint("CK_AssetValuationSnapshots_Amount", "\"Amount\" >= 0");
                    table.ForeignKey(
                        name: "FK_AssetValuationSnapshots_AssetValuationSnapshots_SupersedesSnapshotId",
                        column: x => x.SupersedesSnapshotId,
                        principalTable: "AssetValuationSnapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AssetValuationSnapshots_Assets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Liabilities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SecuredAssetId = table.Column<Guid>(type: "TEXT", nullable: true),
                    LoanEmiId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    OutstandingAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    AnnualInterestRate = table.Column<decimal>(type: "decimal(9,4)", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Liabilities", x => x.Id);
                    table.CheckConstraint("CK_Liabilities_AnnualInterestRate", "\"AnnualInterestRate\" >= 0 AND \"AnnualInterestRate\" <= 100");
                    table.CheckConstraint("CK_Liabilities_OutstandingAmount", "\"OutstandingAmount\" >= 0");
                    table.ForeignKey(
                        name: "FK_Liabilities_Assets_SecuredAssetId",
                        column: x => x.SecuredAssetId,
                        principalTable: "Assets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Liabilities_LoanEmis_LoanEmiId",
                        column: x => x.LoanEmiId,
                        principalTable: "LoanEmis",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Liabilities_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssetOwnerships_AssetId",
                table: "AssetOwnerships",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetOwnerships_HouseholdMemberId",
                table: "AssetOwnerships",
                column: "HouseholdMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_AssetOwnerships_AssetId_HouseholdMemberId",
                table: "AssetOwnerships",
                columns: new[] { "AssetId", "HouseholdMemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assets_UserId",
                table: "Assets",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Assets_UserId_IsArchived_Category",
                table: "Assets",
                columns: new[] { "UserId", "IsArchived", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_AssetValuationSnapshots_AssetId_AsOfDate",
                table: "AssetValuationSnapshots",
                columns: new[] { "AssetId", "AsOfDate" });

            migrationBuilder.CreateIndex(
                name: "IX_AssetValuationSnapshots_SupersedesSnapshotId",
                table: "AssetValuationSnapshots",
                column: "SupersedesSnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Liabilities_LoanEmiId",
                table: "Liabilities",
                column: "LoanEmiId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Liabilities_SecuredAssetId",
                table: "Liabilities",
                column: "SecuredAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_Liabilities_UserId",
                table: "Liabilities",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Liabilities_UserId_IsArchived_Category",
                table: "Liabilities",
                columns: new[] { "UserId", "IsArchived", "Category" });

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_AssetValuationSnapshots_Immutable_Update"
                BEFORE UPDATE ON "AssetValuationSnapshots"
                BEGIN
                    SELECT RAISE(ABORT, 'Asset valuation snapshots are append-only');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_AssetValuationSnapshots_Immutable_Delete"
                BEFORE DELETE ON "AssetValuationSnapshots"
                BEGIN
                    SELECT RAISE(ABORT, 'Asset valuation snapshots are append-only');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_AssetValuationSnapshots_SupersessionAsset"
                BEFORE INSERT ON "AssetValuationSnapshots"
                WHEN NEW."SupersedesSnapshotId" IS NOT NULL
                 AND NOT EXISTS (
                    SELECT 1
                    FROM "AssetValuationSnapshots" AS prior
                    WHERE prior."Id" = NEW."SupersedesSnapshotId"
                      AND prior."AssetId" = NEW."AssetId")
                BEGIN
                    SELECT RAISE(ABORT, 'A valuation can only supersede a snapshot of the same asset');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_AssetOwnerships_Household"
                BEFORE INSERT ON "AssetOwnerships"
                WHEN NEW."HouseholdMemberId" IS NOT NULL
                 AND NOT EXISTS (
                    SELECT 1
                    FROM "Assets" AS asset
                    JOIN "HouseholdMembers" AS member ON member."Id" = NEW."HouseholdMemberId"
                    WHERE asset."Id" = NEW."AssetId"
                      AND asset."UserId" = member."UserId")
                BEGIN
                    SELECT RAISE(ABORT, 'Asset owners must belong to the same household');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_AssetOwnerships_Household_Update"
                BEFORE UPDATE OF "AssetId", "HouseholdMemberId" ON "AssetOwnerships"
                WHEN NEW."HouseholdMemberId" IS NOT NULL
                 AND NOT EXISTS (
                    SELECT 1
                    FROM "Assets" AS asset
                    JOIN "HouseholdMembers" AS member ON member."Id" = NEW."HouseholdMemberId"
                    WHERE asset."Id" = NEW."AssetId"
                      AND asset."UserId" = member."UserId")
                BEGIN
                    SELECT RAISE(ABORT, 'Asset owners must belong to the same household');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_Liabilities_OwnedLinks_Insert"
                BEFORE INSERT ON "Liabilities"
                WHEN (NEW."SecuredAssetId" IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM "Assets" AS asset
                        WHERE asset."Id" = NEW."SecuredAssetId" AND asset."UserId" = NEW."UserId"))
                  OR (NEW."LoanEmiId" IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM "LoanEmis" AS emi
                        WHERE emi."Id" = NEW."LoanEmiId" AND emi."UserId" = NEW."UserId"))
                BEGIN
                    SELECT RAISE(ABORT, 'Liability links must belong to the same household');
                END;
                """);

            migrationBuilder.Sql(
                """
                CREATE TRIGGER "TRG_Liabilities_OwnedLinks_Update"
                BEFORE UPDATE OF "UserId", "SecuredAssetId", "LoanEmiId" ON "Liabilities"
                WHEN (NEW."SecuredAssetId" IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM "Assets" AS asset
                        WHERE asset."Id" = NEW."SecuredAssetId" AND asset."UserId" = NEW."UserId"))
                  OR (NEW."LoanEmiId" IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM "LoanEmis" AS emi
                        WHERE emi."Id" = NEW."LoanEmiId" AND emi."UserId" = NEW."UserId"))
                BEGIN
                    SELECT RAISE(ABORT, 'Liability links must belong to the same household');
                END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetOwnerships");

            migrationBuilder.DropTable(
                name: "AssetValuationSnapshots");

            migrationBuilder.DropTable(
                name: "Liabilities");

            migrationBuilder.DropTable(
                name: "Assets");
        }
    }
}
