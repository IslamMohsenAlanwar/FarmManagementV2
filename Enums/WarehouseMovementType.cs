using System.ComponentModel.DataAnnotations;

namespace FarmManagement.API.Enums
{
    public enum WarehouseMovementType
    {
        [Display(Name = "مرتجع للمورد")]
        SupplierReturn = 1,

        [Display(Name = "صرف لجهة أخرى")]
        ExternalIssue = 2,

        [Display(Name = "تالف")]
        Damage = 3,

    }
}