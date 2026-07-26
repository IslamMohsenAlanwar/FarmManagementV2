namespace FarmManagement.API.Models
{
    public enum ItemType
    {
        RawMaterial = 1,   // أصناف خام
        Medicine = 2,      // أدوية
        FeedMix = 3,       // خلطة علف
        Egg = 4,        // كرتونة بيض
        ReadyFeed = 5   // علف جاهز
    }

    public class Item
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal PricePerKg { get; set; } = 0;

        public ItemType ItemType { get; set; } = ItemType.RawMaterial;

        public int? FeedTypeId { get; set; }

        public ICollection<WarehouseItem> WarehouseItems { get; set; }
            = new List<WarehouseItem>();
    }
}