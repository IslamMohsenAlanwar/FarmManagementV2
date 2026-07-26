namespace FarmManagement.API.Models
{
    public class LitterSale
    {
        public int Id { get; set; }

        public int CycleId { get; set; }
        public Cycle Cycle { get; set; } = null!;

        public int TraderId { get; set; }
        public Trader Trader { get; set; } = null!;

        public DateTime Date { get; set; }

        // الكمية بالكيلو
        public decimal Quantity { get; set; }

        // سعر الكيلو
        public decimal UnitPrice { get; set; }

        public decimal TotalPrice { get; set; }

        public decimal PaidAmount { get; set; }

        public decimal RemainingAmount { get; set; }

        public string? Notes { get; set; }
    }
}