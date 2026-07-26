using FarmManagement.API.Enums;

namespace FarmManagement.API.DTOs
{
    public class CreateWarehouseStockMovementDto
    {
        public int WarehouseId { get; set; }

        public int ItemId { get; set; }

        public decimal Quantity { get; set; }

        public DateTime? Date { get; set; }

        public int? TraderId { get; set; }

        public string? Destination { get; set; }

        public string? Reason { get; set; }

        public string? Notes { get; set; }
    }

}