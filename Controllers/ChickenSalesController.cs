using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.Models;
using FarmManagement.API.DTOs;
using FarmManagement.API.Enums;

namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ChickenSalesController : ControllerBase
    {
        private readonly FarmDbContext _context;

        public ChickenSalesController(FarmDbContext context)
        {
            _context = context;
        }

        // ================= CREATE SALE =================
        [HttpPost]
        public async Task<IActionResult> CreateSale(ChickenSaleCreateDto dto)
        {
            var validationError = ValidateSale(dto);
            if (validationError != null)
                return BadRequest(new { message = validationError });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            // التاجر
            var trader = await _context.Traders
                .FirstOrDefaultAsync(t => t.Id == dto.TraderId);

            if (trader == null || trader.Type != TraderType.عميل)
                return BadRequest("يجب اختيار تاجر مسجل كمشتري.");

            // الدورة
            var cycle = await _context.Cycles
                .FirstOrDefaultAsync(c => c.Id == dto.CycleId);

            if (cycle == null)
                return BadRequest("الدورة غير موجودة.");

            var available = await GetAvailableChickens(dto.CycleId);
            if (!available.HasValue)
                return BadRequest("لا يوجد سجل يومي لهذه الدورة.");

            if (dto.Quantity > available)
                return BadRequest($"الرصيد غير كافٍ. المتاح: {available} فرخة.");

            decimal total = dto.Quantity * dto.UnitPrice;
            decimal remaining = total - dto.PaidAmount;

            try
            {
                // إضافة البيع
                var sale = new ChickenSale
                {
                    CycleId = dto.CycleId,
                    TraderId = dto.TraderId,
                    Date = dto.Date,
                    Quantity = dto.Quantity,
                    UnitPrice = dto.UnitPrice,
                    TotalPrice = total,
                    PaidAmount = dto.PaidAmount,
                    RemainingAmount = remaining,
                    Notes = dto.Notes
                };

                _context.ChickenSales.Add(sale);

                // تحديث رصيد التاجر
                trader.Balance += remaining;

                // ======= تسجيل العملية في الخزنة =======
if (dto.PaidAmount > 0)
{
                var cashBoxEntry = new CashBoxTransaction
                {
                    Date = dto.Date,
                    Type = CashBoxType.Income,
                    Category = CashBoxCategory.ChickenSale,
                    Amount = dto.PaidAmount, // الفلوس اللي اتدفعت فعلياً
                    Notes = $"بيع فراخ لتاجر {trader.Name}",
                    TraderId = trader.Id,
                    ChickenSale = sale
                };
                _context.CashBoxTransactions.Add(cashBoxEntry);
}
                // =======================================

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم بيع الفراخ بنجاح",
                    availableAfterSale = available - dto.Quantity,
                    traderBalance = trader.Balance
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest("خطأ: " + ex.Message);
            }
        }

        [HttpGet("stock")]
        public async Task<IActionResult> GetStock(int cycleId, int? saleId = null)
        {
            var available = await GetAvailableChickens(cycleId);
            if (!available.HasValue)
                return BadRequest(new { message = "لا يوجد سجل يومي للدورة المختارة." });

            var reserved = saleId.HasValue
                ? await _context.ChickenSales.Where(s => s.Id == saleId && s.CycleId == cycleId)
                    .Select(s => s.Quantity).FirstOrDefaultAsync()
                : 0;
            return Ok(new { Available = Math.Max(0, available.Value), MaximumSaleQuantity = Math.Max(0, available.Value + reserved) });
        }

        [HttpGet("{id:int}/edit")]
        public async Task<IActionResult> GetSaleForEdit(int id)
        {
            var sale = await _context.ChickenSales.Where(s => s.Id == id)
                .Select(s => new
                {
                    s.Id, s.CycleId, s.Cycle.FarmId, CycleName = s.Cycle.Name,
                    s.TraderId, s.Date, s.Quantity, s.UnitPrice, s.PaidAmount, s.Notes,
                    CanEdit = !_context.ChickenSales.Any(other => other.CycleId == s.CycleId && other.Id > s.Id)
                }).FirstOrDefaultAsync();
            if (sale == null)
                return NotFound(new { message = "عملية بيع الفراخ غير موجودة." });
            if (!sale.CanEdit)
                return Conflict(new { message = "التعديل متاح لآخر عملية بيع في الدورة بس." });
            return Ok(sale);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateSale(int id, ChickenSaleCreateDto dto)
        {
            var validationError = ValidateSale(dto);
            if (validationError != null)
                return BadRequest(new { message = validationError });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var sale = await _context.ChickenSales.Include(s => s.Cycle).Include(s => s.Trader)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sale == null)
                return NotFound(new { message = "عملية بيع الفراخ غير موجودة." });

            if (await _context.ChickenSales.AnyAsync(s => s.Id > id &&
                (s.CycleId == sale.CycleId || s.CycleId == dto.CycleId)))
                return Conflict(new { message = "التعديل متاح لآخر بيع في الدورة. فيه بيع أحدث في الدورة الأصلية أو المختارة." });

            if (!await _context.Cycles.AnyAsync(c => c.Id == dto.CycleId && c.FarmId == sale.Cycle.FarmId))
                return BadRequest(new { message = "اختار دورة من نفس المزرعة." });

            var buyer = await _context.Traders.FirstOrDefaultAsync(t => t.Id == dto.TraderId && t.Type == TraderType.عميل);
            if (buyer == null)
                return BadRequest(new { message = "اختار مشتري مسجل كعميل." });

            var available = await GetAvailableChickens(dto.CycleId);
            if (!available.HasValue)
                return BadRequest(new { message = "لا يوجد سجل يومي للدورة المختارة." });
            var maximum = Math.Max(0, available.Value + (dto.CycleId == sale.CycleId ? sale.Quantity : 0));
            if (dto.Quantity > maximum)
                return BadRequest(new { message = $"العدد المتاح للتعديل {maximum} فرخة." });

            if (sale.PaidAmount != dto.PaidAmount || sale.TraderId != dto.TraderId || sale.Date != dto.Date)
            {
                var payment = await _context.CashBoxTransactions.FirstOrDefaultAsync(t => t.ChickenSaleId == id);
                if (payment == null && sale.PaidAmount > 0)
                {
                    payment = await FindLegacyPayment(sale);
                    if (payment == null)
                        return Conflict(new { message = "مش ممكن تحديد حركة الخزنة القديمة للبيعة بشكل مؤكد." });
                }

                if (dto.PaidAmount > 0)
                {
                    if (payment == null)
                    {
                        payment = new CashBoxTransaction { Type = CashBoxType.Income, Category = CashBoxCategory.ChickenSale };
                        _context.CashBoxTransactions.Add(payment);
                    }
                    payment.ChickenSaleId = id;
                    payment.TraderId = buyer.Id;
                    payment.Date = dto.Date;
                    payment.Amount = dto.PaidAmount;
                    payment.Notes = $"بيع فراخ لتاجر {buyer.Name}";
                }
                else if (payment != null)
                {
                    _context.CashBoxTransactions.Remove(payment);
                }
            }

            var total = dto.Quantity * dto.UnitPrice;
            var remaining = total - dto.PaidAmount;
            sale.Trader.Balance -= sale.RemainingAmount;
            buyer.Balance += remaining;
            sale.Trader = buyer;
            sale.CycleId = dto.CycleId;
            sale.Date = dto.Date;
            sale.Quantity = dto.Quantity;
            sale.UnitPrice = dto.UnitPrice;
            sale.TotalPrice = total;
            sale.PaidAmount = dto.PaidAmount;
            sale.RemainingAmount = remaining;
            sale.Notes = dto.Notes?.Trim();

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        private static string? ValidateSale(ChickenSaleCreateDto dto)
        {
            if (dto.Quantity <= 0 || dto.UnitPrice <= 0 || dto.UnitPrice >= 1_000_000_000_000m ||
                dto.PaidAmount < 0 || decimal.Round(dto.UnitPrice, 2) != dto.UnitPrice ||
                decimal.Round(dto.PaidAmount, 2) != dto.PaidAmount ||
                dto.Date == default || dto.Date.Date > DateTime.Today)
                return "راجع عدد الفراخ والسعر والمبلغ المدفوع وتاريخ البيع.";

            var total = dto.Quantity * dto.UnitPrice;
            return total >= 1_000_000_000_000m || dto.PaidAmount > total
                ? "راجع إجمالي البيع، المبلغ المدفوع لازم يكون أقل من أو يساوي الإجمالي."
                : null;
        }

        private async Task<long?> GetAvailableChickens(int cycleId)
        {
            var live = await _context.DailyRecords.Where(d => d.CycleId == cycleId)
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
                .Select(d => (int?)d.RemainingChicks).FirstOrDefaultAsync();
            if (!live.HasValue) return null;
            var sold = await _context.ChickenSales.Where(s => s.CycleId == cycleId).SumAsync(s => (long)s.Quantity);
            return live.Value - sold;
        }

        private async Task<CashBoxTransaction?> FindLegacyPayment(ChickenSale sale)
        {
            var matches = await _context.CashBoxTransactions.Where(t =>
                t.ChickenSaleId == null && t.Type == CashBoxType.Income && t.Category == CashBoxCategory.ChickenSale &&
                t.TraderId == sale.TraderId && t.Date == sale.Date && t.Amount == sale.PaidAmount).Take(2).ToListAsync();
            if (matches.Count != 1 || await _context.ChickenSales.AnyAsync(s => s.Id != sale.Id &&
                s.TraderId == sale.TraderId && s.Date == sale.Date && s.PaidAmount == sale.PaidAmount &&
                !_context.CashBoxTransactions.Any(t => t.ChickenSaleId == s.Id)))
                return null;
            return matches[0];
        }

        // ================= GET SALES =================
        [HttpGet]
        public async Task<ActionResult> GetSales(int SkipCount = 0, int MaxResultCount = 7, int? farmId = null)
        {
            var query = _context.ChickenSales
                .Include(s => s.Trader)
                .Include(s => s.Cycle)
                .OrderByDescending(s => s.Id);

            var totalCount = await query.CountAsync();

            var sales = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .Select(s => new ChickenSaleResponseDto
                {
                    Id = s.Id,
                    CanEdit = (!farmId.HasValue || s.Cycle.FarmId == farmId) &&
                        !_context.ChickenSales.Any(other => other.CycleId == s.CycleId && other.Id > s.Id),
                    TraderName = s.Trader.Name,
                    CycleName = s.Cycle.Name,
                    Date = s.Date,
                    Quantity = s.Quantity,
                    UnitPrice = s.UnitPrice,
                    TotalPrice = s.TotalPrice,
                    PaidAmount = s.PaidAmount,
                    RemainingAmount = s.RemainingAmount,
                    TraderBalance = s.Trader.Balance
                })
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                Sales = sales
            });
        }
    }
}
