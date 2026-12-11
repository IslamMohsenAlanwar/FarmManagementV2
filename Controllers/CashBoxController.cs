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
    public class CashBoxController : ControllerBase
    {
        private readonly FarmDbContext _context;

        public CashBoxController(FarmDbContext context)
        {
            _context = context;
        }

        // عرض كل الحركات (الجديد فوق)
        [HttpGet]
        public async Task<IActionResult> GetAll(
            int SkipCount = 0,
            int MaxResultCount = 7)
        {
            var manualCategories = new[]
            {
        CashBoxCategory.Other,
        CashBoxCategory.Electricity,
        CashBoxCategory.Water,
        CashBoxCategory.Kitchen
    };

            var lastManualTransactionId = await _context.CashBoxTransactions
                .Where(t => manualCategories.Contains(t.Category))
                .OrderByDescending(t => t.Id)
                .Select(t => (int?)t.Id)
                .FirstOrDefaultAsync();

            var query = _context.CashBoxTransactions
                .Where(t => t.Category != CashBoxCategory.OpeningBalance)
                .OrderByDescending(t => t.Id);

            var totalCount = await query.CountAsync();

            var transactions = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .Select(t => new
                {
                    t.Id,
                    t.Date,

                    Type = EnumHelper.ToEnumResponse(t.Type),
                    Category = EnumHelper.ToEnumResponse(t.Category),

                    t.Amount,
                    t.Notes,
                    t.TraderId,
                    t.WorkerId,
                    t.WarehouseId,

                    CanDelete =
                        manualCategories.Contains(t.Category)
                        && t.Id == lastManualTransactionId
                })
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                Transactions = transactions
            });
        }

        [HttpPost("opening-balance")]
        public async Task<IActionResult> AddOpeningBalance(CreateCashBoxOpeningBalanceDto dto)
        {
            if (dto.Amount is not decimal amount || amount < 0 || amount >= 1_000_000_000_000m ||
                decimal.Round(amount, 2) != amount)
                return BadRequest(new { message = "أدخل مبلغ غير سالب، بحد أقصى رقمين بعد العلامة العشرية." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            if (await _context.CashBoxTransactions.AnyAsync(t => t.Category == CashBoxCategory.OpeningBalance))
                return Conflict(new { message = "الرصيد الافتتاحي للخزنة متسجل بالفعل." });

            _context.CashBoxTransactions.Add(new CashBoxTransaction
            {
                Category = CashBoxCategory.OpeningBalance,
                Type = CashBoxType.Income,
                Amount = amount,
                Date = DateTime.Now,
                Notes = "الرصيد النقدي عند بداية استخدام النظام"
            });
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        [HttpGet("report")]
        public async Task<IActionResult> GetReport(
            DateTime? from,
            DateTime? to,
            CashBoxCategory? category = null,
            CashBoxType? type = null,
            int SkipCount = 0,
            int MaxResultCount = 7)
        {
            var startDate = from ?? DateTime.MinValue;
            var endDate = to ?? DateTime.MaxValue;

            var initialCash = await _context.CashBoxTransactions
                .Where(t => t.Category == CashBoxCategory.OpeningBalance)
                .Select(t => (decimal?)t.Amount)
                .FirstOrDefaultAsync();
            var movementsQuery = _context.CashBoxTransactions
                .Where(t => t.Category != CashBoxCategory.OpeningBalance);
            var baseQuery = movementsQuery
                .Where(t => t.Date >= startDate && t.Date <= endDate);

            // 🔹 فلترة بالـ Category
            if (category.HasValue)
                baseQuery = baseQuery.Where(t => t.Category == category.Value);

            // 🔹 فلترة بالـ Type
            if (type.HasValue)
                baseQuery = baseQuery.Where(t => t.Type == type.Value);

            var totalCount = await baseQuery.CountAsync();

            var transactions = await baseQuery
                .OrderByDescending(t => t.Id)
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();

            var openingBalance = await movementsQuery
                .Where(t => t.Date < startDate)
                .Where(t => !category.HasValue || t.Category == category)
                .Where(t => !type.HasValue || t.Type == type)
                .SumAsync(t =>
                    t.Type == CashBoxType.Income ? t.Amount : -t.Amount
                );
            if (!category.HasValue && !type.HasValue)
                openingBalance += initialCash ?? 0;

            var totalIncome = await baseQuery
                .Where(t => t.Type == CashBoxType.Income)
                .SumAsync(t => t.Amount);

            var totalExpense = await baseQuery
                .Where(t => t.Type == CashBoxType.Expense)
                .SumAsync(t => t.Amount);

            var closingBalance = openingBalance + totalIncome - totalExpense;

            return Ok(new
            {
                hasInitialCashBalance = initialCash.HasValue,
                openingBalance,
                totalIncome,
                totalExpense,
                closingBalance,
                totalCount,
                skipCount = SkipCount,
                maxResultCount = MaxResultCount,
                transactions = transactions.Select(t => new
                {
                    t.Id,
                    t.Date,
                    Type = EnumHelper.ToEnumResponse(t.Type),
                    Category = EnumHelper.ToEnumResponse(t.Category),
                    t.Amount,
                    t.Notes
                })
            });
        }

        [HttpPost("expense/other")]
        public async Task<IActionResult> AddExpense(
    [FromBody] CreateExpenseDto dto)
        {
            if (dto.Amount <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب أن يكون المبلغ أكبر من صفر"
                });
            }

            if (string.IsNullOrWhiteSpace(dto.Notes))
            {
                return BadRequest(new
                {
                    message = "يجب إدخال الوصف كملاحظة للمبلغ المصروف"
                });
            }

            var allowedCategories = new[]
            {
        CashBoxCategory.Other,
        CashBoxCategory.Electricity,
        CashBoxCategory.Water,
        CashBoxCategory.Kitchen
    };

            if (!allowedCategories.Contains(dto.Category))
            {
                return BadRequest(new
                {
                    message = "التصنيف غير مسموح به للمصروف"
                });
            }

            var date = dto.Date ?? DateTime.Now;

            if (date.Date > DateTime.Today)
            {
                return BadRequest(new
                {
                    message = "لا يمكن اختيار تاريخ مستقبلي"
                });
            }

            var expense = new CashBoxTransaction
            {
                Date = date,
                Type = CashBoxType.Expense,
                Category = dto.Category,
                Amount = dto.Amount,
                Notes = dto.Notes.Trim()
            };

            _context.CashBoxTransactions.Add(expense);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "تم تسجيل المصروف بنجاح",
                expense
            });
        }


        [HttpPost("income/other")]
        public async Task<IActionResult> AddOtherIncome([FromBody] CreateIncomeDto dto)
        {
            if (dto.Amount <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب أن يكون المبلغ أكبر من صفر"
                });
            }

            if (string.IsNullOrWhiteSpace(dto.Notes))
            {
                return BadRequest(new
                {
                    message = "يجب إدخال الوصف كملاحظة للمبلغ الوارد"
                });
            }

            var income = new CashBoxTransaction
            {
                Date = dto.Date ?? DateTime.Now,
                Type = CashBoxType.Income,

                // دائماً أخرى
                Category = CashBoxCategory.Other,

                Amount = dto.Amount,
                Notes = dto.Notes.Trim()
            };

            _context.CashBoxTransactions.Add(income);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "تم تسجيل الإيراد بنجاح",
                income
            });
        }

        [HttpDelete("other/{id}")]
        public async Task<IActionResult> DeleteLastOtherTransaction(int id)
        {
            var transaction = await _context.CashBoxTransactions
                .FirstOrDefaultAsync(t => t.Id == id);

            if (transaction == null)
            {
                return NotFound(new
                {
                    message = "حركة الخزنة غير موجودة"
                });
            }

            // التصنيفات التي تعتبر حركات مضافة يدويًا
            var manualCategories = new[]
            {
        CashBoxCategory.Other,
        CashBoxCategory.Electricity,
        CashBoxCategory.Water,
        CashBoxCategory.Kitchen
    };

            // السماح بحذف الحركات المضافة يدويًا فقط
            if (!manualCategories.Contains(transaction.Category))
            {
                return BadRequest(new
                {
                    message = "لا يمكن حذف هذه الحركة لأنها مرتبطة بعملية أخرى داخل النظام"
                });
            }

            // الحصول على آخر حركة تمت إضافتها يدويًا
            var lastManualTransaction = await _context.CashBoxTransactions
                .Where(t => manualCategories.Contains(t.Category))
                .OrderByDescending(t => t.Id)
                .FirstOrDefaultAsync();

            if (lastManualTransaction == null || lastManualTransaction.Id != id)
            {
                return BadRequest(new
                {
                    message = "يمكن حذف آخر حركة مضافة يدويًا فقط"
                });
            }

            _context.CashBoxTransactions.Remove(transaction);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = transaction.Type == CashBoxType.Income
                    ? "تم حذف الإيراد بنجاح"
                    : "تم حذف المصروف بنجاح"
            });
        }
    }

}
