using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmManagement.API.Migrations
{
    /// <inheritdoc />
    public partial class LinkChickenSalesToCashBox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ChickenSaleId",
                table: "CashBoxTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashBoxTransactions_ChickenSaleId",
                table: "CashBoxTransactions",
                column: "ChickenSaleId",
                unique: true,
                filter: "[ChickenSaleId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CashBoxTransactions_ChickenSales_ChickenSaleId",
                table: "CashBoxTransactions",
                column: "ChickenSaleId",
                principalTable: "ChickenSales",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CashBoxTransactions_ChickenSales_ChickenSaleId",
                table: "CashBoxTransactions");

            migrationBuilder.DropIndex(
                name: "IX_CashBoxTransactions_ChickenSaleId",
                table: "CashBoxTransactions");

            migrationBuilder.DropColumn(
                name: "ChickenSaleId",
                table: "CashBoxTransactions");
        }
    }
}
