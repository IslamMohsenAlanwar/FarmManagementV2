using Microsoft.AspNetCore.Mvc;
using FarmManagement.API.Helpers;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.Models;
using FarmManagement.API.DTOs;
using BCrypt.Net;
using FarmManagement.API.Services;

namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class FeedConsumptionSettingsController : ControllerBase
    {

        private readonly FarmDbContext _context;
        private readonly IFeedConsumptionReportExportService _exportService;

        public FeedConsumptionSettingsController(
            FarmDbContext context,
            IFeedConsumptionReportExportService exportService)
        {
            _context = context;
            _exportService = exportService;
        }

        [HttpPost]
        public async Task<IActionResult> CreateBatch(FeedConsumptionBatchDto dto)
        {
            if (dto.Weeks == null || !dto.Weeks.Any())
                return BadRequest("No weeks provided.");

            var settings = dto.Weeks.Select(week => new FeedConsumptionSetting
            {
                BreedId = dto.BreedId,
                WeekStart = week.WeekStart,
                WeekEnd = week.WeekEnd,
                TargetPerBirdGram = week.TargetPerBirdGram
            }).ToList();

            _context.FeedConsumptionSettings.AddRange(settings);
            await _context.SaveChangesAsync();

            return Ok(settings);
        }


        [HttpGet("by-breed/{breedId}")]
        public async Task<IActionResult> GetByBreed(
     int breedId,
     [FromQuery] int SkipCount = 0,
     [FromQuery] int MaxResultCount = 7)
        {
            var query = _context.FeedConsumptionSettings
                .Where(x => x.BreedId == breedId);

            var totalCount = await query.CountAsync();

            var data = await query
                .OrderByDescending(x => x.Id)
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            return Ok(new
            {
                totalCount,
                SkipCount,
                MaxResultCount,
                data
            });
        }


       [HttpGet("feed-report")]
public async Task<ActionResult> GetFeedReport(
    [FromQuery] int cycleId,
    [FromQuery] int SkipCount = 0,
    [FromQuery] int MaxResultCount = 7)
{
    var cycle = await _context.Cycles
        .Include(c => c.DailyRecords)
        .ThenInclude(d => d.FeedConsumptions)
        .FirstOrDefaultAsync(c => c.Id == cycleId);

    if (cycle == null)
        return BadRequest("Cycle not found.");

    var report = new List<FeedReportDto>();

    // =========================
    // CUMULATIVE
    // =========================
    decimal cumulativeTargetPerBirdGram = 0;
    decimal cumulativeActualPerBirdGram = 0;

    decimal cumulativeTargetHouseKg = 0;
    decimal cumulativeActualHouseKg = 0;

    var settings = await _context.FeedConsumptionSettings
        .Where(x => x.BreedId == cycle.BreedId)
        .ToListAsync();

    foreach (var record in cycle.DailyRecords.OrderBy(d => d.ChickAge))
    {
        var weekNumber = (record.ChickAge / 7) + 1;

        var targetPerBirdGram = settings
            .FirstOrDefault(x =>
                x.WeekStart <= weekNumber &&
                x.WeekEnd >= weekNumber)
            ?.TargetPerBirdGram ?? 0;

        // =========================
        // ACTUAL FEED (KG)
        // =========================
        var actualFeedKg = record.FeedConsumptions
            .Sum(x => x.Quantity);

        // =========================
        // PER BIRD (GRAM)
        // KG × 1000 = Gram
        // =========================
        var actualPerBirdGram = record.RemainingChicks <= 0
            ? 0
            : (actualFeedKg * 1000m) / record.RemainingChicks;

        cumulativeTargetPerBirdGram += targetPerBirdGram;
        cumulativeActualPerBirdGram += actualPerBirdGram;

        var achievementPerBird = targetPerBirdGram <= 0
            ? 0
            : (actualPerBirdGram / targetPerBirdGram) * 100m;

        var cumulativeAchievementPerBird =
            cumulativeTargetPerBirdGram <= 0
                ? 0
                : (cumulativeActualPerBirdGram /
                   cumulativeTargetPerBirdGram) * 100m;

        // =========================
        // HOUSE (KG)
        // Gram × Birds ÷ 1000 = KG
        // =========================
        var targetHouseKg =
            (targetPerBirdGram * record.RemainingChicks) / 1000m;

        var actualHouseKg = actualFeedKg;

        cumulativeTargetHouseKg += targetHouseKg;
        cumulativeActualHouseKg += actualHouseKg;

        var achievementHouse = targetHouseKg <= 0
            ? 0
            : (actualHouseKg / targetHouseKg) * 100m;

        var cumulativeAchievementHouse =
            cumulativeTargetHouseKg <= 0
                ? 0
                : (cumulativeActualHouseKg /
                   cumulativeTargetHouseKg) * 100m;

        report.Add(new FeedReportDto
        {
            ChickAge = record.ChickAge,

            TargetFeedPerBirdGram =
                Math.Round(targetPerBirdGram, 3),

            ActualFeedPerBirdGram =
                Math.Round(actualPerBirdGram, 3),

            AchievementPerBirdPercent =
                Math.Round(achievementPerBird, 2),

            CumulativeTargetFeedPerBirdKg =
                Math.Round(cumulativeTargetPerBirdGram / 1000m, 3),

            CumulativeActualFeedPerBirdKg =
                Math.Round(cumulativeActualPerBirdGram / 1000m, 3),

            CumulativeAchievementPerBirdPercent =
                Math.Round(cumulativeAchievementPerBird, 2),

           TargetFeedPerHouseTon = Math.Round(targetHouseKg / 1000m, 3),

           ActualFeedPerHouseTon = Math.Round(actualHouseKg / 1000m, 3),

            AchievementHousePercent =
                Math.Round(achievementHouse, 2),

            CumulativeTargetFeedHouseTon = Math.Round(cumulativeTargetHouseKg / 1000m, 3),

            CumulativeActualFeedHouseTon = Math.Round(cumulativeActualHouseKg / 1000m, 3),

            CumulativeAchievementHousePercent =
                Math.Round(cumulativeAchievementHouse, 2)
        });
    }

    var paginatedItems = report
        .OrderByDescending(x => x.ChickAge)
        .Skip(SkipCount)
        .Take(MaxResultCount)
        .ToList();

    return Ok(new
    {
        TotalCount = report.Count,
        Items = paginatedItems
    });
}

        [HttpGet("export-excel/{cycleId}")]
        public async Task<IActionResult> ExportExcel(int cycleId)
        {
            var file = await _exportService.ExportReportExcelAsync(cycleId);

            return File(
                file,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"egg-report-{cycleId}.xlsx"
            );
        }


    }
}



