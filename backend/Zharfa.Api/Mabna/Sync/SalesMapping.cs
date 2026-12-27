namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Mabna;
using Zharfa.Api.Purchasing;

/// <summary>
/// Pharmacy or sales representative master: the columns that may be read in the current data mode.
/// <c>Key</c> is the keyset paging column (the single key column, or the map's <c>pageColumn</c> when
/// the key is composite); <c>KeyColumns</c> build the text source key.
/// </summary>
public sealed record SalesMasterSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    string? Name,
    string? Code,
    string? Active,
    IReadOnlyList<MabnaFilter> Filters,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>
/// Sales invoice or return header. <c>DocType</c> is <c>invoice</c> or <c>return</c>
/// (data-model.md §1 <c>mabna.sales_document.doc_type</c>). <c>Key</c> pages the read;
/// <c>KeyColumns</c> build the source key.
/// </summary>
public sealed record SalesDocumentSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    string DocType,
    string? Number,
    string? PharmacyKey,
    string? RepresentativeKey,
    string DateColumn,
    string DateFormat,
    string? DocDiscount,
    string? CancelledColumn,
    object? CancelledValue,
    IReadOnlyList<MabnaFilter> Filters,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>
/// Sales line. Read per the map's strategy; lines are replaced as a set per document
/// (see <see cref="SyncRunner"/>). <c>Gross</c> is one amount column, or the factors of a
/// computed amount (<c>multiply</c>, allowed on <c>salesLine.grossAmount</c> only).
/// </summary>
public sealed record SalesLineSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    IReadOnlyList<string> DocumentKey,
    string? ProductKey,
    string? Quantity,
    IReadOnlyList<string> Gross,
    string GrossSign,
    string? LineDiscount,
    string? Vat,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>Receivable document header (entity <c>receivableDocument</c>; no Phase 8 figure reads it).</summary>
public sealed record ReceivableDocumentSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    string? Number,
    string? PharmacyKey,
    string DateColumn,
    string DateFormat,
    string? Amount,
    string AmountSign,
    string? CancelledColumn,
    object? CancelledValue,
    IReadOnlyList<MabnaFilter> Filters,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>Receivable cheque (entity <c>receivableCheque</c>; instrument type/state stored for later phases).</summary>
public sealed record ReceivableChequeSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    string? PharmacyKey,
    string? IssueDateColumn,
    string IssueDateFormat,
    string? DueDateColumn,
    string? DueDateFormat,
    string? Amount,
    string AmountSign,
    string? InstrumentType,
    string? State,
    string? CancelledColumn,
    object? CancelledValue,
    IReadOnlyList<MabnaFilter> Filters,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>
/// The sales/receivable part of the source map resolved for one data mode (Phase 8, contracts/source-map.md).
/// All seven entities are OPTIONAL: a missing or unusable entity leaves the corresponding source
/// <c>null</c> (unmapped) — the map still loads, the sync skips the table and the dependent figures read
/// «داده در دسترس نیست» (data-model.md §4). Unusable fields are never read, so an unverified column
/// can never reach a stored value. The items whose absence skips a whole entity are listed in
/// <see cref="SalesEntityRequirements"/>; keep both in step. <see cref="PurchaseMapping"/> and <see cref="VendorFinancialMapping"/>
/// are untouched.
/// </summary>
public sealed class SalesMapping
{
    public const string InvoiceDocType = "invoice";
    public const string ReturnType = "return";

    public SalesMapping(SourceMap map, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(map);
        IsProduction = isProduction;

        Pharmacy = BuildMaster(map.Pharmacy, "pharmacy");
        SalesRepresentative = BuildMaster(map.SalesRepresentative, "salesRepresentative");
        SalesInvoice = BuildDocument(map.SalesInvoice, "salesInvoice", InvoiceDocType);
        SalesReturn = BuildDocument(map.SalesReturn, "salesReturn", ReturnType);
        SalesLine = BuildLine(map.SalesLine);
        ReceivableDocument = BuildReceivableDocument(map.ReceivableDocument);
        ReceivableCheque = BuildReceivableCheque(map.ReceivableCheque);

        // Top-level sales items, independent of the purchasing basis (contracts/source-map.md).
        SalesDiscountBasisValue = map.SalesDiscountBasis?.Value;
        SalesDiscountBasisStatus = map.SalesDiscountBasis?.Status;
        IsSalesDiscountBasisUsable = SalesDiscountBasis.IsMapBasisUsable(
            SalesDiscountBasisValue, SalesDiscountBasisStatus, isProduction);

        ProductMasterShared = map.ProductMaster?.Shared;
        ProductMasterStatus = map.ProductMaster?.Status;
        IsProductMasterUsable = SourceMap.IsStatusUsable(ProductMasterStatus, isProduction);
    }

    public bool IsProduction { get; }

    /// <summary>Pharmacy master, or null when absent/unusable in this data mode.</summary>
    public SalesMasterSource? Pharmacy { get; }

    /// <summary>Sales representative master, or null when absent/unusable in this data mode.</summary>
    public SalesMasterSource? SalesRepresentative { get; }

    /// <summary>Sales invoice header, or null when absent/unusable in this data mode.</summary>
    public SalesDocumentSource? SalesInvoice { get; }

    /// <summary>Sales return header, or null when absent/unusable in this data mode.</summary>
    public SalesDocumentSource? SalesReturn { get; }

    /// <summary>Sales line, or null when absent/unusable in this data mode.</summary>
    public SalesLineSource? SalesLine { get; }

    /// <summary>Receivable document header, or null when absent/unusable in this data mode.</summary>
    public ReceivableDocumentSource? ReceivableDocument { get; }

    /// <summary>Receivable cheque, or null when absent/unusable in this data mode.</summary>
    public ReceivableChequeSource? ReceivableCheque { get; }

    /// <summary>Map <c>salesDiscountBasis.value</c> (raw text; canonicalize with <see cref="SalesDiscountBasis.Canonical"/>).</summary>
    public string? SalesDiscountBasisValue { get; }

    /// <summary>Map <c>salesDiscountBasis.status</c> (its own status, independent of purchasing).</summary>
    public string? SalesDiscountBasisStatus { get; }

    /// <summary>True when the map's sales basis is usable for figures in this data mode.</summary>
    public bool IsSalesDiscountBasisUsable { get; }

    /// <summary>
    /// Effective sales basis for figures: the configured <c>salesDiscountBasis</c> when set, else the
    /// map's value — but only while the map item itself is usable in this data mode (a missing or
    /// unverified map item leaves the dependent figures unavailable, whatever is configured;
    /// data-model.md §4). Null when unavailable.
    /// </summary>
    public string? EffectiveSalesBasis(string? configuredBasis) =>
        IsSalesDiscountBasisUsable ? SalesDiscountBasis.Effective(configuredBasis, SalesDiscountBasisValue) : null;

    /// <summary>Map <c>productMaster.shared</c> (null until confirmed/corrected on-site).</summary>
    public bool? ProductMasterShared { get; }

    /// <summary>Map <c>productMaster.status</c>.</summary>
    public string? ProductMasterStatus { get; }

    /// <summary>True when the shared-master decision is usable in this data mode (top products).</summary>
    public bool IsProductMasterUsable { get; }

    /// <summary>Usable column name of a field, or null when the field is absent or not usable.</summary>
    public string? UsableColumn(SourceMapField? field) =>
        SourceMap.IsUsable(field, IsProduction) && field!.ColumnList.Count == 1 ? field.ColumnList[0] : null;

    /// <summary>Usable column list of a field (single or composite), or null when absent or not usable.</summary>
    public IReadOnlyList<string>? UsableColumns(SourceMapField? field) =>
        SourceMap.IsUsable(field, IsProduction) ? field!.ColumnList : null;

    private (IReadOnlyList<string> KeyColumns, string PageColumn)? KeyAndPage(SourceMapEntity entity, string name)
    {
        var keyColumns = UsableColumns(entity.Key);
        if (keyColumns is null)
        {
            return null; // key unmapped/unverified: the entity cannot be read
        }

        var page = UsableColumn(entity.PageColumn);
        if (page is null && keyColumns.Count > 1)
        {
            // The validator refuses a composite key without a pageColumn, but accepts one whose status is
            // not usable in this data mode: the entity is skipped, its figures are unavailable and the
            // Data sync page warns (SalesEntityRequirements).
            return null;
        }

        return (keyColumns, page ?? keyColumns[0]);
    }

    private SalesMasterSource? BuildMaster(SourceMapEntity? entity, string name)
    {
        if (entity is null || !SourceMap.IsUsable(entity, IsProduction))
        {
            return null;
        }

        var keys = KeyAndPage(entity!, name);
        if (keys is null)
        {
            return null;
        }

        var (keyColumns, page) = keys.Value;
        var filters = BuildFilters(entity!, name);
        if (filters is null)
        {
            return null; // a filter is not usable: reading would select the wrong rows
        }

        var change = BuildChange(entity!);
        return new SalesMasterSource(
            entity.Object!,
            page,
            keyColumns,
            UsableColumn(entity.Name),
            UsableColumn(entity.Code),
            UsableColumn(entity.Active),
            filters,
            change,
            Distinct([.. keyColumns, page, UsableColumn(entity.Name), UsableColumn(entity.Code),
                      UsableColumn(entity.Active), ChangeColumnFor(change)]));
    }

    private SalesDocumentSource? BuildDocument(SourceMapEntity? entity, string name, string docType)
    {
        if (entity is null || !SourceMap.IsUsable(entity, IsProduction))
        {
            return null;
        }

        var keys = KeyAndPage(entity!, name);
        if (keys is null)
        {
            return null;
        }

        var dateColumn = UsableColumn(entity.Date);
        if (dateColumn is null)
        {
            return null; // a header without a usable date cannot be period-filtered
        }

        var filters = BuildFilters(entity!, name);
        if (filters is null)
        {
            return null;
        }

        var (keyColumns, page) = keys.Value;
        var cancelled = CancelledRule(entity!.Cancelled, IsProduction);
        var change = BuildChange(entity!);
        return new SalesDocumentSource(
            entity.Object!,
            page,
            keyColumns,
            docType,
            UsableColumn(entity.Number),
            UsableColumn(entity.PharmacyKey),
            UsableColumn(entity.RepresentativeKey),
            dateColumn,
            entity.Date?.Format ?? SourceDateParser.JalaliTextFormat,
            UsableColumn(entity.DocDiscount),
            cancelled?.Column,
            cancelled?.Value,
            filters,
            change,
            Distinct([.. keyColumns, page, UsableColumn(entity.Number), UsableColumn(entity.PharmacyKey),
                      UsableColumn(entity.RepresentativeKey), dateColumn, UsableColumn(entity.DocDiscount),
                      cancelled?.Column, ChangeColumnFor(change)]));
    }

    private SalesLineSource? BuildLine(SourceMapEntity? entity)
    {
        if (entity is null || !SourceMap.IsUsable(entity, IsProduction))
        {
            return null;
        }

        var keys = KeyAndPage(entity!, "salesLine");
        if (keys is null)
        {
            return null;
        }

        var documentKey = UsableColumns(entity.DocumentKey);
        if (documentKey is null)
        {
            return null; // a line without a document link cannot be attached to a header
        }

        var gross = UsableColumns(entity.GrossAmount);
        if (gross is null)
        {
            return null; // a line without a usable amount cannot take part in any figure
        }

        var (keyColumns, page) = keys.Value;
        var change = BuildChange(entity!);
        return new SalesLineSource(
            entity.Object!,
            page,
            keyColumns,
            documentKey,
            UsableColumn(entity.ProductKey),
            UsableColumn(entity.Quantity),
            gross,
            entity.GrossAmount?.AmountSign ?? "asIs",
            UsableColumn(entity.LineDiscount),
            UsableColumn(entity.Vat),
            change,
            Distinct([.. keyColumns, page, .. documentKey, UsableColumn(entity.ProductKey),
                      UsableColumn(entity.Quantity), .. gross, UsableColumn(entity.LineDiscount),
                      UsableColumn(entity.Vat), ChangeColumnFor(change)]));
    }

    private ReceivableDocumentSource? BuildReceivableDocument(SourceMapEntity? entity)
    {
        if (entity is null || !SourceMap.IsUsable(entity, IsProduction))
        {
            return null;
        }

        var keys = KeyAndPage(entity!, "receivableDocument");
        if (keys is null)
        {
            return null;
        }

        var dateColumn = UsableColumn(entity.Date);
        if (dateColumn is null)
        {
            return null; // doc_date is NOT NULL in the synced copy
        }

        var filters = BuildFilters(entity!, "receivableDocument");
        if (filters is null)
        {
            return null;
        }

        var (keyColumns, page) = keys.Value;
        var cancelled = CancelledRule(entity!.Cancelled, IsProduction);
        var change = BuildChange(entity!);
        return new ReceivableDocumentSource(
            entity.Object!,
            page,
            keyColumns,
            UsableColumn(entity.Number),
            UsableColumn(entity.PharmacyKey),
            dateColumn,
            entity.Date?.Format ?? SourceDateParser.JalaliTextFormat,
            UsableColumn(entity.Amount),
            entity.Amount?.AmountSign ?? "asIs",
            cancelled?.Column,
            cancelled?.Value,
            filters,
            change,
            Distinct([.. keyColumns, page, UsableColumn(entity.Number), UsableColumn(entity.PharmacyKey),
                      dateColumn, UsableColumn(entity.Amount), cancelled?.Column, ChangeColumnFor(change)]));
    }

    private ReceivableChequeSource? BuildReceivableCheque(SourceMapEntity? entity)
    {
        if (entity is null || !SourceMap.IsUsable(entity, IsProduction))
        {
            return null;
        }

        var keys = KeyAndPage(entity!, "receivableCheque");
        if (keys is null)
        {
            return null;
        }

        var filters = BuildFilters(entity!, "receivableCheque");
        if (filters is null)
        {
            return null;
        }

        var (keyColumns, page) = keys.Value;
        var issueDate = UsableColumn(entity.Date);
        var dueDate = UsableColumn(entity.DueDate);
        var cancelled = CancelledRule(entity!.Cancelled, IsProduction);
        var change = BuildChange(entity!);
        return new ReceivableChequeSource(
            entity.Object!,
            page,
            keyColumns,
            UsableColumn(entity.PharmacyKey),
            issueDate,
            entity.Date?.Format ?? SourceDateParser.JalaliTextFormat,
            dueDate,
            entity.DueDate?.Format ?? SourceDateParser.JalaliTextFormat,
            UsableColumn(entity.Amount),
            entity.Amount?.AmountSign ?? "asIs",
            UsableColumn(entity.InstrumentType),
            UsableColumn(entity.State),
            cancelled?.Column,
            cancelled?.Value,
            filters,
            change,
            Distinct([.. keyColumns, page, UsableColumn(entity.PharmacyKey), issueDate, dueDate,
                      UsableColumn(entity.Amount), UsableColumn(entity.InstrumentType),
                      UsableColumn(entity.State), cancelled?.Column, ChangeColumnFor(change)]));
    }

    /// <summary>A filter is usable when its status is usable and its column/op parse; null refuses the entity.</summary>
    private IReadOnlyList<MabnaFilter>? BuildFilters(SourceMapEntity entity, string name)
    {
        var filters = new List<MabnaFilter>();
        foreach (var filter in entity.Filter)
        {
            if (!SourceMap.IsStatusUsable(filter.Status, IsProduction) ||
                !MabnaObjectPolicy.IsValidIdentifier(filter.Column) ||
                !Enum.TryParse<MabnaFilterOp>(filter.Op, ignoreCase: false, out var op))
            {
                return null;
            }

            filters.Add(new MabnaFilter(filter.Column!, op, filter.Value));
        }

        return filters;
    }

    /// <summary>The cancelled rule, when it is usable and the sync can apply it (rule <c>column</c> with a value).</summary>
    private static (string Column, object? Value)? CancelledRule(SourceMapCancelledField? cancelled, bool isProduction)
    {
        if (cancelled is null || !SourceMap.IsUsable(cancelled, isProduction) ||
            !string.Equals(cancelled.Rule, SourceMapCancelledField.RuleColumn, StringComparison.Ordinal) ||
            !MabnaObjectPolicy.IsValidIdentifier(cancelled.Column) ||
            cancelled.Value is null)
        {
            return null;
        }

        return ((string)cancelled.Column, (object?)cancelled.Value);
    }

    private static ChangeMarker BuildChange(SourceMapEntity entity)
    {
        if (entity.Change is null || !SyncVocabulary.TryParseStrategy(entity.Change.Strategy, out var strategy))
        {
            return new ChangeMarker(ChangeStrategy.Full, null);
        }

        return new ChangeMarker(strategy, entity.Change.Column);
    }

    private static string? ChangeColumnFor(ChangeMarker change) =>
        change.Strategy == ChangeStrategy.Full ? null : change.Column;

    private static IReadOnlyList<string> Distinct(string?[] columns) =>
        columns
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
