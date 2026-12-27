namespace Zharfa.Api.Purchasing;

using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Per-figure sales metric availability (data-model.md §4, research R2). Which source items each
/// sales figure depends on, and why it is unavailable. Reason codes reuse the Overview vocabulary:
/// no-successful-sync | source-item-unverified | source-item-unmapped | no-previous-data.
/// Purchasing figures keep using <see cref="MetricAvailability"/> unchanged; a sales
/// unavailability never affects them and vice versa. The Overview service additionally sets
/// <see cref="SectionFault"/> when the sales section itself faults (FR-023/FR-025).
/// </summary>
public static class SalesMetricAvailability
{
    public const string NoSuccessfulSync = "no-successful-sync";
    public const string SourceItemUnverified = "source-item-unverified";
    public const string SourceItemUnmapped = "source-item-unmapped";
    public const string NoPreviousData = "no-previous-data";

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
    public const string FigureComparison = "comparison";
    public const string FigureTrend = "trend";
    public const string FigureActivePharmacies = "activePharmacies";
    public const string FigureTopPharmacies = "topPharmacies";
    public const string FigureTopProducts = "topProducts";

    /// <summary>Every sales figure id, in payload order; internal for the degraded-section assembly.</summary>
    internal static readonly string[] AllFigures =
    {
        FigureNet, FigureGross, FigureReturns, FigureDiscounts, FigureVat,
        FigureComparison, FigureTrend, FigureActivePharmacies, FigureTopPharmacies, FigureTopProducts,
    };

    /// <summary>
    /// Evaluates every sales figure. Value <c>null</c> = available; otherwise the reason code.
    /// <paramref name="hasSucceededSync"/> is false when no <c>succeeded</c> sync job exists (every
    /// figure is then unavailable). <paramref name="salesBasis"/> is the effective sales basis
    /// (<c>line</c> or <c>lineAndDocument</c>) resolved from the map's <c>salesDiscountBasis</c>
    /// (value + usable status) and <c>salesDiscountBasis</c>-derived figures are unavailable when it
    /// is null; under <c>lineAndDocument</c> the line-amount figures also need the document-discount
    /// column on both headers. The comparison's "no previous month" case depends on the selected
    /// month and is decided by the Overview service (<see cref="NoPreviousData"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Evaluate(
        SourceMap? map,
        bool isProduction,
        bool hasSucceededSync,
        string? salesBasis = null)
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

        // The line-amount family: basis + both headers + the line's amount items (data-model.md §4).
        var lineAmountReason = First(
            lineReason,
            FieldReason(map?.SalesLine?.LineDiscount, isProduction));

        var netReason = First(
            basisReason,
            invoiceHeaderReason,
            returnHeaderReason,
            lineAmountReason,
            DocDiscountReason(map?.SalesInvoice, lineAndDocument, isProduction),
            DocDiscountReason(map?.SalesReturn, lineAndDocument, isProduction));

        // VAT: headers + a readable line (which includes its gross amount: a line without one is never
        // synced) + vat; independent of the discount basis.
        var vatReason = First(
            invoiceHeaderReason,
            returnHeaderReason,
            lineReason,
            FieldReason(map?.SalesLine?.Vat, isProduction));

        // Active pharmacies: the documents' pharmacy link + a readable pharmacy master (name not needed).
        var pharmacyKeyReason = First(
            FieldReason(map?.SalesInvoice?.PharmacyKey, isProduction),
            FieldReason(map?.SalesReturn?.PharmacyKey, isProduction));
        var pharmacyEntityReason = First(
            EntityReason(map?.Pharmacy, isProduction),
            BlockingReason(SalesEntityRequirements.Master(map?.Pharmacy, isProduction)));
        var activePharmaciesReason = First(
            invoiceHeaderReason,
            returnHeaderReason,
            pharmacyKeyReason,
            pharmacyEntityReason);

        // Top pharmacies: net sales + the pharmacy master's key/name + the document link.
        var topPharmaciesReason = First(
            netReason,
            pharmacyEntityReason,
            FieldReason(map?.Pharmacy?.Name, isProduction),
            pharmacyKeyReason);

        // Top products: net sales + the shared-master decision (productMaster.shared usable, or a
        // separately mapped sales product entity — not mappable in this phase) + the shared product
        // master's key/name + the line's product link.
        var topProductsReason = First(
            netReason,
            ProductMasterReason(map?.ProductMaster, isProduction),
            EntityReason(map?.Product, isProduction),
            FieldReason(map?.Product?.Key, isProduction),
            FieldReason(map?.Product?.Name, isProduction),
            FieldReason(map?.SalesLine?.ProductKey, isProduction));

        result[FigureNet] = netReason;
        result[FigureGross] = netReason;
        result[FigureReturns] = netReason;
        result[FigureDiscounts] = netReason;
        result[FigureVat] = vatReason;
        result[FigureComparison] = netReason;
        result[FigureTrend] = netReason;
        result[FigureActivePharmacies] = activePharmaciesReason;
        result[FigureTopPharmacies] = topPharmaciesReason;
        result[FigureTopProducts] = topProductsReason;

        return result;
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

    private static string? FieldReason(SourceMapField? field, bool isProduction) =>
        Reason(field is { HasColumns: true } ? "mapped" : null, field?.Status, isProduction);

    /// <summary>
    /// The cancelled rule (column with a column and value, zeroHeader, or none when the source
    /// deletes cancelled documents) must be mapped and usable on the header; otherwise cancelled
    /// documents cannot be excluded.
    /// </summary>
    private static string? CancelledReason(SourceMapEntity? entity, bool isProduction)
    {
        var cancelled = entity?.Cancelled;
        if (cancelled is null)
        {
            return SourceItemUnmapped;
        }

        var rule = cancelled.Rule?.Trim();
        if (cancelled.IsNone)
        {
            // Nothing to map: the source has no cancelled documents, only deleted ones.
        }
        else if (string.Equals(rule, "column", System.StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(cancelled.Column) || cancelled.Value is null)
            {
                return SourceItemUnmapped;
            }
        }
        else if (!string.Equals(rule, "zeroHeader", System.StringComparison.OrdinalIgnoreCase))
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
