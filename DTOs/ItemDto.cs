using FarmManagement.API.Models;

namespace FarmManagement.API.DTOs
{
    public class ItemDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public decimal PricePerKg { get; set; }

        public ItemType ItemType { get; set; }
    }
}