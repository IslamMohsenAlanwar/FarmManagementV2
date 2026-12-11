using FarmManagement.API.Models;

namespace FarmManagement.API.DTOs
{
    public record CreateEggOpeningBalanceDto(List<EggOpeningBalanceLineDto> Details);

    public record EggOpeningBalanceLineDto(EggQualityType EggQuality, decimal CartonsCount);
}
