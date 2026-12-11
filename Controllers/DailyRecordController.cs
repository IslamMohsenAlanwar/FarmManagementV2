using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.Models;
using FarmManagement.API.DTOs;
using FarmManagement.API.Services;

namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class DailyRecordsController : ControllerBase
    {
        private readonly FarmDbContext _context;

        private readonly IDailyRecordExportService _exportService;

        public DailyRecordsController(
            FarmDbContext context,
            IDailyRecordExportService exportService)
        {
            _context = context;
            _exportService = exportService;
        }
        // ================= GET =================
        [HttpGet]
        public async Task<ActionResult> GetDailyRecords(
            [FromQuery] int? cycleId,
            [FromQuery] int SkipCount = 0,
            [FromQuery] int MaxResultCount = 7)
        {
            var query = _context.DailyRecords
                        .Include(d => d.Cycle)
                            .ThenInclude(c => c.Breed)
                        .Include(d => d.FeedConsumptions).ThenInclude(f => f.Item)
                        .Include(d => d.MedicineConsumptions).ThenInclude(m => m.Item)
                        .AsQueryable();

            if (cycleId.HasValue)
                query = query.Where(d => d.CycleId == cycleId.Value);

            var totalCount = await query.CountAsync();

            var recordsList = await query
                .OrderByDescending(d => d.Id)
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            // جلب كل إعدادات النفوق مرة واحدة
            var breedIds = recordsList.Select(r => r.Cycle.BreedId).Distinct().ToList();
            var targetSettings = await _context.TargetMortalitySettings
                .Where(t => breedIds.Contains(t.BreedId))
                .ToListAsync();

            var recordsDto = recordsList.Select(d =>
            {
                var egyptDate = TimeZoneHelper.ToEgyptTime(d.Date);

                var week = (d.ChickAge / 7) + 1;

                var targetMortality = targetSettings
                    .Where(t => t.BreedId == d.Cycle.BreedId &&
                                t.WeekStart <= week &&
                                t.WeekEnd >= week)
                    .Select(t => t.ExpectedMortalityRate)
                    .FirstOrDefault();

                return new DailyRecordDto
                {
                    Id = d.Id,
                    CycleId = d.CycleId,
                    Date = egyptDate,
                    DayName = TimeZoneHelper.GetArabicDayName(egyptDate),
                    DayNumber = d.DayNumber,
                    ChickAge = d.ChickAge,
                    DeadCount = d.DeadCount,
                    DeadCumulative = d.DeadCumulative,
                    RemainingChicks = d.RemainingChicks,
                    MortalityRate = d.Cycle.ChickCount == 0
                        ? 0
                        : Math.Round((decimal)d.DeadCumulative / d.Cycle.ChickCount * 100, 2),
                    TargetMortalityRate = targetMortality,
                    FeedConsumptions = d.FeedConsumptions.Select(f => new FeedConsumptionDto
                    {
                        ItemId = f.ItemId,
                        ItemName = f.Item?.Name ?? "غير محدد",
                        Quantity = Math.Round(f.Quantity, 3),
                        Cost = Math.Round(f.Cost, 2)
                    }).ToList(),
                    MedicineConsumptions = d.MedicineConsumptions.Select(m => new MedicineConsumptionDto
                    {
                        ItemId = m.ItemId,
                        ItemName = m.Item?.Name ?? "غير محدد",
                        Quantity = m.Quantity,
                        Cost = m.Cost
                    }).ToList()
                };
            }).ToList();

            return Ok(new
            {
                TotalCount = totalCount,
                DailyRecords = recordsDto
            });
        }

        // ================= POST =================
        [HttpPost]
        public async Task<ActionResult<DailyRecordDto>> CreateDailyRecord(DailyRecordCreateDto dto)
        {
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var cycle = await _context.Cycles
                .Include(c => c.DailyRecords)
                    .ThenInclude(d => d.FeedConsumptions)
                .Include(c => c.DailyRecords)
                    .ThenInclude(d => d.MedicineConsumptions)
                .FirstOrDefaultAsync(c => c.Id == dto.CycleId);

            if (cycle == null)
                return BadRequest("Cycle not found.");

            // آخر سجل (الأهم: حسب التاريخ مش DayNumber)
            var lastRecord = cycle.DailyRecords
                .OrderByDescending(d => d.Date)
                .FirstOrDefault();

            // بداية الدورة
            var baseDate = TimeZoneHelper.ToEgyptTime(cycle.StartDate).Date;

            DateTime recordDate;
            int dayNumber;
            int chickAge;

            if (lastRecord != null)
            {
                var lastDate = TimeZoneHelper.ToEgyptTime(lastRecord.Date).Date;
                recordDate = lastDate.AddDays(1);

                dayNumber = lastRecord.DayNumber + 1;
                chickAge = lastRecord.ChickAge + 1;
            }
            else
            {
                recordDate = baseDate;
                dayNumber = 1;

                //  يبدأ من عمر الدورة الأساسي
                chickAge = cycle.ChickAge;
            }

            int previousDeadCumulative = lastRecord?.DeadCumulative ?? 0;

            int remainingChicks = Math.Max(
                0,
                cycle.ChickCount - (previousDeadCumulative + dto.DeadCount)
            );

            var record = new DailyRecord
            {
                CycleId = dto.CycleId,
                Date = DateTime.SpecifyKind(recordDate, DateTimeKind.Utc),
                DayNumber = dayNumber,
                ChickAge = chickAge,

                DeadCount = dto.DeadCount,
                DeadCumulative = previousDeadCumulative + dto.DeadCount,
                RemainingChicks = remainingChicks,

                FeedConsumptions = new List<DailyFeedConsumption>(),
                MedicineConsumptions = new List<DailyMedicineConsumption>()
            };

            // الأسبوع
            var week = (chickAge / 7) + 1;

            var targetPerBirdGram = await _context.FeedConsumptionSettings
                .Where(t => t.BreedId == cycle.BreedId &&
                            t.WeekStart <= week &&
                            t.WeekEnd >= week)
                .Select(t => t.TargetPerBirdGram)
                .FirstOrDefaultAsync();

            if (targetPerBirdGram == 0)
                return BadRequest("لا يوجد مستهدف للعلف لهذا اليوم للسلالة المحددة.");

            decimal totalFeedKg = 0;

            foreach (var feedDto in dto.FeedConsumptions)
            {
                if (feedDto.Quantity <= 0)
                {
                    return BadRequest("يجب أن تكون كمية العلف أكبر من صفر.");
                }

                var warehouseItem = await _context.WarehouseItems
                    .Include(w => w.Item)
                    .FirstOrDefaultAsync(w =>
                        w.ItemId == feedDto.ItemId &&
                        w.WarehouseId == dto.WarehouseId);

                if (warehouseItem == null)
                {
                    return BadRequest(
                        $"الصنف رقم {feedDto.ItemId} غير موجود في المخزن المحدد."
                    );
                }

                if (warehouseItem.Item.ItemType != ItemType.FeedMix &&
                    warehouseItem.Item.ItemType != ItemType.ReadyFeed)
                {
                    return BadRequest(
                        $"الصنف {warehouseItem.Item.Name} ليس خلطة علف أو علفًا جاهزًا."
                    );
                }

                if (warehouseItem.Quantity < feedDto.Quantity)
                {
                    return BadRequest(
                        $"لا يوجد مخزون كافٍ من الصنف {warehouseItem.Item.Name}."
                    );
                }

                if (warehouseItem.Item.ItemType == ItemType.FeedMix)
                {
                    var feedMixes = await _context.FeedMixes
                        .Where(fm =>
                            fm.WarehouseId == dto.WarehouseId &&
                            fm.FeedTypeId == warehouseItem.Item.FeedTypeId &&
                            fm.Quantity > 0)
                        .OrderBy(fm => fm.Id)
                        .ToListAsync();

                    var availableFeedMixQuantity = feedMixes.Sum(fm => fm.Quantity);

                    if (availableFeedMixQuantity < feedDto.Quantity)
                    {
                        return BadRequest(
                            $"كمية الخلطة المتاحة من {warehouseItem.Item.Name} غير كافية."
                        );
                    }

                    var remaining = feedDto.Quantity;

                    foreach (var feedMix in feedMixes)
                    {
                        if (remaining <= 0)
                            break;

                        var quantityToTake = Math.Min(feedMix.Quantity, remaining);

                        feedMix.Quantity -= quantityToTake;
                        remaining -= quantityToTake;
                    }
                }

                warehouseItem.Quantity -= feedDto.Quantity;
                warehouseItem.Withdrawn += feedDto.Quantity;

                record.FeedConsumptions.Add(new DailyFeedConsumption
                {
                    ItemId = feedDto.ItemId,
                    Quantity = feedDto.Quantity,
                    Cost = feedDto.Quantity * warehouseItem.PricePerUnit
                });

                totalFeedKg += feedDto.Quantity;
            }

            foreach (var medDto in dto.MedicineConsumptions)
            {
                var warehouseItem = await _context.WarehouseItems
                    .Include(w => w.Item)
                    .FirstOrDefaultAsync(w =>
                        w.ItemId == medDto.ItemId &&
                        w.WarehouseId == dto.WarehouseId);

                if (warehouseItem == null)
                    return BadRequest($"Item {medDto.ItemId} not found in this warehouse.");

                if (warehouseItem.Quantity < medDto.Quantity)
                    return BadRequest($"لا يوجد مخزون كافٍ من هذا الصنف {warehouseItem.Item.Name}");

                warehouseItem.Quantity -= medDto.Quantity;
                warehouseItem.Withdrawn += medDto.Quantity;

                record.MedicineConsumptions.Add(new DailyMedicineConsumption
                {
                    ItemId = medDto.ItemId,
                    Quantity = medDto.Quantity,
                    Cost = medDto.Quantity * warehouseItem.PricePerUnit
                });
            }

            var feedPerBirdGram = remainingChicks == 0
                ? 0
                : totalFeedKg * 1000 / remainingChicks;

            _context.DailyRecords.Add(record);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var egyptDate = TimeZoneHelper.ToEgyptTime(record.Date);

            return new DailyRecordDto
            {
                Id = record.Id,
                CycleId = record.CycleId,
                Date = egyptDate,
                DayName = TimeZoneHelper.GetArabicDayName(egyptDate),
                DayNumber = record.DayNumber,
                ChickAge = record.ChickAge,

                DeadCount = record.DeadCount,
                DeadCumulative = record.DeadCumulative,
                RemainingChicks = record.RemainingChicks,

                FeedPerBirdGram = feedPerBirdGram,

                FeedConsumptions = record.FeedConsumptions.Select(f => new FeedConsumptionDto
                {
                    ItemId = f.ItemId,
                    ItemName = f.Item?.Name ?? "غير محدد",
                    Quantity = f.Quantity,
                    Cost = f.Cost
                }).ToList(),

                MedicineConsumptions = record.MedicineConsumptions.Select(m => new MedicineConsumptionDto
                {
                    ItemId = m.ItemId,
                    ItemName = m.Item?.Name ?? "غير محدد",
                    Quantity = m.Quantity,
                    Cost = m.Cost
                }).ToList()
            };
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateDailyRecord(int id,DailyRecordUpdateDto dto)
        {
            var record = await _context.DailyRecords
                .Include(r => r.Cycle)
                .Include(r => r.FeedConsumptions)
                .Include(r => r.MedicineConsumptions)
                .FirstOrDefaultAsync(r => r.Id == id);

            if (record == null)
                return NotFound("السجل اليومي غير موجود.");

            var lastRecord = await _context.DailyRecords
                .Where(r => r.CycleId == record.CycleId)
                .OrderByDescending(r => r.Date)
                .ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync();

            if (record.Id != lastRecord?.Id)
                return BadRequest("يمكن تعديل آخر سجل فقط.");

            if (dto.DeadCount < 0)
                return BadRequest("عدد النافق لا يمكن أن يكون أقل من صفر.");

            await using var transaction =
                await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            try
            {
                // الاحتفاظ بنسخة من الاستهلاكات القديمة
                var oldFeedConsumptions = record.FeedConsumptions.ToList();
                var oldMedicineConsumptions = record.MedicineConsumptions.ToList();

                // ==================================================
                // 1) إلغاء استهلاك العلف القديم وإرجاع الكميات
                // ==================================================
                foreach (var feed in oldFeedConsumptions)
                {
                    var warehouseItem = await _context.WarehouseItems
                        .Include(w => w.Item)
                        .FirstOrDefaultAsync(w =>
                            w.ItemId == feed.ItemId &&
                            w.WarehouseId == dto.WarehouseId);

                    if (warehouseItem == null)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"الصنف رقم {feed.ItemId} غير موجود في المخزن المحدد."
                        );
                    }

                    warehouseItem.Quantity += feed.Quantity;

                    warehouseItem.Withdrawn = Math.Max(
                        0,
                        warehouseItem.Withdrawn - feed.Quantity
                    );

                    // إذا كان الصنف خلطة مصنعة، نرجع الكمية لجدول FeedMixes
                    if (warehouseItem.Item.ItemType == ItemType.FeedMix)
                    {
                        var feedMix = await _context.FeedMixes
                            .Where(fm =>
                                fm.WarehouseId == dto.WarehouseId &&
                                fm.FeedTypeId == warehouseItem.Item.FeedTypeId)
                            .OrderByDescending(fm => fm.Id)
                            .FirstOrDefaultAsync();

                        if (feedMix == null)
                        {
                            await transaction.RollbackAsync();

                            return BadRequest(
                                $"لا توجد خلطة مرتبطة بالصنف {warehouseItem.Item.Name}."
                            );
                        }

                        feedMix.Quantity += feed.Quantity;
                    }
                }

                // ==================================================
                // 2) إلغاء استهلاك الأدوية القديم
                // ==================================================
                foreach (var medicine in oldMedicineConsumptions)
                {
                    var warehouseItem = await _context.WarehouseItems
                        .FirstOrDefaultAsync(w =>
                            w.ItemId == medicine.ItemId &&
                            w.WarehouseId == dto.WarehouseId);

                    if (warehouseItem == null)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"الدواء رقم {medicine.ItemId} غير موجود في المخزن."
                        );
                    }

                    warehouseItem.Quantity += medicine.Quantity;

                    warehouseItem.Withdrawn = Math.Max(
                        0,
                        warehouseItem.Withdrawn - medicine.Quantity
                    );
                }

                // ==================================================
                // 3) حذف تفاصيل الاستهلاك القديمة
                // ==================================================
                _context.DailyFeedConsumptions.RemoveRange(
                    oldFeedConsumptions
                );

                _context.DailyMedicineConsumptions.RemoveRange(
                    oldMedicineConsumptions
                );

                record.FeedConsumptions = new List<DailyFeedConsumption>();
                record.MedicineConsumptions =
                    new List<DailyMedicineConsumption>();

                // ==================================================
                // 4) تحديث بيانات النفوق
                // ==================================================
                var previousDead = await _context.DailyRecords
                    .Where(r =>
                        r.CycleId == record.CycleId &&
                        r.Id != record.Id)
                    .SumAsync(r => r.DeadCount);

                if (previousDead + dto.DeadCount > record.Cycle.ChickCount)
                {
                    await transaction.RollbackAsync();

                    return BadRequest(
                        "إجمالي عدد النافق لا يمكن أن يتجاوز عدد الكتاكيت في الدورة."
                    );
                }

                record.DeadCount = dto.DeadCount;
                record.DeadCumulative = previousDead + dto.DeadCount;

                record.RemainingChicks = Math.Max(
                    0,
                    record.Cycle.ChickCount - record.DeadCumulative
                );

                // ==================================================
                // 5) تطبيق استهلاك العلف الجديد
                // ==================================================
                foreach (var feedDto in dto.FeedConsumptions)
                {
                    if (feedDto.Quantity <= 0)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            "يجب أن تكون كمية العلف أكبر من صفر."
                        );
                    }

                    var warehouseItem = await _context.WarehouseItems
                        .Include(w => w.Item)
                        .FirstOrDefaultAsync(w =>
                            w.ItemId == feedDto.ItemId &&
                            w.WarehouseId == dto.WarehouseId);

                    if (warehouseItem == null)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"الصنف رقم {feedDto.ItemId} غير موجود في المخزن المحدد."
                        );
                    }

                    if (warehouseItem.Item.ItemType != ItemType.FeedMix &&
                        warehouseItem.Item.ItemType != ItemType.ReadyFeed)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"الصنف {warehouseItem.Item.Name} ليس خلطة علف أو علفًا جاهزًا."
                        );
                    }

                    if (warehouseItem.Quantity < feedDto.Quantity)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"لا يوجد مخزون كافٍ من الصنف {warehouseItem.Item.Name}."
                        );
                    }

                    // الخلطة المصنعة تُخصم من جدول FeedMixes
                    if (warehouseItem.Item.ItemType == ItemType.FeedMix)
                    {
                        var feedMixes = await _context.FeedMixes
                            .Where(fm =>
                                fm.WarehouseId == dto.WarehouseId &&
                                fm.FeedTypeId ==
                                    warehouseItem.Item.FeedTypeId &&
                                fm.Quantity > 0)
                            .OrderBy(fm => fm.Id)
                            .ToListAsync();

                        var availableFeedMixQuantity =
                            feedMixes.Sum(fm => fm.Quantity);

                        if (availableFeedMixQuantity < feedDto.Quantity)
                        {
                            await transaction.RollbackAsync();

                            return BadRequest(
                                $"كمية الخلطة المتاحة من {warehouseItem.Item.Name} غير كافية."
                            );
                        }

                        var remainingQuantity = feedDto.Quantity;

                        foreach (var feedMix in feedMixes)
                        {
                            if (remainingQuantity <= 0)
                                break;

                            var quantityToTake = Math.Min(
                                feedMix.Quantity,
                                remainingQuantity
                            );

                            feedMix.Quantity -= quantityToTake;
                            remainingQuantity -= quantityToTake;
                        }
                    }

                    // FeedMix وReadyFeed يُخصمان من المخزن
                    warehouseItem.Quantity -= feedDto.Quantity;
                    warehouseItem.Withdrawn += feedDto.Quantity;

                    record.FeedConsumptions.Add(
                        new DailyFeedConsumption
                        {
                            ItemId = feedDto.ItemId,
                            Quantity = feedDto.Quantity,
                            Cost = feedDto.Quantity *
                                   warehouseItem.PricePerUnit
                        }
                    );
                }

                // ==================================================
                // 6) تطبيق استهلاك الأدوية الجديد
                // ==================================================
                foreach (var medDto in dto.MedicineConsumptions)
                {
                    if (medDto.Quantity <= 0)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            "يجب أن تكون كمية الدواء أكبر من صفر."
                        );
                    }

                    var warehouseItem = await _context.WarehouseItems
                        .Include(w => w.Item)
                        .FirstOrDefaultAsync(w =>
                            w.ItemId == medDto.ItemId &&
                            w.WarehouseId == dto.WarehouseId);

                    if (warehouseItem == null)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"الدواء رقم {medDto.ItemId} غير موجود في المخزن."
                        );
                    }

                    if (warehouseItem.Item.ItemType != ItemType.Medicine)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"الصنف {warehouseItem.Item.Name} ليس دواءً."
                        );
                    }

                    if (warehouseItem.Quantity < medDto.Quantity)
                    {
                        await transaction.RollbackAsync();

                        return BadRequest(
                            $"لا يوجد مخزون كافٍ من الدواء {warehouseItem.Item.Name}."
                        );
                    }

                    warehouseItem.Quantity -= medDto.Quantity;
                    warehouseItem.Withdrawn += medDto.Quantity;

                    record.MedicineConsumptions.Add(
                        new DailyMedicineConsumption
                        {
                            ItemId = medDto.ItemId,
                            Quantity = medDto.Quantity,
                            Cost = medDto.Quantity *
                                   warehouseItem.PricePerUnit
                        }
                    );
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم تعديل آخر سجل بنجاح"
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "حدث خطأ أثناء تعديل السجل اليومي.",
                    details = ex.Message
                });
            }
        }



        [HttpGet("{id}")]
        public async Task<ActionResult> GetDailyRecordById(int id)
        {
            var record = await _context.DailyRecords
                .Include(d => d.Cycle)
                .Include(d => d.FeedConsumptions)
                    .ThenInclude(f => f.Item)
                        .ThenInclude(i => i.WarehouseItems)
                            .ThenInclude(wi => wi.Warehouse)
                .Include(d => d.MedicineConsumptions)
                    .ThenInclude(m => m.Item)
                        .ThenInclude(i => i.WarehouseItems)
                            .ThenInclude(wi => wi.Warehouse)
                .FirstOrDefaultAsync(d => d.Id == id);

            if (record == null)
                return NotFound("Daily record not found.");

            return Ok(new
            {
                id = record.Id,

                cycle = new
                {
                    cycleId = record.CycleId,
                    cycleName = record.Cycle.Name
                },

                deadCount = record.DeadCount,

                feedConsumptions = record.FeedConsumptions.Select(f => new
                {
                    itemId = f.ItemId,
                    itemName = f.Item.Name,

                    warehouseName = f.Item.WarehouseItems
                        .Select(wi => wi.Warehouse.Name)
                        .FirstOrDefault(),

                    quantity = f.Quantity
                }),

                medicineConsumptions = record.MedicineConsumptions.Select(m => new
                {
                    itemId = m.ItemId,
                    itemName = m.Item.Name,

                    warehouseName = m.Item.WarehouseItems
                        .Select(wi => wi.Warehouse.Name)
                        .FirstOrDefault(),

                    quantity = m.Quantity
                })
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
