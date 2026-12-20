namespace Zharfa.Api.Audit;

using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Report keys used by <c>report.opened</c>/<c>report.printed</c> and by the data-quality catalog, with their
/// Persian names (data-model §2.2).
/// </summary>
public static class ReportKeys
{
    public const string Overview = "overview";
    public const string Vendors = "vendors";
    public const string VendorProfile = "vendor-profile";
    public const string ByVendor = "by-vendor";
    public const string ByProduct = "by-product";
    public const string ByCategory = "by-category";
    public const string Trend = "trend";
    public const string TopProducts = "top-products";
    public const string Returns = "returns";
    public const string Transactions = "transactions";
    public const string VendorsCompare = "vendors-compare";
    public const string DrillDown = "drill-down";
    public const string DrillDownLines = "drill-down-lines";
    public const string Generated = "generated";

    // Phase 8 (spec 010, T050): the Overview sales section and the receivables placeholder.
    // Both are added now (not "when referenced"): the Data quality catalog lists them as affected
    // reports of the sales/receivable rules, and the Phase 11 receivables reports reuse the key.
    public const string OverviewSales = "overview-sales";
    public const string Receivables = "receivables";

    // Phase 6: the four financial report keys (specs/008-vendor-financials, data-model §6).
    public const string VendorFinancials = "vendor-financials";
    public const string VendorFinancialsDetail = "vendor-financials-detail";
    public const string VendorFinancialsHistory = "vendor-financials-history";
    public const string VendorFinancialsOutstanding = "vendor-financials-outstanding";

    private static readonly (string Key, string Name)[] Entries =
    [
        (Overview, "نمای کلی خرید"),
        (Vendors, "فهرست و نمایهٔ تأمین‌کنندگان"),
        (VendorProfile, "نمایهٔ تأمین‌کننده"),
        (ByVendor, "خرید به تفکیک تأمین‌کننده"),
        (ByProduct, "خرید به تفکیک کالا"),
        (ByCategory, "خرید به تفکیک گروه کالا"),
        (Trend, "روند ماهانه"),
        (TopProducts, "پرخریدترین کالاها"),
        (Returns, "برگشت از خرید"),
        (Transactions, "تاریخچهٔ تراکنش‌ها"),
        (VendorsCompare, "مقایسهٔ تأمین‌کنندگان"),
        (DrillDown, "جزئیات اسناد"),
        (DrillDownLines, "اقلام سند"),
        (Generated, "گزارش تولیدشده"),
        (VendorFinancials, "اطلاعات مالی تأمین‌کنندگان"),
        (VendorFinancialsDetail, "نمای مالی تأمین‌کننده"),
        (VendorFinancialsHistory, "تاریخچهٔ پرداخت‌ها"),
        (VendorFinancialsOutstanding, "پرداخت‌های معوق"),
        (OverviewSales, "نمای کلی فروش"),
        (Receivables, "دریافتنی‌ها"),
    ];

    /// <summary>The twenty report keys in the data-model order (Phase 8 adds the last two).</summary>
    public static IReadOnlyList<string> All { get; } = Entries.Select(entry => entry.Key).ToArray();

    /// <summary>Persian name of a report key. Unknown keys return the key itself.</summary>
    public static string Name(string key)
    {
        foreach (var entry in Entries)
        {
            if (entry.Key == key)
            {
                return entry.Name;
            }
        }

        return key;
    }
}
