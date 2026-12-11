using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FarmManagement.API.Migrations
{
    /// <inheritdoc />
    public partial class LinkLitterSalesToCashBox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "LitterSaleId",
                table: "CashBoxTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashBoxTransactions_LitterSaleId",
                table: "CashBoxTransactions",
                column: "LitterSaleId",
                unique: true,
                filter: "[LitterSaleId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_CashBoxTransactions_LitterSales_LitterSaleId",
                table: "CashBoxTransactions",
                column: "LitterSaleId",
                principalTable: "LitterSales",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CashBoxTransactions_LitterSales_LitterSaleId",
                table: "CashBoxTransactions");

            migrationBuilder.DropIndex(
                name: "IX_CashBoxTransactions_LitterSaleId",
                table: "CashBoxTransactions");

            migrationBuilder.DropColumn(
                name: "LitterSaleId",
                table: "CashBoxTransactions");
        }
    }
}
