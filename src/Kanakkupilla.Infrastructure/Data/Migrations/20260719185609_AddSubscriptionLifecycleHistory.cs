using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubscriptionLifecycleHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "CancellationEffectiveDate",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                table: "Subscriptions",
                type: "TEXT",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CancellationRequestedAtUtc",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAutoRenewing",
                table: "Subscriptions",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "TrialEndDate",
                table: "Subscriptions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WasActiveBeforeCancellation",
                table: "Subscriptions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WasAutoRenewingBeforeCancellation",
                table: "Subscriptions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SubscriptionLifecycleEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionLifecycleEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubscriptionLifecycleEvents_Subscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "Subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SubscriptionLifecycleEvents_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionPriceChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PreviousAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    PreviousCurrency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true),
                    NewAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    NewCurrency = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    IsInitial = table.Column<bool>(type: "INTEGER", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPriceChanges", x => x.Id);
                    table.CheckConstraint("CK_SubscriptionPriceChanges_NewAmount", "NewAmount > 0");
                    table.CheckConstraint("CK_SubscriptionPriceChanges_PreviousShape", "(IsInitial = 1 AND PreviousAmount IS NULL AND PreviousCurrency IS NULL) OR (IsInitial = 0 AND PreviousAmount > 0 AND PreviousCurrency IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_SubscriptionPriceChanges_Subscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "Subscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SubscriptionPriceChanges_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql(
                """
                INSERT INTO SubscriptionPriceChanges
                    (Id, UserId, SubscriptionId, PreviousAmount, PreviousCurrency,
                     NewAmount, NewCurrency, EffectiveDate, Reason, IsInitial, RecordedAtUtc)
                SELECT
                    lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-' ||
                    lower(hex(randomblob(2))) || '-' || lower(hex(randomblob(2))) || '-' ||
                    lower(hex(randomblob(6))),
                    UserId,
                    Id,
                    NULL,
                    NULL,
                    Amount,
                    Currency,
                    COALESCE(StartDate, substr(CreatedAtUtc, 1, 10)),
                    'Initial recorded subscription price.',
                    1,
                    CreatedAtUtc
                FROM Subscriptions;

                INSERT INTO SubscriptionLifecycleEvents
                    (Id, UserId, SubscriptionId, EventType, EffectiveDate, Note, RecordedAtUtc)
                SELECT
                    lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-' ||
                    lower(hex(randomblob(2))) || '-' || lower(hex(randomblob(2))) || '-' ||
                    lower(hex(randomblob(6))),
                    UserId,
                    Id,
                    'Created',
                    COALESCE(StartDate, substr(CreatedAtUtc, 1, 10)),
                    'Subscription created.',
                    CreatedAtUtc
                FROM Subscriptions;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_CancellationEffectiveDate",
                table: "Subscriptions",
                column: "CancellationEffectiveDate");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Subscriptions_CancellationShape",
                table: "Subscriptions",
                sql: "(CancellationEffectiveDate IS NULL AND CancellationReason IS NULL AND CancellationRequestedAtUtc IS NULL AND WasActiveBeforeCancellation IS NULL AND WasAutoRenewingBeforeCancellation IS NULL) OR (CancellationEffectiveDate IS NOT NULL AND CancellationReason IS NOT NULL AND CancellationRequestedAtUtc IS NOT NULL AND WasActiveBeforeCancellation IS NOT NULL AND WasAutoRenewingBeforeCancellation IS NOT NULL AND IsAutoRenewing = 0 AND IsActive = 0)");

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLifecycleEvents_SubscriptionId_RecordedAtUtc",
                table: "SubscriptionLifecycleEvents",
                columns: new[] { "SubscriptionId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionLifecycleEvents_UserId_RecordedAtUtc",
                table: "SubscriptionLifecycleEvents",
                columns: new[] { "UserId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPriceChanges_SubscriptionId_RecordedAtUtc",
                table: "SubscriptionPriceChanges",
                columns: new[] { "SubscriptionId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SubscriptionPriceChanges_UserId_EffectiveDate",
                table: "SubscriptionPriceChanges",
                columns: new[] { "UserId", "EffectiveDate" });

            migrationBuilder.CreateIndex(
                name: "UX_SubscriptionPriceChanges_Initial",
                table: "SubscriptionPriceChanges",
                column: "SubscriptionId",
                unique: true,
                filter: "IsInitial = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubscriptionLifecycleEvents");

            migrationBuilder.DropTable(
                name: "SubscriptionPriceChanges");

            migrationBuilder.DropIndex(
                name: "IX_Subscriptions_CancellationEffectiveDate",
                table: "Subscriptions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Subscriptions_CancellationShape",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "CancellationEffectiveDate",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "CancellationReason",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "CancellationRequestedAtUtc",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "IsAutoRenewing",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "TrialEndDate",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "WasActiveBeforeCancellation",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "WasAutoRenewingBeforeCancellation",
                table: "Subscriptions");
        }
    }
}
