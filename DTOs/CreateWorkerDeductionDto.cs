using System.ComponentModel.DataAnnotations;
using FarmManagement.API.Models;

namespace FarmManagement.API.DTOs
{
    public record CreateWorkerDeductionDto(
        WorkerDeductionType Type,
        DateOnly Date,
        [Range(1, 12)] int Month,
        [Range(1, 9999)] int Year,
        decimal Amount,
        [MaxLength(500)] string? Notes);
}
