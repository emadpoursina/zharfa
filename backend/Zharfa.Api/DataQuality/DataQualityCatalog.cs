namespace Zharfa.Api.DataQuality;

using System;
using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Audit;

/// <summary>
/// One issue type of the data-quality catalog (data-model §3.3, research R13, contracts/api.md §4 and §9). The
/// <see cref="NotChecked"/> list holds the deferred sub-checks of the type (only inconsistent-amounts); the
/// <see cref="Heuristic"/> note marks a type whose Release 1 rule is a labelled heuristic (only inconsistent-product-ids).
/// </summary>
public sealed record IssueTypeInfo(
    string Id,
    string Label,
    string Description,
    IReadOnlyList<string> AffectedReports,
    IReadOnlyList<(string Code, string Reason)> NotChecked,
    string? Heuristic);

/// <summary>The seven issue types, their field labels, and which reports each one affects (single source on the server).</summary>
public static class DataQualityCatalog
{
    public const string MissingValues = "missing-values";
    public const string DuplicateRecords = "duplicate-records";
    public const string BrokenRelationships = "broken-relationships";
    public const string InconsistentProductIds = "inconsistent-product-ids";
    public const string InvalidDates = "invalid-dates";
    public const string UnexpectedQuantities = "unexpected-quantities";
    public const string InconsistentAmounts = "inconsistent-amounts";

    public const string LineNetMismatch = "line-net-mismatch";
    public const string DocumentTotalMismatch = "document-total-mismatch";

    // Phase 8 (spec 010, data-model.md §6): the four stable Release 2 issue types.
    public const string SalesLineUnknownProduct = "sales-line-unknown-product";
    public const string SalesDocumentUnknownPharmacy = "sales-document-unknown-pharmacy";
    public const string ReceivableDocumentUnknownPharmacy = "receivable-document-unknown-pharmacy";
    public const string ReceivableChequeUnknownPharmacy = "receivable-cheque-unknown-pharmacy";

    // Phase 8 finish (spec 011, US5): a sales-invoice line imported at zero because its price/amount was NULL.
    public const string SalesLineNullPrice = "sales-line-null-price";

    /// <summary>S-DQ-NET: reason of the line-net-mismatch sub-check (contracts/api.md §9).</summary>
    public const string NetReason = "ستون مبلغ خالص ردیف در نقشهٔ منبع تأیید نشده است.";
    /// <summary>S-DQ-TOTAL: reason of the document-total-mismatch sub-check.</summary>
    public const string TotalReason = "ستون جمع سند در نقشهٔ منبع تأیید نشده است.";
    /// <summary>S-DQ-HEURISTIC: the note of inconsistent-product-ids.</summary>
    public const string HeuristicNote = "بررسی تقریبی: یک نام کالا با چند کد کالا. بررسی بر پایهٔ کد کالا پس از تأیید ستون‌های کد در محل فعال می‌شود.";

    /// <summary>The eleven report keys of research R13 ("all 11"): the directory covers the profile, the document list the lines.</summary>
    private static readonly IReadOnlyList<string> AllEleven =
    [
        ReportKeys.Overview,
        ReportKeys.Vendors,
        ReportKeys.ByVendor,
        ReportKeys.ByProduct,
        ReportKeys.ByCategory,
        ReportKeys.Trend,
        ReportKeys.TopProducts,
        ReportKeys.Returns,
        ReportKeys.Transactions,
        ReportKeys.VendorsCompare,
        ReportKeys.DrillDown,
    ];

    /// <summary>
    /// Phase 6 (T021, research R13): the financial report keys, added to every issue type whose rules can flag a
    /// payable, cheque or payment row. The detail key is covered through <see cref="NoticeKey"/>.
    /// </summary>
    private static readonly IReadOnlyList<string> FinancialKeys =
    [
        ReportKeys.VendorFinancials,
        ReportKeys.VendorFinancialsHistory,
        ReportKeys.VendorFinancialsOutstanding,
    ];

    /// <summary>The eleven purchasing keys plus the financial keys (the five types with financial rules).</summary>
    private static readonly IReadOnlyList<string> ElevenPlusFinancial =
        AllEleven.Concat(FinancialKeys).ToArray();

    /// <summary>The seven types in the data-model order (§3.3).</summary>
    public static IReadOnlyList<IssueTypeInfo> IssueTypes { get; } =
    [
        new IssueTypeInfo(
            MissingValues,
            "مقادیر ناقص",
            "سند یا ردیف خرید بدون مقدار لازم (شماره سند، تأمین‌کننده، کالا یا مقدار).",
            ElevenPlusFinancial,
            [],
            null),
        new IssueTypeInfo(
            DuplicateRecords,
            "رکوردهای تکراری",
            "سندهای خرید هم‌نوع با شماره سند یکسان برای یک تأمین‌کننده (به‌جز اولین سند).",
            ElevenPlusFinancial,
            [],
            null),
        new IssueTypeInfo(
            BrokenRelationships,
            "ارتباط‌های ناقص",
            "سند، ردیف یا کالایی که به تأمین‌کننده، کالا یا گروه کالای ثبت‌نشده در فهرست‌ها اشاره می‌کند.",
            [
                ReportKeys.Overview,
                ReportKeys.Vendors,
                ReportKeys.ByVendor,
                ReportKeys.ByProduct,
                ReportKeys.ByCategory,
                ReportKeys.TopProducts,
                ReportKeys.Returns,
                ReportKeys.Transactions,
                ReportKeys.VendorsCompare,
                ReportKeys.DrillDown,
                .. FinancialKeys,
            ],
            [],
            null),
        new IssueTypeInfo(
            InconsistentProductIds,
            "شناسه‌های ناسازگار کالا",
            "کالاهایی با نام یکسان اما شناسه‌های متفاوت (به‌جز اولین کالا).",
            [
                ReportKeys.Overview,
                ReportKeys.Vendors,
                ReportKeys.ByProduct,
                ReportKeys.ByCategory,
                ReportKeys.TopProducts,
                ReportKeys.Returns,
                ReportKeys.DrillDown,
            ],
            [],
            HeuristicNote),
        new IssueTypeInfo(
            InvalidDates,
            "تاریخ‌های نامعتبر",
            "سندهایی با تاریخ بعد از امروز یا پیش از تاریخ شروع مجاز.",
            ElevenPlusFinancial,
            [],
            null),
        new IssueTypeInfo(
            UnexpectedQuantities,
            "مقادیر غیرمنتظره",
            "ردیف‌هایی با مقدار صفر یا منفی.",
            [
                ReportKeys.Vendors,
                ReportKeys.ByVendor,
                ReportKeys.ByProduct,
                ReportKeys.ByCategory,
                ReportKeys.TopProducts,
                ReportKeys.Returns,
                ReportKeys.VendorsCompare,
                ReportKeys.DrillDown,
            ],
            [],
            null),
        new IssueTypeInfo(
            InconsistentAmounts,
            "مبالغ ناسازگار",
            "ردیف‌ها یا سندهایی با تخفیف یا مالیات ناسازگار با مبلغ.",
            ElevenPlusFinancial,
            [
                (LineNetMismatch, NetReason),
                (DocumentTotalMismatch, TotalReason),
            ],
            null),

        // Phase 8 (spec 010, US6, data-model.md §6): the sales and receivables rules. The sales types
        // affect the Overview sales section (overview-sales); the receivable types affect the defined
        // receivables placeholder — later sales report keys are added when those reports exist.
        new IssueTypeInfo(
            SalesLineUnknownProduct,
            "ردیف فروش بدون کالا",
            "ردیف سند فروشِ لغونشده که کالای آن در فهرست کالاها نیست یا ثبت نشده است.",
            [ReportKeys.OverviewSales],
            [],
            null),
        new IssueTypeInfo(
            SalesDocumentUnknownPharmacy,
            "سند فروش بدون داروخانه",
            "سند فروشِ لغونشده که داروخانهٔ آن در فهرست داروخانه‌ها نیست یا ثبت نشده است (ردیف‌هایش با همین یک مورد پوشش داده می‌شوند).",
            [ReportKeys.OverviewSales],
            [],
            null),
        new IssueTypeInfo(
            ReceivableDocumentUnknownPharmacy,
            "سند دریافتنی بدون داروخانه",
            "سند دریافتنیِ لغونشده که داروخانهٔ آن در فهرست داروخانه‌ها نیست یا ثبت نشده است. نمای کلی فروش از دریافتنی‌ها نمی‌خواند.",
            [ReportKeys.Receivables],
            [],
            null),
        new IssueTypeInfo(
            ReceivableChequeUnknownPharmacy,
            "چک دریافتنی بدون داروخانه",
            "چک دریافتنیِ لغونشده که داروخانهٔ آن در فهرست داروخانه‌ها نیست یا ثبت نشده است.",
            [ReportKeys.Receivables],
            [],
            null),
        new IssueTypeInfo(
            SalesLineNullPrice,
            "ردیف فروش با قیمت خالی",
            "ردیف سند فروشِ لغونشده که قیمت/مبلغ آن خالی بوده و با مقدار صفر و مقدار کالا ثبت شده است.",
            [ReportKeys.OverviewSales],
            [],
            null),
    ];

    private static readonly IReadOnlyDictionary<string, string> FieldLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["number"] = "شماره سند",
        ["vendor"] = "تأمین‌کننده",
        ["product"] = "کالا",
        ["quantity"] = "مقدار",
        ["date"] = "تاریخ",
        ["discount"] = "تخفیف ردیف",
        ["vat"] = "مالیات بر ارزش افزوده",
        ["document-discount"] = "تخفیف سند",
        ["category"] = "گروه کالا",
        ["name"] = "نام کالا",
        ["amount"] = "مبلغ",
        ["pharmacy"] = "داروخانه",
        ["price"] = "قیمت",
    };

    /// <summary>Persian label of a field code (data-model §3.3). An unknown code is returned as it is.</summary>
    public static string FieldLabel(string code) =>
        FieldLabels.TryGetValue(code, out var label) ? label : code;

    /// <summary>The info of one issue type, or null for an id outside the catalog.</summary>
    public static IssueTypeInfo? Find(string id) =>
        IssueTypes.FirstOrDefault(type => string.Equals(type.Id, id, StringComparison.Ordinal));

    public static bool IsIssueType(string id) => Find(id) is not null;

    /// <summary>
    /// The key the notice and the catalog use for a report: <c>vendor-profile</c> is covered by <c>vendors</c>,
    /// <c>drill-down-lines</c> by <c>drill-down</c>, and <c>generated</c> by <c>top-products</c>; every other key is its own.
    /// </summary>
    public static string NoticeKey(string reportKey) => reportKey switch
    {
        ReportKeys.VendorProfile => ReportKeys.Vendors,
        ReportKeys.DrillDownLines => ReportKeys.DrillDown,
        ReportKeys.Generated => ReportKeys.TopProducts,
        ReportKeys.VendorFinancialsDetail => ReportKeys.VendorFinancials,
        _ => reportKey,
    };

    /// <summary>The issue type ids whose affected reports contain the report (after <see cref="NoticeKey"/>).</summary>
    public static IReadOnlyList<string> TypesFor(string reportKey)
    {
        var key = NoticeKey(reportKey);
        return IssueTypes
            .Where(type => type.AffectedReports.Contains(key, StringComparer.Ordinal))
            .Select(type => type.Id)
            .ToArray();
    }
}
