namespace FarmManagement.API.DTOs
{
    public class LitterSaleResponseDto
    {
        public int Id { get; set; }
        public bool CanEdit { get; set; }

        public string TraderName { get; set; } = string.Empty;

        public string CycleName { get; set; } = string.Empty;

        public DateTime Date { get; set; }

        public decimal Quantity { get; set; }

        public decimal UnitPrice { get; set; }

        public decimal TotalPrice { get; set; }

        public decimal PaidAmount { get; set; }

        public decimal RemainingAmount { get; set; }

        public decimal TraderBalance { get; set; }

        public string? Notes { get; set; }
    }
}
