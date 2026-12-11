namespace FarmManagement.API.Models
{
    public class FeedTypeIngredient
    {
        public int FeedTypeId { get; set; }
        public int ItemId { get; set; }
        public Item Item { get; set; } = null!;
        public decimal QuantityKg { get; set; }
    }
}
