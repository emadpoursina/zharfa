namespace Zharfa.Api.Mabna.Sync;

using System.Collections.Generic;

/// <summary>
/// Facts about the synced sales copy (spec 011 T048–T050): whether the copy-format marker is
/// current, and the saved per-table fully-read signatures (<c>mabna.sales_copy_format.signatures</c>).
/// Availability (Overview, reconcile sales) uses these to require <c>resync-required</c> per figure
/// only for the usable items that differ from the saved value or were never read; SyncRunner uses
/// the same facts to force a full sales read when a mapped entity's signature differs.
/// <see cref="SavedSignatures"/> null means signature checks are not active (the pure-test default
/// <see cref="CurrentComplete"/>); an empty or partial dictionary means never read for the missing
/// tables. The saved value holds source column names and is never returned through an API, log or
/// error message.
/// </summary>
public sealed record SalesCopyState(
    bool CopyCurrent = true,
    IReadOnlyDictionary<string, string>? SavedSignatures = null)
{
    public static SalesCopyState CurrentComplete { get; } = new();

    /// <summary>
    /// Builds the state from the stored format marker and the stored per-table signatures object.
    /// A missing row/stale marker (<c>format &lt; 2</c>) is not current.
    /// </summary>
    public static SalesCopyState FromStored(int? storedFormat, IReadOnlyDictionary<string, string>? savedSignatures) =>
        new(
            CopyCurrent: !SyncRunner.RequiresFullSalesRead(storedFormat),
            SavedSignatures: savedSignatures is null
                ? null
                : SalesCopySignatures.CanonicalizeSignatures(savedSignatures));

    /// <summary>Never print saved signatures (source column names) in logs or debug output.</summary>
    public override string ToString() => $"SalesCopyState {{ CopyCurrent = {CopyCurrent} }}";
}
