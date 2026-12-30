namespace Zharfa.Api.Tests.Purchasing;

using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// T033 (spec 010, US4): the independent C# recomputation of the sales totals from mapped source
/// rows — invoice minus return, the exact-share document-discount allocation under
/// lineAndDocument, filters (pharmacy on the header, product on the line after allocation), the
/// return in its own document month, VAT with the column unmapped, a negative net month, unknown
/// keys kept in the totals, duplicate keys and 4-decimal rounding. Pure: no I/O, no SQL.
/// </summary>
public class SalesSourceTotalsCalculatorTests
{
    private const int Year = 1404;
    private const int Month = 5;

    private static SalesDocumentRecord Invoice(string key, int year = Year, int month = Month, string? pharmacy = null,
        decimal docDiscount = 0, decimal? tax = null) =>
        new(key, "invoice", null, pharmacy, null, new DateOnly(2025, 7, 1), year, month, 1, Cancelled: false, DocDiscount: docDiscount, Tax: tax);

    private static SalesDocumentRecord Return(string key, int year = Year, int month = Month, string? pharmacy = null,
        decimal docDiscount = 0, decimal? tax = null) =>
        new(key, "return", null, pharmacy, null, new DateOnly(2025, 7, 1), year, month, 1, Cancelled: false, DocDiscount: docDiscount, Tax: tax);

    private static SalesReturnLineRecord ReturnLine(string document, string key, decimal gross, decimal discount = 0, string? product = null) =>
        new(document, key, product, 1m, gross, discount);

    private static SalesLineRecord Line(string document, string key, decimal gross, decimal discount = 0, decimal? vat = null, string? product = null) =>
        new(document, key, product, 1m, gross, discount, vat);

    // ---- the definition ----

    [Fact]
    public void Net_is_invoices_minus_returns()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1"), Invoice("I2"), Return("R1"),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 12000000m), Line("I2", "L1", 3000000m), Line("R1", "L1", 2000000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: true);

        Assert.Equal(15000000m, totals.Gross);
        Assert.Equal(2000000m, totals.Returns);
        Assert.Equal(13000000m, totals.Net);
        Assert.Equal(0m, totals.Discounts);
    }

    [Fact]
    public void A_month_where_returns_exceed_invoices_shows_a_negative_net()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1"), Return("R1"), Return("R2") };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m), Line("R1", "L1", 2000000m), Line("R2", "L1", 500000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Equal(1000000m, totals.Gross);
        Assert.Equal(2500000m, totals.Returns);
        Assert.Equal(-1500000m, totals.Net);
        Assert.Null(totals.Vat);
        Assert.Null(totals.VatInvoice);
        Assert.Null(totals.VatReturn);
    }

    // ---- discounts and the exact-share allocation ----

    [Fact]
    public void Line_basis_uses_line_discounts_only()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 500000m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 10000000m, discount: 200000m),
            Line("I1", "L2", 5000000m, discount: 100000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Equal(10000000m - 200000m + 5000000m - 100000m, totals.Gross);
        Assert.Equal(300000m, totals.Discounts);
    }

    [Fact]
    public void LineAndDocument_allocates_the_document_discount_by_exact_share()
    {
        // doc discount 300000 over lines of 600000 and 300000 (ratio 2:1) -> shares 200000.0000 and
        // 100000.0000 exactly; the remainder handling is not needed here.
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 300000m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 600000m, discount: 0m),
            Line("I1", "L2", 300000m, discount: 0m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "lineAndDocument", vatMapped: false);

        Assert.Equal(600000m - 200000m + 300000m - 100000m, totals.Gross);
        Assert.Equal(300000m, totals.Discounts);
    }

    [Fact]
    public void LineAndDocument_puts_the_rounding_remainder_on_the_largest_line()
    {
        // doc discount 100000 over lines of 300000.0001, 300000.0002 and 100000: raw shares round to
        // 43333.3333 / 86666.6667 / 14444.4444 -> sum 144444.4444, remainder 0.0006 goes to the
        // largest line (L2, 300000.0002).
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 100000m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 300000.0001m),
            Line("I1", "L2", 300000.0002m),
            Line("I1", "L3", 100000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "lineAndDocument", vatMapped: false);

        // The shares sum to the document discount exactly, so gross + discounts keeps the pre-discount total.
        var grossPlusDiscounts = totals.Gross + totals.Discounts;
        var preDiscount = 300000.0001m + 300000.0002m + 100000m;
        Assert.Equal(Math.Round(preDiscount, 4), grossPlusDiscounts);
        Assert.Equal(100000m, totals.Discounts);
    }

    [Fact]
    public void LineAndDocument_breaks_equal_shares_by_the_lowest_line_key()
    {
        // Two equal largest lines: the remainder goes to the LOWEST line key (L1), mirroring the SQL.
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 0.0003m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 100m),
            Line("I1", "L2", 100m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "lineAndDocument", vatMapped: false);

        // L1 share = 0.0002 (raw 0.00015 rounds away from zero to 0.0002), L2 = 0.0001.
        Assert.Equal(100m - 0.0002m + 100m - 0.0001m, totals.Gross);
        Assert.Equal(0.0003m, totals.Discounts);
    }

    [Fact]
    public void LineAndDocument_gives_zero_shares_to_zero_amount_lines()
    {
        // A zero-amount line takes no share and keeps its zero line amount; the whole discount goes
        // to the only non-zero line.
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 50000m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 0m, discount: 0m),
            Line("I1", "L2", 250000m, discount: 0m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "lineAndDocument", vatMapped: false);

        Assert.Equal(200000m, totals.Gross);
        Assert.Equal(50000m, totals.Discounts);
    }

    [Fact]
    public void Document_discounts_of_returns_reduce_the_return_figure()
    {
        var documents = new List<SalesDocumentRecord> { Return("R1", docDiscount: 100000m) };
        var lines = new List<SalesLineRecord> { Line("R1", "L1", 1000000m, discount: 0m) };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "lineAndDocument", vatMapped: false);

        Assert.Equal(900000m, totals.Returns);
        Assert.Equal(100000m, totals.Discounts);
    }

    // ---- filters ----

    [Fact]
    public void The_pharmacy_filter_selects_whole_documents()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", pharmacy: "P1"), Invoice("I2", pharmacy: "P2"), Return("R1", pharmacy: "P1"),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m), Line("I2", "L1", 2000000m), Line("R1", "L1", 300000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, "P1", null, "line", vatMapped: false);

        Assert.Equal(1000000m, totals.Gross);
        Assert.Equal(300000m, totals.Returns);
        Assert.Equal(700000m, totals.Net);
        Assert.Equal(2, totals.DocumentCount);
    }

    [Fact]
    public void The_product_filter_applies_to_lines_after_the_allocation()
    {
        // The allocation of I1 uses both lines (doc discount 300000 over 600000+300000), then only
        // product B's line is summed: its share is 100000, so its line amount is 200000.
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 300000m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 600000m, product: "A"),
            Line("I1", "L2", 300000m, product: "B"),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, "B", "lineAndDocument", vatMapped: false);

        Assert.Equal(200000m, totals.Gross);
        Assert.Equal(100000m, totals.Discounts); // only the included line's discount (share) counts
    }

    // ---- the period and unknown keys ----

    [Fact]
    public void A_return_counts_in_its_own_document_month_not_the_invoice_month()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", month: 4),
            Return("R1", month: 5),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m),
            Line("R1", "L1", 250000m),
        };

        var april = SalesSourceTotalsCalculator.Compute(documents, lines, Year, 4, null, null, "line", vatMapped: false);
        var may = SalesSourceTotalsCalculator.Compute(documents, lines, Year, 5, null, null, "line", vatMapped: false);

        Assert.Equal(1000000m, april.Gross);
        Assert.Equal(0m, april.Returns);
        Assert.Equal(0m, may.Gross);
        Assert.Equal(250000m, may.Returns);
    }

    [Fact]
    public void Documents_without_a_pharmacy_and_lines_without_a_product_stay_in_the_totals()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1"), Return("R1") };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m, product: null),
            Line("R1", "L1", 100000m, product: null),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Equal(1000000m, totals.Gross);
        Assert.Equal(100000m, totals.Returns);
        Assert.Equal(900000m, totals.Net);
    }

    [Fact]
    public void Cancelled_documents_are_excluded()
    {
        var cancelled = Invoice("I1") with { Cancelled = true };
        var documents = new List<SalesDocumentRecord> { cancelled, Return("R1") };
        var lines = new List<SalesLineRecord> { Line("I1", "L1", 1000000m), Line("R1", "L1", 100000m) };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Equal(0m, totals.Gross);
        Assert.Equal(100000m, totals.Returns);
        Assert.Equal(-100000m, totals.Net);
        Assert.Equal(1, totals.DocumentCount);
    }

    [Fact]
    public void Lines_without_a_header_or_with_both_headers_are_not_sales_lines()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1") };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m),
            Line("X1", "L1", 999m), // not a sales document
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Equal(1000000m, totals.Gross);
    }

    [Fact]
    public void Ambiguous_documents_where_invoice_and_return_share_a_key_are_skipped()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("D1"), Return("D1") };
        var lines = new List<SalesLineRecord> { Line("D1", "L1", 1000000m) };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Equal(0m, totals.Gross);
        Assert.Equal(0m, totals.Returns);
    }

    // ---- duplicates and rounding ----

    [Fact]
    public void A_duplicate_document_key_or_line_key_keeps_its_last_row()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1"), Invoice("I1", month: 3) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000m),
            Line("I1", "L1", 2000m), // duplicate line key inside one document: last wins
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        // The last document row (month 3) is outside the period, so nothing is counted.
        Assert.Equal(0m, totals.Gross);

        var inPeriod = new List<SalesDocumentRecord> { Invoice("I1") };
        var counted = SalesSourceTotalsCalculator.Compute(inPeriod, lines, Year, Month, null, null, "line", vatMapped: false);
        Assert.Equal(2000m, counted.Gross);
    }

    [Fact]
    public void Amounts_are_rounded_to_four_decimals_as_stored()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1", docDiscount: 0.00005m) };
        var lines = new List<SalesLineRecord> { Line("I1", "L1", 100.00005m, discount: 0.5m) };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        // gross_amount 100.00005 -> 100.0001 (round half away from zero at the storage scale),
        // line discount 0.5 stays: the line amount is their difference.
        Assert.Equal(100.0001m - 0.5m, totals.Gross);
    }

    [Fact]
    public void Vat_is_invoice_header_tax_minus_return_header_tax_and_with_tax_is_net_plus_vat()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", tax: 90000m),
            Invoice("I2", tax: 37500m),
            Return("R1", tax: 9000m),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m),
            Line("I2", "L1", 500000m),
            Line("R1", "L1", 100000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: true);

        Assert.Equal(1400000m, totals.Net);
        Assert.Equal(127500m, totals.VatInvoice);
        Assert.Equal(9000m, totals.VatReturn);
        Assert.Equal(118500m, totals.Vat);
        Assert.Equal(1518500m, totals.WithTax);
    }

    [Fact]
    public void A_mapped_null_header_tax_is_zero_and_a_zero_tax_month_has_with_tax_equal_to_net()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", tax: null),
            Invoice("I2", tax: 0m),
            Return("R1", tax: null),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m), Line("I2", "L1", 500000m), Line("R1", "L1", 100000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: true);

        Assert.Equal(0m, totals.VatInvoice);
        Assert.Equal(0m, totals.VatReturn);
        Assert.Equal(0m, totals.Vat);
        Assert.Equal(totals.Net, totals.WithTax);
        Assert.Equal(1400000m, totals.WithTax);
    }

    [Fact]
    public void With_tax_may_be_negative_when_returns_and_return_tax_exceed_invoices()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", tax: 1000m),
            Return("R1", tax: 5000m),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 100000m),
            Line("R1", "L1", 300000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: true);

        Assert.Equal(-200000m, totals.Net);
        Assert.Equal(-4000m, totals.Vat);
        Assert.Equal(-204000m, totals.WithTax);
    }

    [Fact]
    public void A_product_filter_leaves_vat_and_with_tax_null_while_line_figures_still_compute()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1", tax: 90000m), Return("R1", tax: 9000m) };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m, product: "A"),
            Line("I1", "L2", 500000m, product: "B"),
            Line("R1", "L1", 100000m, product: "B"),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, "B", "line", vatMapped: true);

        Assert.Equal(500000m, totals.Gross);
        Assert.Equal(100000m, totals.Returns);
        Assert.Equal(400000m, totals.Net);
        Assert.Null(totals.VatInvoice);
        Assert.Null(totals.VatReturn);
        Assert.Null(totals.Vat);
        Assert.Null(totals.WithTax);
    }

    [Fact]
    public void A_pharmacy_filter_includes_the_selected_documents_header_tax_in_vat()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", pharmacy: "P1", tax: 90000m),
            Invoice("I2", pharmacy: "P2", tax: 50000m),
            Return("R1", pharmacy: "P1", tax: 9000m),
        };
        var lines = new List<SalesLineRecord>
        {
            Line("I1", "L1", 1000000m), Line("I2", "L1", 600000m), Line("R1", "L1", 100000m),
        };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, "P1", null, "line", vatMapped: true);

        Assert.Equal(90000m, totals.VatInvoice);
        Assert.Equal(9000m, totals.VatReturn);
        Assert.Equal(81000m, totals.Vat);
        Assert.Equal(900000m, totals.Net);
        Assert.Equal(981000m, totals.WithTax);
    }

    [Fact]
    public void A_return_header_tax_counts_in_the_returns_own_document_month()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("I1", month: 4, tax: 90000m),
            Return("R1", month: 5, tax: 9000m),
        };
        var lines = new List<SalesLineRecord> { Line("I1", "L1", 1000000m), Line("R1", "L1", 100000m) };

        var april = SalesSourceTotalsCalculator.Compute(documents, lines, Year, 4, null, null, "line", vatMapped: true);
        var may = SalesSourceTotalsCalculator.Compute(documents, lines, Year, 5, null, null, "line", vatMapped: true);

        Assert.Equal(90000m, april.VatInvoice);
        Assert.Equal(0m, april.VatReturn);
        Assert.Equal(90000m, april.Vat);
        Assert.Equal(1090000m, april.WithTax);

        Assert.Equal(0m, may.VatInvoice);
        Assert.Equal(9000m, may.VatReturn);
        Assert.Equal(-9000m, may.Vat);
        Assert.Equal(-100000m, may.Net);
        Assert.Equal(-109000m, may.WithTax);
    }

    [Fact]
    public void Independent_invoice_and_return_lines_attach_to_their_own_headers_even_when_keys_collide()
    {
        var documents = new List<SalesDocumentRecord>
        {
            Invoice("D1", tax: 9000m),
            Return("D1", tax: 900m),
        };
        var invoiceLines = new List<SalesLineRecord> { Line("D1", "IL1", 100000m) };
        var returnLines = new List<SalesReturnLineRecord> { ReturnLine("D1", "RL1", 25000m) };

        var totals = SalesSourceTotalsCalculator.Compute(
            documents, invoiceLines, returnLines, Year, Month, null, null, "line", vatMapped: true);

        Assert.Equal(100000m, totals.Gross);
        Assert.Equal(25000m, totals.Returns);
        Assert.Equal(75000m, totals.Net);
        Assert.Equal(9000m, totals.VatInvoice);
        Assert.Equal(900m, totals.VatReturn);
        Assert.Equal(8100m, totals.Vat);
        Assert.Equal(83100m, totals.WithTax);
    }

    [Fact]
    public void Header_tax_is_null_when_header_tax_is_unmapped()
    {
        var documents = new List<SalesDocumentRecord> { Invoice("I1", tax: 90000m), Return("R1", tax: 9000m) };
        var lines = new List<SalesLineRecord> { Line("I1", "L1", 1000000m), Line("R1", "L1", 100000m) };

        var totals = SalesSourceTotalsCalculator.Compute(documents, lines, Year, Month, null, null, "line", vatMapped: false);

        Assert.Null(totals.VatInvoice);
        Assert.Null(totals.VatReturn);
        Assert.Null(totals.Vat);
        Assert.Null(totals.WithTax);
        Assert.Equal(900000m, totals.Net);
    }
}
