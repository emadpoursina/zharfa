namespace Zharfa.Api.Purchasing;

using System;
using System.Collections.Generic;
using System.Linq;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// Sales totals of one Jalali month, recomputed in C# from mapped source rows (FR-019, research R11).
/// It is the source side of <c>reconcile sales</c>: it applies the definitions in
/// <c>docs/metrics/sales.md</c> and shares no SQL with <c>mabna.fn_sales_totals</c>.
/// Amounts are rounded to 4 decimals as the database stores them. Pure: no I/O.
/// </summary>
/// <param name="Gross">Σ line amount of invoices (gross sales, after the basis, excl. VAT).</param>
/// <param name="Returns">Σ line amount of returns (positive figure).</param>
/// <param name="Net">Gross − returns (may be negative; excl. VAT, by document date).</param>
/// <param name="Discounts">Σ (line discount + document-discount share) of invoices and returns.</param>
/// <param name="VatInvoice">Σ header tax of invoices; null when header tax is unavailable or a product filter is set.</param>
/// <param name="VatReturn">Σ header tax of returns; null when header tax is unavailable or a product filter is set.</param>
/// <param name="Vat">VatInvoice − VatReturn; null when header tax is unavailable or a product filter is set.</param>
/// <param name="WithTax">Net + Vat; null when either is unavailable or a product filter is set.</param>
/// <param name="DocumentCount">Non-cancelled documents of the month that match the pharmacy filter.</param>
public sealed record SalesTotals(
    decimal Gross,
    decimal Returns,
    decimal Net,
    decimal Discounts,
    decimal? VatInvoice,
    decimal? VatReturn,
    decimal? Vat,
    decimal? WithTax,
    int DocumentCount);

public static class SalesSourceTotalsCalculator
{
    public const string InvoiceType = "invoice";
    public const string ReturnType = "return";

    /// <summary>
    /// Computes the totals of one month and filter from a single line list (legacy shape): a line
    /// attaches to the header type whose key matches; an unlinked or ambiguous line is skipped.
    /// </summary>
    public static SalesTotals Compute(
        IReadOnlyList<SalesDocumentRecord> documents,
        IReadOnlyList<SalesLineRecord> lines,
        int jalaliYear,
        int jalaliMonth,
        string? pharmacySourceKey,
        string? productSourceKey,
        string discountBasis,
        bool vatMapped)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentException.ThrowIfNullOrWhiteSpace(discountBasis);

        var invoices = BuildHeaders(documents, InvoiceType);
        var returns = BuildHeaders(documents, ReturnType);
        var invoiceLines = new List<SalesLineRecord>();
        var returnLines = new List<SalesLineRecord>();
        foreach (var line in lines)
        {
            var hasInvoice = invoices.ContainsKey(line.DocumentSourceKey);
            var hasReturn = returns.ContainsKey(line.DocumentSourceKey);
            if (hasInvoice == hasReturn)
            {
                continue;
            }

            (hasInvoice ? invoiceLines : returnLines).Add(line);
        }

        return ComputeCore(documents, invoiceLines, returnLines, jalaliYear, jalaliMonth,
            pharmacySourceKey, productSourceKey, discountBasis, vatMapped);
    }

    /// <summary>
    /// Computes the totals of one month and filter from independent invoice and return line lists
    /// (spec 011): invoice lines belong only to invoice headers and return lines only to return
    /// headers, so a header-key collision never mixes the two.
    /// </summary>
    public static SalesTotals Compute(
        IReadOnlyList<SalesDocumentRecord> documents,
        IReadOnlyList<SalesLineRecord> invoiceLines,
        IReadOnlyList<SalesReturnLineRecord> returnLines,
        int jalaliYear,
        int jalaliMonth,
        string? pharmacySourceKey,
        string? productSourceKey,
        string discountBasis,
        bool vatMapped)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(invoiceLines);
        ArgumentNullException.ThrowIfNull(returnLines);
        ArgumentException.ThrowIfNullOrWhiteSpace(discountBasis);

        var convertedReturns = returnLines
            .Select(line => new SalesLineRecord(
                line.DocumentSourceKey, line.SourceKey, line.ProductSourceKey, line.Quantity, line.GrossAmount, line.LineDiscount, null))
            .ToList();
        return ComputeCore(documents, invoiceLines, convertedReturns, jalaliYear, jalaliMonth,
            pharmacySourceKey, productSourceKey, discountBasis, vatMapped);
    }

    private static SalesTotals ComputeCore(
        IReadOnlyList<SalesDocumentRecord> documents,
        IReadOnlyList<SalesLineRecord> invoiceLines,
        IReadOnlyList<SalesLineRecord> returnLines,
        int jalaliYear,
        int jalaliMonth,
        string? pharmacySourceKey,
        string? productSourceKey,
        string discountBasis,
        bool vatMapped)
    {
        var invoices = BuildHeaders(documents, InvoiceType);
        var returns = BuildHeaders(documents, ReturnType);
        var invoiceLinesByDocument = GroupLines(invoices, invoiceLines);
        var returnLinesByDocument = GroupLines(returns, returnLines);

        var lineAndDocument = string.Equals(discountBasis.Trim(), SalesDiscountBasis.LineAndDocument, StringComparison.OrdinalIgnoreCase);
        // Header tax cannot be split by product: a product-filtered VAT is unavailable, never
        // apportioned or zero (spec 011 FR-019).
        var includeVat = vatMapped && productSourceKey is null;

        decimal gross = 0;
        decimal returned = 0;
        decimal discounts = 0;
        decimal vatInvoice = 0;
        decimal vatReturn = 0;
        var documentCount = 0;

        foreach (var (headers, type, linesByDocument) in new[]
                 {
                     (invoices.Values, InvoiceType, invoiceLinesByDocument),
                     (returns.Values, ReturnType, returnLinesByDocument),
                 })
        {
            foreach (var header in headers)
            {
                if (!InPeriod(header, jalaliYear, jalaliMonth, pharmacySourceKey))
                {
                    continue;
                }

                documentCount++;
                if (includeVat)
                {
                    var headerTax = Round4(header.Tax ?? 0m);
                    if (type == InvoiceType)
                    {
                        vatInvoice += headerTax;
                    }
                    else
                    {
                        vatReturn += headerTax;
                    }
                }

                if (!linesByDocument.TryGetValue(header.SourceKey, out var group))
                {
                    continue;
                }

                // Every line of the document takes part in the discount allocation, before the product filter.
                var ordered = group.Values.OrderBy(l => l.SourceKey, StringComparer.Ordinal).ToList();
                var amounts = ordered
                    .Select(l => (Key: l.SourceKey, Amount: Round4(l.GrossAmount) - Round4(l.LineDiscount)))
                    .ToList();
                var shares = lineAndDocument
                    ? DiscountAllocator.ShareOf(amounts, Round4(header.DocDiscount))
                    : Enumerable.Repeat(0m, amounts.Count).ToList();

                for (var i = 0; i < ordered.Count; i++)
                {
                    var line = ordered[i];
                    var lineAmount = amounts[i].Amount - shares[i];
                    if (productSourceKey is not null && !string.Equals(line.ProductSourceKey, productSourceKey, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // Discounts: the line discount plus this line's share of the document discount.
                    discounts += Round4(line.LineDiscount) + shares[i];
                    if (type == InvoiceType)
                    {
                        gross += lineAmount;
                    }
                    else
                    {
                        returned += lineAmount;
                    }
                }
            }
        }

        var net = gross - returned;
        var vat = includeVat ? vatInvoice - vatReturn : (decimal?)null;
        return new SalesTotals(
            Gross: gross,
            Returns: returned,
            Net: net,
            Discounts: discounts,
            VatInvoice: includeVat ? vatInvoice : null,
            VatReturn: includeVat ? vatReturn : null,
            Vat: vat,
            WithTax: includeVat ? net + vat!.Value : null,
            DocumentCount: documentCount);
    }

    private static Dictionary<string, SalesDocumentRecord> BuildHeaders(
        IReadOnlyList<SalesDocumentRecord> documents, string docType)
    {
        var headers = new Dictionary<string, SalesDocumentRecord>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (document.DocType == docType)
            {
                headers[document.SourceKey] = document;
            }
        }

        return headers;
    }

    private static Dictionary<string, Dictionary<string, SalesLineRecord>> GroupLines(
        Dictionary<string, SalesDocumentRecord> headers,
        IReadOnlyList<SalesLineRecord> lines)
    {
        var grouped = new Dictionary<string, Dictionary<string, SalesLineRecord>>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (!headers.ContainsKey(line.DocumentSourceKey))
            {
                continue;
            }

            if (!grouped.TryGetValue(line.DocumentSourceKey, out var group))
            {
                group = new Dictionary<string, SalesLineRecord>(StringComparer.Ordinal);
                grouped[line.DocumentSourceKey] = group;
            }

            // A duplicate line key inside one document keeps its last row, as the upsert does.
            group[line.SourceKey] = line;
        }

        return grouped;
    }

    private static bool InPeriod(SalesDocumentRecord header, int jalaliYear, int jalaliMonth, string? pharmacySourceKey) =>
        !header.Cancelled &&
        header.JalaliYear == jalaliYear &&
        header.JalaliMonth == jalaliMonth &&
        (pharmacySourceKey is null || string.Equals(header.PharmacySourceKey, pharmacySourceKey, StringComparison.Ordinal));

    /// <summary>Rounds to 4 decimals, half away from zero, as <c>numeric(24,4)</c> storage does.</summary>
    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);
}
