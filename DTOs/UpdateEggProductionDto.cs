namespace FarmManagement.API.DTOs
{
    public record UpdateEggProductionDto(
        List<CreateEggProductionDetailDto> Details, string? Notes, int? CycleId, DateTime? Date);
}
