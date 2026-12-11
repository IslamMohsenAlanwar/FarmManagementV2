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
    public class LitterSalesController : ControllerBase
    {
        private readonly FarmDbContext _context;

        public LitterSalesController(FarmDbContext context)
        {
            _context = context;
        }

        // ================= CREATE SALE =================
        [HttpPost]
        public async Task<IActionResult> CreateSale(
            LitterSaleCreateDto dto)
        {
            if (dto.Quantity <= 0)
                return BadRequest("يجب أن تكون الكمية أكبر من صفر.");

            if (dto.UnitPrice <= 0)
                return BadRequest("يجب أن يكون سعر الوحدة أكبر من صفر.");

            if (dto.PaidAmount < 0)
                return BadRequest("القيمة المدفوعة لا يمكن أن تكون سالبة.");

            var date = dto.Date;

            if (date.Date > DateTime.Today)
                return BadRequest("لا يمكن اختيار تاريخ مستقبلي.");

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            // المشتري
            var trader = await _context.Traders
                .FirstOrDefaultAsync(t => t.Id == dto.TraderId);

            if (trader == null || trader.Type != TraderType.عميل)
                return BadRequest("يجب اختيار تاجر مسجل كمشتري.");

            // الدورة
            var cycle = await _context.Cycles
                .FirstOrDefaultAsync(c => c.Id == dto.CycleId);

            if (cycle == null)
                return BadRequest("الدورة غير موجودة.");

            decimal total =
                dto.Quantity * dto.UnitPrice;

            if (dto.PaidAmount > total)
            {
                return BadRequest(
                    "القيمة المدفوعة لا يمكن أن تكون أكبر من إجمالي البيع.");
            }

            decimal remaining =
                total - dto.PaidAmount;

            try
            {
                var sale = new LitterSale
                {
                    CycleId = dto.CycleId,
                    TraderId = dto.TraderId,
                    Date = date,

                    Quantity = dto.Quantity,
                    UnitPrice = dto.UnitPrice,

                    TotalPrice = total,
                    PaidAmount = dto.PaidAmount,
                    RemainingAmount = remaining,

                    Notes = dto.Notes
                };

                _context.LitterSales.Add(sale);

                // تحديث رصيد العميل بالمبلغ المتبقي
                trader.Balance += remaining;

                // تسجيل المبلغ المدفوع في الخزنة
                if (dto.PaidAmount > 0)
                {
                    var cashBoxEntry =
                        new CashBoxTransaction
                        {
                            Date = date,
                            Type = CashBoxType.Income,
                            Category = CashBoxCategory.LitterSale,

                            Amount = dto.PaidAmount,

                            Notes =
                                $"بيع سبلة للعميل {trader.Name}",

                            TraderId = trader.Id,
                            LitterSale = sale
                        };

                    _context.CashBoxTransactions.Add(
                        cashBoxEntry);
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم تسجيل بيع السبلة بنجاح",

                    saleId = sale.Id,

                    quantity =
                        Math.Round(sale.Quantity, 3),

                    unitPrice =
                        Math.Round(sale.UnitPrice, 2),

                    totalPrice =
                        Math.Round(sale.TotalPrice, 2),

                    paidAmount =
                        Math.Round(sale.PaidAmount, 2),

                    remainingAmount =
                        Math.Round(sale.RemainingAmount, 2),

                    traderBalance =
                        Math.Round(trader.Balance, 2)
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message =
                        "حدث خطأ أثناء تسجيل بيع السبلة.",

                    error = ex.Message
                });
            }
        }

        [HttpGet("{id:int}/edit")]
        public async Task<IActionResult> GetSaleForEdit(int id)
        {
            var sale = await _context.LitterSales.Where(s => s.Id == id)
                .Select(s => new
                {
                    s.Id, s.CycleId, s.Cycle.FarmId, CycleName = s.Cycle.Name,
                    s.TraderId, s.Date, s.Quantity, s.UnitPrice, s.PaidAmount, s.Notes,
                    CanEdit = !_context.LitterSales.Any(other => other.CycleId == s.CycleId && other.Id > s.Id)
                }).FirstOrDefaultAsync();
            if (sale == null)
                return NotFound(new { message = "عملية بيع السبلة غير موجودة." });
            if (!sale.CanEdit)
                return Conflict(new { message = "التعديل متاح لآخر عملية بيع سبلة في الدورة بس." });
            return Ok(sale);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateSale(int id, LitterSaleCreateDto dto)
        {
            const decimal limit = 1_000_000_000_000m;
            if (dto.Quantity <= 0 || dto.Quantity >= limit || dto.UnitPrice <= 0 || dto.UnitPrice >= limit ||
                dto.PaidAmount < 0 || dto.PaidAmount >= limit || dto.Date == default || dto.Date.Date > DateTime.Today ||
                decimal.Round(dto.Quantity, 6) != dto.Quantity || decimal.Round(dto.UnitPrice, 6) != dto.UnitPrice ||
                decimal.Round(dto.PaidAmount, 6) != dto.PaidAmount)
                return BadRequest(new { message = "راجع كمية السبلة وسعر الوحدة والمدفوع وتاريخ البيع." });

            var total = decimal.Round(dto.Quantity * dto.UnitPrice, 6, MidpointRounding.AwayFromZero);
            if (total >= limit || dto.PaidAmount > total)
                return BadRequest(new { message = "راجع إجمالي البيع، المدفوع لازم يكون أقل من أو يساوي الإجمالي." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var sale = await _context.LitterSales.Include(s => s.Cycle).Include(s => s.Trader)
                .FirstOrDefaultAsync(s => s.Id == id);
            if (sale == null)
                return NotFound(new { message = "عملية بيع السبلة غير موجودة." });

            if (await _context.LitterSales.AnyAsync(s => s.Id > id &&
                (s.CycleId == sale.CycleId || s.CycleId == dto.CycleId)))
                return Conflict(new { message = "التعديل متاح لآخر بيع سبلة. فيه بيع أحدث في الدورة الأصلية أو المختارة." });

            if (!await _context.Cycles.AnyAsync(c => c.Id == dto.CycleId && c.FarmId == sale.Cycle.FarmId))
                return BadRequest(new { message = "اختار دورة من نفس المزرعة." });

            var buyer = await _context.Traders.FirstOrDefaultAsync(t => t.Id == dto.TraderId && t.Type == TraderType.عميل);
            if (buyer == null)
                return BadRequest(new { message = "اختار مشتري مسجل كعميل." });

            if (sale.PaidAmount != dto.PaidAmount || sale.TraderId != dto.TraderId || sale.Date != dto.Date)
            {
                var payment = await _context.CashBoxTransactions.FirstOrDefaultAsync(t => t.LitterSaleId == id);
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
                        payment = new CashBoxTransaction { Type = CashBoxType.Income, Category = CashBoxCategory.LitterSale };
                        _context.CashBoxTransactions.Add(payment);
                    }
                    payment.LitterSaleId = id;
                    payment.TraderId = buyer.Id;
                    payment.Date = dto.Date;
                    payment.Amount = dto.PaidAmount;
                    payment.Notes = $"بيع سبلة للعميل {buyer.Name}";
                }
                else if (payment != null)
                {
                    _context.CashBoxTransactions.Remove(payment);
                }
            }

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

        private async Task<CashBoxTransaction?> FindLegacyPayment(LitterSale sale)
        {
            var matches = await _context.CashBoxTransactions.Where(t =>
                t.LitterSaleId == null && t.Type == CashBoxType.Income && t.Category == CashBoxCategory.LitterSale &&
                t.TraderId == sale.TraderId && t.Date == sale.Date && t.Amount == sale.PaidAmount).Take(2).ToListAsync();
            if (matches.Count != 1 || await _context.LitterSales.AnyAsync(s => s.Id != sale.Id &&
                s.TraderId == sale.TraderId && s.Date == sale.Date && s.PaidAmount == sale.PaidAmount &&
                !_context.CashBoxTransactions.Any(t => t.LitterSaleId == s.Id)))
                return null;
            return matches[0];
        }

        // ================= GET SALES =================
        [HttpGet]
        public async Task<ActionResult> GetSales(
            int SkipCount = 0,
            int MaxResultCount = 7,
            int? farmId = null)
        {
            var query = _context.LitterSales
                .Include(s => s.Trader)
                .Include(s => s.Cycle)
                .OrderByDescending(s => s.Id);

            var totalCount = await query.CountAsync();

            var sales = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .Select(s => new LitterSaleResponseDto
                {
                    Id = s.Id,
                    CanEdit = (!farmId.HasValue || s.Cycle.FarmId == farmId) &&
                        !_context.LitterSales.Any(other => other.CycleId == s.CycleId && other.Id > s.Id),

                    TraderName = s.Trader.Name,

                    CycleName = s.Cycle.Name,

                    Date = s.Date,

                    Quantity =
                        Math.Round(s.Quantity, 3),

                    UnitPrice =
                        Math.Round(s.UnitPrice, 2),

                    TotalPrice =
                        Math.Round(s.TotalPrice, 2),

                    PaidAmount =
                        Math.Round(s.PaidAmount, 2),

                    RemainingAmount =
                        Math.Round(s.RemainingAmount, 2),

                    TraderBalance =
                        Math.Round(s.Trader.Balance, 2),

                    Notes = s.Notes
                })
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                Sales = sales
            });
        }

        // ================= GET BY ID =================
        [HttpGet("{id}")]
        public async Task<ActionResult> GetSaleById(int id)
        {
            var sale = await _context.LitterSales
                .Include(s => s.Trader)
                .Include(s => s.Cycle)
                .FirstOrDefaultAsync(s => s.Id == id);

            if (sale == null)
                return NotFound("عملية بيع السبلة غير موجودة.");

            return Ok(new LitterSaleResponseDto
            {
                Id = sale.Id,
                TraderName = sale.Trader.Name,
                CycleName = sale.Cycle.Name,
                Date = sale.Date,

                Quantity =
                    Math.Round(sale.Quantity, 3),

                UnitPrice =
                    Math.Round(sale.UnitPrice, 2),

                TotalPrice =
                    Math.Round(sale.TotalPrice, 2),

                PaidAmount =
                    Math.Round(sale.PaidAmount, 2),

                RemainingAmount =
                    Math.Round(sale.RemainingAmount, 2),

                TraderBalance =
                    Math.Round(sale.Trader.Balance, 2),

                Notes = sale.Notes
            });
        }
    }
}
