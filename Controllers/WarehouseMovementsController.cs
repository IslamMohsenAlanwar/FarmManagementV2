using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.DTOs;
using FarmManagement.API.Enums;
using FarmManagement.API.Models;

namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class WarehouseMovementsController : ControllerBase
    {
        private readonly FarmDbContext _context;

        public WarehouseMovementsController(FarmDbContext context)
        {
            _context = context;
        }

        // =========================
        // صرف صنف لجهة أخرى
        // =========================
        [HttpPost("external-issue")]
        public async Task<IActionResult> CreateExternalIssue(
            [FromBody] CreateExternalIssueDto dto)
        {
            if (dto.WarehouseId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد المخزن"
                });
            }

            if (dto.ItemId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد الصنف"
                });
            }

            if (dto.Quantity <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب أن تكون الكمية أكبر من صفر"
                });
            }

            if (string.IsNullOrWhiteSpace(dto.Destination))
            {
                return BadRequest(new
                {
                    message = "يجب إدخال الجهة المصروف إليها"
                });
            }

            if (string.IsNullOrWhiteSpace(dto.Reason))
            {
                return BadRequest(new
                {
                    message = "يجب إدخال سبب الصرف"
                });
            }

            var warehouseItem = await _context.WarehouseItems
                .Include(w => w.Item)
                .FirstOrDefaultAsync(w =>
                    w.WarehouseId == dto.WarehouseId &&
                    w.ItemId == dto.ItemId);

            if (warehouseItem == null)
            {
                return NotFound(new
                {
                    message = "الصنف غير موجود في المخزن المحدد"
                });
            }

            var allowedItemTypes = new[]
            {
                ItemType.RawMaterial,
                ItemType.Medicine,
                ItemType.ReadyFeed,
                ItemType.FeedMix
            };

            if (!allowedItemTypes.Contains(warehouseItem.Item.ItemType))
            {
                return BadRequest(new
                {
                    message = $"لا يمكن صرف الصنف {warehouseItem.Item.Name} لجهة أخرى"
                });
            }

            if (warehouseItem.Quantity < dto.Quantity)
            {
                return BadRequest(new
                {
                    message =
                        $"الكمية المتاحة من الصنف {warehouseItem.Item.Name} هي " +
                        $"{warehouseItem.Quantity} فقط"
                });
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            try
            {
                warehouseItem.Quantity -= dto.Quantity;
                warehouseItem.Withdrawn += dto.Quantity;

                var movement = new WarehouseStockMovement
                {
                    WarehouseId = dto.WarehouseId,
                    ItemId = dto.ItemId,

                    MovementType = WarehouseMovementType.ExternalIssue,

                    Quantity = dto.Quantity,

                    PricePerKg = warehouseItem.PricePerUnit,
                    TotalPrice = dto.Quantity * warehouseItem.PricePerUnit,

                    Date = dto.Date ?? DateTime.Now,

                    Destination = dto.Destination.Trim(),
                    Reason = dto.Reason.Trim(),
                    Notes = string.IsNullOrWhiteSpace(dto.Notes)
                        ? null
                        : dto.Notes.Trim()
                };

                _context.WarehouseStockMovements.Add(movement);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم صرف الصنف لجهة أخرى بنجاح",

                    movement = new
                    {
                        movement.Id,
                        movement.WarehouseId,
                        movement.ItemId,
                        ItemName = warehouseItem.Item.Name,

                        MovementType =
                            EnumHelper.ToEnumResponse(movement.MovementType),

                        movement.Quantity,
                        movement.PricePerKg,
                        movement.TotalPrice,
                        movement.Date,
                        movement.Destination,
                        movement.Reason,
                        movement.Notes,

                        RemainingQuantity = warehouseItem.Quantity
                    }
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "حدث خطأ أثناء صرف الصنف",
                    details = ex.Message
                });
            }
        }





        // =========================
        // مرتجع الموردين
        // =========================

        [HttpPost("supplier-return")]
        public async Task<IActionResult> CreateSupplierReturn(
    [FromBody] CreateSupplierReturnDto dto)
        {
            // =========================
            // Validation
            // =========================

            if (dto.WarehouseId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد المخزن"
                });
            }

            if (dto.TraderId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد المورد"
                });
            }

            if (dto.ItemId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد الصنف"
                });
            }

            if (dto.Quantity <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب أن تكون كمية المرتجع أكبر من صفر"
                });
            }

            if (dto.PricePerKg <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب أن يكون سعر المرتجع أكبر من صفر"
                });
            }

            if (string.IsNullOrWhiteSpace(dto.Reason))
            {
                return BadRequest(new
                {
                    message = "يجب إدخال سبب المرتجع"
                });
            }

            if (!Enum.IsDefined(
                    typeof(SupplierReturnSettlementType),
                    dto.SettlementType))
            {
                return BadRequest(new
                {
                    message = "طريقة تسوية المرتجع غير صحيحة"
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

            // =========================
            // المورد
            // =========================

            var trader = await _context.Traders
                .FirstOrDefaultAsync(t =>
                    t.Id == dto.TraderId &&
                    t.Type == TraderType.مورد);

            if (trader == null)
            {
                return BadRequest(new
                {
                    message = "المورد غير موجود"
                });
            }

            // =========================
            // الصنف داخل المخزن
            // =========================

            var warehouseItem = await _context.WarehouseItems
                .Include(w => w.Item)
                .FirstOrDefaultAsync(w =>
                    w.WarehouseId == dto.WarehouseId &&
                    w.ItemId == dto.ItemId);

            if (warehouseItem == null)
            {
                return NotFound(new
                {
                    message = "الصنف غير موجود في المخزن المحدد"
                });
            }

            var allowedItemTypes = new[]
            {
        ItemType.RawMaterial,
        ItemType.Medicine,
        ItemType.ReadyFeed
    };

            if (!allowedItemTypes.Contains(warehouseItem.Item.ItemType))
            {
                return BadRequest(new
                {
                    message =
                        $"لا يمكن عمل مرتجع مورد للصنف {warehouseItem.Item.Name}"
                });
            }

            if (warehouseItem.Quantity < dto.Quantity)
            {
                return BadRequest(new
                {
                    message =
                        $"الكمية المتاحة من الصنف {warehouseItem.Item.Name} هي " +
                        $"{warehouseItem.Quantity} فقط"
                });
            }

            var totalPrice = dto.Quantity * dto.PricePerKg;
            var previousTraderBalance = trader.Balance;

            // في خصم المديونية لا نسمح بتجاوز رصيد المورد
            if (dto.SettlementType ==
                    SupplierReturnSettlementType.ReduceSupplierDebt &&
                totalPrice > trader.Balance)
            {
                return BadRequest(new
                {
                    message =
                        $"قيمة المرتجع ({totalPrice}) أكبر من مديونية المورد الحالية " +
                        $"({trader.Balance})"
                });
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            try
            {
                // =========================
                // 1) خصم الكمية من المخزن
                // =========================

                warehouseItem.Quantity -= dto.Quantity;
                warehouseItem.Withdrawn += dto.Quantity;

                // =========================
                // 2) تسجيل حركة المخزن
                // =========================

                var movement = new WarehouseStockMovement
                {
                    WarehouseId = dto.WarehouseId,
                    ItemId = dto.ItemId,
                    TraderId = dto.TraderId,

                    MovementType = WarehouseMovementType.SupplierReturn,
                    SettlementType = dto.SettlementType,

                    Quantity = dto.Quantity,
                    PricePerKg = dto.PricePerKg,
                    TotalPrice = totalPrice,

                    Date = date,

                    Reason = dto.Reason.Trim(),

                    Notes = string.IsNullOrWhiteSpace(dto.Notes)
                        ? null
                        : dto.Notes.Trim()
                };

                _context.WarehouseStockMovements.Add(movement);

                // =========================
                // 3) التسوية المالية
                // =========================

                string ledgerNotes;

                switch (dto.SettlementType)
                {
                    // =========================
                    // خصم من مديونية المورد
                    // =========================
                    case SupplierReturnSettlementType.ReduceSupplierDebt:

                        trader.Balance -= totalPrice;

                        ledgerNotes =
                            dto.Notes ??
                            $"مرتجع مشتريات للصنف {warehouseItem.Item.Name} - " +
                            "خصم من مديونية المورد";

                        _context.TraderLedgers.Add(new TraderLedger
                        {
                            TraderId = trader.Id,
                            Date = date,

                            Debit = 0,
                            Credit = totalPrice,

                            Balance = trader.Balance,
                            Notes = ledgerNotes
                        });

                        break;

                    // =========================
                    // استرداد نقدي إلى الخزنة
                    // =========================
                    case SupplierReturnSettlementType.CashRefund:

                        // رصيد المورد لا يتغير؛ لأن المورد أعاد المبلغ نقدًا
                        ledgerNotes =
                            dto.Notes ??
                            $"مرتجع مشتريات للصنف {warehouseItem.Item.Name} - " +
                            "استرداد نقدي";

                        _context.TraderLedgers.Add(new TraderLedger
                        {
                            TraderId = trader.Id,
                            Date = date,

                            Debit = 0,
                            Credit = totalPrice,

                            Balance = trader.Balance,
                            Notes = ledgerNotes
                        });

                        _context.CashBoxTransactions.Add(
                            new CashBoxTransaction
                            {
                                Date = date,
                                Type = CashBoxType.Income,
                                Category = CashBoxCategory.PurchaseReturn,
                                Amount = totalPrice,

                                Notes =
                                    $"استرداد نقدي من المورد {trader.Name} " +
                                    $"مقابل مرتجع الصنف {warehouseItem.Item.Name}",

                                TraderId = trader.Id,
                                WarehouseId = dto.WarehouseId
                            }
                        );

                        break;

                    // =========================
                    // رصيد دائن لصالح المزرعة
                    // =========================
                    case SupplierReturnSettlementType.SupplierCredit:

                        // يمكن أن يصبح الرصيد سالبًا
                        trader.Balance -= totalPrice;

                        ledgerNotes =
                            dto.Notes ??
                            $"مرتجع مشتريات للصنف {warehouseItem.Item.Name} - " +
                            "رصيد دائن لصالح المزرعة";

                        _context.TraderLedgers.Add(new TraderLedger
                        {
                            TraderId = trader.Id,
                            Date = date,

                            Debit = 0,
                            Credit = totalPrice,

                            Balance = trader.Balance,
                            Notes = ledgerNotes
                        });

                        break;

                    default:
                        await transaction.RollbackAsync();

                        return BadRequest(new
                        {
                            message = "طريقة تسوية المرتجع غير مدعومة"
                        });
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم تسجيل مرتجع المورد بنجاح",

                    movement = new
                    {
                        movement.Id,
                        movement.WarehouseId,
                        movement.ItemId,

                        ItemName = warehouseItem.Item.Name,

                        movement.TraderId,
                        TraderName = trader.Name,

                        MovementType =
                            EnumHelper.ToEnumResponse(movement.MovementType),

                        SettlementType =
                            movement.SettlementType.HasValue
                                ? EnumHelper.ToEnumResponse(
                                    movement.SettlementType.Value)
                                : null,

                        movement.Quantity,
                        movement.PricePerKg,
                        movement.TotalPrice,
                        movement.Date,
                        movement.Reason,
                        movement.Notes,

                        RemainingQuantity = warehouseItem.Quantity,

                        PreviousTraderBalance = previousTraderBalance,
                        CurrentTraderBalance = trader.Balance,

                        CashBoxAffected =
                            dto.SettlementType ==
                            SupplierReturnSettlementType.CashRefund
                    }
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "حدث خطأ أثناء تسجيل مرتجع المورد",
                    details = ex.Message
                });
            }
        }


        // =========================
        // تسجيل صنف تالف
        // =========================
        [HttpPost("damage")]
        public async Task<IActionResult> CreateDamage(
            [FromBody] CreateWarehouseDamageDto dto)
        {
            if (dto.WarehouseId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد المخزن"
                });
            }

            if (dto.ItemId <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب تحديد الصنف"
                });
            }

            if (dto.Quantity <= 0)
            {
                return BadRequest(new
                {
                    message = "يجب أن تكون كمية التالف أكبر من صفر"
                });
            }

            if (string.IsNullOrWhiteSpace(dto.Reason))
            {
                return BadRequest(new
                {
                    message = "يجب إدخال سبب التلف"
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

            var warehouseItem = await _context.WarehouseItems
                .Include(w => w.Item)
                .FirstOrDefaultAsync(w =>
                    w.WarehouseId == dto.WarehouseId &&
                    w.ItemId == dto.ItemId);

            if (warehouseItem == null)
            {
                return NotFound(new
                {
                    message = "الصنف غير موجود في المخزن المحدد"
                });
            }

            var allowedItemTypes = new[]
            {
        ItemType.RawMaterial,
        ItemType.Medicine,
        ItemType.ReadyFeed
    };

            if (!allowedItemTypes.Contains(warehouseItem.Item.ItemType))
            {
                return BadRequest(new
                {
                    message =
                        $"لا يمكن تسجيل الصنف {warehouseItem.Item.Name} كتالف"
                });
            }

            if (warehouseItem.Quantity < dto.Quantity)
            {
                return BadRequest(new
                {
                    message =
                        $"الكمية المتاحة من الصنف {warehouseItem.Item.Name} هي " +
                        $"{warehouseItem.Quantity} فقط"
                });
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            try
            {
                // خصم كمية التالف من المخزن
                warehouseItem.Quantity -= dto.Quantity;
                warehouseItem.Withdrawn += dto.Quantity;

                var movement = new WarehouseStockMovement
                {
                    WarehouseId = dto.WarehouseId,
                    ItemId = dto.ItemId,

                    MovementType = WarehouseMovementType.Damage,
                    SettlementType = null,

                    Quantity = dto.Quantity,

                    PricePerKg = warehouseItem.PricePerUnit,
                    TotalPrice = dto.Quantity * warehouseItem.PricePerUnit,

                    Date = date,

                    TraderId = null,
                    Destination = null,

                    Reason = dto.Reason.Trim(),

                    Notes = string.IsNullOrWhiteSpace(dto.Notes)
                        ? null
                        : dto.Notes.Trim()
                };

                _context.WarehouseStockMovements.Add(movement);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "تم تسجيل التالف وخصم الكمية من المخزن بنجاح",

                    movement = new
                    {
                        movement.Id,
                        movement.WarehouseId,
                        movement.ItemId,

                        ItemName = warehouseItem.Item.Name,

                        MovementType =
                            EnumHelper.ToEnumResponse(movement.MovementType),

                        movement.Quantity,
                        movement.PricePerKg,
                        movement.TotalPrice,
                        movement.Date,
                        movement.Reason,
                        movement.Notes,

                        RemainingQuantity = warehouseItem.Quantity
                    }
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "حدث خطأ أثناء تسجيل التالف",
                    details = ex.Message
                });
            }
        }




        // =========================
        // عرض الحركات
        // =========================


        [HttpGet]
        public async Task<IActionResult> GetAll(
            int SkipCount = 0,
            int MaxResultCount = 7)
        {
            var query = _context.WarehouseStockMovements
                .Include(w => w.Item)
                .Include(w => w.Trader)
                .OrderByDescending(w => w.Id);

            var totalCount = await query.CountAsync();

            var movements = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .Select(w => new
                {
                    w.Id,

                    w.Date,

                    MovementType =
                        EnumHelper.ToEnumResponse(w.MovementType),

                    SettlementType = w.SettlementType.HasValue
                        ? EnumHelper.ToEnumResponse(w.SettlementType.Value)
                        : null,

                    Warehouse = new
                    {
                        w.WarehouseId
                    },

                    Item = new
                    {
                        w.ItemId,
                        w.Item.Name
                    },

                    Trader = w.TraderId == null
                        ? null
                        : new
                        {
                            w.TraderId,
                            Name = w.Trader!.Name
                        },

                    w.Quantity,
                    w.PricePerKg,
                    w.TotalPrice,

                    w.Destination,
                    w.Reason,
                    w.Notes
                })
                .ToListAsync();

            return Ok(new
            {
                TotalCount = totalCount,
                Movements = movements
            });
        }
    }
}