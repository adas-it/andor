using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andor.Accounts.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DashboardMovementIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovementLine_FinancialMovementId",
                schema: "Accounts",
                table: "FinancialMovementLine");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_Date",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementLine_FinancialMovementId",
                schema: "Accounts",
                table: "FinancialMovementLine",
                column: "FinancialMovementId")
                .Annotation("SqlServer:Include", new[] { "SubCategoryId", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_CreatedAt",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "CreatedAt" },
                descending: new[] { false, true },
                filter: "[IsDeleted] = CAST(0 AS bit)");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_Date",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "Date" })
                .Annotation("SqlServer:Include", new[] { "Name", "Value", "Type", "Status", "PaymentMethodId", "SubCategoryId", "InvoiceYear", "InvoiceMonth", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "InvoiceCardId", "InvoiceYear", "InvoiceMonth" })
                .Annotation("SqlServer:Include", new[] { "Status", "PaymentMethodId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "PaymentMethodId", "InvoiceYear", "InvoiceMonth" })
                .Annotation("SqlServer:Include", new[] { "Date", "Name", "Value", "Type", "Status", "SubCategoryId", "IsDeleted" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FinancialMovementLine_FinancialMovementId",
                schema: "Accounts",
                table: "FinancialMovementLine");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_CreatedAt",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_Date",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.DropIndex(
                name: "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovementLine_FinancialMovementId",
                schema: "Accounts",
                table: "FinancialMovementLine",
                column: "FinancialMovementId");

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_Date",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_InvoiceCardId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "InvoiceCardId", "InvoiceYear", "InvoiceMonth" });

            migrationBuilder.CreateIndex(
                name: "IX_FinancialMovement_AccountId_PaymentMethodId_InvoiceYear_InvoiceMonth",
                schema: "Accounts",
                table: "FinancialMovement",
                columns: new[] { "AccountId", "PaymentMethodId", "InvoiceYear", "InvoiceMonth" });
        }
    }
}
