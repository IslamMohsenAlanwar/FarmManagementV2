using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FarmManagement.API.Data;
using FarmManagement.API.Models;
using FarmManagement.API.DTOs;

namespace FarmManagement.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class FeedMixController : ControllerBase
    {
        private readonly FarmDbContext _context;

        public FeedMixController(FarmDbContext context)
        {
            _context = context;
        }

        // GET: api/feedmix

        [HttpGet]
        public async Task<ActionResult> GetFeedMixes(
    int SkipCount = 0,
    int MaxResultCount = 7,
    int? farmId = null)
        {
            var query = _context.FeedMixes
                .Include(fm => fm.FeedType)
                .Include(fm => fm.Details)
                    .ThenInclude(d => d.Item)
                .OrderByDescending(fm => fm.Id);

            var totalCount = await query.CountAsync();

            var feedMixesList = await query
                .Skip(SkipCount)
                .Take(MaxResultCount)
                .ToListAsync();
            var candidateIds = feedMixesList
                .Where(mix => mix.Quantity == mix.TotalWeight).Select(mix => mix.Id).ToArray();
            var editableIds = (await _context.FeedMixes.Where(mix => candidateIds.Contains(mix.Id) &&
                (!farmId.HasValue || _context.Warehouses.Any(w => w.Id == mix.WarehouseId && w.FarmId == farmId)) &&
                !_context.FeedMixes.Any(other => other.WarehouseId == mix.WarehouseId && other.Id > mix.Id))
                .Select(mix => mix.Id).ToListAsync()).ToHashSet();

            var result = feedMixesList.Select(fm => new FeedMixDto
            {
                Id = fm.Id,
                CanEdit = editableIds.Contains(fm.Id),
                Name = $"{fm.FeedType.Name} - خلطة جاهزة",
                TotalWeight = fm.TotalWeight,
                TotalPrice = fm.TotalPrice,
                Items = fm.Details.Select(d => new FeedMixDetailDto
                {
                    ItemId = d.ItemId,
                    ItemName = d.Item.Name,
                    Quantity = d.Quantity
                }).ToList()
            }).ToList();

            return Ok(new
            {
                TotalCount = totalCount,
                FeedMixes = result
            });
        }


        // POST: api/feedmix
        [HttpPost]
        public async Task<ActionResult<FeedMixDto>> CreateFeedMix(FeedMixCreateDto dto)
        {
            if (!ValidRecipe(dto))
                return BadRequest(new { message = "أدخل صنف خام وكمية موجبة لكل بند من غير تكرار الأصناف." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

            var feedType = await _context.FeedTypes.FindAsync(dto.FeedTypeId);
            if (feedType == null)
                return BadRequest("Invalid Feed Type");

            decimal totalWeight = 0;
            decimal totalPrice = 0;
            var details = new List<FeedMixDetail>();

            foreach (var dtoItem in dto.Items)
            {
                var warehouseItem = await _context.WarehouseItems
                    .Include(wi => wi.Item)
                    .FirstOrDefaultAsync(wi =>
                        wi.WarehouseId == dto.WarehouseId &&
                        wi.ItemId == dtoItem.ItemId);

                if (warehouseItem == null || warehouseItem.Item.ItemType != ItemType.RawMaterial)
                    return BadRequest(new { message = "اختار مواد خام موجودة في المخزن." });

                if (warehouseItem.Quantity < dtoItem.Quantity)
                    return BadRequest($"لا يوجد مخزون كاف من {warehouseItem.Item.Name}.");

                warehouseItem.Quantity -= dtoItem.Quantity;
                warehouseItem.Withdrawn += dtoItem.Quantity;

                var itemPrice = dtoItem.Quantity * warehouseItem.PricePerUnit;
                totalWeight += dtoItem.Quantity;
                totalPrice += itemPrice;

                details.Add(new FeedMixDetail
                {
                    ItemId = dtoItem.ItemId,
                    Quantity = dtoItem.Quantity,
                    Price = itemPrice
                });
            }

            if (totalPrice < 0 || totalPrice >= 1_000_000_000_000m || totalPrice / totalWeight >= 1_000_000_000_000m)
                return BadRequest(new { message = "تكلفة الخلطة خارج الحد المدعوم." });

            var feedMix = new FeedMix
            {
                FeedTypeId = dto.FeedTypeId,
                WarehouseId = dto.WarehouseId,  // ← ضيف ده
                TotalWeight = totalWeight,
                TotalPrice = totalPrice,
                Quantity = totalWeight,
                Details = details
            };
            _context.FeedMixes.Add(feedMix);

            var warehouseItemName = $"{feedType.Name} - خلطة جاهزة";

            var existingWarehouseItem = await _context.WarehouseItems
                .Include(wi => wi.Item)
                .FirstOrDefaultAsync(wi => wi.WarehouseId == dto.WarehouseId &&
                    wi.Item.ItemType == ItemType.FeedMix && wi.Item.FeedTypeId == dto.FeedTypeId);

            if (existingWarehouseItem == null)
            {
                var feedMixItem = new Item
                {
                    Name = warehouseItemName,
                    ItemType = ItemType.FeedMix,
                    PricePerKg = totalPrice / totalWeight,
                    FeedTypeId = dto.FeedTypeId
                    
                };
                var warehouseFeedMixItem = new WarehouseItem
                {
                    WarehouseId = dto.WarehouseId,
                    Item = feedMixItem,
                    Quantity = totalWeight,
                    PricePerUnit = totalPrice / totalWeight,
                    Withdrawn = 0
                };
                _context.WarehouseItems.Add(warehouseFeedMixItem);
            }
            else
            {
                var existingTotalValue = existingWarehouseItem.Quantity * existingWarehouseItem.PricePerUnit;
                var newTotalValue = existingTotalValue + totalPrice;
                existingWarehouseItem.Quantity += totalWeight;
                existingWarehouseItem.PricePerUnit = newTotalValue / existingWarehouseItem.Quantity;
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            var feedMixDto = new FeedMixDto
            {
                Id = feedMix.Id,
                Name = warehouseItemName,
                TotalWeight = totalWeight,
                TotalPrice = totalPrice,
                Items = details.Select(d => new FeedMixDetailDto
                {
                    ItemId = d.ItemId,
                    ItemName = _context.Items.First(i => i.Id == d.ItemId).Name,
                    Quantity = d.Quantity
                }).ToList()
            };

            return Ok(feedMixDto);
        }


        [HttpGet("{id:int}/edit")]
        public async Task<IActionResult> GetForEdit(int id)
        {
            var mix = await _context.FeedMixes.Where(m => m.Id == id).Select(m => new
            {
                m.Id, m.FeedTypeId, FeedTypeName = m.FeedType.Name, m.WarehouseId,
                m.Quantity, m.TotalWeight,
                Items = m.Details.OrderBy(d => d.Id).Select(d => new { d.ItemId, d.Quantity, ItemName = d.Item.Name }).ToList()
            }).FirstOrDefaultAsync();
            if (mix == null) return NotFound(new { message = "الخلطة غير موجودة." });
            if (mix.Quantity != mix.TotalWeight || await HasNewerMix(mix.Id, mix.WarehouseId))
                return Conflict(new { message = "التعديل متاح لآخر خلطة في المخزن بشرط إن ما اتصرفش منها." });
            var warehouse = await _context.Warehouses.Where(w => w.Id == mix.WarehouseId)
                .Select(w => new { w.Id, w.Name }).FirstOrDefaultAsync();
            if (warehouse == null) return Conflict(new { message = "مخزن الخلطة غير موجود." });
            return Ok(new { mix.FeedTypeId, mix.FeedTypeName, Warehouse = warehouse, mix.Items });
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> UpdateFeedMix(int id, FeedMixCreateDto dto)
        {
            if (!ValidRecipe(dto))
                return BadRequest(new { message = "أدخل صنف خام وكمية موجبة لكل بند من غير تكرار الأصناف." });

            await using var transaction = await _context.Database
                .BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var mix = await _context.FeedMixes.Include(m => m.Details).FirstOrDefaultAsync(m => m.Id == id);
            if (mix == null) return NotFound(new { message = "الخلطة غير موجودة." });
            if (mix.WarehouseId != dto.WarehouseId)
                return BadRequest(new { message = "التعديل لازم يكون في نفس مخزن الخلطة." });
            if (mix.Quantity != mix.TotalWeight || await HasNewerMix(id, mix.WarehouseId))
                return Conflict(new { message = "التعديل متاح لآخر خلطة في المخزن بشرط إن ما اتصرفش منها." });

            var feedType = await _context.FeedTypes.FindAsync(dto.FeedTypeId);
            if (feedType == null) return BadRequest(new { message = "نوع الخلطة غير موجود." });

            var previous = mix.Details.GroupBy(d => d.ItemId).ToDictionary(group => group.Key,
                group => new { Quantity = group.Sum(d => d.Quantity), Price = group.Sum(d => d.Price) });
            var updated = dto.Items.ToDictionary(i => i.ItemId, i => i.Quantity);
            var ids = previous.Keys.Union(updated.Keys).ToArray();
            var materials = await _context.WarehouseItems.Include(w => w.Item)
                .Where(w => w.WarehouseId == mix.WarehouseId && ids.Contains(w.ItemId)).ToListAsync();
            var details = new List<FeedMixDetail>();

            foreach (var itemId in ids)
            {
                var matching = materials.Where(w => w.ItemId == itemId).Take(2).ToList();
                if (matching.Count != 1 || matching[0].Item.ItemType != ItemType.RawMaterial)
                    return Conflict(new { message = "أرصدة المواد الخام المرتبطة بالخلطة محتاجة مراجعة." });

                var material = matching[0];
                previous.TryGetValue(itemId, out var original);
                var quantity = updated.GetValueOrDefault(itemId);
                var oldQuantity = original?.Quantity ?? 0;
                var difference = quantity - oldQuantity;
                if (material.Quantity < difference)
                    return BadRequest(new { message = $"مفيش رصيد كافي من «{material.Item.Name}»." });
                if (material.Withdrawn + difference < 0 || material.Quantity - difference >= 1_000_000_000_000m)
                    return Conflict(new { message = $"رصيد «{material.Item.Name}» محتاج مراجعة قبل التعديل." });

                material.Quantity -= difference;
                material.Withdrawn += difference;
                if (quantity == 0) continue;

                var retained = Math.Min(oldQuantity, quantity);
                var retainedCost = oldQuantity > 0 ? original!.Price * (retained / oldQuantity) : 0;
                var cost = decimal.Round(retainedCost + (quantity - retained) * material.PricePerUnit, 6);
                details.Add(new FeedMixDetail { ItemId = itemId, Quantity = quantity, Price = cost });
            }

            var totalWeight = details.Sum(d => d.Quantity);
            var totalPrice = details.Sum(d => d.Price);
            if (totalPrice < 0 || totalPrice >= 1_000_000_000_000m || totalPrice / totalWeight >= 1_000_000_000_000m)
                return BadRequest(new { message = "تكلفة الخلطة خارج الحد المدعوم." });

            foreach (var typeId in new[] { mix.FeedTypeId, dto.FeedTypeId }.Distinct())
            {
                var outputs = await _context.WarehouseItems.Where(w => w.WarehouseId == mix.WarehouseId &&
                    w.Item.ItemType == ItemType.FeedMix && w.Item.FeedTypeId == typeId).Take(2).ToListAsync();
                var batches = await _context.FeedMixes.Where(m => m.WarehouseId == mix.WarehouseId &&
                    m.FeedTypeId == typeId && m.Id != id && m.Quantity > 0)
                    .Select(m => new { m.Quantity, m.TotalWeight, m.TotalPrice }).ToListAsync();
                var output = outputs.FirstOrDefault();
                var otherWeight = batches.Sum(m => m.Quantity);
                var originalWeight = otherWeight + (typeId == mix.FeedTypeId ? mix.TotalWeight : 0);
                if (outputs.Count > 1 || (output?.Quantity ?? 0) != originalWeight ||
                    batches.Any(m => m.TotalWeight <= 0))
                    return Conflict(new { message = "رصيد العلف الجاهز مش مطابق للخلطات المسجلة. راجع حركات المخزن قبل التعديل." });

                var newWeight = otherWeight + (typeId == dto.FeedTypeId ? totalWeight : 0);
                var otherValue = batches.Sum(m => m.TotalPrice * (m.Quantity / m.TotalWeight));
                var newValue = otherValue + (typeId == dto.FeedTypeId ? totalPrice : 0);
                var unitPrice = newWeight > 0 ? newValue / newWeight : 0;
                if (newWeight >= 1_000_000_000_000m || unitPrice >= 1_000_000_000_000m)
                    return BadRequest(new { message = "رصيد العلف أو سعر الوحدة خارج الحد المدعوم." });

                if (output == null)
                {
                    output = new WarehouseItem
                    {
                        WarehouseId = mix.WarehouseId,
                        Item = new Item
                        {
                            Name = $"{feedType.Name} - خلطة جاهزة", ItemType = ItemType.FeedMix,
                            FeedTypeId = feedType.Id, PricePerKg = unitPrice
                        }
                    };
                    _context.WarehouseItems.Add(output);
                }
                output.Quantity = newWeight;
                output.PricePerUnit = unitPrice;
            }

            _context.FeedMixDetails.RemoveRange(mix.Details.ToArray());
            mix.Details.Clear();
            foreach (var detail in details) mix.Details.Add(detail);
            mix.FeedTypeId = feedType.Id;
            mix.TotalWeight = totalWeight;
            mix.TotalPrice = totalPrice;
            mix.Quantity = totalWeight;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return NoContent();
        }

        private Task<bool> HasNewerMix(int id, int warehouseId) =>
            _context.FeedMixes.AnyAsync(m => m.WarehouseId == warehouseId && m.Id > id);

        private static bool ValidRecipe(FeedMixCreateDto dto) =>
            dto.Items is { Count: > 0 } && dto.Items.All(i => i != null && i.ItemId > 0 &&
                i.Quantity > 0 && i.Quantity < 1_000_000_000_000m &&
                decimal.Round(i.Quantity, 6) == i.Quantity) &&
            dto.Items.Select(i => i.ItemId).Distinct().Count() == dto.Items.Count &&
            dto.Items.Sum(i => i.Quantity) < 1_000_000_000_000m;
    }
}
