using FarmManagement.API.Enums;

namespace FarmManagement.API.Models
{
    public class WarehouseStockMovement
    {
        public int Id { get; set; }

        public int WarehouseId { get; set; }
        public Warehouse Warehouse { get; set; } = null!;

        public int ItemId { get; set; }
        public Item Item { get; set; } = null!;

        public WarehouseMovementType MovementType { get; set; }

        // تستخدم فقط مع SupplierReturn
        public SupplierReturnSettlementType? SettlementType { get; set; }

        public decimal Quantity { get; set; }

        public decimal PricePerKg { get; set; }

        public decimal TotalPrice { get; set; }

        public DateTime Date { get; set; }

        public int? TraderId { get; set; }
        public Trader? Trader { get; set; }

        public string? Destination { get; set; }

        public string? Reason { get; set; }

        public string? Notes { get; set; }
    }
}