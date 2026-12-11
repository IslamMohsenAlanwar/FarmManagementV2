using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmManagement.API.Migrations
{
    /// <inheritdoc />
    public partial class LinkEggSalesToCashBox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EggSaleId",
                table: "CashBoxTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashBoxTransactions_EggSaleId",
                table: "CashBoxTransactions",
                column: "EggSaleId",
                unique: true,
                filter: "[EggSaleId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CashBoxTransactions_EggSales_EggSaleId",
                table: "CashBoxTransactions",
                column: "EggSaleId",
                principalTable: "EggSales",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CashBoxTransactions_EggSales_EggSaleId",
                table: "CashBoxTransactions");

            migrationBuilder.DropIndex(
                name: "IX_CashBoxTransactions_EggSaleId",
                table: "CashBoxTransactions");

            migrationBuilder.DropColumn(
                name: "EggSaleId",
                table: "CashBoxTransactions");
        }
    }
}
