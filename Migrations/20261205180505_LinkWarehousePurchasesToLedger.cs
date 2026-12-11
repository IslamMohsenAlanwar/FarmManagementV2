using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmManagement.API.Migrations
{
    /// <inheritdoc />
    public partial class LinkWarehousePurchasesToLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PurchaseLedgerId",
                table: "WarehouseTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PurchaseLedgerId",
                table: "CashBoxTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WarehouseTransactions_PurchaseLedgerId",
                table: "WarehouseTransactions",
                column: "PurchaseLedgerId");

            migrationBuilder.CreateIndex(
                name: "IX_CashBoxTransactions_PurchaseLedgerId",
                table: "CashBoxTransactions",
                column: "PurchaseLedgerId",
                unique: true,
                filter: "[PurchaseLedgerId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CashBoxTransactions_TraderLedgers_PurchaseLedgerId",
                table: "CashBoxTransactions",
                column: "PurchaseLedgerId",
                principalTable: "TraderLedgers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_WarehouseTransactions_TraderLedgers_PurchaseLedgerId",
                table: "WarehouseTransactions",
                column: "PurchaseLedgerId",
                principalTable: "TraderLedgers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CashBoxTransactions_TraderLedgers_PurchaseLedgerId",
                table: "CashBoxTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_WarehouseTransactions_TraderLedgers_PurchaseLedgerId",
                table: "WarehouseTransactions");

            migrationBuilder.DropIndex(
                name: "IX_WarehouseTransactions_PurchaseLedgerId",
                table: "WarehouseTransactions");

            migrationBuilder.DropIndex(
                name: "IX_CashBoxTransactions_PurchaseLedgerId",
                table: "CashBoxTransactions");

            migrationBuilder.DropColumn(
                name: "PurchaseLedgerId",
                table: "WarehouseTransactions");

            migrationBuilder.DropColumn(
                name: "PurchaseLedgerId",
                table: "CashBoxTransactions");
        }
    }
}
