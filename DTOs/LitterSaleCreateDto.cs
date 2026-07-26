namespace FarmManagement.API.DTOs
{
    public class LitterSaleCreateDto
    {
        public int CycleId { get; set; }

        public int TraderId { get; set; }

        public decimal Quantity { get; set; }

        public decimal UnitPrice { get; set; }

        public decimal PaidAmount { get; set; }

        public DateTime Date { get; set; }

        public string? Notes { get; set; }
    }
}