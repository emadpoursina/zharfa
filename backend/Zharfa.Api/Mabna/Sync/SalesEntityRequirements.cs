namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Mabna;

/// <summary>
/// An essential item that keeps a Release 2 entity from being read. <c>Item</c> is the logical item
/// name (<c>key</c>, <c>pageColumn</c>, …), never a source column. <c>IsMapped</c> is false when the
/// item has no usable column at all, true when only its status is not usable in this data mode.
/// </summary>
public readonly record struct SalesBlockingItem(string Item, bool IsMapped);

/// <summary>
/// The essential items of each Release 2 entity: without any one of them <see cref="SalesMapping"/>
/// resolves the entity to <c>null</c> and the sync skips its whole table. This is the one rule shared
/// by the figures' availability (<see cref="Purchasing.SalesMetricAvailability"/>) and the Data sync
/// warnings (<see cref="SourceMapProductionGate"/>), so a skipped table can neither leave a figure
/// available nor go unreported. Keep it in step with the <c>Build*</c> guards of
/// <see cref="SalesMapping"/>. The entity's own object/status is checked by the callers.
/// </summary>
public static class SalesEntityRequirements
{
    /// <summary>Pharmacy or sales representative master: key, page column, filters.</summary>
    public static IReadOnlyList<SalesBlockingItem> Master(SourceMapEntity? entity, bool isProduction) =>
        Blocking([.. KeyAndPage(entity, isProduction), Filters(entity, isProduction)]);

    /// <summary>Sales invoice/return or receivable document header: key, page column, date, filters.</summary>
    public static IReadOnlyList<SalesBlockingItem> Document(SourceMapEntity? entity, bool isProduction) =>
        Blocking([
            .. KeyAndPage(entity, isProduction),
            SingleColumn("date", entity?.Date, isProduction),
            Filters(entity, isProduction)]);

    /// <summary>Sales line: key, page column, document link, gross amount.</summary>
    public static IReadOnlyList<SalesBlockingItem> Line(SourceMapEntity? entity, bool isProduction) =>
        Blocking([
            .. KeyAndPage(entity, isProduction),
            Columns("documentKey", entity?.DocumentKey, isProduction),
            Columns("grossAmount", entity?.GrossAmount, isProduction)]);

    /// <summary>Sales return line: key, page column, document link, gross amount.</summary>
    public static IReadOnlyList<SalesBlockingItem> ReturnLine(SourceMapEntity? entity, bool isProduction) =>
        Line(entity, isProduction);

    /// <summary>Receivable cheque: key, page column, filters (its dates are optional).</summary>
    public static IReadOnlyList<SalesBlockingItem> Cheque(SourceMapEntity? entity, bool isProduction) =>
        Master(entity, isProduction);

    /// <summary>
    /// The page column is essential for a composite key only; a single key column pages the read itself,
    /// so an unusable <c>pageColumn</c> next to it blocks nothing.
    /// </summary>
    private static SalesBlockingItem?[] KeyAndPage(SourceMapEntity? entity, bool isProduction) =>
    [
        Columns("key", entity?.Key, isProduction),
        entity?.Key?.ColumnList.Count > 1 ? SingleColumn("pageColumn", entity.PageColumn, isProduction) : null,
    ];

    private static SalesBlockingItem? Columns(string item, SourceMapField? field, bool isProduction) =>
        SourceMap.IsUsable(field, isProduction) ? null : new SalesBlockingItem(item, field?.HasColumns == true);

    private static SalesBlockingItem? SingleColumn(string item, SourceMapField? field, bool isProduction) =>
        field is { ColumnList.Count: > 1 }
            ? new SalesBlockingItem(item, IsMapped: false)
            : Columns(item, field, isProduction);

    private static SalesBlockingItem? Filters(SourceMapEntity? entity, bool isProduction)
    {
        foreach (var filter in entity?.Filter ?? [])
        {
            if (!MabnaObjectPolicy.IsValidIdentifier(filter.Column) ||
                !Enum.TryParse<MabnaFilterOp>(filter.Op, ignoreCase: false, out _))
            {
                return new SalesBlockingItem("filter", IsMapped: false);
            }

            if (!SourceMap.IsStatusUsable(filter.Status, isProduction))
            {
                return new SalesBlockingItem("filter", IsMapped: true);
            }
        }

        return null;
    }

    private static IReadOnlyList<SalesBlockingItem> Blocking(SalesBlockingItem?[] items) =>
        items.Where(item => item is not null).Select(item => item!.Value).ToList();
}
