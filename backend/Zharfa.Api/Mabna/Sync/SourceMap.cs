namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Zharfa.Api.Data;

/// <summary>One problem found while loading or validating the source map.</summary>
public sealed record SourceMapProblem(string Code, string Message);

/// <summary>Result of loading a source map file.</summary>
public sealed record SourceMapLoadResult(
    SourceMap? Map,
    bool Configured,
    IReadOnlyList<SourceMapProblem> Problems)
{
    public bool IsValid => Map is not null && Problems.Count == 0;
}

/// <summary>A mapped column with its verification status (contracts/source-map.md).</summary>
public class SourceMapField
{
    public string? Column { get; set; }

    /// <summary>
    /// Composite form (<c>"columns": ["Year1", "InvCode", "Serial"]</c>), allowed on <c>key</c> and
    /// <c>documentKey</c> only. The values are joined with <see cref="SourceMap.KeySeparator"/> into one
    /// text source key. Takes precedence over <see cref="Column"/>.
    /// </summary>
    public List<string>? Columns { get; set; }

    /// <summary>confirmed | corrected | candidate | unknown.</summary>
    public string? Status { get; set; }

    /// <summary>The mapped columns: the composite list, or the single column, or empty.</summary>
    public virtual IReadOnlyList<string> ColumnList =>
        Columns is { Count: > 0 } ? Columns
        : string.IsNullOrWhiteSpace(Column) ? Array.Empty<string>()
        : new[] { Column };

    /// <summary>True when at least one column is mapped and none is blank.</summary>
    public bool HasColumns => ColumnList.Count > 0 && ColumnList.All(c => !string.IsNullOrWhiteSpace(c));
}

public sealed class SourceMapDateField : SourceMapField
{
    /// <summary>jalaliText | jalaliInt | gregorian.</summary>
    public string? Format { get; set; }
}

public sealed class SourceMapAmountField : SourceMapField
{
    /// <summary>asIs | negate | abs.</summary>
    public string? AmountSign { get; set; }

    /// <summary>
    /// Computed amount (<c>"multiply": ["Qty", "Price"]</c>), allowed on <c>purchaseLine.grossAmount</c>
    /// only: the amount is the product of these columns. Takes precedence over <see cref="SourceMapField.Column"/>.
    /// </summary>
    public List<string>? Multiply { get; set; }

    public override IReadOnlyList<string> ColumnList =>
        Multiply is { Count: > 0 } ? Multiply : base.ColumnList;
}

public sealed class SourceMapCancelledField
{
    /// <summary>Rule <c>column</c>: the header column equals <see cref="Value"/>.</summary>
    public const string RuleColumn = "column";

    /// <summary>Rule <c>zeroHeader</c>: header total = 0 and no lines. No sync applies it (the map has no header total).</summary>
    public const string RuleZeroHeader = "zeroHeader";

    /// <summary>
    /// Rule <c>none</c>: the source has no cancelled marker because it deletes cancelled documents
    /// (Mabna deletes draft receipts; a final one is corrected by a return). No row is ever stored as
    /// cancelled, and a deleted document leaves the copy on the next sync. Takes no column or value.
    /// </summary>
    public const string RuleNone = "none";

    /// <summary>column | zeroHeader (header total = 0 and no lines) | none (source deletes cancelled documents).</summary>
    public string? Rule { get; set; }

    /// <summary>True when the rule is <see cref="RuleNone"/> (case-insensitive, trimmed).</summary>
    public bool IsNone => string.Equals(Rule?.Trim(), RuleNone, StringComparison.OrdinalIgnoreCase);

    public string? Column { get; set; }

    public object? Value { get; set; }

    public string? Status { get; set; }

    /// <summary>True when the rule is <see cref="RuleColumn"/> (case-insensitive, trimmed) with a valid column and a value.</summary>
    public bool IsColumnRule =>
        string.Equals(Rule?.Trim(), RuleColumn, StringComparison.OrdinalIgnoreCase) &&
        MabnaObjectPolicy.IsValidIdentifier(Column) &&
        Value is not null;

    /// <summary>
    /// True when the sales and vendor-financial sync can apply the rule: a complete <see cref="RuleColumn"/> rule, or
    /// <see cref="RuleNone"/>. Any other rule (<see cref="RuleZeroHeader"/> included) would store cancelled
    /// documents as active. Shared by <see cref="SalesMapping"/>, <see cref="VendorFinancialMapping"/>, the
    /// figures' availability and the Data sync warnings. The status is checked separately.
    /// </summary>
    public bool IsApplicable => IsNone || IsColumnRule;
}

public sealed class SourceMapFilterField
{
    public string? Column { get; set; }

    /// <summary>A <see cref="MabnaFilterOp"/> name, e.g. Eq.</summary>
    public string? Op { get; set; }

    public object? Value { get; set; }

    public string? Status { get; set; }
}

public sealed class SourceMapChange
{
    /// <summary>rowversion | modifiedAt | idWatermark | full.</summary>
    public string? Strategy { get; set; }

    public string? Column { get; set; }
}

/// <summary>Top-level balance formula marker (Phase 6, contracts/source-map.md).</summary>
public sealed class SourceMapBalanceFormula
{
    /// <summary>confirmed | corrected | candidate | unknown.</summary>
    public string? Status { get; set; }

    /// <summary>Candidate mix id, e.g. openPayablesPlusUnpaidCheques.</summary>
    public string? Mix { get; set; }
}

/// <summary>Top-level partial-payment split marker (Phase 6, research R4).</summary>
public sealed class SourceMapPartialPayment
{
    /// <summary>confirmed | corrected | candidate | unknown.</summary>
    public string? Status { get; set; }
}

/// <summary>
/// Top-level sales discount basis (Phase 8, contracts/source-map.md): <c>value</c> plus its own
/// <c>status</c>, independent of the Release 1 purchasing <c>discountBasis</c>. A missing item or an
/// unusable status leaves the sales line-amount figures unavailable; it is never a load error.
/// </summary>
public sealed class SourceMapSalesDiscountBasis
{
    /// <summary>line | lineAndDocument.</summary>
    public string? Value { get; set; }

    /// <summary>confirmed | corrected | candidate | unknown.</summary>
    public string? Status { get; set; }
}

/// <summary>
/// Top-level shared-product-master marker (Phase 8): whether sales lines reference the purchasing
/// product master. <c>shared</c> is a boolean once the status is <c>confirmed</c>/<c>corrected</c>;
/// <c>unknown</c> is accepted and makes top products unavailable in production (on-site question,
/// Phase 12 dependency).
/// </summary>
public sealed class SourceMapProductMaster
{
    public bool? Shared { get; set; }

    /// <summary>confirmed | corrected | candidate | unknown.</summary>
    public string? Status { get; set; }
}

/// <summary>
/// Top-level customer-type mapping (Phase 8 finish, 011): which raw customer-type values mean a
/// pharmacy. Every other non-blank value on an existing master row is known other/staff; a missing
/// master row or a blank/NULL type is unknown.
/// </summary>
public sealed class SourceMapCustomerTypes
{
    /// <summary>Normalized text values that classify a customer as a pharmacy (numbers as invariant text).</summary>
    public List<string> PharmacyValues { get; } = new();

    /// <summary>confirmed | corrected | candidate | unknown.</summary>
    public string? Status { get; set; }

    /// <summary>True when the item was present but its shape is not an array of non-blank strings/numbers.</summary>
    public bool ShapeInvalid { get; set; }
}

/// <summary>One mapped source entity (vendor, product, invoice, return, line).</summary>
public sealed class SourceMapEntity
{
    public string? Object { get; set; }

    /// <summary>table | view.</summary>
    public string Kind { get; set; } = "table";

    public bool? HostFiltered { get; set; }

    public string? Status { get; set; }

    public List<SourceMapFilterField> Filter { get; } = new();

    public SourceMapField? Key { get; set; }

    /// <summary>
    /// Keyset paging column: unique, non-null and orderable (e.g. <c>rowguid</c>). Required when
    /// <see cref="Key"/> is composite; optional otherwise (the single key column pages the read).
    /// </summary>
    public SourceMapField? PageColumn { get; set; }

    public SourceMapField? Name { get; set; }
    public SourceMapField? Active { get; set; }
    public SourceMapField? Number { get; set; }
    public SourceMapField? VendorKey { get; set; }
    public SourceMapField? DocDiscount { get; set; }

    /// <summary>Header tax column (salesInvoice.tax, salesReturn.tax): one amount per document.</summary>
    public SourceMapField? Tax { get; set; }

    /// <summary>Customer type column (pharmacy.type): raw value stored and classified at query time.</summary>
    public SourceMapField? Type { get; set; }

    public SourceMapField? DocumentKey { get; set; }
    public SourceMapField? ProductKey { get; set; }
    public SourceMapField? Quantity { get; set; }
    public SourceMapField? LineDiscount { get; set; }

    /// <summary>Retired line VAT (<c>salesLine.vat</c>): still parsed for old maps, never read.</summary>
    public SourceMapField? Vat { get; set; }

    /// <summary>Phase 2, optional: the vendor code shown to users (vendor entity only).</summary>
    public SourceMapField? Code { get; set; }

    /// <summary>Phase 2, optional: the drug group key of a product (product entity only).</summary>
    public SourceMapField? CategoryKey { get; set; }

    // ---- Phase 8 (sales), all optional ----

    /// <summary>Pharmacy (customer) key of a sales/receivable document header.</summary>
    public SourceMapField? PharmacyKey { get; set; }

    /// <summary>Sales representative key of a sales document header.</summary>
    public SourceMapField? RepresentativeKey { get; set; }

    /// <summary>Due date (receivableCheque), stored for later phases.</summary>
    public SourceMapDateField? DueDate { get; set; }

    // ---- Phase 6 (vendor financials), all optional ----

    /// <summary>Face / paid amount (payableCheque.amount, vendorPayment.amount, paymentAllocation.amount).</summary>
    public SourceMapAmountField? Amount { get; set; }

    /// <summary>Document / instrument remaining amount (payableDocument signed, payableCheque non-negative).</summary>
    public SourceMapAmountField? RemainingAmount { get; set; }

    /// <summary>Instrument type column + status (payableCheque, vendorPayment).</summary>
    public SourceMapField? InstrumentType { get; set; }

    /// <summary>Open/paid/cancelled state column + status (payableCheque).</summary>
    public SourceMapField? State { get; set; }

    /// <summary>Payment/clear date (payableCheque.clearedAt).</summary>
    public SourceMapDateField? ClearedAt { get; set; }

    /// <summary>Link to the cheque/document the payment settles (vendorPayment, paymentAllocation).</summary>
    public SourceMapField? InstrumentKey { get; set; }

    public SourceMapDateField? Date { get; set; }
    public SourceMapAmountField? GrossAmount { get; set; }
    public SourceMapCancelledField? Cancelled { get; set; }
    public SourceMapChange? Change { get; set; }
}

/// <summary>
/// Model and loader for the gitignored purchasing source map
/// (contracts/source-map.md). The file is supplied on the server via
/// <c>MabnaSync__SourceMapFile</c>; the repository holds only the committed
/// example with made-up names. Loading never throws: malformed JSON and an
/// unknown version come back as <see cref="SourceMapProblem"/>s.
/// </summary>
public sealed class SourceMap
{
    public const int SupportedVersion = 1;

    /// <summary>Joins the parts of a composite source key (e.g. <c>1404|31|1250</c>).</summary>
    public const string KeySeparator = "|";

    public int Version { get; private set; }

    /// <summary>Jalali date of the last on-site verification (display only).</summary>
    public string? VerifiedOn { get; private set; }

    public string DiscountBasisValue { get; private set; } = "line";

    public string? DiscountBasisStatus { get; private set; }

    public SourceMapEntity? Vendor { get; private set; }
    public SourceMapEntity? Product { get; private set; }
    public SourceMapEntity? PurchaseInvoice { get; private set; }
    public SourceMapEntity? PurchaseReturn { get; private set; }
    public SourceMapEntity? PurchaseLine { get; private set; }

    /// <summary>Phase 2, optional: the drug group master (product categories).</summary>
    public SourceMapEntity? ProductCategory { get; private set; }

    // ---- Phase 6, optional: the vendor-financial entities. Missing = valid map, financial figures unavailable. ----

    public SourceMapEntity? PayableDocument { get; private set; }
    public SourceMapEntity? PayableCheque { get; private set; }
    public SourceMapEntity? VendorPayment { get; private set; }
    public SourceMapEntity? PaymentAllocation { get; private set; }

    /// <summary>Top-level balance formula marker; null when the map does not declare one (balance unavailable).</summary>
    public SourceMapBalanceFormula? BalanceFormula { get; private set; }

    /// <summary>Top-level partial-payment marker; null when the map does not declare one.</summary>
    public SourceMapPartialPayment? PartialPayment { get; private set; }

    // ---- Phase 8 (sales, spec 010), all optional: missing entities keep a Release 1 map valid. ----

    /// <summary>Top-level sales discount basis; null when the map does not declare one (sales figures unavailable).</summary>
    public SourceMapSalesDiscountBasis? SalesDiscountBasis { get; private set; }

    /// <summary>Top-level shared-product-master marker; null when the map does not declare one.</summary>
    public SourceMapProductMaster? ProductMaster { get; private set; }

    /// <summary>Top-level customer-type mapping; null when the map does not declare one.</summary>
    public SourceMapCustomerTypes? CustomerTypes { get; set; }

    public SourceMapEntity? Pharmacy { get; private set; }
    public SourceMapEntity? SalesRepresentative { get; private set; }
    public SourceMapEntity? SalesInvoice { get; private set; }
    public SourceMapEntity? SalesReturn { get; private set; }
    public SourceMapEntity? SalesLine { get; private set; }

    /// <summary>Return lines (shared source object with purchaseLine); optional for old maps.</summary>
    public SourceMapEntity? SalesReturnLine { get; set; }

    public SourceMapEntity? ReceivableDocument { get; private set; }
    public SourceMapEntity? ReceivableCheque { get; private set; }

    /// <summary>Loads from <c>MabnaSync__SourceMapFile</c>; unset → not configured.</summary>
    public static SourceMapLoadResult LoadFromFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new SourceMapLoadResult(null, false, Array.Empty<SourceMapProblem>());
        }

        if (!File.Exists(path))
        {
            return new SourceMapLoadResult(null, true, new[]
            {
                new SourceMapProblem("map-missing",
                    "فایل نقشه منبع (MabnaSync__SourceMapFile) پیدا نشد. " +
                    "The configured source map file does not exist.")
            });
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SourceMapLoadResult(null, true, new[]
            {
                new SourceMapProblem("map-unreadable",
                    "فایل نقشه منبع خوانده نشد. The source map file could not be read: " + RedactionHelper.Scrub(ex.Message))
            });
        }

        return Parse(json);
    }

    /// <summary>Parses the JSON text; never throws.</summary>
    public static SourceMapLoadResult Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return new SourceMapLoadResult(null, true, new[]
            {
                new SourceMapProblem("map-malformed",
                    "فایل نقشه منبع معتبر نیست (JSON نادرست). The source map file is not valid JSON.")
            });
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new SourceMapLoadResult(null, true, new[]
                {
                    new SourceMapProblem("map-malformed",
                        "فایل نقشه منبع معتبر نیست (ریشه باید object باشد). The source map root must be a JSON object.")
                });
            }

            if (!root.TryGetProperty("version", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.Number ||
                !versionElement.TryGetInt32(out var version) ||
                version != SupportedVersion)
            {
                return new SourceMapLoadResult(null, true, new[]
                {
                    new SourceMapProblem("version-unknown",
                        $"نسخه نقشه منبع پشتیبانی نمی‌شود (فقط version {SupportedVersion}). " +
                        "Unknown source map version.")
                });
            }

            var map = new SourceMap { Version = version };

            if (root.TryGetProperty("verifiedOn", out var verified) &&
                verified.ValueKind == JsonValueKind.String)
            {
                map.VerifiedOn = verified.GetString();
            }

            if (root.TryGetProperty("discountBasis", out var basis) &&
                basis.ValueKind == JsonValueKind.Object)
            {
                if (basis.TryGetProperty("value", out var basisValue) && basisValue.ValueKind == JsonValueKind.String)
                {
                    map.DiscountBasisValue = basisValue.GetString() ?? "line";
                }

                if (basis.TryGetProperty("status", out var basisStatus) && basisStatus.ValueKind == JsonValueKind.String)
                {
                    map.DiscountBasisStatus = basisStatus.GetString();
                }
            }

            // Phase 6 optional top-level markers (contracts/source-map.md). Absent is valid.
            if (root.TryGetProperty("balanceFormula", out var balance) &&
                balance.ValueKind == JsonValueKind.Object)
            {
                var formula = new SourceMapBalanceFormula();
                if (TryString(balance, "status", out var formulaStatus))
                {
                    formula.Status = formulaStatus;
                }

                if (TryString(balance, "mix", out var mix))
                {
                    formula.Mix = mix;
                }

                map.BalanceFormula = formula;
            }

            if (root.TryGetProperty("partialPayment", out var partial) &&
                partial.ValueKind == JsonValueKind.Object)
            {
                var partialPayment = new SourceMapPartialPayment();
                if (TryString(partial, "status", out var partialStatus))
                {
                    partialPayment.Status = partialStatus;
                }

                map.PartialPayment = partialPayment;
            }

            // Phase 8 optional top-level items (contracts/source-map.md). Absent is valid.
            if (root.TryGetProperty("salesDiscountBasis", out var salesBasis) &&
                salesBasis.ValueKind == JsonValueKind.Object)
            {
                var basisItem = new SourceMapSalesDiscountBasis();
                if (TryString(salesBasis, "value", out var salesBasisValue))
                {
                    basisItem.Value = salesBasisValue;
                }

                if (TryString(salesBasis, "status", out var salesBasisStatus))
                {
                    basisItem.Status = salesBasisStatus;
                }

                map.SalesDiscountBasis = basisItem;
            }

            if (root.TryGetProperty("productMaster", out var productMaster) &&
                productMaster.ValueKind == JsonValueKind.Object)
            {
                var master = new SourceMapProductMaster();
                if (productMaster.TryGetProperty("shared", out var shared))
                {
                    master.Shared = shared.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => null
                    };
                }

                if (TryString(productMaster, "status", out var masterStatus))
                {
                    master.Status = masterStatus;
                }

                map.ProductMaster = master;
            }

            if (root.TryGetProperty("customerTypes", out var customerTypes))
            {
                var item = new SourceMapCustomerTypes();
                if (customerTypes.ValueKind != JsonValueKind.Object)
                {
                    item.ShapeInvalid = true;
                }
                else
                {
                    if (TryString(customerTypes, "status", out var ctStatus))
                    {
                        item.Status = ctStatus;
                    }

                    if (customerTypes.TryGetProperty("pharmacyValues", out var pharmacyValues))
                    {
                        if (pharmacyValues.ValueKind != JsonValueKind.Array)
                        {
                            item.ShapeInvalid = true;
                        }
                        else
                        {
                            foreach (var value in pharmacyValues.EnumerateArray())
                            {
                                if (value.ValueKind == JsonValueKind.String)
                                {
                                    var text = value.GetString()?.Trim() ?? string.Empty;
                                    if (text.Length == 0)
                                    {
                                        item.ShapeInvalid = true;
                                    }
                                    else
                                    {
                                        item.PharmacyValues.Add(text);
                                    }
                                }
                                else if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
                                {
                                    item.PharmacyValues.Add(number == decimal.Truncate(number)
                                        ? decimal.Truncate(number).ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                                        : number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                                }
                                else
                                {
                                    item.ShapeInvalid = true;
                                }
                            }
                        }
                    }
                }

                map.CustomerTypes = item;
            }

            if (!root.TryGetProperty("entities", out var entities) ||
                entities.ValueKind != JsonValueKind.Object)
            {
                return new SourceMapLoadResult(null, true, new[]
                {
                    new SourceMapProblem("entity-missing",
                        "بخش entities در نقشه منبع وجود ندارد. The entities section is missing.")
                });
            }

            map.Vendor = ReadEntity(entities, "vendor");
            map.Product = ReadEntity(entities, "product");
            map.PurchaseInvoice = ReadEntity(entities, "purchaseInvoice");
            map.PurchaseReturn = ReadEntity(entities, "purchaseReturn");
            map.PurchaseLine = ReadEntity(entities, "purchaseLine");
            map.ProductCategory = ReadEntity(entities, "productCategory");
            map.PayableDocument = ReadEntity(entities, "payableDocument");
            map.PayableCheque = ReadEntity(entities, "payableCheque");
            map.VendorPayment = ReadEntity(entities, "vendorPayment");
            map.PaymentAllocation = ReadEntity(entities, "paymentAllocation");

            // Phase 8 optional sales/receivable entities: absent keeps a Release 1 map valid.
            map.Pharmacy = ReadEntity(entities, "pharmacy");
            map.SalesRepresentative = ReadEntity(entities, "salesRepresentative");
            map.SalesInvoice = ReadEntity(entities, "salesInvoice");
            map.SalesReturn = ReadEntity(entities, "salesReturn");
            map.SalesLine = ReadEntity(entities, "salesLine");
            map.SalesReturnLine = ReadEntity(entities, "salesReturnLine");
            map.ReceivableDocument = ReadEntity(entities, "receivableDocument");
            map.ReceivableCheque = ReadEntity(entities, "receivableCheque");

            var problems = new List<SourceMapProblem>();
            if (map.PurchaseInvoice is null)
            {
                problems.Add(new SourceMapProblem("entity-missing",
                    "نهاد purchaseInvoice در نقشه منبع وجود ندارد. The purchaseInvoice entity is required."));
            }

            if (map.PurchaseLine is null)
            {
                problems.Add(new SourceMapProblem("entity-missing",
                    "نهاد purchaseLine در نقشه منبع وجود ندارد. The purchaseLine entity is required."));
            }

            return new SourceMapLoadResult(
                problems.Count == 0 ? map : null,
                true,
                problems);
        }
    }

    /// <summary>
    /// Usability of a status in the given data mode (research R2):
    /// production accepts confirmed/corrected only; demo also accepts candidate.
    /// </summary>
    public static bool IsStatusUsable(string? status, bool isProduction)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return false;
        }

        var s = status.Trim().ToLowerInvariant();
        if (s is "confirmed" or "corrected")
        {
            return true;
        }

        if (s is "candidate")
        {
            return !isProduction;
        }

        return false; // unknown, or an unrecognized value: unusable, never an error
    }

    /// <summary>An item is usable when it has a column and a usable status.</summary>
    public static bool IsUsable(SourceMapField? field, bool isProduction) =>
        field is not null &&
        field.HasColumns &&
        IsStatusUsable(field.Status, isProduction);

    public static bool IsUsable(SourceMapCancelledField? cancelled, bool isProduction) =>
        cancelled is not null &&
        IsStatusUsable(cancelled.Status, isProduction);

    public static bool IsUsable(SourceMapEntity? entity, bool isProduction) =>
        entity is not null &&
        !string.IsNullOrWhiteSpace(entity.Object) &&
        IsStatusUsable(entity.Status, isProduction);

    // ---- JSON reading helpers ----

    private static SourceMapEntity? ReadEntity(JsonElement entities, string name)
    {
        if (!entities.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var entity = new SourceMapEntity();

        if (TryString(element, "object", out var objectName))
        {
            entity.Object = objectName;
        }

        if (TryString(element, "kind", out var kind) && kind is not null)
        {
            entity.Kind = kind;
        }

        if (element.TryGetProperty("hostFiltered", out var hf))
        {
            entity.HostFiltered = hf.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            };
        }

        if (TryString(element, "status", out var status))
        {
            entity.Status = status;
        }

        if (element.TryGetProperty("filter", out var filter) && filter.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in filter.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var f = new SourceMapFilterField();
                if (TryString(item, "column", out var fc))
                {
                    f.Column = fc;
                }

                if (TryString(item, "op", out var op))
                {
                    f.Op = op;
                }

                if (TryString(item, "status", out var fs))
                {
                    f.Status = fs;
                }

                if (item.TryGetProperty("value", out var fv))
                {
                    f.Value = ReadScalar(fv);
                }

                entity.Filter.Add(f);
            }
        }

        entity.Key = ReadField(element, "key");
        entity.PageColumn = ReadField(element, "pageColumn");
        entity.Name = ReadField(element, "name");
        entity.Active = ReadField(element, "active");
        entity.Number = ReadField(element, "number");
        entity.VendorKey = ReadField(element, "vendorKey");
        entity.DocDiscount = ReadField(element, "docDiscount");
        entity.Tax = ReadField(element, "tax");
        entity.Type = ReadField(element, "type");
        entity.DocumentKey = ReadField(element, "documentKey");
        entity.ProductKey = ReadField(element, "productKey");
        entity.Quantity = ReadField(element, "quantity");
        entity.LineDiscount = ReadField(element, "lineDiscount");
        entity.Vat = ReadField(element, "vat");
        entity.Code = ReadField(element, "code");
        entity.CategoryKey = ReadField(element, "categoryKey");
        entity.PharmacyKey = ReadField(element, "pharmacyKey");
        entity.RepresentativeKey = ReadField(element, "representativeKey");
        entity.Amount = ReadAmountField(element, "amount");
        entity.RemainingAmount = ReadAmountField(element, "remainingAmount");
        entity.InstrumentType = ReadField(element, "instrumentType");
        entity.State = ReadField(element, "state");
        entity.InstrumentKey = ReadField(element, "instrumentKey");

        if (element.TryGetProperty("date", out var date) && date.ValueKind == JsonValueKind.Object)
        {
            var df = new SourceMapDateField();
            if (TryString(date, "column", out var dc))
            {
                df.Column = dc;
            }

            if (TryString(date, "format", out var fmt))
            {
                df.Format = fmt;
            }

            if (TryString(date, "status", out var ds))
            {
                df.Status = ds;
            }

            entity.Date = df;
        }

        if (element.TryGetProperty("grossAmount", out var gross) && gross.ValueKind == JsonValueKind.Object)
        {
            var gf = new SourceMapAmountField();
            if (TryString(gross, "column", out var gc))
            {
                gf.Column = gc;
            }

            if (TryString(gross, "amountSign", out var sign))
            {
                gf.AmountSign = sign;
            }

            gf.Multiply = ReadStringList(gross, "multiply");
            gf.Columns = ReadStringList(gross, "columns");

            if (TryString(gross, "status", out var gs))
            {
                gf.Status = gs;
            }

            entity.GrossAmount = gf;
        }

        // Phase 6: clearedAt is a date field (format as the other dates).
        if (element.TryGetProperty("clearedAt", out var clearedAt) && clearedAt.ValueKind == JsonValueKind.Object)
        {
            var cf = new SourceMapDateField();
            if (TryString(clearedAt, "column", out var clearedColumn))
            {
                cf.Column = clearedColumn;
            }

            if (TryString(clearedAt, "format", out var clearedFormat))
            {
                cf.Format = clearedFormat;
            }

            if (TryString(clearedAt, "status", out var clearedStatus))
            {
                cf.Status = clearedStatus;
            }

            entity.ClearedAt = cf;
        }

        // Phase 8: receivableCheque.dueDate is a date field (stored for later phases).
        if (element.TryGetProperty("dueDate", out var dueDate) && dueDate.ValueKind == JsonValueKind.Object)
        {
            var df = new SourceMapDateField();
            if (TryString(dueDate, "column", out var dueColumn))
            {
                df.Column = dueColumn;
            }

            if (TryString(dueDate, "format", out var dueFormat))
            {
                df.Format = dueFormat;
            }

            if (TryString(dueDate, "status", out var dueStatus))
            {
                df.Status = dueStatus;
            }

            entity.DueDate = df;
        }

        if (element.TryGetProperty("cancelled", out var cancelled) && cancelled.ValueKind == JsonValueKind.Object)
        {
            var cf = new SourceMapCancelledField();
            if (TryString(cancelled, "rule", out var rule))
            {
                cf.Rule = rule;
            }

            if (TryString(cancelled, "column", out var cc))
            {
                cf.Column = cc;
            }

            if (TryString(cancelled, "status", out var cs))
            {
                cf.Status = cs;
            }

            if (cancelled.TryGetProperty("value", out var cv))
            {
                cf.Value = ReadScalar(cv);
            }

            entity.Cancelled = cf;
        }

        if (element.TryGetProperty("change", out var change) && change.ValueKind == JsonValueKind.Object)
        {
            var ch = new SourceMapChange();
            if (TryString(change, "strategy", out var strategy))
            {
                ch.Strategy = strategy;
            }

            if (TryString(change, "column", out var changeColumn))
            {
                ch.Column = changeColumn;
            }

            // A retired "lookbackDays" key, if a map still carries it, is ignored (research R5).
            entity.Change = ch;
        }

        return entity;
    }

    private static SourceMapField? ReadField(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var element))
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            return new SourceMapField(); // column: null → unusable, not an error
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var field = new SourceMapField();
        if (TryString(element, "column", out var column))
        {
            field.Column = column;
        }

        field.Columns = ReadStringList(element, "columns");

        if (TryString(element, "status", out var status))
        {
            field.Status = status;
        }

        return field;
    }

    /// <summary>
    /// A JSON array of strings, or null when absent or not an array. A non-string item becomes an
    /// empty string, which leaves the field without usable columns (the validator names it).
    /// </summary>
    private static List<string>? ReadStringList(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return element.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty)
            .ToList();
    }

    /// <summary>An amount field with its sign convention (asIs | negate | abs).</summary>
    private static SourceMapAmountField? ReadAmountField(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var element))
        {
            return null;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            return new SourceMapAmountField(); // column: null → unusable, not an error
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var field = new SourceMapAmountField();
        if (TryString(element, "column", out var column))
        {
            field.Column = column;
        }

        if (TryString(element, "amountSign", out var sign))
        {
            field.AmountSign = sign;
        }

        // multiply is allowed on purchaseLine/salesLine grossAmount only, but it is read on every
        // amount field so the validator can reject it wherever it does not belong.
        field.Multiply = ReadStringList(element, "multiply");

        if (TryString(element, "status", out var status))
        {
            field.Status = status;
        }

        return field;
    }

    /// <summary>
    /// A filter or cancelled value: a string, a whole number that fits in <see cref="long"/>
    /// (kept as <c>long</c> so the SQL parameter stays integer-typed, not decimal), a decimal
    /// number for the rest, or null when the JSON value is neither (or a number outside decimal
    /// range). Null makes the validator report <c>filter-value-invalid</c>; parsing never throws.
    /// </summary>
    private static object? ReadScalar(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Number:
                if (!value.TryGetDecimal(out var number))
                {
                    return null;
                }

                if (number == decimal.Truncate(number) &&
                    number >= long.MinValue && number <= long.MaxValue)
                {
                    return (long)number;
                }

                return number;
            default:
                return null;
        }
    }

    private static bool TryString(JsonElement element, string name, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property))
        {
            return false;
        }

        if (property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString();
            return true;
        }

        if (property.ValueKind == JsonValueKind.Null)
        {
            return true; // explicit null
        }

        return false;
    }
}
