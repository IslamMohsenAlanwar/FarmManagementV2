using System.ComponentModel.DataAnnotations;

namespace FarmManagement.API.Enums
{
    public enum SupplierReturnSettlementType
    {
        [Display(Name = "خصم من مديونية المورد")]
        ReduceSupplierDebt = 1,

        [Display(Name = "استرداد نقدي إلى الخزنة")]
        CashRefund = 2,

        [Display(Name = "رصيد دائن لدى المورد")]
        SupplierCredit = 3
    }
}