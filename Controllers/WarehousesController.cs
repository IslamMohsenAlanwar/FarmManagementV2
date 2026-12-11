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
    public partial class WarehouseController : ControllerBase
    {
        private readonly FarmDbContext _context;

        public WarehouseController(FarmDbContext context)
        {
            _context = context;
        }


        // CRUD Warehouses


        [HttpPost]
        public async Task<ActionResult> CreateWarehouse(WarehouseCreateDto dto)
        {
            var farm = await _context.Farms.FindAsync(dto.FarmId);
            if (farm == null) return BadRequest("المزرعة غير موجودة");

            var exists = await _context.Warehouses.AnyAsync(w => w.FarmId == dto.FarmId);
            if (exists) return BadRequest("هذه المزرعة تمتلك مخزناً بالفعل.");

            var warehouse = new Warehouse
            {
                Name = dto.Name,
                FarmId = dto.FarmId
            };

            _context.Warehouses.Add(warehouse);
            await _context.SaveChangesAsync();

            return Ok(new { message = "تم إنشاء المخزن بنجاح", warehouse.Id, warehouse.Name });
        }

        [HttpGet]
        public async Task<ActionResult> GetWarehouses()
        {
            var warehouses = await _context.Warehouses
                .Include(w => w.Farm)
                .Select(w => new { w.Id, w.Name, FarmName = w.Farm.Name })
                .ToListAsync();

            return Ok(warehouses);
        }

        [HttpPut("{id}")]
        public async Task<ActionResult> UpdateWarehouse(int id, WarehouseUpdateDto dto)
        {
            var warehouse = await _context.Warehouses.FindAsync(id);
            if (warehouse == null) return NotFound("المخزن غير موجود");

            warehouse.Name = dto.Name;

            await _context.SaveChangesAsync();

            return Ok(new { message = "تم تحديث المخزن بنجاح", warehouse.Id, warehouse.Name });
        }


        [HttpDelete("{id}")]
        public async Task<ActionResult> DeleteWarehouse(int id)
        {
            var warehouse = await _context.Warehouses.FindAsync(id);
            if (warehouse == null) return NotFound("المخزن غير موجود");

            if (await _context.WarehouseItems.AnyAsync(wi => wi.WarehouseId == id))
                return BadRequest("لا يمكن حذف المخزن لأنه يحتوي على أصناف.");

            if (await _context.WarehouseTransactions.AnyAsync(t => t.WarehouseId == id))
                return BadRequest("لا يمكن حذف المخزن لوجود حركات مسجلة عليه.");

            _context.Warehouses.Remove(warehouse);
            await _context.SaveChangesAsync();
            return Ok(new { message = "تم حذف المخزن بنجاح" });
        }

        // Warehouse Transactions (Purchases Only)


        [HttpPost("transaction")]
        public async Task<ActionResult> AddWarehouseTransaction(WarehouseTransactionCreateDto dto)
        {
            var error = ValidatePurchase(dto);
            if (error != null) return BadRequest(new { message = error });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var trader = await _context.Traders.FindAsync(dto.TraderId);
            if (trader == null || trader.Type != TraderType.مورد)
                return BadRequest("يجب اختيار تاجر من نوع مورد.");

            var date = dto.Date ?? DateTime.Now;
            if (date.Date > DateTime.Today)
                return BadRequest("لا يمكن اختيار تاريخ مستقبلي.");

            if (!await _context.Warehouses.AnyAsync(w => w.Id == dto.WarehouseId) || !await HasValidPurchaseItems(dto))
                return BadRequest(new { message = "اختار مخزن وأصناف توريد صحيحة." });

            try
            {
                decimal totalInvoiceAmount = 0;
                var ledgerEntry = new TraderLedger();

                // =========================
                // تحديث المخزن وتسجيل حركة كل صنف
                // =========================
                foreach (var itemDto in dto.Items)
                {
                    var totalPrice = PurchaseLineTotal(itemDto);
                    totalInvoiceAmount += totalPrice;

                    var warehouseTrans = new WarehouseTransaction
                    {
                        WarehouseId = dto.WarehouseId,
                        TraderId = dto.TraderId,
                        ItemId = itemDto.ItemId,
                        Quantity = itemDto.Quantity,
                        PricePerKg = itemDto.PricePerKg,
                        TotalPrice = totalPrice,
                        Date = date,
                        TransactionType = "Purchase",
                        PurchaseLedger = ledgerEntry
                    };
                    _context.WarehouseTransactions.Add(warehouseTrans);

                    var warehouseItem = await _context.WarehouseItems
                        .FirstOrDefaultAsync(x => x.WarehouseId == dto.WarehouseId && x.ItemId == itemDto.ItemId);

                    if (warehouseItem == null)
                    {
                        _context.WarehouseItems.Add(new WarehouseItem
                        {
                            WarehouseId = dto.WarehouseId,
                            ItemId = itemDto.ItemId,
                            Quantity = itemDto.Quantity,
                            PricePerUnit = itemDto.PricePerKg,
                            Withdrawn = 0
                        });
                    }
                    else
                    {
                        warehouseItem.Quantity += itemDto.Quantity;
                        warehouseItem.PricePerUnit = itemDto.PricePerKg;
                    }
                }

                // =========================
                // تسجيل المدفوع في الخزنة
                // =========================
                if (dto.PaidAmount > 0)
                {
                    var cashBoxEntry = new CashBoxTransaction
                    {
                        Date = date,
                        Type = CashBoxType.Expense,
                        Category = CashBoxCategory.Purchase,
                        Amount = dto.PaidAmount,
                        Notes = $"دفع لـ {trader.Name}",
                        TraderId = trader.Id,
                        WarehouseId = dto.WarehouseId,
                        PurchaseLedger = ledgerEntry
                    };
                    _context.CashBoxTransactions.Add(cashBoxEntry);
                }

                // =========================
                // تحديث Ledger التاجر
                // =========================
                var lastLedger = await _context.TraderLedgers
                    .Where(l => l.TraderId == trader.Id)
                    .OrderByDescending(l => l.Id)
                    .FirstOrDefaultAsync();

                decimal previousBalance = lastLedger?.Balance ?? 0;
                decimal newBalance = previousBalance + totalInvoiceAmount - dto.PaidAmount;

                trader.Balance = newBalance;

                ledgerEntry.TraderId = trader.Id;
                ledgerEntry.Date = date;
                ledgerEntry.Debit = totalInvoiceAmount;
                ledgerEntry.Credit = dto.PaidAmount;
                ledgerEntry.Balance = newBalance;
                ledgerEntry.Notes = PurchaseLedgerNote;
                _context.TraderLedgers.Add(ledgerEntry);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم تسجيل التوريد بنجاح",
                    totalInvoice = totalInvoiceAmount,
                    paid = dto.PaidAmount,
                    remaining = totalInvoiceAmount - dto.PaidAmount,
                    currentTraderBalance = newBalance
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "حدث خطأ أثناء حفظ العملية", error = ex.Message });
            }
        }



        [HttpPost("opening-balance")]
public async Task<ActionResult> AddOpeningBalance(
    WarehouseOpeningBalanceDto dto)
{
    var warehouse = await _context.Warehouses
        .FindAsync(dto.WarehouseId);

    if (warehouse == null)
        return BadRequest("المخزن غير موجود.");

    if (dto.Items == null || !dto.Items.Any())
        return BadRequest("يجب إضافة صنف واحد على الأقل.");

    var date = dto.Date ?? DateTime.Now;

    if (date.Date > DateTime.Today)
        return BadRequest("لا يمكن اختيار تاريخ مستقبلي.");

    await using var transaction =
        await _context.Database.BeginTransactionAsync();

    try
    {
        decimal totalOpeningValue = 0;

        foreach (var itemDto in dto.Items)
        {
            if (itemDto.Quantity <= 0)
            {
                return BadRequest(new
                {
                    message =
                        $"يجب أن تكون كمية الصنف رقم {itemDto.ItemId} أكبر من صفر."
                });
            }

            if (itemDto.PricePerKg < 0)
            {
                return BadRequest(new
                {
                    message =
                        $"سعر الكيلو للصنف رقم {itemDto.ItemId} لا يمكن أن يكون سالبًا."
                });
            }

            var item = await _context.Items
                .FindAsync(itemDto.ItemId);

            if (item == null)
            {
                return BadRequest(new
                {
                    message = $"الصنف رقم {itemDto.ItemId} غير موجود."
                });
            }

            var totalPrice =
                itemDto.Quantity * itemDto.PricePerKg;

            totalOpeningValue += totalPrice;

            var warehouseItem = await _context.WarehouseItems
                .FirstOrDefaultAsync(x =>
                    x.WarehouseId == dto.WarehouseId &&
                    x.ItemId == itemDto.ItemId);

            if (warehouseItem == null)
            {
                warehouseItem = new WarehouseItem
                {
                    WarehouseId = dto.WarehouseId,
                    ItemId = itemDto.ItemId,
                    Quantity = itemDto.Quantity,
                    PricePerUnit = itemDto.PricePerKg,
                    Withdrawn = 0
                };

                _context.WarehouseItems.Add(warehouseItem);
            }
            else
            {
                warehouseItem.Quantity += itemDto.Quantity;
                warehouseItem.PricePerUnit = itemDto.PricePerKg;
            }

            var warehouseTransaction = new WarehouseTransaction
            {
                WarehouseId = dto.WarehouseId,
                ItemId = itemDto.ItemId,
                Quantity = itemDto.Quantity,
                PricePerKg = itemDto.PricePerKg,
                TotalPrice = totalPrice,
                Date = date,
                TransactionType = "OpeningBalance",

                // لا يوجد مورد في الرصيد الافتتاحي
                TraderId = null
            };

            _context.WarehouseTransactions.Add(
                warehouseTransaction);
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return Ok(new
        {
            message = "تم تسجيل الرصيد الافتتاحي بنجاح.",
            warehouseId = dto.WarehouseId,
            totalOpeningValue =
                Math.Round(totalOpeningValue, 2)
        });
    }
    catch (Exception ex)
    {
        await transaction.RollbackAsync();

        return BadRequest(new
        {
            message = "حدث خطأ أثناء تسجيل الرصيد الافتتاحي.",
            error = ex.Message
        });
    }
}




        [HttpGet("{warehouseId}/items")]
        public async Task<ActionResult> GetWarehouseItems(
        int warehouseId,
        [FromQuery] int SkipCount = 0,
        [FromQuery] int MaxResultCount = 7,
        [FromQuery] string? search = null)
        {
            var query = _context.WarehouseItems
                .Include(wi => wi.Item)
                .Include(wi => wi.Warehouse)
                .Where(wi => wi.WarehouseId == warehouseId &&
                             wi.Item.ItemType != ItemType.Egg);

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(wi =>
                    wi.Item.Name.Contains(search));
            }

            var totalCount = await query.CountAsync();

            var items = await query
                .OrderByDescending(wi => wi.Id)
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .Select(wi => new WarehouseItemDto
                {
                    Id = wi.Id,
                    WarehouseId = wi.WarehouseId,
                    WarehouseName = wi.Warehouse.Name,

                    ItemId = wi.ItemId,
                    ItemName = wi.Item.Name,

                    Quantity = Math.Round(wi.Quantity, 3),
                    Withdrawn = Math.Round(wi.Withdrawn, 3),

                    PricePerUnit = Math.Round(wi.PricePerUnit, 2),

                    TotalValue = Math.Round(wi.Quantity * wi.PricePerUnit, 2),
                    RemainingQuantity = Math.Round(wi.Quantity - wi.Withdrawn, 3),

                    EggQuality = null
                })
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                Items = items
            });
        }
    }
}
