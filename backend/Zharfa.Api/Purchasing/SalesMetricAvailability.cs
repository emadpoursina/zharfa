namespace Zharfa.Api.Purchasing;

using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Per-figure sales metric availability (data-model.md §4/§5, research R2/R5). Which source items
/// each sales figure depends on, and why it is unavailable. Reason codes reuse the Overview
/// vocabulary: no-successful-sync | source-item-unverified | source-item-unmapped |
/// no-previous-data | resync-required. Purchasing figures keep using <see cref="MetricAvailability"/>
/// unchanged; a sales unavailability never affects them and vice versa. The Overview service
/// additionally sets <see cref="SectionFault"/> when the sales section itself faults (FR-023/FR-025).
/// </summary>
public static class SalesMetricAvailability
{
    public const string NoSuccessfulSync = "no-successful-sync";
    public const string SourceItemUnverified = "source-item-unverified";
    public const string SourceItemUnmapped = "source-item-unmapped";
    public const string NoPreviousData = "no-previous-data";

    /// <summary>The synced sales copy lacks the current signature for a usable item; a full sync is required.</summary>
    public const string ResyncRequired = "resync-required";

    /// <summary>
    /// The sales section faulted while it was being computed (for example a sales query failed).
    /// The purchasing Overview catches the fault, logs it and degrades the WHOLE sales section to
    /// «داده در دسترس نیست» with this reason, so the purchasing figures stay unchanged
    /// (FR-023/FR-025). Not a source-availability verdict: nothing is implied about the map —
    /// the section is recomputed on the next request.
    /// </summary>
    public const string SectionFault = "sales-section-fault";

    public const string FigureNet = "net";
    public const string FigureGross = "gross";
    public const string FigureReturns = "returns";
    public const string FigureDiscounts = "discounts";
    public const string FigureVat = "vat";
    public const string FigureWithTax = "withTax";
    public const string FigureComparison = "comparison";
    public const string FigureTrend = "trend";
    public const string FigureActivePharmacies = "activePharmacies";
    public const string FigureTopPharmacies = "topPharmacies";
    public const string FigureNonPharmacyNet = "nonPharmacyNet";
    public const string FigureTopProducts = "topProducts";

    /// <summary>Every sales figure id, in payload order; internal for the degraded-section assembly.</summary>
    internal static readonly string[] AllFigures =
    {
        FigureNet, FigureGross, FigureReturns, FigureDiscounts, FigureVat, FigureWithTax,
        FigureComparison, FigureTrend, FigureActivePharmacies, FigureTopPharmacies,
        FigureNonPharmacyNet, FigureTopProducts,
    };

    /// <summary>The copy-format marker is current (format &gt;= 2); a missing/stale copy needs a full sync.</summary>
    internal static bool IsCopyCurrent(int? storedFormat) => !SyncRunner.RequiresFullSalesRead(storedFormat);

    // Signature slots checked per figure dependency (see SalesCopySignatures for the canonical shape).
    private static readonly string[] HeaderCoreSlots =
        ["object", "filters", "cancelled", "dateFormat", "items.key", "items.pageColumn", "items.date"];

    private static readonly string[] HeaderTaxSlots = ["items.tax"];
    private static readonly string[] HeaderDocDiscountSlots = ["items.docDiscount"];
    private static readonly string[] HeaderPharmacyKeySlots = ["items.pharmacyKey"];

    private static readonly string[] HeaderCoreTaxSlots =
        [.. HeaderCoreSlots, .. HeaderTaxSlots];

    private static readonly string[] HeaderCorePharmacyKeySlots =
        [.. HeaderCoreSlots, .. HeaderPharmacyKeySlots];

    private static readonly string[] MasterCoreSlots =
        ["object", "filters", "items.key", "items.pageColumn"];

    private static readonly string[] MasterTypeSlots =
        [.. MasterCoreSlots, "items.type"];

    private static readonly string[] MasterTypeNameSlots =
        [.. MasterTypeSlots, "items.name"];

    private static readonly string[] LineCoreSlots =
        ["object", "filters", "items.key", "items.pageColumn", "items.documentKey", "items.grossAmount", "amountSign"];

    private static readonly string[] LineAmountSlots =
        [.. LineCoreSlots, "items.lineDiscount"];

    private static readonly string[] LineProductKeySlots = ["items.productKey"];

    private static readonly IReadOnlyDictionary<string, string> NoSignatures =
        new Dictionary<string, string>();

    /// <summary>
    /// Evaluates every sales figure. Value <c>null</c> = available; otherwise the reason code.
    /// <paramref name="hasSucceededSync"/> is false when no <c>succeeded</c> sync job exists (every
    /// figure is then unavailable). <paramref name="salesBasis"/> is the effective sales basis
    /// (<c>line</c> or <c>lineAndDocument</c>) resolved from the map's <c>salesDiscountBasis</c>
    /// (value + usable status) and <c>salesDiscountBasis</c>-derived figures are unavailable when it
    /// is null; under <c>lineAndDocument</c> the line-amount figures also need the document-discount
    /// column on both headers. The comparison's "no previous month" case depends on the selected
    /// month and is decided by the Overview service (<see cref="NoPreviousData"/>).
    /// Map reasons always win: a missing/unverified map item returns its own reason before any
    /// signature check. Otherwise, a usable item whose saved per-table signature is missing (never
    /// read, including a stale/missing format marker and a missing saved value) or differs from the
    /// current map gives <see cref="ResyncRequired"/> ONLY for the figures that depend on that item.
    /// A Release-1-only map has only map reasons and never becomes resync-required.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Evaluate(
        SourceMap? map,
        bool isProduction,
        bool hasSucceededSync,
        string? salesBasis = null,
        bool copyCurrent = true,
        SalesCopyState? copy = null)
    {
        var result = new Dictionary<string, string?>();
        if (!hasSucceededSync)
        {
            foreach (var figure in AllFigures)
            {
                result[figure] = NoSuccessfulSync;
            }

            return result;
        }

        var copyIsCurrent = (copy?.CopyCurrent ?? true) && copyCurrent;
        var savedSignatures = copy?.SavedSignatures;
        var signaturesChecked = !copyIsCurrent || savedSignatures is not null;
        var mapping = map is null ? null : new SalesMapping(map, isProduction);
        var currentSignatures = signaturesChecked && mapping is not null
            ? SalesCopySignatures.Build(mapping)
            : NoSignatures;
        IReadOnlyDictionary<string, string> saved = !copyIsCurrent
            ? NoSignatures
            : savedSignatures is null
                ? NoSignatures
                : SalesCopySignatures.CanonicalizeSignatures(savedSignatures);

        string? SignatureGap(params (string Table, string[] Slots)[] dependencies)
        {
            if (!signaturesChecked)
            {
                return null;
            }

            foreach (var (table, slots) in dependencies)
            {
                if (!currentSignatures.TryGetValue(table, out var current) ||
                    !saved.TryGetValue(table, out var savedSignature) ||
                    !SalesCopySignatures.MatchesAll(current, savedSignature, slots))
                {
                    return ResyncRequired;
                }
            }

            return null;
        }

        var lineAndDocument = string.Equals(
            salesBasis?.Trim(), SalesDiscountBasis.LineAndDocument, System.StringComparison.OrdinalIgnoreCase);

        // The sales-specific basis item: independent of the purchasing basis. Missing item → unmapped;
        // candidate/unknown status in production → unverified (data-model.md §4). A null effective basis
        // therefore carries the map item's own reason.
        var basisReason = SalesBasisReason(map?.SalesDiscountBasis, isProduction);

        // Every entity a figure reads must actually be synced: SalesEntityRequirements lists the items
        // without which the sync skips the whole table (a skipped return table would otherwise leave
        // net sales available but too high).

        // Header dependencies without the basis (VAT and active pharmacies do not need the basis).
        var invoiceHeaderReason = First(
            EntityReason(map?.SalesInvoice, isProduction),
            BlockingReason(SalesEntityRequirements.Document(map?.SalesInvoice, isProduction)),
            CancelledReason(map?.SalesInvoice, isProduction));

        var returnHeaderReason = First(
            EntityReason(map?.SalesReturn, isProduction),
            BlockingReason(SalesEntityRequirements.Document(map?.SalesReturn, isProduction)),
            CancelledReason(map?.SalesReturn, isProduction));

        var lineReason = First(
            EntityReason(map?.SalesLine, isProduction),
            BlockingReason(SalesEntityRequirements.Line(map?.SalesLine, isProduction)));

        var returnLineReason = First(
            EntityReason(map?.SalesReturnLine, isProduction),
            BlockingReason(SalesEntityRequirements.ReturnLine(map?.SalesReturnLine, isProduction)));

        // The line-amount family: basis + both headers + the line's amount items (data-model.md §4).
        var lineAmountReason = First(
            lineReason,
            returnLineReason,
            FieldReason(map?.SalesLine?.LineDiscount, isProduction),
            FieldReason(map?.SalesReturnLine?.LineDiscount, isProduction));

        var netMapReason = First(
            basisReason,
            invoiceHeaderReason,
            returnHeaderReason,
            lineAmountReason,
            DocDiscountReason(map?.SalesInvoice, lineAndDocument, isProduction),
            DocDiscountReason(map?.SalesReturn, lineAndDocument, isProduction));

        // VAT: both headers and their header tax items only; independent of the discount basis,
        // the line entities and the retired line VAT (spec 011 FR-019).
        var vatMapReason = First(
            invoiceHeaderReason,
            returnHeaderReason,
            FieldReason(map?.SalesInvoice?.Tax, isProduction),
            FieldReason(map?.SalesReturn?.Tax, isProduction));

        // Customer-type classification: pharmacy.type column + top-level customerTypes values +
        // status (spec 011 FR-005/FR-021). Missing/unverified blanks active/top pharmacies and the
        // non-pharmacy line only; company totals stay shown. Values are applied at query time, so
        // changing only pharmacyValues needs no resync.
        var pharmacyTypeReason = FieldReason(map?.Pharmacy?.Type, isProduction);
        var customerTypesReason = CustomerTypesReason(map?.CustomerTypes, isProduction);

        // Active pharmacies: the documents' pharmacy link + readable lines (a document without lines does
        // not count) + a readable pharmacy master (name not needed) + the pharmacy-kind mapping.
        var pharmacyKeyReason = First(
            FieldReason(map?.SalesInvoice?.PharmacyKey, isProduction),
            FieldReason(map?.SalesReturn?.PharmacyKey, isProduction));
        var pharmacyEntityReason = First(
            EntityReason(map?.Pharmacy, isProduction),
            BlockingReason(SalesEntityRequirements.Master(map?.Pharmacy, isProduction)));

        var activePharmaciesMapReason = First(
            invoiceHeaderReason,
            returnHeaderReason,
            lineReason,
            returnLineReason,
            pharmacyKeyReason,
            pharmacyEntityReason,
            pharmacyTypeReason,
            customerTypesReason);

        // Top pharmacies: net sales + the pharmacy master's key/name + the document link + pharmacy-kind.
        var topPharmaciesMapReason = First(
            netMapReason,
            pharmacyEntityReason,
            FieldReason(map?.Pharmacy?.Name, isProduction),
            pharmacyKeyReason,
            pharmacyTypeReason,
            customerTypesReason);

        // Non-pharmacy net sales: net sales + the header customer link + the master + pharmacy-kind
        // mapping (any other non-blank type value is known other/staff).
        var nonPharmacyNetMapReason = First(
            netMapReason,
            pharmacyKeyReason,
            pharmacyEntityReason,
            pharmacyTypeReason,
            customerTypesReason);

        // Top products: net sales + the shared-master decision (productMaster.shared usable, or a
        // separately mapped sales product entity — not mappable in this phase) + the shared product
        // master's key/name + the product link on both line entities.
        var topProductsMapReason = First(
            netMapReason,
            ProductMasterReason(map?.ProductMaster, isProduction),
            EntityReason(map?.Product, isProduction),
            FieldReason(map?.Product?.Key, isProduction),
            FieldReason(map?.Product?.Name, isProduction),
            FieldReason(map?.SalesLine?.ProductKey, isProduction),
            FieldReason(map?.SalesReturnLine?.ProductKey, isProduction));

        var withTaxMapReason = First(netMapReason, vatMapReason);

        // Per-figure signature dependencies. Only usable items are in a signature, so a newly
        // confirmed item adds its slot and clears only the figures that depend on it.
        var netDependencies = new List<(string Table, string[] Slots)>
        {
            (LogicalTables.SalesInvoice, HeaderCoreSlots),
            (LogicalTables.SalesReturn, HeaderCoreSlots),
            (LogicalTables.SalesLine, LineAmountSlots),
            (LogicalTables.SalesReturnLine, LineAmountSlots),
        };
        if (lineAndDocument)
        {
            netDependencies.Add((LogicalTables.SalesInvoice, HeaderDocDiscountSlots));
            netDependencies.Add((LogicalTables.SalesReturn, HeaderDocDiscountSlots));
        }

        var vatDependencies = new (string Table, string[] Slots)[]
        {
            (LogicalTables.SalesInvoice, HeaderCoreTaxSlots),
            (LogicalTables.SalesReturn, HeaderCoreTaxSlots),
        };

        var activePharmaciesDependencies = new (string Table, string[] Slots)[]
        {
            (LogicalTables.SalesInvoice, HeaderCorePharmacyKeySlots),
            (LogicalTables.SalesReturn, HeaderCorePharmacyKeySlots),
            (LogicalTables.SalesLine, LineCoreSlots),
            (LogicalTables.SalesReturnLine, LineCoreSlots),
            (LogicalTables.Pharmacy, MasterTypeSlots),
        };

        var topPharmaciesDependencies = new List<(string Table, string[] Slots)>(netDependencies)
        {
            (LogicalTables.SalesInvoice, HeaderPharmacyKeySlots),
            (LogicalTables.SalesReturn, HeaderPharmacyKeySlots),
            (LogicalTables.Pharmacy, MasterTypeNameSlots),
        };

        var nonPharmacyNetDependencies = new List<(string Table, string[] Slots)>(netDependencies)
        {
            (LogicalTables.SalesInvoice, HeaderPharmacyKeySlots),
            (LogicalTables.SalesReturn, HeaderPharmacyKeySlots),
            (LogicalTables.Pharmacy, MasterTypeSlots),
        };

        var topProductsDependencies = new List<(string Table, string[] Slots)>(netDependencies)
        {
            (LogicalTables.SalesLine, LineProductKeySlots),
            (LogicalTables.SalesReturnLine, LineProductKeySlots),
        };

        var netReason = First(netMapReason, SignatureGap(netDependencies.ToArray()));
        var vatReason = First(vatMapReason, SignatureGap(vatDependencies));

        // With-tax total: net sales + net tax; unavailable whenever either side is unavailable,
        // with map reasons first and then the first signature gap of either side (FR-020).
        var withTaxDependencies = netDependencies.Concat(vatDependencies).ToArray();
        var withTaxReason = First(withTaxMapReason, SignatureGap(withTaxDependencies));

        var activePharmaciesReason = First(
            activePharmaciesMapReason,
            SignatureGap(activePharmaciesDependencies));

        var topPharmaciesReason = First(
            topPharmaciesMapReason,
            SignatureGap(topPharmaciesDependencies.ToArray()));

        var nonPharmacyNetReason = First(
            nonPharmacyNetMapReason,
            SignatureGap(nonPharmacyNetDependencies.ToArray()));

        var topProductsReason = First(
            topProductsMapReason,
            SignatureGap(topProductsDependencies.ToArray()));

        result[FigureNet] = netReason;
        result[FigureGross] = netReason;
        result[FigureReturns] = netReason;
        result[FigureDiscounts] = netReason;
        result[FigureVat] = vatReason;
        result[FigureWithTax] = withTaxReason;
        result[FigureComparison] = netReason;
        result[FigureTrend] = netReason;
        result[FigureActivePharmacies] = activePharmaciesReason;
        result[FigureTopPharmacies] = topPharmaciesReason;
        result[FigureNonPharmacyNet] = nonPharmacyNetReason;
        result[FigureTopProducts] = topProductsReason;

        return result;
    }

    /// <summary>
    /// Adds the filter's own key item to a compared metric's reason for a filtered reconciliation:
    /// <c>--pharmacy</c> needs header <c>pharmacyKey</c> on both headers (map reason and
    /// <c>items.pharmacyKey</c> signature slot), <c>--product</c> needs line <c>productKey</c> on
    /// both line entities (map reason and <c>items.productKey</c> signature slot). Map reasons win
    /// over a signature gap; an unfiltered run or one with no signature state is unchanged. Saved
    /// signatures are never returned, only the reason code.
    /// </summary>
    internal static string? FilterKeyReason(
        SourceMap? map,
        bool isProduction,
        string? filterKind,
        string? existingReason,
        bool copyCurrent = true,
        SalesCopyState? copy = null)
    {
        (string Table, string[] Slots)[] dependencies;
        string? keyMapReason;
        if (string.Equals(filterKind, "pharmacy", System.StringComparison.Ordinal))
        {
            keyMapReason = First(
                FieldReason(map?.SalesInvoice?.PharmacyKey, isProduction),
                FieldReason(map?.SalesReturn?.PharmacyKey, isProduction));
            dependencies =
            [
                (LogicalTables.SalesInvoice, HeaderPharmacyKeySlots),
                (LogicalTables.SalesReturn, HeaderPharmacyKeySlots),
            ];
        }
        else if (string.Equals(filterKind, "product", System.StringComparison.Ordinal))
        {
            keyMapReason = First(
                FieldReason(map?.SalesLine?.ProductKey, isProduction),
                FieldReason(map?.SalesReturnLine?.ProductKey, isProduction));
            dependencies =
            [
                (LogicalTables.SalesLine, LineProductKeySlots),
                (LogicalTables.SalesReturnLine, LineProductKeySlots),
            ];
        }
        else
        {
            return existingReason;
        }

        if (keyMapReason is not null)
        {
            // A map reason always wins; keep another map reason when it already explains the figure.
            return existingReason is not null && existingReason != ResyncRequired
                ? existingReason
                : keyMapReason;
        }

        if (existingReason is not null)
        {
            return existingReason;
        }

        var copyIsCurrent = (copy?.CopyCurrent ?? true) && copyCurrent;
        var savedSignatures = copy?.SavedSignatures;
        var signaturesChecked = !copyIsCurrent || savedSignatures is not null;
        if (!signaturesChecked)
        {
            return null;
        }

        var mapping = map is null ? null : new SalesMapping(map, isProduction);
        var currentSignatures = mapping is null
            ? NoSignatures
            : SalesCopySignatures.Build(mapping);
        IReadOnlyDictionary<string, string> saved = !copyIsCurrent
            ? NoSignatures
            : savedSignatures is null
                ? NoSignatures
                : SalesCopySignatures.CanonicalizeSignatures(savedSignatures);

        foreach (var (table, slots) in dependencies)
        {
            if (!currentSignatures.TryGetValue(table, out var current) ||
                !saved.TryGetValue(table, out var savedSignature) ||
                !SalesCopySignatures.MatchesAll(current, savedSignature, slots))
            {
                return ResyncRequired;
            }
        }

        return null;
    }

    /// <summary>First non-null reason in order, or null when every item is usable.</summary>
    private static string? First(params string?[] reasons) =>
        reasons.FirstOrDefault(reason => reason is not null);

    /// <summary>
    /// The map's <c>salesDiscountBasis</c> item: unmapped when the item or its value is missing,
    /// unverified when its status is not usable in this data mode, usable otherwise.
    /// </summary>
    private static string? SalesBasisReason(SourceMapSalesDiscountBasis? basis, bool isProduction)
    {
        if (basis is null || string.IsNullOrWhiteSpace(basis.Value))
        {
            return SourceItemUnmapped;
        }

        return SourceMap.IsStatusUsable(basis.Status, isProduction) ? null : SourceItemUnverified;
    }

    /// <summary>
    /// The shared-master decision: unverified while its status is not usable in this data mode;
    /// an answered <c>shared</c> other than true needs a separate sales product entity, which this
    /// phase's map cannot express yet, so it stays unmapped until a future phase adds it.
    /// </summary>
    private static string? ProductMasterReason(SourceMapProductMaster? master, bool isProduction)
    {
        if (master is null)
        {
            return SourceItemUnmapped;
        }

        if (!SourceMap.IsStatusUsable(master.Status, isProduction))
        {
            return SourceItemUnverified;
        }

        return master.Shared == true ? null : SourceItemUnmapped;
    }

    private static string? EntityReason(SourceMapEntity? entity, bool isProduction) =>
        Reason(entity?.Object, entity?.Status, isProduction);

    /// <summary>
    /// The customer-type mapping: missing item or no pharmacy values reads unmapped, an invalid
    /// shape or a status not usable in this data mode reads unverified, usable otherwise.
    /// </summary>
    private static string? CustomerTypesReason(SourceMapCustomerTypes? customerTypes, bool isProduction)
    {
        if (customerTypes is null || customerTypes.PharmacyValues.Count == 0)
        {
            return SourceItemUnmapped;
        }

        if (customerTypes.ShapeInvalid || !SourceMap.IsStatusUsable(customerTypes.Status, isProduction))
        {
            return SourceItemUnverified;
        }

        return null;
    }

    private static string? FieldReason(SourceMapField? field, bool isProduction) =>
        Reason(field is { HasColumns: true } ? "mapped" : null, field?.Status, isProduction);

    /// <summary>
    /// The cancelled rule must be one the sync applies (column with a column and value, or none when the
    /// source deletes cancelled documents) and usable on the header; otherwise cancelled documents
    /// cannot be excluded. <c>zeroHeader</c> is not applied by the sync, so it reads unmapped.
    /// </summary>
    private static string? CancelledReason(SourceMapEntity? entity, bool isProduction)
    {
        var cancelled = entity?.Cancelled;
        if (cancelled is null || !cancelled.IsApplicable)
        {
            return SourceItemUnmapped;
        }

        return SourceMap.IsStatusUsable(cancelled.Status, isProduction) ? null : SourceItemUnverified;
    }

    /// <summary>
    /// Under basis <c>lineAndDocument</c> the line amount subtracts the header's document discount,
    /// so <c>docDiscount</c> must be mapped and usable. Other bases do not need it.
    /// </summary>
    private static string? DocDiscountReason(SourceMapEntity? entity, bool lineAndDocument, bool isProduction) =>
        lineAndDocument ? FieldReason(entity?.DocDiscount, isProduction) : null;

    /// <summary>The reason of the first essential item that keeps the entity from being synced, or null.</summary>
    private static string? BlockingReason(IReadOnlyList<SalesBlockingItem> blocking) =>
        blocking.Count == 0 ? null : blocking[0].IsMapped ? SourceItemUnverified : SourceItemUnmapped;

    /// <summary>
    /// A dependency is unmapped when its object/column is missing, unverified when its status is not
    /// usable in this data mode, and usable otherwise.
    /// </summary>
    private static string? Reason(string? identifier, string? status, bool isProduction)
    {
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return SourceItemUnmapped;
        }

        return SourceMap.IsStatusUsable(status, isProduction) ? null : SourceItemUnverified;
    }
}
