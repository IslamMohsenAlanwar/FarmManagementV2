using FarmManagement.API.Enums;

namespace FarmManagement.API.DTOs
{
    public class CreateSupplierReturnDto
    {
        public int WarehouseId { get; set; }

        public int TraderId { get; set; }

        public int ItemId { get; set; }

        public decimal Quantity { get; set; }

        public decimal PricePerKg { get; set; }

        public SupplierReturnSettlementType SettlementType { get; set; }

        public DateTime? Date { get; set; }

        public string? Reason { get; set; }

        public string? Notes { get; set; }
    }
}