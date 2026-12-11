using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.Models;
using FarmManagement.API.DTOs;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using FarmManagement.API.Helpers;

namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EggProductionController : ControllerBase
    {
        private readonly FarmDbContext _context;
        private const string OpeningBalanceTransactionType = "EggOpeningBalance";
        private const string ProductionTransactionType = "EggProduction";
        private const int EggsPerCarton = 30;
        public EggProductionController(FarmDbContext context) => _context = context;

        [HttpPost("farm/{farmId}/warehouse-eggs/opening-balance")]
        public async Task<IActionResult> AddOpeningBalance(int farmId, CreateEggOpeningBalanceDto dto)
        {
            if (dto.Details is not { Count: > 0 } ||
                dto.Details.Any(detail => detail is null ||
                    !Enum.IsDefined(detail.EggQuality) ||
                    detail.CartonsCount <= 0 ||
                    detail.CartonsCount >= 1_000_000_000_000m ||
                    decimal.Round(detail.CartonsCount, 6) != detail.CartonsCount) ||
                dto.Details.Select(detail => detail.EggQuality).Distinct().Count() != dto.Details.Count)
            {
                return BadRequest(new { message = "أدخل كمية كراتين صحيحة وموجبة لكل جودة تختارها." });
            }

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            var warehouse = await _context.Warehouses.FirstOrDefaultAsync(w => w.FarmId == farmId);
            if (warehouse == null)
                return BadRequest(new { message = "أضف مخزن للمزرعة قبل تسجيل الرصيد الافتتاحي." });

            if (await _context.WarehouseTransactions.AnyAsync(t =>
                t.WarehouseId == warehouse.Id && t.TransactionType == OpeningBalanceTransactionType))
            {
                return Conflict(new { message = "الرصيد الافتتاحي للبيض متسجل بالفعل للمزرعة دي." });
            }

            var eggItem = await _context.Items
                .FirstOrDefaultAsync(i => i.ItemType == ItemType.Egg);
            if (eggItem == null)
                return BadRequest(new { message = "صنف البيض غير معرّف في النظام." });

            var warehouseItems = await _context.WarehouseItems
                .Where(item => item.WarehouseId == warehouse.Id && item.ItemId == eggItem.Id)
                .ToListAsync();
            var date = DateTime.UtcNow;

            foreach (var detail in dto.Details)
            {
                var item = warehouseItems.FirstOrDefault(item => item.EggQuality == detail.EggQuality);
                if (item == null)
                {
                    item = new WarehouseItem
                    {
                        WarehouseId = warehouse.Id,
                        ItemId = eggItem.Id,
                        EggQuality = detail.EggQuality,
                        Type = "Egg"
                    };
                    _context.WarehouseItems.Add(item);
                }

                item.Quantity += detail.CartonsCount;
                _context.WarehouseTransactions.Add(new WarehouseTransaction
                {
                    WarehouseId = warehouse.Id,
                    ItemId = eggItem.Id,
                    EggQuality = detail.EggQuality,
                    Quantity = detail.CartonsCount,
                    Date = date,
                    TransactionType = OpeningBalanceTransactionType
                });
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        // ================= POST =================
        [HttpPost]
        public async Task<ActionResult<EggProductionRecordDto>> Create(CreateEggProductionDto dto)
        {
            var cycle = await _context.Cycles
                .Include(c => c.DailyRecords)
                .FirstOrDefaultAsync(c => c.Id == dto.CycleId);

            if (cycle == null)
                return BadRequest("Cycle not found.");

            // ================= VALIDATION (IMPORTANT) =================

            if (!cycle.DailyRecords.Any())
                return BadRequest("لا يوجد تسجيل يومي للدورة ، يجب إضافة تسجيل يومي أولاً.");

            var hasDailyRecordForDate = cycle.DailyRecords
                .Any(d => d.Date.Date == dto.Date.Date);

            if (!hasDailyRecordForDate)
                return BadRequest("يجب إنشاء تسجيل يومي أولاً لنفس تاريخ الإنتاج قبل تسجيل الإنتاج.");

            // ==========================================================

            var dailyRecord = cycle.DailyRecords
                .First(d => d.Date.Date == dto.Date.Date);

            var liveBirds = dailyRecord.RemainingChicks;

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            try
            {
                var record = new EggProductionRecord
                {
                    FarmId = dto.FarmId,
                    BarnId = dto.BarnId,
                    CycleId = dto.CycleId,
                    Date = dto.Date,
                    LiveBirdsCount = liveBirds,
                    Notes = dto.Notes
                };

                decimal totalEggs = 0;

                foreach (var d in dto.Details)
                {
                    var eggs = d.CartonsCount * EggsPerCarton;
                    totalEggs += eggs;

                    record.Details.Add(new EggProductionDetail
                    {
                        EggQuality = d.EggQuality,
                        CartonsCount = d.CartonsCount,
                        TotalEggs = eggs
                    });
                }

                record.TotalEggs = totalEggs;
                record.ProductionRate = liveBirds == 0
                    ? 0
                    : (decimal)totalEggs / liveBirds * 100;

                _context.EggProductionRecords.Add(record);
                await _context.SaveChangesAsync();

                // ===== تحديث المخزن =====
                var eggItem = await _context.Items
                    .FirstOrDefaultAsync(i => i.ItemType == ItemType.Egg);

                var eggWarehouse = await _context.Warehouses
                    .FirstOrDefaultAsync(w => w.FarmId == dto.FarmId);

                if (eggItem == null || eggWarehouse == null)
                    return BadRequest("Egg item or warehouse not configured.");

                foreach (var d in dto.Details)
                {
                    var warehouseItem = await _context.WarehouseItems
                        .FirstOrDefaultAsync(w =>
                            w.WarehouseId == eggWarehouse.Id &&
                            w.ItemId == eggItem.Id &&
                            w.EggQuality == d.EggQuality);

                    if (warehouseItem == null)
                    {
                        warehouseItem = new WarehouseItem
                        {
                            WarehouseId = eggWarehouse.Id,
                            ItemId = eggItem.Id,
                            EggQuality = d.EggQuality,
                            Quantity = 0,
                            Type = "Egg"
                        };

                        _context.WarehouseItems.Add(warehouseItem);
                    }

                    warehouseItem.Quantity += d.CartonsCount;

                    _context.WarehouseTransactions.Add(new WarehouseTransaction
                    {
                        WarehouseId = eggWarehouse.Id,
                        ItemId = eggItem.Id,
                        Quantity = d.CartonsCount,
                        Date = dto.Date,
                        TransactionType = ProductionTransactionType,
                        EggQuality = d.EggQuality,
                        EggProductionRecordId = record.Id
                    });
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new EggProductionRecordDto
                {
                    Id = record.Id,
                    Date = record.Date,
                    TotalEggs = record.TotalEggs,
                    LiveBirdsCount = record.LiveBirdsCount,
                    ProductionRate = record.ProductionRate,
                    Notes = record.Notes,
                    Details = record.Details.Select(d => new EggProductionDetailDto
                    {
                        EggQuality = d.EggQuality.ToArabic(),
                        CartonsCount = d.CartonsCount,
                        TotalEggs = d.TotalEggs
                    }).ToList()
                });
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetForEdit(int id)
        {
            var record = await _context.EggProductionRecords.Where(r => r.Id == id)
                .Select(r => new
                {
                    r.Id, r.FarmId, r.CycleId, r.BarnId, r.Date, r.Notes,
                    CycleName = r.Cycle.Name,
                    BarnName = r.Barn.Name,
                    Details = r.Details.Select(d => new { d.EggQuality, d.CartonsCount }).ToList(),
                    CanEdit = !_context.EggProductionRecords.Any(other => other.CycleId == r.CycleId &&
                        (other.Date > r.Date || (other.Date == r.Date && other.Id > r.Id)))
                }).FirstOrDefaultAsync();

            if (record == null)
                return NotFound(new { message = "سجل إنتاج البيض غير موجود." });
            return Ok(record);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, UpdateEggProductionDto dto)
        {
            if (dto.Details is not { Count: > 0 } ||
                dto.Details.Any(d => d is null || !Enum.IsDefined(d.EggQuality) ||
                    d.CartonsCount <= 0 || d.CartonsCount >= 1_000_000_000m ||
                    decimal.Round(d.CartonsCount, 6) != d.CartonsCount) ||
                dto.Details.Select(d => d.EggQuality).Distinct().Count() != dto.Details.Count)
                return BadRequest(new { message = "أدخل كمية موجبة صحيحة لكل جودة، من غير تكرار الجودة." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            var record = await _context.EggProductionRecords.Include(r => r.Details)
                .FirstOrDefaultAsync(r => r.Id == id);
            if (record == null)
                return NotFound(new { message = "سجل إنتاج البيض غير موجود." });
            if (await _context.EggProductionRecords.AnyAsync(r => r.CycleId == record.CycleId &&
                (r.Date > record.Date || (r.Date == record.Date && r.Id > record.Id))))
                return Conflict(new { message = "يمكن تعديل آخر سجل إنتاج في الدورة فقط." });

            var targetCycleId = dto.CycleId ?? record.CycleId;
            var targetDate = dto.Date ?? record.Date;
            if (targetDate == default)
                return BadRequest(new { message = "اختار تاريخ إنتاج صحيح." });

            if (targetCycleId != record.CycleId || targetDate.Date != record.Date.Date)
            {
                var cycle = await _context.Cycles.FirstOrDefaultAsync(c =>
                    c.Id == targetCycleId && c.FarmId == record.FarmId);
                if (cycle == null)
                    return BadRequest(new { message = "اختار دورة من نفس المزرعة." });

                var liveBirds = await _context.DailyRecords
                    .Where(d => d.CycleId == targetCycleId && d.Date.Date == targetDate.Date)
                    .OrderByDescending(d => d.Id)
                    .Select(d => (int?)d.RemainingChicks)
                    .FirstOrDefaultAsync();
                if (!liveBirds.HasValue)
                    return BadRequest(new { message = "لازم يكون فيه تسجيل يومي للدورة المختارة في نفس تاريخ الإنتاج." });

                record.CycleId = cycle.Id;
                record.BarnId = cycle.BarnId;
                record.Date = targetDate.Date;
                record.LiveBirdsCount = liveBirds.Value;
            }

            var warehouse = await _context.Warehouses.FirstOrDefaultAsync(w => w.FarmId == record.FarmId);
            var eggItem = await _context.Items.FirstOrDefaultAsync(i => i.ItemType == ItemType.Egg);
            if (warehouse == null || eggItem == null)
                return BadRequest(new { message = "مخزن المزرعة أو صنف البيض غير معرّف." });

            var oldQuantities = record.Details.GroupBy(d => d.EggQuality)
                .ToDictionary(group => group.Key, group => group.Sum(d => d.CartonsCount));
            var quantities = dto.Details.ToDictionary(d => d.EggQuality, d => d.CartonsCount);
            var stock = await _context.WarehouseItems
                .Where(w => w.WarehouseId == warehouse.Id && w.ItemId == eggItem.Id).ToListAsync();

            foreach (var quality in oldQuantities.Keys.Union(quantities.Keys))
            {
                var previousQuantity = oldQuantities.GetValueOrDefault(quality);
                var difference = quantities.GetValueOrDefault(quality) - previousQuantity;
                var row = stock.FirstOrDefault(w => w.EggQuality == quality);
                if (row == null)
                {
                    if (previousQuantity > 0)
                        return Conflict(new { message = $"رصيد جودة «{quality.ToArabic()}» المرتبط بالسجل مفقود من المخزن." });

                    row = new WarehouseItem
                    {
                        WarehouseId = warehouse.Id, ItemId = eggItem.Id, EggQuality = quality, Type = "Egg"
                    };
                    _context.WarehouseItems.Add(row);
                }

                if (row.Quantity + difference < row.Withdrawn)
                    return BadRequest(new { message = $"التعديل هيخلّي رصيد جودة «{quality.ToArabic()}» أقل من الكمية المسحوبة." });
                row.Quantity += difference;
            }

            var movements = await _context.WarehouseTransactions
                .Where(t => t.EggProductionRecordId == id && t.TransactionType == ProductionTransactionType)
                .ToListAsync();
            _context.WarehouseTransactions.RemoveRange(movements);
            _context.RemoveRange(record.Details.ToArray());
            record.Details.Clear();
            foreach (var detail in dto.Details)
            {
                record.Details.Add(new EggProductionDetail
                {
                    EggQuality = detail.EggQuality,
                    CartonsCount = detail.CartonsCount,
                    TotalEggs = detail.CartonsCount * EggsPerCarton
                });
                _context.WarehouseTransactions.Add(new WarehouseTransaction
                {
                    WarehouseId = warehouse.Id, ItemId = eggItem.Id, EggQuality = detail.EggQuality,
                    Quantity = detail.CartonsCount, Date = record.Date,
                    TransactionType = ProductionTransactionType, EggProductionRecordId = record.Id
                });
            }

            record.Notes = dto.Notes;
            record.TotalEggs = record.Details.Sum(d => d.TotalEggs);
            record.ProductionRate = record.LiveBirdsCount == 0 ? 0 : record.TotalEggs / record.LiveBirdsCount * 100;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        // ================= GET: By Farm =================
        [HttpGet("farm/{farmId}/eggs")]
        public async Task<ActionResult> GetEggProductionByFarm(
            int farmId,
            int SkipCount = 0,
            int MaxResultCount = 7,
             int? CycleId = null)

        {
            var arabicCulture = new CultureInfo("ar-EG");

            var query = _context.EggProductionRecords
                .Include(r => r.Barn)
                .Include(r => r.Cycle)
                .Include(r => r.Details)
                .Where(r => r.FarmId == farmId);

            if (CycleId.HasValue)
            {
                query = query.Where(r => r.CycleId == CycleId.Value);
            }
            query = query.OrderByDescending(r => r.Date).ThenByDescending(r => r.Id);


            var totalCount = await query.CountAsync();

            var records = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            // ================= ChickAge Lookup =================

            var cycleIds = records.Select(r => r.CycleId).Distinct().ToList();
            var recordIds = records.Select(r => r.Id).ToList();
            var editableIds = (await _context.EggProductionRecords
                .Where(r => recordIds.Contains(r.Id) &&
                    !_context.EggProductionRecords.Any(other => other.CycleId == r.CycleId &&
                        (other.Date > r.Date || (other.Date == r.Date && other.Id > r.Id))))
                .Select(r => r.Id).ToListAsync()).ToHashSet();
            var dates = records.Select(r => r.Date.Date).Distinct().ToList();

            var dailyRecords = await _context.DailyRecords
                .Where(d => cycleIds.Contains(d.CycleId) && dates.Contains(d.Date.Date))
                .ToListAsync();

            var chickAgeLookup = dailyRecords
                .ToDictionary(
                    d => new { d.CycleId, Date = d.Date.Date },
                    d => d.ChickAge
                );

            // ================= Mapping =================

            var result = records.SelectMany(r => r.Details.Select((d, index) => new EggProductionByBarnDto
            {
                RecordId = r.Id,
                CanEdit = index == 0 && editableIds.Contains(r.Id),
                BarnName = r.Barn.Name,
                CycleName = r.Cycle.Name,
                CycleId = r.CycleId,
                EggQuality = d.EggQuality.ToArabic(),
                CartonsCount = d.CartonsCount,
                TotalEggs = d.TotalEggs,
                Day = arabicCulture.DateTimeFormat.GetDayName(r.Date.DayOfWeek),
                Date = r.Date,

                //  Chick Age
                ChickAge = chickAgeLookup.TryGetValue(
                    new { r.CycleId, Date = r.Date.Date },
                    out var age
                ) ? age : 0
            })).ToList();

            return Ok(new
            {
                TotalCount = totalCount,
                EggRecords = result
            });
        }


        [HttpGet("farm/{farmId}/warehouse-eggs")]
        public async Task<ActionResult> GetEggWarehouseItems(
      int farmId,
      int SkipCount = 0,
      int MaxResultCount = 7)
        {
            var query = _context.WarehouseItems
                .Include(wi => wi.Item)
                .Include(wi => wi.Warehouse)
                .Where(wi => wi.Warehouse.FarmId == farmId
                          && wi.Item.ItemType == ItemType.Egg)
                .OrderByDescending(wi => wi.Id);

            var totalCount = await query.CountAsync();

            var hasOpeningBalance = await _context.WarehouseTransactions.AnyAsync(t =>
                t.Warehouse.FarmId == farmId && t.TransactionType == OpeningBalanceTransactionType);

            var items = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .Select(wi => new WarehouseItemDto
                {
                    Id = wi.Id,
                    WarehouseId = wi.WarehouseId,
                    WarehouseName = wi.Warehouse.Name,
                    ItemId = wi.ItemId,
                    ItemName = wi.Item.Name,

                    Quantity = wi.Quantity,
                    Withdrawn = wi.Withdrawn,

                    RemainingQuantity = wi.Quantity - wi.Withdrawn,

                    EggQuality = wi.EggQuality.HasValue
                        ? wi.EggQuality.Value.ToArabic()
                        : null
                })
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                WarehouseEggs = items,
                HasOpeningBalance = hasOpeningBalance
            });
        }

        [HttpGet("farm/{farmId}/eggs/summary-by-cycle")]
        public async Task<ActionResult> GetEggSummaryByCycle(
            int farmId,
            int SkipCount = 0,
            int MaxResultCount = 7)
        {
            var baseQuery = _context.EggProductionRecords
                .Include(r => r.Cycle)
                .Include(r => r.Details)
                .Where(r => r.FarmId == farmId)
                .SelectMany(r => r.Details, (r, d) => new
                {
                    r.CycleId,
                    CycleName = r.Cycle.Name,
                    d.CartonsCount,
                    d.EggQuality
                })
                .GroupBy(x => new { x.CycleId, x.CycleName })
                .Select(g => new CycleEggSummaryDto
                {
                    CycleId = g.Key.CycleId,
                    CycleName = g.Key.CycleName,

                    TotalCartons = g.Sum(x => x.CartonsCount),

                    NormalEggs = g.Where(x => x.EggQuality == EggQualityType.Normal)
                                  .Sum(x => x.CartonsCount),

                    BrokenEggs = g.Where(x => x.EggQuality == EggQualityType.Broken)
                                  .Sum(x => x.CartonsCount),

                    DoubleEggs = g.Where(x => x.EggQuality == EggQualityType.Double)
                                  .Sum(x => x.CartonsCount),

                    FarzaEggs = g.Where(x => x.EggQuality == EggQualityType.Farza)
                                 .Sum(x => x.CartonsCount)
                });

            // 🔥 إجمالي عدد الدورات
            var totalCount = await baseQuery.CountAsync();

            // 🔥 Pagination على الدورات
            var result = await baseQuery
                .OrderByDescending(x => x.CycleId)
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                Data = result
            });
        }
    }
}
