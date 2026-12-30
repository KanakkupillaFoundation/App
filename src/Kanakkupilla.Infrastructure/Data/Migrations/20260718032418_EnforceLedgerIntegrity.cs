using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kanakkupilla.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceLedgerIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_RecurringTransactionId",
                table: "Transactions");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Tags",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                collation: "NOCASE",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 50);

            migrationBuilder.CreateIndex(
                name: "UX_Transactions_RecurringRule_Date",
                table: "Transactions",
                columns: new[] { "RecurringTransactionId", "TransactionDate" },
                unique: true,
                filter: "\"RecurringTransactionId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_Amount_Positive",
                table: "Transactions",
                sql: "\"Amount\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_Transfer_Shape",
                table: "Transactions",
                sql: "(\"TransactionType\" = 'Transfer' AND \"TransferToAccountId\" IS NOT NULL AND \"AccountId\" <> \"TransferToAccountId\") OR (\"TransactionType\" <> 'Transfer' AND \"TransferToAccountId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringTransactions_Amount_Positive",
                table: "RecurringTransactions",
                sql: "\"Amount\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringTransactions_DateRange",
                table: "RecurringTransactions",
                sql: "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringTransactions_DayOfMonth",
                table: "RecurringTransactions",
                sql: "\"DayOfMonth\" IS NULL OR (\"DayOfMonth\" >= 1 AND \"DayOfMonth\" <= 28)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RecurringTransactions_NoTransfer",
                table: "RecurringTransactions",
                sql: "\"TransactionType\" <> 'Transfer'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_Transactions_RecurringRule_Date",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_Amount_Positive",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_Transfer_Shape",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringTransactions_Amount_Positive",
                table: "RecurringTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringTransactions_DateRange",
                table: "RecurringTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringTransactions_DayOfMonth",
                table: "RecurringTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RecurringTransactions_NoTransfer",
                table: "RecurringTransactions");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Tags",
                type: "TEXT",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldMaxLength: 50,
                oldCollation: "NOCASE");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_RecurringTransactionId",
                table: "Transactions",
                column: "RecurringTransactionId");
        }
    }
}
