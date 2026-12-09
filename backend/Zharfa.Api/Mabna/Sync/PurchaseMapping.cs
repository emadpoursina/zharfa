namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Mabna;

/// <summary>Master (vendor or product): the columns that may be read in the current data mode.</summary>
/// <remarks>
/// <c>Key</c> is the keyset paging column: the single key column, or the map's <c>pageColumn</c> when the
/// key is composite. <c>KeyColumns</c> build the text source key (see <see cref="PurchaseRowMapper.KeyOf"/>).
/// </remarks>
public sealed record MasterSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    string? Name,
    string? Active,
    IReadOnlyList<MabnaFilter> Filters,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>Invoice or return header. <c>Key</c> pages the read; <c>KeyColumns</c> build the source key.</summary>
public sealed record DocumentSource(
    string Object,
    string Key,
    IReadOnlyList<string> KeyColumns,
    string? Number,
    string? VendorKey,
    string Date,
    string DateFormat,
    string? DocDiscount,
    string? CancelledColumn,
    object? CancelledValue,
    IReadOnlyList<MabnaFilter> Filters,
    ChangeMarker Change,
    IReadOnlyList<string> Columns);

/// <summary>
/// Purchase line. Always read in full (see <see cref="SyncRunner"/>). <c>Key</c> pages the read;
/// <c>KeyColumns</c> and <c>DocumentKeyColumns</c> build the line and header source keys;
/// <c>Gross</c> is one amount column, or the factors of a computed amount (<c>multiply</c>).
/// </summary>
public sealed record LineSource(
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
    IReadOnlyList<string> Columns);

/// <summary>
/// The source map resolved for one data mode. A field is used only when its status is usable
/// (production: confirmed/corrected; demo: also candidate). Unusable fields are never read, so
/// an unverified column never reaches a stored value. Required items are checked by
/// <see cref="SourceMapRequirements"/> before any run starts.
/// </summary>
public sealed class PurchaseMapping
{
    public PurchaseMapping(SourceMap map, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(map);
        IsProduction = isProduction;

        // Phase 2 optional items: each is used only when usable; otherwise its figure is unavailable.
        // They are resolved before the masters so that their columns join the master read lists.
        VendorCode = UsableColumn(map.Vendor?.Code);
        ProductCategoryKey = UsableColumn(map.Product?.CategoryKey);

        Vendor = BuildMaster(map.Vendor, "vendor", VendorCode);
        Product = BuildMaster(map.Product, "product", ProductCategoryKey);
        Invoice = BuildDocument(map.PurchaseInvoice, "purchaseInvoice");
        Return = BuildDocument(map.PurchaseReturn, "purchaseReturn");
        Line = BuildLine(map.PurchaseLine);

        ProductCategory = BuildOptionalCategory(map.ProductCategory);
    }

    public bool IsProduction { get; }

    public MasterSource Vendor { get; }

    public MasterSource Product { get; }

    public DocumentSource Invoice { get; }

    public DocumentSource Return { get; }

    public LineSource Line { get; }

    /// <summary>Usable vendor code column (Phase 2), or null when not usable.</summary>
    public string? VendorCode { get; }

    /// <summary>Usable product drug group key column (Phase 2), or null when not usable.</summary>
    public string? ProductCategoryKey { get; }

    /// <summary>Usable product category master (Phase 2), or null when absent or not usable.</summary>
    public MasterSource? ProductCategory { get; }

    /// <summary>Usable column name of a field, or null when the field is absent or not usable.</summary>
    public string? UsableColumn(SourceMapField? field) =>
        SourceMap.IsUsable(field, IsProduction) && field!.ColumnList.Count == 1 ? field.ColumnList[0] : null;

    /// <summary>Usable column list of a field (single or composite), or null when absent or not usable.</summary>
    public IReadOnlyList<string>? UsableColumns(SourceMapField? field) =>
        SourceMap.IsUsable(field, IsProduction) ? field!.ColumnList : null;

    /// <summary>
    /// Key columns plus the paging column: the single key column pages the read unless the map names a
    /// usable <c>pageColumn</c>; a composite key needs one (the validator refuses a map without it).
    /// </summary>
    private (IReadOnlyList<string> KeyColumns, string PageColumn) KeyAndPage(SourceMapEntity entity, string name)
    {
        var keyColumns = UsableColumns(entity.Key) ??
                         throw new InvalidOperationException($"{name}.key is not usable in this data mode.");
        var page = UsableColumn(entity.PageColumn);
        if (page is null && keyColumns.Count > 1)
        {
            throw new InvalidOperationException($"{name}.pageColumn is required for a composite key and is not usable in this data mode.");
        }

        return (keyColumns, page ?? keyColumns[0]);
    }

    private MasterSource? BuildOptionalCategory(SourceMapEntity? entity)
    {
        if (entity is null || !SourceMap.IsUsable(entity, IsProduction) ||
            entity.Filter.Any(filter => !SourceMap.IsStatusUsable(filter.Status, IsProduction)))
        {
            return null;
        }

        var keyColumns = UsableColumns(entity.Key);
        var name = UsableColumn(entity.Name);
        var page = UsableColumn(entity.PageColumn) ?? (keyColumns?.Count == 1 ? keyColumns[0] : null);
        if (keyColumns is null || name is null || page is null)
        {
            return null;
        }

        var change = BuildChange(entity);
        return new MasterSource(
            entity.Object!,
            page,
            keyColumns,
            name,
            null,
            BuildFilters(entity, "productCategory"),
            change,
            Distinct([.. keyColumns, page, name, ChangeColumnFor(change)]));
    }

    /// <param name="optionalColumn">Phase 2 optional column (vendor code or product drug group key), or null when not usable.
    /// It joins the read list so the row mapper receives it; a missing optional column never fails the read.</param>
    private MasterSource BuildMaster(SourceMapEntity? entity, string name, string? optionalColumn)
    {
        RequireUsable(entity, name);
        var (keyColumns, page) = KeyAndPage(entity!, name);
        var label = Require(UsableColumn(entity!.Name), name, "name");
        var active = UsableColumn(entity.Active);
        var filters = BuildFilters(entity, name);
        var change = BuildChange(entity);
        return new MasterSource(
            entity.Object!,
            page,
            keyColumns,
            label,
            active,
            filters,
            change,
            Distinct([.. keyColumns, page, label, active, ChangeColumnFor(change), optionalColumn]));
    }

    private DocumentSource BuildDocument(SourceMapEntity? entity, string name)
    {
        RequireUsable(entity, name);
        var (keyColumns, page) = KeyAndPage(entity!, name);
        var date = entity!.Date ?? throw new InvalidOperationException($"{name}.date is missing from the source map.");
        var dateColumn = Require(UsableColumn(date), name, "date");
        var number = UsableColumn(entity.Number);
        var vendorKey = UsableColumn(entity.VendorKey);
        var docDiscount = UsableColumn(entity.DocDiscount);

        string? cancelledColumn = null;
        object? cancelledValue = null;
        var cancelled = entity.Cancelled;
        if (cancelled is not null && SourceMap.IsUsable(cancelled, IsProduction) &&
            string.Equals(cancelled.Rule, "column", StringComparison.Ordinal) &&
            MabnaObjectPolicy.IsValidIdentifier(cancelled.Column))
        {
            cancelledColumn = cancelled.Column;
            cancelledValue = cancelled.Value;
        }

        var filters = BuildFilters(entity, name);
        var change = BuildChange(entity);
        return new DocumentSource(
            entity.Object!,
            page,
            keyColumns,
            number,
            vendorKey,
            dateColumn,
            date.Format ?? SourceDateParser.JalaliTextFormat,
            docDiscount,
            cancelledColumn,
            cancelledValue,
            filters,
            change,
            Distinct([.. keyColumns, page, number, vendorKey, dateColumn, docDiscount, cancelledColumn, ChangeColumnFor(change)]));
    }

    private LineSource BuildLine(SourceMapEntity? entity)
    {
        RequireUsable(entity, "purchaseLine");
        var (keyColumns, page) = KeyAndPage(entity!, "purchaseLine");
        var documentKey = UsableColumns(entity!.DocumentKey) ??
                          throw new InvalidOperationException("purchaseLine.documentKey is not usable in this data mode.");
        var gross = entity.GrossAmount ?? throw new InvalidOperationException("purchaseLine.grossAmount is missing from the source map.");
        var grossColumns = UsableColumns(gross) ??
                           throw new InvalidOperationException("purchaseLine.grossAmount is not usable in this data mode.");
        var productKey = UsableColumn(entity.ProductKey);
        var quantity = UsableColumn(entity.Quantity);
        var lineDiscount = UsableColumn(entity.LineDiscount);
        var vat = UsableColumn(entity.Vat);
        return new LineSource(
            entity.Object!,
            page,
            keyColumns,
            documentKey,
            productKey,
            quantity,
            grossColumns,
            gross.AmountSign ?? "asIs",
            lineDiscount,
            vat,
            Distinct([.. keyColumns, page, .. documentKey, productKey, quantity, .. grossColumns, lineDiscount, vat]));
    }

    private IReadOnlyList<MabnaFilter> BuildFilters(SourceMapEntity entity, string name)
    {
        var filters = new List<MabnaFilter>();
        foreach (var filter in entity.Filter)
        {
            if (!SourceMap.IsStatusUsable(filter.Status, IsProduction) ||
                !MabnaObjectPolicy.IsValidIdentifier(filter.Column) ||
                !Enum.TryParse<MabnaFilterOp>(filter.Op, ignoreCase: false, out var op))
            {
                throw new InvalidOperationException($"{name} has a filter that is not usable in this data mode.");
            }

            filters.Add(new MabnaFilter(filter.Column!, op, filter.Value));
        }

        return filters;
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

    private void RequireUsable(SourceMapEntity? entity, string name)
    {
        if (entity is null)
        {
            throw new InvalidOperationException($"{name} is missing from the source map.");
        }

        if (!SourceMap.IsUsable(entity, IsProduction))
        {
            throw new InvalidOperationException($"{name} is not usable in this data mode.");
        }
    }

    private static string Require(string? column, string entity, string item) =>
        column ?? throw new InvalidOperationException($"{entity}.{item} is not usable in this data mode.");

    private static IReadOnlyList<string> Distinct(string?[] columns) =>
        columns
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}

/// <summary>
/// Required items for a sync run (research R2). A missing or unusable required item refuses the
/// run with <c>source-map-invalid</c>; optional items only make dependent figures unavailable.
/// </summary>
public static class SourceMapRequirements
{
    public static IReadOnlyList<string> Problems(SourceMap map, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(map);
        var problems = new List<string>();

        RequireEntity(map.Vendor, "vendor", isProduction, problems, ("key", map.Vendor?.Key), ("name", map.Vendor?.Name));
        RequireEntity(map.Product, "product", isProduction, problems, ("key", map.Product?.Key), ("name", map.Product?.Name));
        RequireDocument(map.PurchaseInvoice, "purchaseInvoice", isProduction, problems);
        RequireDocument(map.PurchaseReturn, "purchaseReturn", isProduction, problems);

        var line = map.PurchaseLine;
        RequireEntity(line, "purchaseLine", isProduction, problems,
            ("key", line?.Key),
            ("documentKey", line?.DocumentKey),
            ("grossAmount", line?.GrossAmount));

        return problems;
    }

    private static void RequireEntity(
        SourceMapEntity? entity,
        string name,
        bool isProduction,
        List<string> problems,
        params (string Item, SourceMapField? Field)[] items)
    {
        if (entity is null)
        {
            problems.Add($"نهاد {name} در نقشه منبع نیست. Entity {name} is missing from the source map.");
            return;
        }

        if (!SourceMap.IsUsable(entity, isProduction))
        {
            problems.Add($"نهاد {name} تأیید نشده یا object ندارد (status={entity.Status ?? "unknown"}). " +
                         $"Entity {name} is not verified or has no object.");
        }

        foreach (var (item, field) in items)
        {
            if (!SourceMap.IsUsable(field, isProduction))
            {
                problems.Add($"{name}.{item} تأیید نشده یا ستون ندارد. {name}.{item} is not verified or has no column.");
            }
        }
    }

    private static void RequireDocument(SourceMapEntity? entity, string name, bool isProduction, List<string> problems)
    {
        RequireEntity(entity, name, isProduction, problems,
            ("key", entity?.Key),
            ("date", entity?.Date));

        if (entity is null)
        {
            return;
        }

        foreach (var filter in entity.Filter)
        {
            if (!SourceMap.IsStatusUsable(filter.Status, isProduction) || string.IsNullOrWhiteSpace(filter.Column))
            {
                problems.Add($"{name}.filter[{filter.Column ?? "?"}] تأیید نشده است. " +
                             $"{name}.filter[{filter.Column ?? "?"}] is not verified.");
            }
        }

        var cancelled = entity.Cancelled;
        if (cancelled is not null && SourceMap.IsUsable(cancelled, isProduction))
        {
            if (cancelled.IsNone)
            {
                if (cancelled.Column is not null || cancelled.Value is not null)
                {
                    problems.Add($"{name}.cancelled: قاعده rule=none ستون یا مقدار نمی‌گیرد. " +
                                 $"{name}.cancelled rule=none takes no column or value.");
                }
            }
            else if (!string.Equals(cancelled.Rule, SourceMapCancelledField.RuleColumn, StringComparison.Ordinal) ||
                     !MabnaObjectPolicy.IsValidIdentifier(cancelled.Column))
            {
                problems.Add($"{name}.cancelled: قاعده تأییدشده فقط rule=column با ستون معتبر یا rule=none را پشتیبانی می‌کند. " +
                             $"{name}.cancelled must use rule=column with a valid column, or rule=none, when verified.");
            }
        }
    }
}
