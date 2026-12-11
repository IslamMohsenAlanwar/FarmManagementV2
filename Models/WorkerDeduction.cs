namespace FarmManagement.API.Models
{
    public enum WorkerDeductionType
    {
        Absence = 1,
        Penalty = 2,
        Deduction = 3
    }

    public class WorkerDeduction
    {
        public int Id { get; set; }
        public int WorkerId { get; set; }
        public Worker Worker { get; set; } = null!;
        public WorkerDeductionType Type { get; set; }
        public DateOnly Date { get; set; }
        public int Month { get; set; }
        public int Year { get; set; }
        public decimal Amount { get; set; }
        public string? Notes { get; set; }
        public int? SalaryId { get; set; }
        public Salary? Salary { get; set; }
    }
}
