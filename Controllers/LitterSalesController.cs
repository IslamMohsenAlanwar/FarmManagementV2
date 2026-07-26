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

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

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

                            TraderId = trader.Id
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

        // ================= GET SALES =================
        [HttpGet]
        public async Task<ActionResult> GetSales(
            int SkipCount = 0,
            int MaxResultCount = 7)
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