using System.ComponentModel.DataAnnotations;

namespace FarmManagement.API.Enums
{
    public enum CashBoxCategory
    {
        [Display(Name = "بيع بيض")]
        EggSale,

        [Display(Name = "بيع فراخ")]
        ChickenSale,

        [Display(Name = "رواتب")]
        Salary,

        [Display(Name = "سلف")]
        Advance,

        [Display(Name = "شراء خامات/أدوية")]
        Purchase,

        [Display(Name = "أخرى")]
        Other,

        [Display(Name = "بيع سبلة")]
        LitterSale,

        [Display(Name = "كهرباء")]
        Electricity,

        [Display(Name = "مياه")]
        Water,

        [Display(Name = "مرتجع مشتريات")]
        PurchaseReturn,

        [Display(Name = "المطبخ")]
        Kitchen,

        [Display(Name = "رصيد افتتاحي")]
        OpeningBalance
    }

    public enum CashBoxType
    {
        [Display(Name = "إيراد")]
        Income,

        [Display(Name = "منصرف")]
        Expense
    }
}
