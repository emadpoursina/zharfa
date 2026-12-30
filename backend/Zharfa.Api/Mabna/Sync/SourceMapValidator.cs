namespace Zharfa.Api.Mabna.Sync;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Zharfa.Api.Mabna;

/// <summary>
/// Validates a loaded source map against contracts/source-map.md rules 1–6.
/// Returns a list of problems (Persian message + machine code) and never
/// throws. Items with status <c>unknown</c> or <c>column: null</c> are not
/// errors — they only make dependent metrics unavailable
/// (see <see cref="Purchasing.MetricAvailability"/>).
/// </summary>
public static class SourceMapValidator
{
    private static readonly string[] DateFormats = { "jalaliText", "jalaliInt", "gregorian" };
    private static readonly string[] AmountSigns = { "asIs", "negate", "abs" };
    private static readonly string[] ChangeStrategies = { "rowversion", "modifiedAt", "idWatermark", "full" };

    /// <summary>The candidate balance mixes the code knows (contracts/source-map.md). Anything else is unknown.</summary>
    private static readonly string[] KnownBalanceMixes = { "openPayablesPlusUnpaidCheques" };

    /// <summary>Statuses a top-level item may carry (contracts/source-map.md). Anything else is a validation error.</summary>
    private static readonly string[] KnownStatuses = { "confirmed", "corrected", "candidate", "unknown" };

    /// <param name="policy">Connector policy used for rule 2 (exclusions + allowlist).</param>
    public static IReadOnlyList<SourceMapProblem> Validate(SourceMap? map, MabnaObjectPolicy policy)
    {
        var problems = new List<SourceMapProblem>();
        if (map is null)
        {
            problems.Add(new SourceMapProblem("map-missing",
                "نقشه منبع بارگذاری نشده است. The source map is not loaded."));
            return problems;
        }

        // Rule 2: object and column identifiers, hard exclusions, allowlist.
        foreach (var (entityName, entity) in Entities(map))
        {
            if (entity is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(entity.Object))
            {
                problems.Add(new SourceMapProblem("object-missing",
                    $"نهاد {entityName} object ندارد. Entity {entityName} has no object."));
                continue;
            }

            if (!MabnaObjectPolicy.TryParse(entity.Object, out var objectName, out var parseError))
            {
                problems.Add(new SourceMapProblem("object-invalid",
                    $"نام object نهاد {entityName} نامعتبر است: {parseError}. Invalid object identifier."));
                continue;
            }

            if (MabnaObjectPolicy.IsExcluded(objectName.Name))
            {
                problems.Add(new SourceMapProblem("object-excluded",
                    $"object نهاد {entityName} در فهرست محروم‌شده‌هاست. Object is hard-excluded."));
            }
            else
            {
                try
                {
                    policy.Authorize(entity.Object);
                }
                catch (MabnaAccessDeniedException)
                {
                    problems.Add(new SourceMapProblem("object-not-allowlisted",
                        $"object نهاد {entityName} در allowlist مجاز نیست. Object is not on the connector allowlist."));
                }
            }

            // Rule 3: HOST_ID()-filtered report views are never read live.
            if (string.Equals(entity.Kind, "view", StringComparison.OrdinalIgnoreCase))
            {
                if (entity.HostFiltered is null)
                {
                    problems.Add(new SourceMapProblem("host-filtered-missing",
                        $"kind=view برای {entityName} بدون hostFiltered مجاز نیست. A view must declare hostFiltered explicitly."));
                }
                else if (entity.HostFiltered == true)
                {
                    problems.Add(new SourceMapProblem("host-filtered",
                        $"نهاد {entityName} گزارش فیلترشده با HOST_ID() است و هرگز خوانده نمی‌شود. " +
                        "hostFiltered=true is never read on live Mabna."));
                }
            }
            else if (entity.HostFiltered == true)
            {
                problems.Add(new SourceMapProblem("host-filtered",
                    $"نهاد {entityName} hostFiltered=true دارد. hostFiltered must be false."));
            }

            // Rule 4: filter op/value.
            foreach (var filter in entity.Filter)
            {
                if (string.IsNullOrWhiteSpace(filter.Op) ||
                    !Enum.GetNames<MabnaFilterOp>().Contains(filter.Op))
                {
                    problems.Add(new SourceMapProblem("filter-op-invalid",
                        $"عملگر فیلتر {filter.Op ?? "(خالی)"} برای {entityName} نامعتبر است. " +
                        "filter[].op must be a MabnaFilterOp name."));
                }

                if (filter.Value is null ||
                    filter.Value is not (string or decimal or double or int or long or float))
                {
                    problems.Add(new SourceMapProblem("filter-value-invalid",
                        $"مقدار فیلتر {filter.Column ?? "?"} برای {entityName} باید عدد یا رشته باشد. " +
                        "filter[].value must be a number or string."));
                }
            }

            // Rules 4–5: enum-valued fields.
            if (entity.Date is not null &&
                (string.IsNullOrWhiteSpace(entity.Date.Format) ||
                 !DateFormats.Contains(entity.Date.Format)))
            {
                problems.Add(new SourceMapProblem("date-format-invalid",
                    $"قالب تاریخ '{entity.Date.Format ?? "(خالی)"}' برای {entityName} نامعتبر است. " +
                    "date.format must be jalaliText, jalaliInt or gregorian."));
            }

            if (entity.GrossAmount is not null &&
                (string.IsNullOrWhiteSpace(entity.GrossAmount.AmountSign) ||
                 !AmountSigns.Contains(entity.GrossAmount.AmountSign)))
            {
                problems.Add(new SourceMapProblem("amount-sign-invalid",
                    $"amountSign '{entity.GrossAmount.AmountSign}' برای {entityName} نامعتبر است. " +
                    "amountSign must be asIs, negate or abs."));
            }

            // Phase 6 amount fields (payable remaining is signed, cheque/payment amounts are non-negative).
            if (entity.Amount is not null &&
                (string.IsNullOrWhiteSpace(entity.Amount.AmountSign) ||
                 !AmountSigns.Contains(entity.Amount.AmountSign)))
            {
                problems.Add(new SourceMapProblem("amount-sign-invalid",
                    $"amountSign '{entity.Amount.AmountSign}' برای {entityName} نامعتبر است. " +
                    "amountSign must be asIs, negate or abs."));
            }

            if (entity.RemainingAmount is not null &&
                (string.IsNullOrWhiteSpace(entity.RemainingAmount.AmountSign) ||
                 !AmountSigns.Contains(entity.RemainingAmount.AmountSign)))
            {
                problems.Add(new SourceMapProblem("amount-sign-invalid",
                    $"amountSign '{entity.RemainingAmount.AmountSign}' برای {entityName} نامعتبر است. " +
                    "amountSign must be asIs, negate or abs."));
            }

            if (entity.ClearedAt is not null &&
                (string.IsNullOrWhiteSpace(entity.ClearedAt.Format) ||
                 !DateFormats.Contains(entity.ClearedAt.Format)))
            {
                problems.Add(new SourceMapProblem("date-format-invalid",
                    $"قالب تاریخ '{entity.ClearedAt.Format ?? "(خالی)"}' برای {entityName} نامعتبر است. " +
                    "clearedAt.format must be jalaliText, jalaliInt or gregorian."));
            }

            // Phase 8: receivableCheque.dueDate is a date field like every other date.
            if (entity.DueDate is not null &&
                (string.IsNullOrWhiteSpace(entity.DueDate.Format) ||
                 !DateFormats.Contains(entity.DueDate.Format)))
            {
                problems.Add(new SourceMapProblem("date-format-invalid",
                    $"قالب تاریخ '{entity.DueDate.Format ?? "(خالی)"}' برای {entityName} نامعتبر است. " +
                    "dueDate.format must be jalaliText, jalaliInt or gregorian."));
            }

            if (entity.Change is not null &&
                (string.IsNullOrWhiteSpace(entity.Change.Strategy) ||
                 !ChangeStrategies.Contains(entity.Change.Strategy)))
            {
                problems.Add(new SourceMapProblem("change-strategy-invalid",
                    $"استراتژی تغییر '{entity.Change.Strategy ?? "(خالی)"}' برای {entityName} نامعتبر است. " +
                    "change.strategy must be rowversion, modifiedAt, idWatermark or full."));
            }

            // Rule 2: change.column is a column name like every other mapped column.
            if (entity.Change?.Column is not null && !MabnaObjectPolicy.IsValidIdentifier(entity.Change.Column))
            {
                problems.Add(new SourceMapProblem("column-invalid",
                    $"نام ستون تغییر '{entity.Change.Column}' در {entityName} نامعتبر است. Invalid change column identifier."));
            }

            foreach (var (fieldName, field) in NamedFields(entity))
            {
                if (field?.Column is not null && !MabnaObjectPolicy.IsValidIdentifier(field.Column))
                {
                    problems.Add(new SourceMapProblem("column-invalid",
                        $"نام ستون '{field.Column}' در {entityName} نامعتبر است. Invalid column identifier."));
                }

                foreach (var listed in ListedColumns(field))
                {
                    if (!MabnaObjectPolicy.IsValidIdentifier(listed))
                    {
                        problems.Add(new SourceMapProblem("column-invalid",
                            $"نام ستون '{listed}' در {entityName}.{fieldName} نامعتبر است. Invalid column identifier."));
                    }
                }

                // Composite columns: key and documentKey only. multiply: purchaseLine.grossAmount only.
                if (field?.Columns is { Count: > 0 } && fieldName is not ("key" or "documentKey"))
                {
                    problems.Add(new SourceMapProblem("columns-not-allowed",
                        $"columns فقط برای key و documentKey مجاز است ({entityName}.{fieldName}). " +
                        "A column list is allowed on key and documentKey only."));
                }

                if (field is SourceMapAmountField { Multiply.Count: > 0 } &&
                    !((entityName == "purchaseLine" || entityName == "salesLine" || entityName == "salesReturnLine") &&
                      fieldName == "grossAmount"))
                {
                    problems.Add(new SourceMapProblem("multiply-not-allowed",
                        $"multiply فقط برای purchaseLine.grossAmount، salesLine.grossAmount و salesReturnLine.grossAmount مجاز است ({entityName}.{fieldName}). " +
                        "multiply is allowed on purchaseLine.grossAmount, salesLine.grossAmount and salesReturnLine.grossAmount only."));
                }
            }

            if (entityName != "salesReturnLine" &&
                entity.GrossAmount is { Multiply: { Count: > 0 } multiply } && multiply.Count < 2)
            {
                problems.Add(new SourceMapProblem("multiply-invalid",
                    $"multiply در {entityName}.grossAmount باید دست‌کم دو ستون داشته باشد. " +
                    "grossAmount.multiply needs at least two columns."));
            }

            // Composite key: keyset paging needs one unique, non-null column (e.g. rowguid).
            var compositeKey = entity.Key?.ColumnList.Count > 1;
            if (compositeKey && entity.PageColumn?.HasColumns != true)
            {
                problems.Add(new SourceMapProblem("page-column-missing",
                    $"کلید {entityName} چندستونی است و pageColumn (ستون یکتا مثل rowguid) لازم دارد. " +
                    "A composite key requires pageColumn (a unique, non-null column such as rowguid)."));
            }

            if (entity.PageColumn?.Columns is { Count: > 0 })
            {
                problems.Add(new SourceMapProblem("columns-not-allowed",
                    $"pageColumn در {entityName} باید یک ستون باشد. pageColumn must be a single column."));
            }

            if (compositeKey &&
                string.Equals(entity.Change?.Strategy, "idWatermark", StringComparison.Ordinal) &&
                string.IsNullOrWhiteSpace(entity.Change?.Column))
            {
                problems.Add(new SourceMapProblem("change-column-missing",
                    $"idWatermark با کلید چندستونی در {entityName} به change.column عددی نیاز دارد. " +
                    "idWatermark with a composite key requires a numeric change.column."));
            }
            if (entity.Cancelled?.Column is not null &&
                !MabnaObjectPolicy.IsValidIdentifier(entity.Cancelled.Column))
            {
                problems.Add(new SourceMapProblem("column-invalid",
                    $"نام ستون لغو '{entity.Cancelled.Column}' در {entityName} نامعتبر است. Invalid column identifier."));
            }
        }

        // Rule 6: line linkage (purchase).
        var invoice = map.PurchaseInvoice;
        var line = map.PurchaseLine;
        if (line is not null && line.DocumentKey?.HasColumns != true)
        {
            problems.Add(new SourceMapProblem("document-key-missing",
                "purchaseLine.documentKey الزامی است. purchaseLine.documentKey is required."));
        }

        // Line documentKey text must be built like the header key text: same number of parts.
        if (line?.DocumentKey is { HasColumns: true } purchaseDocumentKey)
        {
            foreach (var (headerName, header) in new[] { ("purchaseInvoice", invoice), ("purchaseReturn", map.PurchaseReturn) })
            {
                if (header?.Key is { HasColumns: true } headerKey && headerKey.ColumnList.Count != purchaseDocumentKey.ColumnList.Count)
                {
                    problems.Add(new SourceMapProblem("document-key-mismatch",
                        $"تعداد ستون‌های purchaseLine.documentKey با کلید {headerName} برابر نیست. " +
                        $"purchaseLine.documentKey must have as many columns as {headerName}.key."));
                }
            }
        }

        // Phase 8 validation addition 4 (011): sales line linkage. Invoice lines attach only to
        // salesInvoice.key; return lines (their own entity) attach only to salesReturn.key.
        var salesLine = map.SalesLine;
        if (salesLine is not null && salesLine.DocumentKey?.HasColumns != true)
        {
            problems.Add(new SourceMapProblem("document-key-missing",
                "salesLine.documentKey الزامی است. salesLine.documentKey is required."));
        }

        if (salesLine?.DocumentKey is { HasColumns: true } salesDocumentKey &&
            map.SalesInvoice?.Key is { HasColumns: true } invoiceHeaderKey &&
            invoiceHeaderKey.ColumnList.Count != salesDocumentKey.ColumnList.Count)
        {
            problems.Add(new SourceMapProblem("document-key-mismatch",
                "تعداد ستون‌های salesLine.documentKey با کلید salesInvoice برابر نیست. " +
                "salesLine.documentKey must have as many columns as salesInvoice.key."));
        }

        var salesReturnLine = map.SalesReturnLine;
        if (salesReturnLine is not null)
        {
            if (salesReturnLine.DocumentKey?.HasColumns != true)
            {
                problems.Add(new SourceMapProblem("document-key-missing",
                    "salesReturnLine.documentKey الزامی است. salesReturnLine.documentKey is required."));
            }
            else if (map.SalesReturn?.Key is { HasColumns: true } returnHeaderKey &&
                     returnHeaderKey.ColumnList.Count != salesReturnLine.DocumentKey.ColumnList.Count)
            {
                problems.Add(new SourceMapProblem("document-key-mismatch",
                    "تعداد ستون‌های salesReturnLine.documentKey با کلید salesReturn برابر نیست. " +
                    "salesReturnLine.documentKey must have as many columns as salesReturn.key."));
            }

            // Return line amount is quantity x verified price: multiply with exactly two identifiers.
            if (salesReturnLine.GrossAmount is not { Multiply.Count: 2 })
            {
                problems.Add(new SourceMapProblem("multiply-invalid",
                    "salesReturnLine.grossAmount.multiply باید دقیقاً دو ستون داشته باشد. " +
                    "salesReturnLine.grossAmount.multiply requires exactly two columns."));
            }
        }

        // Phase 8: sales headers on the same object must be separable by their filters, like purchases.
        if (map.SalesInvoice is { } salesInvoice && map.SalesReturn is { } salesReturn &&
            !string.IsNullOrWhiteSpace(salesInvoice.Object) &&
            string.Equals(salesInvoice.Object, salesReturn.Object, StringComparison.OrdinalIgnoreCase) &&
            SameFilters(salesInvoice.Filter, salesReturn.Filter))
        {
            problems.Add(new SourceMapProblem("line-linkage-ambiguous",
                "salesInvoice و salesReturn بدون filter قابل تفکیک نیستند؛ ارتباط خط‌ها مبهم است. " +
                "Sales invoice and return entities without filters make line linkage ambiguous."));
        }

        // Phase 8 validation addition 7: productMaster.shared must be a boolean once its status is
        // confirmed/corrected; unknown (or candidate) is accepted and only makes top products unavailable.
        if (map.ProductMaster is { } productMaster &&
            (string.Equals(productMaster.Status?.Trim(), "confirmed", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(productMaster.Status?.Trim(), "corrected", StringComparison.OrdinalIgnoreCase)) &&
            productMaster.Shared is null)
        {
            problems.Add(new SourceMapProblem("product-master-shared-missing",
                "productMaster.shared باید با status تأییدشده مقدار boolean داشته باشد. " +
                "productMaster.shared must be a boolean when its status is confirmed or corrected."));
        }

        // Phase 8 validation addition 8: salesDiscountBasis (independent of the purchasing basis). A
        // missing item, or an unknown/candidate status, is accepted for loading and only makes the
        // dependent figures unavailable; a present item with a bad value or status is invalid.
        if (map.SalesDiscountBasis is { } salesBasis)
        {
            var valueKnown = string.IsNullOrWhiteSpace(salesBasis.Value) ||
                string.Equals(salesBasis.Value.Trim(), "line", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(salesBasis.Value.Trim(), "lineAndDocument", StringComparison.OrdinalIgnoreCase);
            var statusKnown = string.IsNullOrWhiteSpace(salesBasis.Status) ||
                KnownStatuses.Contains(salesBasis.Status.Trim());
            if (!valueKnown || !statusKnown)
            {
                problems.Add(new SourceMapProblem("sales-discount-basis-invalid",
                    $"پایه تخفیف فروش '{salesBasis.Value ?? "(خالی)"}' (status '{salesBasis.Status ?? "(خالی)"}') نامعتبر است؛ " +
                    "فقط value=line|lineAndDocument و status در {confirmed, corrected, candidate, unknown} مجاز است. " +
                    "salesDiscountBasis must be line or lineAndDocument with a known status."));
            }
        }

        // Phase 8 finish (011): customerTypes shape/status and pharmacy values.
        if (map.CustomerTypes is { } customerTypes)
        {
            var status = customerTypes.Status?.Trim();
            var statusKnown = !string.IsNullOrWhiteSpace(status) && KnownStatuses.Contains(status);
            var verified = string.Equals(status, "confirmed", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(status, "corrected", StringComparison.OrdinalIgnoreCase);
            if (customerTypes.ShapeInvalid || !statusKnown ||
                (verified && customerTypes.PharmacyValues.Count == 0))
            {
                problems.Add(new SourceMapProblem("customer-types-invalid",
                    "customerTypes باید pharmacyValues (فهرست رشته/عدد غیرخالی) و status معتبر داشته باشد؛ " +
                    "وضعیت confirmed/corrected بدون مقدار داروخانه مجاز نیست. " +
                    "customerTypes must have a known status and a pharmacyValues array of non-blank strings/numbers; " +
                    "confirmed/corrected requires at least one pharmacy value."));
            }
        }

        // Phase 6 (contracts/source-map.md "Validation additions"): a declared balance formula must name a
        // known mix; absent balanceFormula is not an error (it only makes the balance unavailable).
        if (map.BalanceFormula is not null &&
            (string.IsNullOrWhiteSpace(map.BalanceFormula.Mix) ||
             !KnownBalanceMixes.Contains(map.BalanceFormula.Mix.Trim())))
        {
            problems.Add(new SourceMapProblem("balance-mix-unknown",
                $"مخلوط مانده '{map.BalanceFormula.Mix ?? "(خالی)"}' شناخته نشده است. " +
                "balanceFormula.mix must be a known mix id."));
        }

        // Phase 6: a mapped payableCheque must declare instrumentType and state — either a column or an
        // explicit unknown status — so the formulas know which types/states they cover (FR-001).
        if (map.PayableCheque is not null &&
            (IsRequiredItemMissing(map.PayableCheque.InstrumentType) ||
             IsRequiredItemMissing(map.PayableCheque.State)))
        {
            problems.Add(new SourceMapProblem("payable-cheque-type-state-missing",
                "payableCheque.instrumentType و payableCheque.state باید ستون یا status=unknown صریح داشته باشند. " +
                "payableCheque requires an instrumentType and a state item (column or explicit unknown)."));
        }

        if (invoice is not null && map.PurchaseReturn is not null &&
            !string.IsNullOrWhiteSpace(invoice.Object) &&
            string.Equals(invoice.Object, map.PurchaseReturn.Object, StringComparison.OrdinalIgnoreCase) &&
            SameFilters(invoice.Filter, map.PurchaseReturn.Filter))
        {
            // Same object with identical filters (none counts as identical): invoice and
            // return documents (and therefore their lines) cannot be told apart.
            problems.Add(new SourceMapProblem("line-linkage-ambiguous",
                "invoice و return بدون filter قابل تفکیک نیستند؛ ارتباط خط‌ها مبهم است. " +
                "Invoice and return entities without filters make line linkage ambiguous."));
        }

        return problems;
    }

    /// <summary>
    /// True when both filter lists select the same rows: same column, operator and value,
    /// compared as a multiset (order does not matter). Two empty lists are the same.
    /// </summary>
    private static bool SameFilters(IEnumerable<SourceMapFilterField> left, IEnumerable<SourceMapFilterField> right) =>
        FilterKeys(left).SequenceEqual(FilterKeys(right), StringComparer.Ordinal);

    private static List<string> FilterKeys(IEnumerable<SourceMapFilterField> filters)
    {
        var keys = filters
            .Select(f => string.Join(
                "|",
                (f.Column ?? string.Empty).ToUpperInvariant(),
                (f.Op ?? string.Empty).ToUpperInvariant(),
                FilterValueKey(f.Value)))
            .ToList();
        keys.Sort(StringComparer.Ordinal);
        return keys;
    }

    /// <summary>
    /// Canonical text of a filter value for linkage comparison: whole numbers and decimals compare
    /// by their numeric value (0, 0.0 and 0m are the same), strings as their text.
    /// </summary>
    private static string FilterValueKey(object? value) => value switch
    {
        null => string.Empty,
        decimal d when d == decimal.Truncate(d) =>
            decimal.Truncate(d).ToString("0", CultureInfo.InvariantCulture),
        decimal d => d.ToString(CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.'),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static IEnumerable<(string Name, SourceMapEntity? Entity)> Entities(SourceMap map)
    {
        yield return ("vendor", map.Vendor);
        yield return ("product", map.Product);
        yield return ("purchaseInvoice", map.PurchaseInvoice);
        yield return ("purchaseReturn", map.PurchaseReturn);
        yield return ("purchaseLine", map.PurchaseLine);
        yield return ("productCategory", map.ProductCategory);
        yield return ("payableDocument", map.PayableDocument);
        yield return ("payableCheque", map.PayableCheque);
        yield return ("vendorPayment", map.VendorPayment);
        yield return ("paymentAllocation", map.PaymentAllocation);
        yield return ("pharmacy", map.Pharmacy);
        yield return ("salesRepresentative", map.SalesRepresentative);
        yield return ("salesInvoice", map.SalesInvoice);
        yield return ("salesReturn", map.SalesReturn);
        yield return ("salesLine", map.SalesLine);
        yield return ("salesReturnLine", map.SalesReturnLine);
        yield return ("receivableDocument", map.ReceivableDocument);
        yield return ("receivableCheque", map.ReceivableCheque);
    }

    /// <summary>
    /// A required Phase 6 item is present when it exists and carries either a column or an explicit
    /// <c>unknown</c> status. A missing item, or an item with neither, is invalid for a required formula item.
    /// </summary>
    private static bool IsRequiredItemMissing(SourceMapField? field) =>
        field is null ||
        (string.IsNullOrWhiteSpace(field.Column) &&
         !string.Equals(field.Status?.Trim(), "unknown", StringComparison.OrdinalIgnoreCase));

    /// <summary>Entries of a composite <c>columns</c> or <c>multiply</c> list (empty for a single column).</summary>
    private static IEnumerable<string> ListedColumns(SourceMapField? field) =>
        (field?.Columns ?? Enumerable.Empty<string>())
        .Concat((field as SourceMapAmountField)?.Multiply ?? Enumerable.Empty<string>());

    private static IEnumerable<(string Name, SourceMapField? Field)> NamedFields(SourceMapEntity entity)
    {
        yield return ("key", entity.Key);
        yield return ("pageColumn", entity.PageColumn);
        yield return ("name", entity.Name);
        yield return ("active", entity.Active);
        yield return ("number", entity.Number);
        yield return ("vendorKey", entity.VendorKey);
        yield return ("docDiscount", entity.DocDiscount);
        yield return ("tax", entity.Tax);
        yield return ("type", entity.Type);
        yield return ("documentKey", entity.DocumentKey);
        yield return ("productKey", entity.ProductKey);
        yield return ("quantity", entity.Quantity);
        yield return ("lineDiscount", entity.LineDiscount);
        yield return ("vat", entity.Vat);
        yield return ("code", entity.Code);
        yield return ("categoryKey", entity.CategoryKey);
        yield return ("amount", entity.Amount);
        yield return ("remainingAmount", entity.RemainingAmount);
        yield return ("instrumentType", entity.InstrumentType);
        yield return ("state", entity.State);
        yield return ("clearedAt", entity.ClearedAt);
        yield return ("instrumentKey", entity.InstrumentKey);
        yield return ("pharmacyKey", entity.PharmacyKey);
        yield return ("representativeKey", entity.RepresentativeKey);
        yield return ("dueDate", entity.DueDate);
        yield return ("date", entity.Date);
        yield return ("grossAmount", entity.GrossAmount);
        foreach (var filter in entity.Filter)
        {
            yield return ($"filter[{filter.Column}]", new SourceMapField { Column = filter.Column, Status = filter.Status });
        }
    }
}

/// <summary>
/// The production gate for the source map (Phase 8, spec 010 US3, FR-014):
/// <list type="bullet">
/// <item><b>Refusal:</b> a production configuration that points at the committed made-up
/// <c>Sim*</c> example objects (the simulator/demo map and allowlist) is refused — the examples are
/// demonstration stand-ins, never real objects.</item>
/// <item><b>Warning:</b> a Release 2 entity that is mapped but <c>candidate</c>/<c>unknown</c> in
/// production, or confirmed with an unusable essential item (<see cref="SalesEntityRequirements"/>), is never read (its source resolves to null and the run skips its table); the Data sync
/// page surfaces one warning per skipped entity so the missing table counts are explained.</item>
/// <item><b>Warning:</b> a sales or vendor-financial entity whose verified cancelled rule the sync cannot
/// apply (<see cref="SourceMapCancelledField.IsApplicable"/>); its table is still read.</item>
/// </list>
/// Demo/simulator mode is untouched: it keeps using the committed <c>Sim*</c> example map/allowlist.
/// </summary>
public static class SourceMapProductionGate
{
    /// <summary>The made-up prefix of every committed example object (FR-003, SC-008).</summary>
    public const string ExampleObjectPrefix = "Sim";

    /// <summary>
    /// Hard problems for a production map: every mapped object whose name carries the committed
    /// example prefix. Empty in demo mode (the caller decides) and for a real-objects map.
    /// </summary>
    public static IReadOnlyList<SourceMapProblem> Problems(SourceMap? map)
    {
        var problems = new List<SourceMapProblem>();
        if (map is null)
        {
            return problems;
        }

        foreach (var (entityName, entity) in AllEntities(map))
        {
            if (entity?.Object is null || !MabnaObjectPolicy.TryParse(entity.Object, out var name, out _))
            {
                continue;
            }

            if (name.Name.StartsWith(ExampleObjectPrefix, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add(new SourceMapProblem("example-object-in-production",
                    $"در حالت production نقشه منبع به object نمونه‌ای {entityName} اشاره می‌کند؛ " +
                    "objectهای نمونه‌ای (Sim*) فقط برای شبیه‌ساز/نمونه هستند. " +
                    $"A production source map must not point at the made-up example object of {entityName} " +
                    "(the Sim* examples are simulator/demo stand-ins)."));
            }
        }

        return problems;
    }

    /// <summary>
    /// Warnings for a production map: one per Release 2 entity that is mapped but unusable in
    /// production (candidate/unknown, or confirmed while an essential item such as the key or the page
    /// column of a composite key is not usable; the entity is skipped, never read), one per sales or
    /// vendor-financial entity whose verified cancelled rule the sync cannot apply (the entity is still
    /// read), plus one for an unusable top-level sales item. In every case the dependent figures read
    /// «داده در دسترس نیست». Messages name the logical entity and items only; no real object or column
    /// name is carried.
    /// </summary>
    public static IReadOnlyList<string> Warnings(SourceMap? map, bool isProduction)
    {
        var warnings = new List<string>();
        if (!isProduction || map is null)
        {
            return warnings;
        }

        foreach (var (entityName, entity, essentials) in SalesEntities(map))
        {
            if (entity is null)
            {
                continue; // absent entities are simply unmapped (a Release 1-only map)
            }

            if (string.IsNullOrWhiteSpace(entity.Object) || !SourceMap.IsStatusUsable(entity.Status, isProduction))
            {
                warnings.Add(
                    $"نهاد {entityName} در حالت production تأیید نشده است و خوانده نمی‌شود؛ شمارنده‌های این جدول صفر می‌ماند و شکل‌های وابسته «داده در دسترس نیست» را نشان می‌دهند. " +
                    $"Entity {entityName} is not verified for production and is never read; its table stays unsynced and the dependent figures show \"data unavailable\".");
                continue;
            }

            var blocking = essentials(entity, isProduction);
            if (blocking.Count > 0)
            {
                var items = blocking.Select(b => $"{entityName}.{b.Item}").ToList();
                warnings.Add(
                    $"نهاد {entityName} تأیید شده است، اما موارد ضروری آن در حالت production تأیید نشده یا ستون ندارند ({string.Join("، ", items)})؛ این نهاد خوانده نمی‌شود، جدول آن همگام نمی‌شود و شکل‌های وابسته «داده در دسترس نیست» را نشان می‌دهند. " +
                    $"Entity {entityName} is verified, but essential items are not verified for production or have no column ({string.Join(", ", items)}); it is never read, its table stays unsynced and the dependent figures show \"data unavailable\".");
                continue;
            }

            AddCancelledRuleWarning(warnings, entityName, entity, isProduction);
        }

        // Vendor financials (Release 1): only the cancelled rule warns; other unusable items just read unavailable.
        foreach (var (entityName, entity) in VendorFinancialEntities(map))
        {
            if (entity is not null && !string.IsNullOrWhiteSpace(entity.Object) && SourceMap.IsStatusUsable(entity.Status, isProduction))
            {
                AddCancelledRuleWarning(warnings, entityName, entity, isProduction);
            }
        }

        if (map.SalesDiscountBasis is { } basis && !string.IsNullOrWhiteSpace(basis.Value) &&
            !SourceMap.IsStatusUsable(basis.Status, isProduction))
        {
            warnings.Add(
                "پایه تخفیف فروش (salesDiscountBasis) در حالت production تأیید نشده است؛ شکل‌های مبلغ ردیف فروش «داده در دسترس نیست» را نشان می‌دهند. " +
                "The sales discount basis (salesDiscountBasis) is not verified for production; the sales line-amount figures show \"data unavailable\".");
        }

        if (map.CustomerTypes is { } customerTypes &&
            !SourceMap.IsStatusUsable(customerTypes.Status, isProduction))
        {
            warnings.Add(
                "نوع مشتری (customerTypes) در حالت production تأیید نشده است؛ داروخانه‌های فعال/برتر و سهم مشتریان غیرداروخانه «داده در دسترس نیست» را نشان می‌دهند. " +
                "The customer-type mapping (customerTypes) is not verified for production; active/top pharmacies and the non-pharmacy line show \"data unavailable\".");
        }

        return warnings;
    }

    /// <summary>
    /// Warns about a verified cancelled rule the sync cannot apply: the table is synced, but its cancelled
    /// documents cannot be told apart, so the dependent figures are unavailable.
    /// </summary>
    private static void AddCancelledRuleWarning(List<string> warnings, string entityName, SourceMapEntity entity, bool isProduction)
    {
        if (entity.Cancelled is not { IsApplicable: false } cancelled || !SourceMap.IsStatusUsable(cancelled.Status, isProduction))
        {
            return;
        }

        warnings.Add(
            $"قاعده {entityName}.cancelled تأیید شده است، اما همگام‌سازی نمی‌تواند آن را اعمال کند (فقط rule=column با ستون و مقدار، یا rule=none)؛ اسناد لغوشده جدا نمی‌شوند و شکل‌های وابسته «داده در دسترس نیست» را نشان می‌دهند. " +
            $"The verified rule {entityName}.cancelled cannot be applied by the sync (only rule=column with a column and value, or rule=none); cancelled documents are not separated and the dependent figures show \"data unavailable\".");
    }

    private static IEnumerable<(string Name, SourceMapEntity? Entity)> VendorFinancialEntities(SourceMap map)
    {
        yield return ("payableDocument", map.PayableDocument);
        yield return ("payableCheque", map.PayableCheque);
        yield return ("vendorPayment", map.VendorPayment);
    }

    private static IEnumerable<(string Name, SourceMapEntity? Entity)> AllEntities(SourceMap map)
    {
        yield return ("vendor", map.Vendor);
        yield return ("product", map.Product);
        yield return ("purchaseInvoice", map.PurchaseInvoice);
        yield return ("purchaseReturn", map.PurchaseReturn);
        yield return ("purchaseLine", map.PurchaseLine);
        yield return ("productCategory", map.ProductCategory);
        yield return ("payableDocument", map.PayableDocument);
        yield return ("payableCheque", map.PayableCheque);
        yield return ("vendorPayment", map.VendorPayment);
        yield return ("paymentAllocation", map.PaymentAllocation);
        yield return ("pharmacy", map.Pharmacy);
        yield return ("salesRepresentative", map.SalesRepresentative);
        yield return ("salesInvoice", map.SalesInvoice);
        yield return ("salesReturn", map.SalesReturn);
        yield return ("salesLine", map.SalesLine);
        yield return ("salesReturnLine", map.SalesReturnLine);
        yield return ("receivableDocument", map.ReceivableDocument);
        yield return ("receivableCheque", map.ReceivableCheque);
    }

    private static IEnumerable<(string Name, SourceMapEntity? Entity, Func<SourceMapEntity?, bool, IReadOnlyList<SalesBlockingItem>> Essentials)> SalesEntities(SourceMap map)
    {
        yield return ("pharmacy", map.Pharmacy, SalesEntityRequirements.Master);
        yield return ("salesRepresentative", map.SalesRepresentative, SalesEntityRequirements.Master);
        yield return ("salesInvoice", map.SalesInvoice, SalesEntityRequirements.Document);
        yield return ("salesReturn", map.SalesReturn, SalesEntityRequirements.Document);
        yield return ("salesLine", map.SalesLine, SalesEntityRequirements.Line);
        yield return ("salesReturnLine", map.SalesReturnLine, SalesEntityRequirements.ReturnLine);
        yield return ("receivableDocument", map.ReceivableDocument, SalesEntityRequirements.Document);
        yield return ("receivableCheque", map.ReceivableCheque, SalesEntityRequirements.Cheque);
    }
}
