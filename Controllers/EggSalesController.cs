using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.Models;
using FarmManagement.API.DTOs;
using FarmManagement.API.Helpers;
using FarmManagement.API.Enums;


namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EggSalesController : ControllerBase
    {
        private readonly FarmDbContext _context;
        public EggSalesController(FarmDbContext context) => _context = context;

        // ================= POST: Create Sale =================
        [HttpPost]
        public async Task<ActionResult> CreateSale(EggSaleCreateDto dto)
        {
            // =========================
            // التحقق من العميل
            // =========================
            var trader = await _context.Traders
                .FirstOrDefaultAsync(t => t.Id == dto.TraderId);

            if (trader == null || trader.Type != TraderType.عميل)
                return BadRequest("يجب اختيار تاجر مسجل كـ (عميل).");

            // =========================
            // التحقق من التاريخ
            // =========================
            var saleDate = dto.Date;

            if (saleDate.Date > DateTime.Today)
                return BadRequest("لا يمكن اختيار تاريخ مستقبلي.");

            // =========================
            // جلب صنف البيض
            // =========================
            var eggItem = await _context.Items
                .FirstOrDefaultAsync(i => i.ItemType == ItemType.Egg);

            if (eggItem == null)
                return BadRequest("صنف البيض غير معرف.");

            // =========================
            // جلب المخزون حسب الجودة
            // =========================
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var warehouseItem = await _context.WarehouseItems
                .FirstOrDefaultAsync(wi =>
                    wi.WarehouseId == dto.WarehouseId &&
                    wi.ItemId == eggItem.Id &&
                    wi.EggQuality == dto.EggQuality);

            if (warehouseItem == null)
                return BadRequest($"لا يوجد مخزون للنوع {dto.EggQuality.ToArabic()}.");

            decimal availableQty = warehouseItem.Quantity - warehouseItem.Withdrawn;

            if (availableQty < dto.Quantity)
                return BadRequest(
                    $"الرصيد غير كافٍ للنوع {dto.EggQuality.ToArabic()}. المتاح: {availableQty}");

            try
            {
                // =========================
                // إنشاء فاتورة البيع
                // =========================
                var sale = new EggSale
                {
                    WarehouseId = dto.WarehouseId,
                    TraderId = dto.TraderId,
                    Date = saleDate,
                    Quantity = dto.Quantity,
                    UnitPrice = 0,
                    TotalPrice = 0,
                    PaidAmount = dto.PaidAmount,
                    RemainingAmount = 0,
                    Notes = dto.Notes
                };

                _context.EggSales.Add(sale);

                // =========================
                // تحديث المخزون
                // =========================
                warehouseItem.Withdrawn += dto.Quantity;

                // =========================
                // حركة المخزن
                // =========================
                _context.WarehouseTransactions.Add(new WarehouseTransaction
                {
                    WarehouseId = dto.WarehouseId,
                    ItemId = eggItem.Id,
                    TraderId = dto.TraderId,
                    Quantity = dto.Quantity,
                    TransactionType = "Sale",
                    Date = saleDate,
                    EggSale = sale,
                    EggQuality = dto.EggQuality
                });

                // =========================
                // تسجيل الخزنة
                // =========================
                if (dto.PaidAmount > 0)
                {
                    _context.CashBoxTransactions.Add(new CashBoxTransaction
                    {
                        Date = saleDate,
                        Type = CashBoxType.Income,
                        Category = CashBoxCategory.EggSale,
                        Amount = dto.PaidAmount,
                        Notes = $"دفعة من العميل {trader.Name}",
                        TraderId = trader.Id,
                        WarehouseId = dto.WarehouseId,
                        EggSale = sale
                    });
                }

                // =========================
                // حفظ
                // =========================
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم تسجيل البيع بنجاح",
                    soldQuantity = dto.Quantity,
                    paid = dto.PaidAmount,
                    remainingStock = warehouseItem.Quantity - warehouseItem.Withdrawn
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "حدث خطأ أثناء تسجيل البيع",
                    error = ex.Message
                });
            }
        }

        [HttpGet("stock")]
        public async Task<IActionResult> GetStock(int warehouseId, EggQualityType eggQuality, int? saleId = null)
        {
            if (warehouseId <= 0 || !Enum.IsDefined(eggQuality))
                return BadRequest(new { message = "اختار مخزن ونوع بيض صحيحين." });

            var existingSale = saleId.HasValue
                ? await _context.WarehouseTransactions.Where(t => t.EggSaleId == saleId && t.TransactionType == "Sale")
                    .Select(t => new { t.WarehouseId, t.ItemId, t.EggQuality, t.Quantity }).FirstOrDefaultAsync()
                : null;
            var eggItemId = existingSale?.ItemId ?? await _context.Items.Where(i => i.ItemType == ItemType.Egg)
                .Select(i => i.Id).FirstOrDefaultAsync();
            var stock = await _context.WarehouseItems.Where(i =>
                    i.WarehouseId == warehouseId && i.ItemId == eggItemId && i.EggQuality == eggQuality)
                .Select(i => new { i.Quantity, i.Withdrawn }).FirstOrDefaultAsync();

            var available = stock == null ? 0 : stock.Quantity - stock.Withdrawn;
            var reservedForSale = stock != null && existingSale?.WarehouseId == warehouseId &&
                existingSale.EggQuality == eggQuality ? existingSale.Quantity : 0;
            return Ok(new
            {
                Available = Math.Max(0, available),
                MaximumSaleQuantity = Math.Max(0, available + reservedForSale)
            });
        }

        [HttpGet("{id:int}/edit")]
        public async Task<IActionResult> GetSaleForEdit(int id)
        {
            var sale = await _context.EggSales.Include(s => s.WarehouseTransactions).FirstOrDefaultAsync(s => s.Id == id);
            if (sale == null)
                return NotFound(new { message = "عملية بيع البيض غير موجودة." });
            if (!await IsLatestUnpricedSale(sale))
                return Conflict(new { message = "التعديل متاح لآخر عملية بيع في المخزن قبل تسعيرها فقط." });

            var movements = sale.WarehouseTransactions.Where(t => t.TransactionType == "Sale").Take(2).ToList();
            if (movements.Count != 1 || movements[0].EggQuality == null)
                return Conflict(new { message = "حركة المخزون المرتبطة بعملية البيع مش موجودة أو بياناتها ناقصة." });

            var warehouses = await _context.Warehouses.OrderBy(w => w.FarmId)
                .Select(w => new { w.Id, w.Name, FarmName = w.Farm.Name }).ToListAsync();
            return Ok(new
            {
                sale.WarehouseId, sale.TraderId, sale.Date, sale.Quantity, sale.PaidAmount, sale.Notes,
                movements[0].EggQuality, Warehouses = warehouses
            });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateSale(int id, EggSaleCreateDto dto)
        {
            if (!Enum.IsDefined(dto.EggQuality) || dto.Quantity <= 0 || dto.Quantity >= 1_000_000_000_000m ||
                decimal.Round(dto.Quantity, 6) != dto.Quantity || dto.PaidAmount < 0 ||
                dto.PaidAmount >= 10_000_000_000_000_000m || decimal.Round(dto.PaidAmount, 2) != dto.PaidAmount ||
                dto.Date == default || dto.Date.Date > DateTime.Today)
                return BadRequest(new { message = "راجع نوع البيض، عدد الأطباق، المبلغ المدفوع والتاريخ." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            var sale = await _context.EggSales.Include(s => s.WarehouseTransactions)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sale == null)
                return NotFound(new { message = "عملية بيع البيض غير موجودة." });

            if (!await IsLatestUnpricedSale(sale))
                return Conflict(new { message = "التعديل متاح لآخر عملية بيع في المخزن قبل تسعيرها فقط." });

            var movements = sale.WarehouseTransactions.Where(t => t.TransactionType == "Sale").Take(2).ToList();
            if (movements.Count != 1 || movements[0].EggQuality == null)
                return Conflict(new { message = "حركة المخزون المرتبطة بعملية البيع مش موجودة أو بياناتها ناقصة." });

            var movement = movements[0];
            if (dto.WarehouseId != sale.WarehouseId &&
                await _context.EggSales.AnyAsync(s => s.WarehouseId == dto.WarehouseId && s.Id > sale.Id))
                return Conflict(new { message = "فيه عملية بيع أحدث في المخزن المختار." });

            var buyer = await _context.Traders.FirstOrDefaultAsync(t => t.Id == dto.TraderId && t.Type == TraderType.عميل);
            if (buyer == null)
                return BadRequest(new { message = "اختار مشتري مسجل كعميل." });

            var oldStock = await _context.WarehouseItems.FirstOrDefaultAsync(w =>
                w.WarehouseId == sale.WarehouseId && w.ItemId == movement.ItemId &&
                w.EggQuality == movement.EggQuality);
            if (oldStock == null || oldStock.Withdrawn < sale.Quantity || movement.Quantity != sale.Quantity)
                return Conflict(new { message = "كمية البيع ومخزون البيض محتاجين مراجعة قبل التعديل." });

            var targetStock = await _context.WarehouseItems.FirstOrDefaultAsync(w =>
                w.WarehouseId == dto.WarehouseId && w.ItemId == movement.ItemId && w.EggQuality == dto.EggQuality);
            if (targetStock == null)
                return BadRequest(new { message = "نوع البيض ده مش موجود في المخزن المختار." });

            var available = targetStock.Quantity - targetStock.Withdrawn + (targetStock.Id == oldStock.Id ? sale.Quantity : 0);
            if (dto.Quantity > available)
                return BadRequest(new { message = $"الرصيد مش كافي للعدد المطلوب. المتاح للتعديل {available:0.######} طبق." });

            if (sale.PaidAmount != dto.PaidAmount || sale.TraderId != dto.TraderId ||
                sale.WarehouseId != dto.WarehouseId || sale.Date != dto.Date)
            {
                var payment = await _context.CashBoxTransactions.FirstOrDefaultAsync(t => t.EggSaleId == id);
                if (payment == null && sale.PaidAmount > 0)
                {
                    payment = await FindUnambiguousLegacyPayment(sale);
                    if (payment == null)
                        return Conflict(new { message = "مش ممكن تحديد حركة الخزنة القديمة للبيعة بشكل مؤكد. راجع الدفعة قبل تعديل البيانات دي." });
                }

                if (dto.PaidAmount > 0)
                {
                    if (payment == null)
                    {
                        payment = new CashBoxTransaction { Type = CashBoxType.Income, Category = CashBoxCategory.EggSale };
                        _context.CashBoxTransactions.Add(payment);
                    }
                    payment.EggSaleId = sale.Id;
                    payment.Amount = dto.PaidAmount;
                    payment.Date = dto.Date;
                    payment.TraderId = dto.TraderId;
                    payment.WarehouseId = dto.WarehouseId;
                    payment.Notes = $"دفعة من العميل {buyer.Name}";
                }
                else if (payment != null)
                {
                    _context.CashBoxTransactions.Remove(payment);
                }
            }

            oldStock.Withdrawn -= sale.Quantity;
            targetStock.Withdrawn += dto.Quantity;
            movement.Quantity = dto.Quantity;
            movement.EggQuality = dto.EggQuality;
            movement.Date = dto.Date;
            movement.WarehouseId = dto.WarehouseId;
            movement.TraderId = dto.TraderId;
            sale.Quantity = dto.Quantity;
            sale.Date = dto.Date;
            sale.WarehouseId = dto.WarehouseId;
            sale.TraderId = dto.TraderId;
            sale.PaidAmount = dto.PaidAmount;
            sale.Notes = dto.Notes?.Trim();
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        private async Task<bool> IsLatestUnpricedSale(EggSale sale) =>
            sale.UnitPrice == 0 && !await _context.EggSales.AnyAsync(s =>
                s.WarehouseId == sale.WarehouseId && s.Id > sale.Id);

        private async Task<CashBoxTransaction?> FindUnambiguousLegacyPayment(EggSale sale)
        {
            var matches = await _context.CashBoxTransactions.Where(t =>
                t.EggSaleId == null && t.Type == CashBoxType.Income && t.Category == CashBoxCategory.EggSale &&
                t.TraderId == sale.TraderId && t.WarehouseId == sale.WarehouseId &&
                t.Date == sale.Date && t.Amount == sale.PaidAmount).Take(2).ToListAsync();
            if (matches.Count != 1 || await _context.EggSales.AnyAsync(s => s.Id != sale.Id &&
                s.TraderId == sale.TraderId && s.WarehouseId == sale.WarehouseId &&
                s.Date == sale.Date && s.PaidAmount == sale.PaidAmount &&
                !_context.CashBoxTransactions.Any(t => t.EggSaleId == s.Id)))
                return null;
            return matches[0];
        }

        // ================= PUT: Set Price =================
        [HttpPut("{id}/set-price")]
        public async Task<ActionResult> SetPrice(int id, EggSaleUpdatePriceDto dto)
        {
            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var sale = await _context.EggSales
                .Include(s => s.Trader)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (sale == null)
                return NotFound("عملية البيع غير موجودة.");

            if (sale.UnitPrice > 0)
                return BadRequest("تم إدخال السعر مسبقًا.");

            var totalPrice = sale.Quantity * dto.UnitPrice;
            var remaining = totalPrice - sale.PaidAmount;

            sale.UnitPrice = dto.UnitPrice;
            sale.TotalPrice = totalPrice;
            sale.RemainingAmount = remaining;

            // تحديث رصيد التاجر
            if (sale.Trader != null)
                sale.Trader.Balance += remaining;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                message = "تم تحديث السعر بنجاح",
                totalPrice,
                remaining,
                traderBalance = sale.Trader?.Balance
            });
        }

        // ================= GET: List Sales =================
        [HttpGet]
        public async Task<ActionResult> GetSales(
            int SkipCount = 0,
            int MaxResultCount = 7)  // القيمة الافتراضية 7
        {
            var query = _context.EggSales
                .Include(s => s.Trader)
                .Include(s => s.Warehouse)
                .Include(s => s.WarehouseTransactions)
                .OrderByDescending(s => s.Id);

            var totalCount = await query.CountAsync();

            var salesList = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            var result = salesList.Select(s => new EggSaleResponseDto
            {
                Id = s.Id,
                TraderName = s.Trader != null ? s.Trader.Name : "غير معروف",
                WarehouseName = s.Warehouse != null ? s.Warehouse.Name : "غير معروف",
                Date = s.Date,
                Quantity = s.Quantity,
                UnitPrice = s.UnitPrice,
                TotalPrice = s.TotalPrice,
                PaidAmount = s.PaidAmount,
                RemainingAmount = s.RemainingAmount,
                CumulativeBalance = s.Trader != null ? s.Trader.Balance : 0,
                EggQuality = s.WarehouseTransactions.FirstOrDefault()?.EggQuality.ToArabic()
            }).ToList();

            return Ok(new
            {
                TotalCount = totalCount,
                Sales = result
            });
        }


        [HttpGet("lite")]
        public async Task<ActionResult> GetSalesLite(
    int SkipCount = 0,
    int MaxResultCount = 7,
    int? farmId = null)
        {
            var query = _context.EggSales
                .Include(s => s.Trader)
                .Include(s => s.Warehouse)
                .Include(s => s.WarehouseTransactions)
                .OrderByDescending(s => s.Id);

            var totalCount = await query.CountAsync();

            var salesList = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            var saleIds = salesList.Where(s => s.UnitPrice == 0 &&
                (!farmId.HasValue || s.Warehouse?.FarmId == farmId)).Select(s => s.Id).ToList();
            var editableIds = (await _context.EggSales
                .Where(s => saleIds.Contains(s.Id) &&
                    !_context.EggSales.Any(other => other.WarehouseId == s.WarehouseId && other.Id > s.Id))
                .Select(s => s.Id).ToListAsync()).ToHashSet();

            var result = salesList.Select(s => new EggSaleLiteDto
            {
                Id = s.Id,
                CanEdit = editableIds.Contains(s.Id),
                TraderName = s.Trader != null ? s.Trader.Name : "غير معروف",
                WarehouseName = s.Warehouse != null ? s.Warehouse.Name : "غير معروف",
                Date = s.Date,
                Quantity = s.Quantity,
                EggQuality = s.WarehouseTransactions.FirstOrDefault()?.EggQuality.ToArabic()
            }).ToList();

            return Ok(new
            {
                TotalCount = totalCount,
                Sales = result
            });
        }
    }
}
