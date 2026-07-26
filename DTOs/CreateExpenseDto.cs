using FarmManagement.API.Enums;

namespace FarmManagement.API.DTOs
{
    public class CreateExpenseDto
    {
        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public DateTime? Date { get; set; }

        public CashBoxCategory Category { get; set; }
    }

    public class CreateIncomeDto
    {
        public decimal Amount { get; set; }

        public string? Notes { get; set; }

        public DateTime? Date { get; set; }

    }
}