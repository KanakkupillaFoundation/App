using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLoanEmiServicingHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAtUtc",
                table: "LoanEmis",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ClosureDate",
                table: "LoanEmis",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosureKind",
                table: "LoanEmis",
                type: "TEXT",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosureReason",
                table: "LoanEmis",
                type: "TEXT",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LoanEmiServicingEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LoanEmiId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TransactionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    PaymentAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    PrincipalComponent = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    InterestComponent = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    PrepaymentStrategy = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    RateChangeStrategy = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    PreviousOutstandingAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    NewOutstandingAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    PreviousAnnualInterestRate = table.Column<decimal>(type: "decimal(9,4)", nullable: false),
                    NewAnnualInterestRate = table.Column<decimal>(type: "decimal(9,4)", nullable: false),
                    PreviousEmiAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    NewEmiAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    PreviousRemainingMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    NewRemainingMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    PreviousIsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    NewIsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanEmiServicingEvents", x => x.Id);
                    table.CheckConstraint("CK_LoanEmiServicingEvents_PaymentShape", "((EventType = 'ScheduledPayment' OR EventType = 'Prepayment') AND TransactionId IS NOT NULL AND CAST(PaymentAmount AS REAL) > 0 AND CAST(PrincipalComponent AS REAL) >= 0 AND CAST(InterestComponent AS REAL) >= 0 AND ABS(CAST(PaymentAmount AS REAL) - CAST(PrincipalComponent AS REAL) - CAST(InterestComponent AS REAL)) < 0.005) OR ((EventType = 'RateChanged' OR EventType = 'ClosedExternally' OR EventType = 'Reopened') AND TransactionId IS NULL AND PaymentAmount IS NULL AND PrincipalComponent IS NULL AND InterestComponent IS NULL)");
                    table.CheckConstraint("CK_LoanEmiServicingEvents_Snapshot", "PreviousOutstandingAmount >= 0 AND NewOutstandingAmount >= 0 AND PreviousAnnualInterestRate >= 0 AND PreviousAnnualInterestRate <= 100 AND NewAnnualInterestRate >= 0 AND NewAnnualInterestRate <= 100 AND PreviousEmiAmount >= 0 AND NewEmiAmount >= 0 AND PreviousRemainingMonths >= 0 AND NewRemainingMonths >= 0");
                    table.CheckConstraint("CK_LoanEmiServicingEvents_StrategyShape", "(EventType = 'Prepayment' AND PrepaymentStrategy IS NOT NULL AND RateChangeStrategy IS NULL) OR (EventType = 'RateChanged' AND PrepaymentStrategy IS NULL AND RateChangeStrategy IS NOT NULL) OR ((EventType = 'ScheduledPayment' OR EventType = 'ClosedExternally' OR EventType = 'Reopened') AND PrepaymentStrategy IS NULL AND RateChangeStrategy IS NULL)");
                    table.ForeignKey(
                        name: "FK_LoanEmiServicingEvents_LoanEmis_LoanEmiId",
                        column: x => x.LoanEmiId,
                        principalTable: "LoanEmis",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanEmiServicingEvents_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoanEmiServicingEvents_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanEmis_ClosureDate",
                table: "LoanEmis",
                column: "ClosureDate");

            migrationBuilder.CreateIndex(
                name: "IX_LoanEmiServicingEvents_LoanEmiId_RecordedAtUtc",
                table: "LoanEmiServicingEvents",
                columns: new[] { "LoanEmiId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LoanEmiServicingEvents_TransactionId",
                table: "LoanEmiServicingEvents",
                column: "TransactionId",
                unique: true,
                filter: "TransactionId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoanEmiServicingEvents_UserId",
                table: "LoanEmiServicingEvents",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_LoanEmiServicingEvents_ScheduledPayment_Date",
                table: "LoanEmiServicingEvents",
                columns: new[] { "LoanEmiId", "EffectiveDate" },
                unique: true,
                filter: "EventType = 'ScheduledPayment'");

            CreateLoanStateTriggers(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_LoanEmis_State_Insert\";");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS \"TRG_LoanEmis_State_Update\";");

            migrationBuilder.DropTable(
                name: "LoanEmiServicingEvents");

            migrationBuilder.DropIndex(
                name: "IX_LoanEmis_ClosureDate",
                table: "LoanEmis");

            migrationBuilder.DropColumn(
                name: "ClosedAtUtc",
                table: "LoanEmis");

            migrationBuilder.DropColumn(
                name: "ClosureDate",
                table: "LoanEmis");

            migrationBuilder.DropColumn(
                name: "ClosureKind",
                table: "LoanEmis");

            migrationBuilder.DropColumn(
                name: "ClosureReason",
                table: "LoanEmis");
        }

        private static void CreateLoanStateTriggers(MigrationBuilder migrationBuilder)
        {
            const string invalidState = """
                (NEW."IsArchived" = 1 AND NEW."IsActive" = 1)
                OR NOT (
                    (NEW."ClosureDate" IS NULL AND NEW."ClosureKind" IS NULL
                     AND NEW."ClosureReason" IS NULL AND NEW."ClosedAtUtc" IS NULL)
                    OR
                    (NEW."ClosureDate" IS NOT NULL
                     AND NEW."ClosureKind" IN ('PaidOff', 'SettledExternally')
                     AND NEW."ClosureReason" IS NOT NULL
                     AND length(trim(NEW."ClosureReason")) BETWEEN 1 AND 300
                     AND NEW."ClosedAtUtc" IS NOT NULL
                     AND NEW."OutstandingAmount" = 0
                     AND NEW."RemainingMonths" = 0
                     AND NEW."EmiAmount" = 0
                     AND NEW."IsActive" = 0)
                )
                """;
            migrationBuilder.Sql($$"""
                CREATE TRIGGER "TRG_LoanEmis_State_Insert"
                BEFORE INSERT ON "LoanEmis"
                WHEN {{invalidState}}
                BEGIN
                    SELECT RAISE(ABORT, 'Loan EMI active or closure state is invalid');
                END;
                """);
            migrationBuilder.Sql($$"""
                CREATE TRIGGER "TRG_LoanEmis_State_Update"
                BEFORE UPDATE OF "IsArchived", "IsActive", "ClosureDate", "ClosureKind", "ClosureReason",
                                 "ClosedAtUtc", "OutstandingAmount", "RemainingMonths", "EmiAmount"
                ON "LoanEmis"
                WHEN {{invalidState}}
                BEGIN
                    SELECT RAISE(ABORT, 'Loan EMI active or closure state is invalid');
                END;
                """);
        }
    }
}
