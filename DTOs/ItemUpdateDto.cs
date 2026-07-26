using FarmManagement.API.Models;

namespace FarmManagement.API.DTOs
{
    public class ItemUpdateDto
    {
        public string Name { get; set; } = string.Empty;

        public decimal PricePerKg { get; set; }

        public ItemType ItemType { get; set; }   // 1 = أصناف خام ، 2 = أدوية
    }
}