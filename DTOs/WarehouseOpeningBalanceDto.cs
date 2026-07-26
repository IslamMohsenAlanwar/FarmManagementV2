namespace FarmManagement.API.DTOs
{
    public class WarehouseOpeningBalanceDto
    {
        public int WarehouseId { get; set; }

        public DateTime? Date { get; set; }

        public List<WarehouseOpeningBalanceItemDto> Items { get; set; } = new();
    }

    public class WarehouseOpeningBalanceItemDto
    {
        public int ItemId { get; set; }

        public decimal Quantity { get; set; }

        public decimal PricePerKg { get; set; }
    }
}