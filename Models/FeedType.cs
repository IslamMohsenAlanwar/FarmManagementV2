namespace FarmManagement.API.Models
{
    public class FeedType
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int? RecipeWeightKg { get; set; }

        public ICollection<FeedMix> FeedMixes { get; set; } = new List<FeedMix>();
        public ICollection<FeedTypeIngredient> Ingredients { get; set; } = new List<FeedTypeIngredient>();
    }
}
