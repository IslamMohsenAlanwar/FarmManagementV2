using FarmManagement.API.DTOs;
using FarmManagement.API.Enums;
using FarmManagement.API.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FarmManagement.API.Controllers
{
    public partial class WarehouseController
    {
        private const string PurchaseLedgerNote = "فاتورة توريد للمخزن الرئيسي";

        [HttpGet("transaction/latest/{warehouseId:int}")]
        public async Task<IActionResult> GetLatestPurchase(int warehouseId)
        {
            var latest = await LatestPurchaseLine(warehouseId);
            if (latest == null) return NoContent();
            var batch = await ResolvePurchase(latest);
            if (batch == null)
                return Conflict(new { message = "مش ممكن تحديد كل بنود وحساب آخر توريد قديم بشكل مؤكد." });

            return Ok(new
            {
                ReferenceId = latest.Id,
                latest.WarehouseId,
                latest.TraderId,
                latest.Date,
                PaidAmount = batch.Ledger.Credit,
                Items = batch.Lines.Select(t => new { t.ItemId, t.Quantity, t.PricePerKg })
            });
        }

        [HttpPut("transaction/latest/{warehouseId:int}/{referenceId:int}")]
        public async Task<IActionResult> UpdateLatestPurchase(int warehouseId, int referenceId, WarehouseTransactionCreateDto dto)
        {
            var error = ValidatePurchase(dto);
            if (error != null) return BadRequest(new { message = error });
            if (dto.WarehouseId != warehouseId)
                return BadRequest(new { message = "التعديل لازم يكون في نفس مخزن التوريد." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var latest = await LatestPurchaseLine(warehouseId);
            if (latest == null || latest.Id != referenceId)
                return Conflict(new { message = "بيانات آخر توريد اتغيرت. افتحه من جديد قبل الحفظ." });

            var batch = await ResolvePurchase(latest);
            if (batch == null)
                return Conflict(new { message = "مش ممكن تحديد كل بنود وحساب التوريد القديم بشكل مؤكد." });

            var ledger = batch.Ledger;
            var oldSupplier = await _context.Traders.FindAsync(ledger.TraderId);
            var supplier = await _context.Traders.FindAsync(dto.TraderId);
            if (oldSupplier == null || supplier == null || supplier.Type != TraderType.مورد || !await HasValidPurchaseItems(dto))
                return BadRequest(new { message = "اختار مورد وأصناف توريد صحيحة." });

            var date = dto.Date ?? latest.Date;
            var cash = await _context.CashBoxTransactions.FirstOrDefaultAsync(t => t.PurchaseLedgerId == ledger.Id);
            if (cash == null && ledger.Credit > 0)
            {
                var legacyMatches = await _context.CashBoxTransactions.Where(t =>
                    t.PurchaseLedgerId == null && t.EggSaleId == null && t.ChickenSaleId == null && t.LitterSaleId == null &&
                    t.Type == CashBoxType.Expense && t.Category == CashBoxCategory.Purchase &&
                    t.Date == ledger.Date && t.Amount == ledger.Credit && t.TraderId == ledger.TraderId &&
                    t.WarehouseId == warehouseId).Take(2).ToListAsync();
                if (legacyMatches.Count != 1 || await _context.TraderLedgers.AnyAsync(l =>
                    l.Id != ledger.Id && l.TraderId == ledger.TraderId && l.Date == ledger.Date &&
                    l.Credit == ledger.Credit))
                    return Conflict(new { message = "مش ممكن تحديد دفعة الخزنة القديمة للتوريد بشكل مؤكد." });
                cash = legacyMatches[0];
            }

            var previous = batch.Lines.GroupBy(t => t.ItemId)
                .ToDictionary(g => g.Key, g => g.Sum(t => t.Quantity));
            var updated = dto.Items.ToDictionary(t => t.ItemId);
            var itemIds = previous.Keys.Union(updated.Keys).ToArray();
            var stockRows = await _context.WarehouseItems.Where(w =>
                w.WarehouseId == warehouseId && itemIds.Contains(w.ItemId)).ToListAsync();
            var batchIds = batch.Lines.Select(t => t.Id).ToArray();

            foreach (var itemId in itemIds)
            {
                var trackedRows = stockRows.Where(w => w.ItemId == itemId).Take(2).ToList();
                var row = trackedRows.FirstOrDefault();
                updated.TryGetValue(itemId, out var line);
                var originalQuantity = previous.GetValueOrDefault(itemId);
                if (trackedRows.Count > 1 || (row == null && originalQuantity > 0))
                    return Conflict(new { message = "أرصدة بعض أصناف التوريد محتاجة مراجعة قبل التعديل." });

                var resultingQuantity = (row?.Quantity ?? 0) - originalQuantity + (line?.Quantity ?? 0);
                if (resultingQuantity < 0)
                    return BadRequest(new { message = "الكمية الجديدة أقل من اللي اتصرف من المخزون لأحد الأصناف." });
                if (resultingQuantity >= 1_000_000_000_000m)
                    return BadRequest(new { message = "كمية أحد الأصناف أكبر من الحد المدعوم." });

                if (row == null)
                {
                    row = new WarehouseItem { WarehouseId = warehouseId, ItemId = itemId };
                    _context.WarehouseItems.Add(row);
                }
                row.Quantity = resultingQuantity;
                var otherPrice = await _context.WarehouseTransactions.Where(t =>
                        t.WarehouseId == warehouseId && t.ItemId == itemId && !batchIds.Contains(t.Id) &&
                        (t.TransactionType == "Purchase" || t.TransactionType == "OpeningBalance"))
                    .OrderByDescending(t => t.Id).Select(t => new { t.Id, t.PricePerKg }).FirstOrDefaultAsync();
                if (originalQuantity > 0 && otherPrice?.Id > latest.Id)
                    continue; // A later opening-balance entry already set the unit price.
                if (line != null)
                    row.PricePerUnit = line.PricePerKg;
                else if (otherPrice != null)
                    row.PricePerUnit = otherPrice.PricePerKg;
                else if (resultingQuantity == 0)
                    row.PricePerUnit = 0;
                else
                    return Conflict(new { message = "مش ممكن تحديد سعر مخزون الصنف بعد حذفه من التوريد." });
            }

            var total = dto.Items.Sum(PurchaseLineTotal);
            var oldNet = ledger.Debit - ledger.Credit;
            var newNet = total - dto.PaidAmount;
            var oldSupplierId = ledger.TraderId;
            var oldSuffix = _context.TraderLedgers.Where(l => l.TraderId == oldSupplierId && l.Id > ledger.Id);
            if (supplier.Id == oldSupplierId)
            {
                var difference = newNet - oldNet;
                await oldSuffix.ExecuteUpdateAsync(set => set.SetProperty(l => l.Balance, l => l.Balance + difference));
                supplier.Balance += difference;
                ledger.Balance += difference;
            }
            else
            {
                var previousBalance = await _context.TraderLedgers.Where(l => l.TraderId == supplier.Id && l.Id < ledger.Id)
                    .OrderByDescending(l => l.Id).Select(l => l.Balance).FirstOrDefaultAsync();
                await oldSuffix.ExecuteUpdateAsync(set => set.SetProperty(l => l.Balance, l => l.Balance - oldNet));
                await _context.TraderLedgers.Where(l => l.TraderId == supplier.Id && l.Id > ledger.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(l => l.Balance, l => l.Balance + newNet));
                oldSupplier.Balance -= oldNet;
                supplier.Balance += newNet;
                ledger.Balance = previousBalance + newNet;
            }

            ledger.TraderId = supplier.Id;
            ledger.Date = date;
            ledger.Debit = total;
            ledger.Credit = dto.PaidAmount;
            if (dto.PaidAmount > 0)
            {
                if (cash == null)
                {
                    cash = new CashBoxTransaction { Type = CashBoxType.Expense, Category = CashBoxCategory.Purchase };
                    _context.CashBoxTransactions.Add(cash);
                }
                cash.PurchaseLedgerId = ledger.Id;
                cash.TraderId = supplier.Id;
                cash.WarehouseId = warehouseId;
                cash.Date = date;
                cash.Amount = dto.PaidAmount;
                cash.Notes = $"دفع لـ {supplier.Name}";
            }
            else if (cash != null)
            {
                _context.CashBoxTransactions.Remove(cash);
            }

            _context.WarehouseTransactions.RemoveRange(batch.Lines);
            _context.WarehouseTransactions.AddRange(dto.Items.Select(line => new WarehouseTransaction
            {
                WarehouseId = warehouseId, TraderId = supplier.Id, ItemId = line.ItemId,
                Quantity = line.Quantity, PricePerKg = line.PricePerKg, TotalPrice = PurchaseLineTotal(line),
                Date = date, TransactionType = "Purchase", PurchaseLedgerId = ledger.Id
            }));
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        private Task<WarehouseTransaction?> LatestPurchaseLine(int warehouseId) =>
            _context.WarehouseTransactions.Where(t => t.WarehouseId == warehouseId && t.TransactionType == "Purchase")
                .OrderByDescending(t => t.Id).FirstOrDefaultAsync();

        private async Task<PurchaseBatch?> ResolvePurchase(WarehouseTransaction last)
        {
            var query = _context.WarehouseTransactions.Where(t => t.WarehouseId == last.WarehouseId &&
                t.TransactionType == "Purchase");
            var lines = await (last.PurchaseLedgerId.HasValue
                ? query.Where(t => t.PurchaseLedgerId == last.PurchaseLedgerId)
                : query.Where(t => t.PurchaseLedgerId == null && t.TraderId == last.TraderId && t.Date == last.Date))
                .OrderBy(t => t.Id).ToListAsync();
            if (last.PurchaseLedgerId is int ledgerId)
            {
                var linked = await _context.TraderLedgers.FindAsync(ledgerId);
                return linked == null ? null : new PurchaseBatch(lines, linked);
            }

            var candidates = await _context.TraderLedgers.Where(l =>
                l.TraderId == last.TraderId && l.Date == last.Date && l.Notes == PurchaseLedgerNote &&
                !_context.WarehouseTransactions.Any(w => w.PurchaseLedgerId == l.Id))
                .Take(2).ToListAsync();
            if (candidates.Count != 1 || candidates[0].Debit != lines.Sum(t => t.TotalPrice) ||
                await _context.WarehouseTransactions.AnyAsync(t => t.WarehouseId != last.WarehouseId &&
                    t.TransactionType == "Purchase" && t.PurchaseLedgerId == null &&
                    t.TraderId == last.TraderId && t.Date == last.Date))
                return null;
            return new PurchaseBatch(lines, candidates[0]);
        }

        private static string? ValidatePurchase(WarehouseTransactionCreateDto dto)
        {
            const decimal limit = 1_000_000_000_000m;
            if (dto.Items is not { Count: > 0 } || dto.Items.Any(i => i is null || i.ItemId <= 0 ||
                i.Quantity <= 0 || i.Quantity >= limit || i.PricePerKg < 0 || i.PricePerKg >= limit ||
                decimal.Round(i.Quantity, 6) != i.Quantity || decimal.Round(i.PricePerKg, 6) != i.PricePerKg) ||
                dto.Items.Select(i => i.ItemId).Distinct().Count() != dto.Items.Count ||
                dto.PaidAmount < 0 || dto.PaidAmount >= limit || decimal.Round(dto.PaidAmount, 6) != dto.PaidAmount ||
                dto.Date?.Date > DateTime.Today || dto.Items.Sum(PurchaseLineTotal) >= limit)
                return "راجع تاريخ التوريد والأصناف والكميات والأسعار والمبلغ المدفوع.";
            return null;
        }

        private async Task<bool> HasValidPurchaseItems(WarehouseTransactionCreateDto dto)
        {
            var ids = dto.Items.Select(i => i.ItemId).ToArray();
            return await _context.Items.CountAsync(i => ids.Contains(i.Id) && (i.ItemType == ItemType.RawMaterial ||
                i.ItemType == ItemType.Medicine || i.ItemType == ItemType.ReadyFeed)) == ids.Length;
        }

        private static decimal PurchaseLineTotal(WarehouseTransactionItemDto line) =>
            decimal.Round(line.Quantity * line.PricePerKg, 6, MidpointRounding.AwayFromZero);

        private sealed record PurchaseBatch(List<WarehouseTransaction> Lines, TraderLedger Ledger);
    }
}
