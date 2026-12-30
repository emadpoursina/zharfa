namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// T021 (spec 010): <see cref="SalesRowMapper"/> maps source rows of the seven Release 2 entities —
/// composite keys, invoice/return doc types, ي/ك normalization, the three date formats, amount signs,
/// the cancelled rules, unmapped document discount/VAT, and rejection codes. Pure: no I/O.
/// </summary>
public class SalesMappingTests
{
    /// <summary>Builds the sales part of a map (all items candidate → demo-usable) with optional edits.</summary>
    private static SalesMapping Mapping(Action<JsonObject>? edit = null)
    {
        var root = new JsonObject
        {
            ["version"] = 1,
            ["entities"] = new JsonObject
            {
                // Minimal Release 1 entities: SourceMap.Parse requires purchaseInvoice/purchaseLine.
                ["purchaseInvoice"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = "candidate" },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = "candidate" },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["purchaseReturn"] = new JsonObject
                {
                    ["object"] = "dbo.SimRetDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = "candidate" },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = "candidate" },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["purchaseLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "ItemID", ["status"] = "candidate" },
                    ["documentKey"] = new JsonObject { ["column"] = "DocID", ["status"] = "candidate" },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["pharmacy"] = new JsonObject
                {
                    ["object"] = "dbo.SimPharmacy", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["columns"] = new JsonArray("SimCntr", "SimPharmacyId"), ["status"] = "candidate" },
                    ["name"] = new JsonObject { ["column"] = "SimPharmacyName", ["status"] = "candidate" },
                    ["code"] = new JsonObject { ["column"] = "SimPharmacyCode", ["status"] = "candidate" },
                    ["active"] = new JsonObject { ["column"] = "SimPharmacyActive", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                    ["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = "candidate" },
                },
                ["salesRepresentative"] = new JsonObject
                {
                    ["object"] = "dbo.SimRepresentative", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "SimRepId", ["status"] = "candidate" },
                    ["name"] = new JsonObject { ["column"] = "SimRepName", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesInvoice"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimDocKind", ["op"] = "Eq", ["value"] = 21, ["status"] = "candidate" }),
                    ["key"] = new JsonObject { ["columns"] = new JsonArray("SimYear", "SimCntr", "SimSerial"), ["status"] = "candidate" },
                    ["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = "candidate" },
                    ["number"] = new JsonObject { ["column"] = "SimDocNo", ["status"] = "candidate" },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = "candidate" },
                    ["representativeKey"] = new JsonObject { ["column"] = "SimRepId", ["status"] = "candidate" },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = "candidate" },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = "candidate" },
                    ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesReturn"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["filter"] = new JsonArray(new JsonObject { ["column"] = "SimDocKind", ["op"] = "Eq", ["value"] = 22, ["status"] = "candidate" }),
                    ["key"] = new JsonObject { ["columns"] = new JsonArray("SimYear", "SimCntr", "SimSerial"), ["status"] = "candidate" },
                    ["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = "candidate" },
                    ["number"] = new JsonObject { ["column"] = "SimDocNo", ["status"] = "candidate" },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = "candidate" },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = "candidate" },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = "candidate" },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "SimItemId", ["status"] = "candidate" },
                    ["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = "candidate" },
                    ["documentKey"] = new JsonObject { ["columns"] = new JsonArray("SimYear", "SimCntr", "SimSerial"), ["status"] = "candidate" },
                    ["productKey"] = new JsonObject { ["column"] = "SimPrd", ["status"] = "candidate" },
                    ["quantity"] = new JsonObject { ["column"] = "SimQty", ["status"] = "candidate" },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = "candidate" },
                    ["lineDiscount"] = new JsonObject { ["column"] = "SimDisc", ["status"] = "candidate" },
                    ["vat"] = new JsonObject { ["column"] = "SimVat", ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["receivableDocument"] = new JsonObject
                {
                    ["object"] = "dbo.SimReceivableDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "SimRecDocId", ["status"] = "candidate" },
                    ["number"] = new JsonObject { ["column"] = "SimRecDocNo", ["status"] = "candidate" },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = "candidate" },
                    ["date"] = new JsonObject { ["column"] = "SimRecDate", ["format"] = "jalaliText", ["status"] = "candidate" },
                    ["amount"] = new JsonObject { ["column"] = "SimRecAmount", ["amountSign"] = "asIs", ["status"] = "candidate" },
                    ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["receivableCheque"] = new JsonObject
                {
                    ["object"] = "dbo.SimReceivableCheque", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                    ["key"] = new JsonObject { ["column"] = "SimChequeId", ["status"] = "candidate" },
                    ["pharmacyKey"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = "candidate" },
                    ["date"] = new JsonObject { ["column"] = "SimChequeDate", ["format"] = "jalaliText", ["status"] = "candidate" },
                    ["dueDate"] = new JsonObject { ["column"] = "SimDueDate", ["format"] = "jalaliText", ["status"] = "candidate" },
                    ["amount"] = new JsonObject { ["column"] = "SimChequeAmount", ["amountSign"] = "abs", ["status"] = "candidate" },
                    ["instrumentType"] = new JsonObject { ["column"] = "SimChequeType", ["status"] = "candidate" },
                    ["state"] = new JsonObject { ["column"] = "SimChequeState", ["status"] = "candidate" },
                    ["cancelled"] = new JsonObject { ["rule"] = "column", ["column"] = "SimIsCancelled", ["value"] = 1, ["status"] = "candidate" },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
            },
        };

        edit?.Invoke(root);

        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return new SalesMapping(result.Map!, isProduction: false);
    }

    private static SourceRow Row(params (string Column, object? Value)[] values) =>
        SourceRow.Create(values.Select(v => v.Column).ToList(), values.Select(v => v.Value).ToList());

    // ---- masters ----

    [Fact]
    public void Pharmacy_master_maps_composite_key_code_active_and_normalizes_the_name()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapPharmacy(Row(
            ("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimRowGuid", Guid.NewGuid()),
            ("SimPharmacyName", "  داروخانه نمونه ياس  "),
            ("SimPharmacyCode", "P-077 "), ("SimPharmacyActive", 1)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("31|77", mapped.Record!.SourceKey);
        Assert.Equal("داروخانه نمونه یاس", mapped.Record.NameFa); // Arabic ي → Persian ی, trimmed
        Assert.Equal("P-077", mapped.Record.Code);
        Assert.True(mapped.Record.IsActiveSource);
    }

    [Fact]
    public void Pharmacy_without_code_or_active_still_maps()
    {
        var mapper = new SalesRowMapper(Mapping(root =>
        {
            var pharmacy = root["entities"]!["pharmacy"]!.AsObject();
            pharmacy.Remove("code");
            pharmacy.Remove("active");
        }));

        var mapped = mapper.MapPharmacy(Row(("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimPharmacyName", "داروخانه كوثر")));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("داروخانه کوثر", mapped.Record!.NameFa); // Arabic ك → Persian ک
        Assert.Null(mapped.Record.Code);
        Assert.Null(mapped.Record.IsActiveSource);
    }

    [Fact]
    public void Representative_maps_and_normalizes()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapRepresentative(Row(("SimRepId", 3), ("SimRepName", "نماینده نمونه ياس")));

        Assert.Equal("3", mapped.Record!.SourceKey);
        Assert.Equal("نماینده نمونه یاس", mapped.Record.NameFa);
    }

    [Fact]
    public void A_master_without_a_key_is_rejected()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapRepresentative(Row(("SimRepId", null), ("SimRepName", "x")));

        Assert.Null(mapped.Record);
        Assert.Equal(SalesRowMapper.KeyMissing, mapped.RejectReason);
    }

    // ---- headers ----

    [Fact]
    public void Invoice_and_return_headers_carry_their_own_doc_type_and_filters()
    {
        var mapping = Mapping();
        var mapper = new SalesRowMapper(mapping);

        Assert.Equal("invoice", mapping.SalesInvoice!.DocType);
        Assert.Equal("return", mapping.SalesReturn!.DocType);

        var row = Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1001), ("SimPharmacyId", 9), ("SimRepId", 2),
            ("SimDocDate", "14040101"), ("SimDocDisc", 500000m), ("SimIsCancelled", 0));
        var invoice = mapper.MapInvoice(row);
        var header = mapper.MapReturn(row);

        Assert.Null(invoice.RejectReason);
        Assert.Equal("invoice", invoice.Record!.DocType);
        Assert.Equal("1404|31|1250", invoice.Record.SourceKey);
        Assert.Equal("9", invoice.Record.PharmacySourceKey);
        Assert.Equal("2", invoice.Record.RepresentativeSourceKey);
        Assert.Equal(500000m, invoice.Record.DocDiscount);
        Assert.False(invoice.Record.Cancelled);
        Assert.Equal(new DateOnly(2025, 3, 21), invoice.Record.DocumentDate); // 1404/01/01
        Assert.Equal(1404, invoice.Record.JalaliYear);
        Assert.Equal(1, invoice.Record.JalaliMonth);

        Assert.Equal("return", header.Record!.DocType);
    }

    [Fact]
    public void Cancelled_rules_column_zeroHeader_and_none()
    {
        // Invoice: rule column, value 1 → cancelled when the column equals the value.
        var mapper = new SalesRowMapper(Mapping());
        var cancelled = mapper.MapInvoice(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1001), ("SimPharmacyId", 9), ("SimDocDate", "14040101"), ("SimIsCancelled", 1)));
        Assert.True(cancelled.Record!.Cancelled);

        // Return: rule none → the source deletes cancelled documents; nothing is ever stored cancelled.
        var none = mapper.MapReturn(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1251), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1002), ("SimPharmacyId", 9), ("SimDocDate", "14040101"), ("SimIsCancelled", 1)));
        Assert.False(none.Record!.Cancelled);

        // zeroHeader loads, but the sync cannot apply it: the row is stored as not cancelled, so
        // SalesMetricAvailability makes the document figures unavailable and the Data sync page warns.
        var zero = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesReturn"]!["cancelled"] = new JsonObject { ["rule"] = "zeroHeader", ["status"] = "candidate" }));
        var zeroHeader = zero.MapReturn(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1252), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1003), ("SimPharmacyId", 9), ("SimDocDate", "14040101")));
        Assert.False(zeroHeader.Record!.Cancelled);
    }

    [Fact]
    public void Document_discount_is_zero_when_unmapped()
    {
        var mapper = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesInvoice"]!["docDiscount"] = new JsonObject { ["column"] = null, ["status"] = "unknown" }));

        var mapped = mapper.MapInvoice(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1001), ("SimPharmacyId", 9), ("SimDocDate", "14040101"), ("SimDocDisc", 123456m)));

        Assert.Equal(0m, mapped.Record!.DocDiscount);
    }

    [Fact]
    public void Each_date_format_parses()
    {
        var mapper = new SalesRowMapper(Mapping());

        var jalaliInt = mapper.MapInvoice(Row(
            ("SimYear", (short)1403), ("SimCntr", (short)31), ("SimSerial", 1), ("SimRowGuid", Guid.NewGuid()),
            ("SimPharmacyId", 9), ("SimDocDate", "14031230")));
        Assert.Equal(1403, jalaliInt.Record!.JalaliYear);
        Assert.Equal(12, jalaliInt.Record.JalaliMonth);
        Assert.Equal(30, jalaliInt.Record.JalaliDay);

        var jalaliText = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesInvoice"]!["date"]!["format"] = "jalaliText"));
        var text = jalaliText.MapInvoice(Row(
            ("SimYear", (short)1403), ("SimCntr", (short)31), ("SimSerial", 2), ("SimRowGuid", Guid.NewGuid()),
            ("SimPharmacyId", 9), ("SimDocDate", "1403/12/30")));
        Assert.Equal(1403, text.Record!.JalaliYear);

        var gregorian = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesInvoice"]!["date"]!["format"] = "gregorian"));
        var date = gregorian.MapInvoice(Row(
            ("SimYear", (short)1403), ("SimCntr", (short)31), ("SimSerial", 3), ("SimRowGuid", Guid.NewGuid()),
            ("SimPharmacyId", 9), ("SimDocDate", "2025-03-20")));
        Assert.Equal(1403, date.Record!.JalaliYear);
        Assert.Equal(12, date.Record.JalaliMonth);
    }

    [Fact]
    public void An_unparseable_date_rejects_the_header()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapInvoice(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimPharmacyId", 9), ("SimDocDate", "not-a-date")));

        Assert.Null(mapped.Record);
        Assert.Equal(SalesRowMapper.DateInvalid, mapped.RejectReason);
    }

    [Fact]
    public void A_negative_document_discount_rejects_the_header()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapInvoice(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimPharmacyId", 9), ("SimDocDate", "14040101"), ("SimDocDisc", -5m)));

        Assert.Equal(SalesRowMapper.DiscountNegative, mapped.RejectReason);
    }

    // ---- lines ----

    [Fact]
    public void Lines_map_composite_keys_document_link_discounts_and_retired_line_vat_is_not_read()
    {
        var mapping = Mapping();
        var mapper = new SalesRowMapper(mapping);

        var mapped = mapper.MapLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 301), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 10m), ("SimLineAmount", 12000000m), ("SimDisc", 500000m), ("SimVat", 90000m)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("301", mapped.Record!.SourceKey);
        Assert.Equal("1404|31|1250", mapped.Record.DocumentSourceKey);
        Assert.Equal("501", mapped.Record.ProductSourceKey);
        Assert.Equal(10m, mapped.Record.Quantity);
        Assert.Equal(12000000m, mapped.Record.GrossAmount);
        Assert.Equal(500000m, mapped.Record.LineDiscount);
        Assert.Null(mapped.Record.VatAmount); // salesLine.vat is retired: parsed but never read/stored
        Assert.Null(mapping.SalesLine!.Vat);
        Assert.DoesNotContain("SimVat", mapping.SalesLine.Columns, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Line_amount_signs_asIs_negate_and_abs()
    {
        var asIs = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesLine"]!["grossAmount"]!["amountSign"] = "asIs"));
        var negated = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesLine"]!["grossAmount"]!["amountSign"] = "negate"));

        var row = Row(("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 301),
                      ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()), ("SimLineAmount", -7500000m));

        // asIs keeps the sign and the stored amount must be non-negative: the row is rejected.
        Assert.Null(asIs.MapLine(row).Record);
        Assert.Equal(SalesRowMapper.AmountNegative, asIs.MapLine(row).RejectReason);
        Assert.Equal(7500000m, negated.MapLine(row).Record!.GrossAmount);
    }

    [Fact]
    public void An_abs_line_never_stores_a_negative_amount()
    {
        var mapper = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesLine"]!["grossAmount"]!["amountSign"] = "asIs"));

        var mapped = mapper.MapLine(Row(("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 316), ("SimPrd", 501),
                                         ("SimRowGuid", Guid.NewGuid()), ("SimLineAmount", -1m)));

        Assert.Equal(SalesRowMapper.AmountNegative, mapped.RejectReason);
    }

    [Fact]
    public void Vat_is_null_when_unmapped_and_discount_is_zero()
    {
        var mapper = new SalesRowMapper(Mapping(root =>
        {
            var line = root["entities"]!["salesLine"]!.AsObject();
            line["vat"] = new JsonObject { ["column"] = null, ["status"] = "unknown" };
            line["lineDiscount"] = new JsonObject { ["column"] = null, ["status"] = "unknown" };
        }));

        var mapped = mapper.MapLine(Row(("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 312), ("SimPrd", 501),
                                        ("SimRowGuid", Guid.NewGuid()), ("SimLineAmount", 500m), ("SimDisc", 99m), ("SimVat", 1m)));

        Assert.Null(mapped.Record!.VatAmount);
        Assert.Equal(0m, mapped.Record.LineDiscount);
    }

    [Fact]
    public void A_line_without_product_or_quantity_still_maps()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapLine(Row(("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 310), ("SimPrd", null),
                                        ("SimRowGuid", Guid.NewGuid()), ("SimLineAmount", 500m)));

        Assert.Null(mapped.Record!.ProductSourceKey); // unknown product bucket
        Assert.Null(mapped.Record.Quantity);
    }

    [Fact]
    public void A_line_without_a_document_key_is_rejected()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapLine(Row(("SimYear", null), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 313), ("SimPrd", 501),
                                        ("SimRowGuid", Guid.NewGuid()), ("SimLineAmount", 500m)));

        Assert.Equal(SalesRowMapper.DocumentKeyMissing, mapped.RejectReason);
    }

    [Fact]
    public void A_line_discount_above_the_gross_amount_is_a_warning_not_a_reject()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapLine(Row(("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 314), ("SimPrd", 501),
                                        ("SimRowGuid", Guid.NewGuid()), ("SimLineAmount", 100m), ("SimDisc", 200m)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal(SalesRowMapper.DiscountExceedsGross, mapped.Warning);
    }

    [Fact]
    public void Multiply_gross_amounts_are_computed_from_the_factors()
    {
        var mapper = new SalesRowMapper(Mapping(root =>
        {
            var gross = root["entities"]!["salesLine"]!["grossAmount"]!.AsObject();
            gross.Remove("column");
            gross["multiply"] = new JsonArray("SimQty", "SimPrice");
        }));

        var mapped = mapper.MapLine(Row(("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimItemId", 315), ("SimPrd", 501),
                                        ("SimRowGuid", Guid.NewGuid()), ("SimQty", 2.5m), ("SimPrice", 1200), ("SimLineAmount", null)));

        Assert.Equal(3000m, mapped.Record!.GrossAmount);
    }

    // ---- spec 011 US5 (T026): NULL-price sales-invoice lines are imported at zero and flagged ----

    [Fact]
    public void A_null_price_sales_line_imports_with_its_quantity_a_zero_amount_and_the_flag()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 312), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 4m), ("SimLineAmount", null), ("SimDisc", 0m)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal(4m, mapped.Record!.Quantity);
        Assert.Equal(0m, mapped.Record.GrossAmount);
        Assert.Equal(0m, mapped.Record.LineDiscount);
        Assert.True(mapped.Record.PriceWasNull);
        Assert.Null(mapped.Warning);
    }

    [Fact]
    public void A_null_multiply_price_factor_also_imports_at_zero_with_the_quantity()
    {
        var mapper = new SalesRowMapper(Mapping(root =>
        {
            var gross = root["entities"]!["salesLine"]!["grossAmount"]!.AsObject();
            gross.Remove("column");
            gross["multiply"] = new JsonArray("SimQty", "SimPrice");
        }));

        var mapped = mapper.MapLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 318), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 2.5m), ("SimPrice", null), ("SimLineAmount", 999m)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal(2.5m, mapped.Record!.Quantity);
        Assert.Equal(0m, mapped.Record.GrossAmount);
        Assert.True(mapped.Record.PriceWasNull);
    }

    [Fact]
    public void Null_price_leniency_does_not_change_non_numeric_null_quantity_null_product_or_negative_rules()
    {
        var single = new SalesRowMapper(Mapping());
        SourceRow SingleRow(object? quantity, object? amount, object? product = null) => Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 312), ("SimPrd", product), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", quantity), ("SimLineAmount", amount));

        // Non-numeric amount / quantity still reject.
        Assert.Equal(SalesRowMapper.AmountInvalid, single.MapLine(SingleRow(4m, "bad")).RejectReason);
        Assert.Equal(SalesRowMapper.QuantityInvalid, single.MapLine(SingleRow("bad", 500m)).RejectReason);

        // NULL quantity with a valid amount keeps today's behavior; NULL quantity with NULL price rejects.
        var nullQuantity = single.MapLine(SingleRow(null, 750000m));
        Assert.Null(nullQuantity.RejectReason);
        Assert.Null(nullQuantity.Record!.Quantity);
        Assert.Equal(750000m, nullQuantity.Record.GrossAmount);
        Assert.False(nullQuantity.Record.PriceWasNull);
        Assert.Equal(SalesRowMapper.AmountInvalid, single.MapLine(SingleRow(null, null)).RejectReason);

        // NULL product keeps the unknown-product path, even on a NULL-price line.
        var nullProduct = single.MapLine(SingleRow(4m, null, product: null));
        Assert.Null(nullProduct.RejectReason);
        Assert.Null(nullProduct.Record!.ProductSourceKey);
        Assert.Equal(0m, nullProduct.Record.GrossAmount);
        Assert.True(nullProduct.Record.PriceWasNull);

        // Negatives still reject (leniency is only for a NULL price/amount).
        var asIs = new SalesRowMapper(Mapping(root =>
            root["entities"]!["salesLine"]!["grossAmount"]!["amountSign"] = "asIs"));
        Assert.Equal(SalesRowMapper.AmountNegative, asIs.MapLine(SingleRow(4m, -1m)).RejectReason);

        var multiply = new SalesRowMapper(Mapping(root =>
        {
            var gross = root["entities"]!["salesLine"]!["grossAmount"]!.AsObject();
            gross.Remove("column");
            gross["multiply"] = new JsonArray("SimQty", "SimPrice");
            gross["amountSign"] = "asIs";
        }));
        var badMultiplyPrice = multiply.MapLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 319), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 2m), ("SimPrice", "bad")));
        Assert.Equal(SalesRowMapper.AmountInvalid, badMultiplyPrice.RejectReason);
        var negativeMultiplyPrice = multiply.MapLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 320), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 2m), ("SimPrice", -10m)));
        Assert.Equal(SalesRowMapper.AmountNegative, negativeMultiplyPrice.RejectReason);
    }

    /// <summary>Builds a sales map with the 011 additions (return line, header tax, type, customer types).</summary>
    private static SalesMapping NewMapping(Action<JsonObject>? edit = null)
    {
        return Mapping(root =>
        {
            var entities = root["entities"]!.AsObject();
            entities["pharmacy"]!["type"] = new JsonObject { ["column"] = "SimPharmacyType", ["status"] = "candidate" };
            entities["salesInvoice"]!["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = "candidate" };
            entities["salesReturn"]!["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = "candidate" };
            entities["salesReturnLine"] = new JsonObject
            {
                ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "candidate",
                ["key"] = new JsonObject { ["column"] = "SimLineId", ["status"] = "candidate" },
                ["documentKey"] = new JsonObject { ["columns"] = new JsonArray("SimYear", "SimCntr", "SimSerial"), ["status"] = "candidate" },
                ["productKey"] = new JsonObject { ["column"] = "SimProductId", ["status"] = "candidate" },
                ["quantity"] = new JsonObject { ["column"] = "SimQuantity", ["status"] = "candidate" },
                ["grossAmount"] = new JsonObject
                {
                    ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                    ["amountSign"] = "abs",
                    ["status"] = "candidate",
                },
                ["lineDiscount"] = new JsonObject { ["column"] = "SimLineDiscount", ["status"] = "candidate" },
                ["change"] = new JsonObject { ["strategy"] = "full" },
            };
            root["customerTypes"] = new JsonObject
            {
                ["pharmacyValues"] = new JsonArray("SimKindPharmacy"),
                ["status"] = "candidate",
            };
            edit?.Invoke(root);
        });
    }

    [Fact]
    public void Return_line_maps_document_key_multiply_amount_discount_and_uses_verified_price_only()
    {
        var mapping = NewMapping();
        var mapper = new SalesRowMapper(mapping);

        var mapped = mapper.MapReturnLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimLineId", 801), ("SimProductId", 501), ("SimQuantity", 3m),
            ("SimPrice", 1200000m), ("SimPlaceholderPrice", 999999m), ("SimLineDiscount", 60000m)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("801", mapped.Record!.SourceKey);
        Assert.Equal("1404|31|1250", mapped.Record.DocumentSourceKey);
        Assert.Equal("501", mapped.Record.ProductSourceKey);
        Assert.Equal(3m, mapped.Record.Quantity);
        Assert.Equal(3600000m, mapped.Record.GrossAmount); // quantity x verified price, not placeholder
        Assert.Equal(60000m, mapped.Record.LineDiscount);
        Assert.Equal(["SimQuantity", "SimPrice"], mapping.SalesReturnLine!.Gross);
        Assert.DoesNotContain("SimPlaceholderPrice", mapping.SalesReturnLine.Columns, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Return_line_sign_negative_discount_and_strict_null_factor_rules()
    {
        var asIs = new SalesRowMapper(NewMapping(root =>
            root["entities"]!["salesReturnLine"]!["grossAmount"]!["amountSign"] = "asIs"));
        var negated = new SalesRowMapper(NewMapping(root =>
            root["entities"]!["salesReturnLine"]!["grossAmount"]!["amountSign"] = "negate"));

        SourceRow RowWith(object? qty, object? price, object? discount = null) => Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimLineId", 801), ("SimProductId", 501), ("SimQuantity", qty), ("SimPrice", price),
            ("SimLineDiscount", discount));

        Assert.Equal(SalesRowMapper.AmountNegative, asIs.MapReturnLine(RowWith(3m, -1000m)).RejectReason);
        Assert.Equal(3000m, negated.MapReturnLine(RowWith(3m, -1000m)).Record!.GrossAmount);
        Assert.Equal(SalesRowMapper.AmountInvalid, asIs.MapReturnLine(RowWith(3m, null)).RejectReason);
        Assert.Equal(SalesRowMapper.AmountInvalid, asIs.MapReturnLine(RowWith(null, 1000m)).RejectReason);
        Assert.Equal(SalesRowMapper.DiscountNegative, asIs.MapReturnLine(RowWith(3m, 1000m, -1m)).RejectReason);
        var warning = asIs.MapReturnLine(RowWith(1m, 100m, 200m));
        Assert.Equal(SalesRowMapper.DiscountExceedsGross, warning.Warning);
    }

    [Fact]
    public void Header_tax_maps_value_null_as_zero_rejects_invalid_and_negative_and_unusable_is_null()
    {
        var mapper = new SalesRowMapper(NewMapping());
        SourceRow Header(object? tax) => Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1001), ("SimPharmacyId", 9), ("SimDocDate", "14040101"), ("SimTax", tax));

        Assert.Equal(90000m, mapper.MapInvoice(Header(90000m)).Record!.Tax);
        Assert.Equal(0m, mapper.MapInvoice(Header(null)).Record!.Tax);
        Assert.Equal(SalesRowMapper.AmountInvalid, mapper.MapInvoice(Header("abc")).RejectReason);
        Assert.Equal(SalesRowMapper.AmountNegative, mapper.MapInvoice(Header(-5m)).RejectReason);

        var unmapped = new SalesRowMapper(NewMapping(root =>
            root["entities"]!["salesInvoice"]!["tax"]!["status"] = "unknown"));
        Assert.Null(unmapped.MapInvoice(Header(90000m)).Record!.Tax);
    }

    [Fact]
    public void Return_representative_is_ignored_stored_null_and_not_read()
    {
        var mapping = NewMapping(root =>
            root["entities"]!["salesReturn"]!["representativeKey"] = new JsonObject { ["column"] = "SimRepId", ["status"] = "candidate" });
        var mapper = new SalesRowMapper(mapping);

        Assert.Null(mapping.SalesReturn!.RepresentativeKey);
        Assert.DoesNotContain("SimRepId", mapping.SalesReturn.Columns, StringComparer.OrdinalIgnoreCase);

        var mapped = mapper.MapReturn(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250), ("SimRowGuid", Guid.NewGuid()),
            ("SimDocNo", 1001), ("SimPharmacyId", 9), ("SimRepId", 7), ("SimDocDate", "14040101")));
        Assert.Null(mapped.Record!.RepresentativeSourceKey);
    }

    [Fact]
    public void Pharmacy_type_is_raw_trimmed_and_blank_is_null()
    {
        var mapper = new SalesRowMapper(NewMapping());
        var typed = mapper.MapPharmacy(Row(
            ("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimPharmacyName", "داروخانه نمونه"),
            ("SimPharmacyType", " SimKindPharmacy ")));
        Assert.Equal("SimKindPharmacy", typed.Record!.Type);

        var blank = mapper.MapPharmacy(Row(
            ("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimPharmacyName", "داروخانه نمونه"),
            ("SimPharmacyType", "   ")));
        Assert.Null(blank.Record!.Type);

        var unusable = new SalesRowMapper(NewMapping(root =>
            root["entities"]!["pharmacy"]!["type"]!["status"] = "unknown"));
        var ignored = unusable.MapPharmacy(Row(
            ("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimPharmacyName", "داروخانه نمونه"),
            ("SimPharmacyType", "SimKindPharmacy")));
        Assert.Null(ignored.Record!.Type);
    }

    [Theory]
    [InlineData("candidate", false, true)]
    [InlineData("confirmed", true, true)]
    public void Type_tax_and_customer_types_usability_depends_on_the_data_mode(string status, bool productionUsable, bool demoUsable)
    {
        var map = SourceMap.Parse(NewMapRoot(status, pharmacySingleKey: true, salesInvoicePageLeaf: false).ToJsonString()).Map!;

        var demo = new SalesMapping(map, isProduction: false);
        Assert.Equal(demoUsable, demo.IsPharmacyTypeUsable);
        Assert.Equal(demoUsable, demo.IsInvoiceTaxUsable);
        Assert.Equal(demoUsable, demo.IsReturnTaxUsable);
        Assert.Equal(demoUsable, demo.IsCustomerTypesUsable);
        Assert.Equal(["SimKindPharmacy"], demo.CustomerTypesValues);

        var production = new SalesMapping(map, isProduction: true);
        Assert.Equal(productionUsable, production.IsPharmacyTypeUsable);
        Assert.Equal(productionUsable, production.IsInvoiceTaxUsable);
        Assert.Equal(productionUsable, production.IsReturnTaxUsable);
        Assert.Equal(productionUsable, production.IsCustomerTypesUsable);
    }

    [Fact]
    public void Customer_types_without_values_are_unusable_and_old_map_vat_is_parsed_but_ignored()
    {
        var root = NewMapRoot("candidate", pharmacySingleKey: true, salesInvoicePageLeaf: false);
        root["customerTypes"]!["pharmacyValues"] = new JsonArray();
        var map = SourceMap.Parse(root.ToJsonString()).Map!;
        Assert.False(new SalesMapping(map, isProduction: false).IsCustomerTypesUsable);

        // Old 010-style map: salesLine.vat is parsed for compatibility, never read/mapped.
        var oldMap = Mapping();
        Assert.Null(oldMap.SalesLine!.Vat);
        var rawOld = SourceMap.Parse(SerializeOldMapWithVat()).Map!;
        Assert.NotNull(rawOld.SalesLine!.Vat);
        var mappedOld = new SalesMapping(rawOld, isProduction: false);
        Assert.Null(mappedOld.SalesLine!.Vat);
        Assert.DoesNotContain("SimVat", mappedOld.SalesLine.Columns, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Single_column_key_pages_by_the_key_when_page_column_is_unusable()
    {
        // Demo: candidate key usable; the pageColumn is unknown, so paging falls back to the key itself.
        var root = NewMapRoot("candidate", pharmacySingleKey: true, salesInvoicePageLeaf: false);
        root["entities"]!["pharmacy"]!["pageColumn"] = new JsonObject { ["column"] = "SimPharmacyPage", ["status"] = "unknown" };
        var map = SourceMap.Parse(root.ToJsonString()).Map!;
        var demo = new SalesMapping(map, isProduction: false);
        Assert.Equal("SimPharmacyId", demo.Pharmacy!.Key);
        Assert.Equal(["SimPharmacyId"], demo.Pharmacy.KeyColumns);

        // Composite key with an unusable pageColumn in the current mode is skipped.
        var composite = NewMapRoot("candidate", pharmacySingleKey: false, salesInvoicePageLeaf: false);
        composite["entities"]!["salesInvoice"]!["key"] = new JsonObject
        {
            ["columns"] = new JsonArray("SimDocYear", "SimDocId"),
            ["status"] = "candidate",
        };
        composite["entities"]!["salesInvoice"]!["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = "unknown" };
        var compositeMap = SourceMap.Parse(composite.ToJsonString()).Map!;
        Assert.Null(new SalesMapping(compositeMap, isProduction: false).SalesInvoice);
    }

    private static JsonObject NewMapRoot(string status, bool pharmacySingleKey, bool salesInvoicePageLeaf)
    {
        var pharmacy = new JsonObject
        {
            ["object"] = "dbo.SimPharmacy", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
            ["name"] = new JsonObject { ["column"] = "SimPharmacyName", ["status"] = status },
            ["type"] = new JsonObject { ["column"] = "SimPharmacyType", ["status"] = status },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };
        if (pharmacySingleKey)
        {
            pharmacy["key"] = new JsonObject { ["column"] = "SimPharmacyId", ["status"] = status };
        }
        else
        {
            pharmacy["key"] = new JsonObject { ["columns"] = new JsonArray("SimCntr", "SimPharmacyId"), ["status"] = status };
            pharmacy["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = status };
        }

        return new JsonObject
        {
            ["version"] = 1,
            ["salesDiscountBasis"] = new JsonObject { ["value"] = "lineAndDocument", ["status"] = status },
            ["productMaster"] = new JsonObject { ["shared"] = true, ["status"] = status },
            ["customerTypes"] = new JsonObject
            {
                ["pharmacyValues"] = new JsonArray("SimKindPharmacy"),
                ["status"] = status,
            },
            ["entities"] = new JsonObject
            {
                ["purchaseInvoice"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["purchaseLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "ItemID", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["pharmacy"] = pharmacy,
                ["salesInvoice"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["pageColumn"] = new JsonObject { ["column"] = "SimRowGuid", ["status"] = salesInvoicePageLeaf ? "candidate" : "unknown" },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliInt", ["status"] = status },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = status },
                    ["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesReturn"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDoc", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["date"] = new JsonObject { ["column"] = "SimDocDate", ["format"] = "jalaliText", ["status"] = status },
                    ["docDiscount"] = new JsonObject { ["column"] = "SimDocDisc", ["status"] = status },
                    ["tax"] = new JsonObject { ["column"] = "SimTax", ["status"] = status },
                    ["cancelled"] = new JsonObject { ["rule"] = "none", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimSalesItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimItemId", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "SimDocId", ["status"] = status },
                    ["grossAmount"] = new JsonObject { ["column"] = "SimLineAmount", ["amountSign"] = "abs", ["status"] = status },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
                ["salesReturnLine"] = new JsonObject
                {
                    ["object"] = "dbo.SimInvDocItem", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = status,
                    ["key"] = new JsonObject { ["column"] = "SimLineId", ["status"] = status },
                    ["documentKey"] = new JsonObject { ["column"] = "DocID", ["status"] = status },
                    ["grossAmount"] = new JsonObject
                    {
                        ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                        ["amountSign"] = "abs",
                        ["status"] = status,
                    },
                    ["change"] = new JsonObject { ["strategy"] = "full" },
                },
            },
        };
    }

    private static string SerializeOldMapWithVat()
    {
        var root = JsonNode.Parse("""
            {"version":1,"entities":{
              "purchaseInvoice":{"object":"dbo.SimInvDoc","kind":"table","hostFiltered":false,"status":"candidate",
                "key":{"column":"DocID","status":"candidate"},
                "date":{"column":"SimDocDate","format":"jalaliText","status":"candidate"},
                "cancelled":{"rule":"none","status":"candidate"},
                "change":{"strategy":"full"}},
              "purchaseLine":{"object":"dbo.SimInvDocItem","kind":"table","hostFiltered":false,"status":"candidate",
                "key":{"column":"ItemID","status":"candidate"},
                "documentKey":{"column":"DocID","status":"candidate"},
                "grossAmount":{"column":"SimLineAmount","amountSign":"abs","status":"candidate"},
                "change":{"strategy":"full"}},
              "salesLine":{"object":"dbo.SimSalesItem","kind":"table","hostFiltered":false,"status":"candidate",
                "key":{"column":"SimItemId","status":"candidate"},
                "documentKey":{"column":"SimDocId","status":"candidate"},
                "grossAmount":{"column":"SimLineAmount","amountSign":"abs","status":"candidate"},
                "vat":{"column":"SimVat","status":"candidate"},
                "change":{"strategy":"full"}}}}
            """)!.AsObject();
        return root.ToJsonString();
    }

    // ---- receivables ----

    [Fact]
    public void Receivable_documents_store_their_fields_without_computing_anything()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapReceivableDocument(Row(
            ("SimRecDocId", 401), ("SimRecDocNo", "RCP-1001"), ("SimPharmacyId", 9),
            ("SimRecDate", "1404/01/05"), ("SimRecAmount", 5000000m), ("SimIsCancelled", 0)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("401", mapped.Record!.SourceKey);
        Assert.Equal("RCP-1001", mapped.Record.DocNumber);
        Assert.Equal("9", mapped.Record.PharmacySourceKey);
        Assert.Equal(1404, mapped.Record.JalaliYear);
        Assert.Equal(1, mapped.Record.JalaliMonth);
        Assert.Equal(5, mapped.Record.JalaliDay);
        Assert.Equal(5000000m, mapped.Record.Amount);
        Assert.False(mapped.Record.Cancelled);
    }

    [Fact]
    public void Receivable_cheques_store_dates_amounts_type_state_and_the_cancelled_flag()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapReceivableCheque(Row(
            ("SimChequeId", 501), ("SimPharmacyId", 9), ("SimChequeDate", "1404/01/10"),
            ("SimDueDate", "1404/03/10"), ("SimChequeAmount", -2500000m),
            ("SimChequeType", "cheque"), ("SimChequeState", "R"), ("SimIsCancelled", 1)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal("501", mapped.Record!.SourceKey);
        Assert.Equal(1404, mapped.Record.JalaliYear);
        Assert.Equal(1, mapped.Record.JalaliMonth);
        Assert.Equal(10, mapped.Record.JalaliDay);
        Assert.NotNull(mapped.Record.DueDate);
        Assert.Equal(2500000m, mapped.Record.Amount); // abs per the map
        Assert.Equal("cheque", mapped.Record.InstrumentType);
        Assert.Equal("R", mapped.Record.State);
        Assert.True(mapped.Record.Cancelled);
    }

    [Fact]
    public void A_cheque_without_an_issue_date_keeps_null_date_parts_instead_of_rejecting()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapReceivableCheque(Row(
            ("SimChequeId", 502), ("SimPharmacyId", 9), ("SimChequeDate", null),
            ("SimDueDate", "1404/05/20"), ("SimChequeAmount", 1800000m)));

        Assert.Null(mapped.RejectReason);
        Assert.Null(mapped.Record!.IssueDate);
        Assert.Null(mapped.Record.JalaliYear);
        Assert.Null(mapped.Record.JalaliMonth);
        Assert.Null(mapped.Record.JalaliDay);
        Assert.NotNull(mapped.Record.DueDate);
    }

    [Fact]
    public void A_receivable_row_without_a_key_is_rejected()
    {
        var mapper = new SalesRowMapper(Mapping());

        var document = mapper.MapReceivableDocument(Row(("SimRecDocId", null), ("SimRecDate", "1404/01/05")));
        Assert.Equal(SalesRowMapper.KeyMissing, document.RejectReason);

        var cheque = mapper.MapReceivableCheque(Row(("SimChequeId", null), ("SimChequeDate", "1404/01/05")));
        Assert.Equal(SalesRowMapper.KeyMissing, cheque.RejectReason);
    }

    [Fact]
    public void An_invalid_receivable_amount_is_rejected()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapReceivableDocument(Row(
            ("SimRecDocId", 401), ("SimRecDate", "1404/01/05"), ("SimRecAmount", "abc")));

        Assert.Equal(SalesRowMapper.AmountInvalid, mapped.RejectReason);
    }

    // ---- spec 011 US4 (T022): page-column selection and type change on the master ----

    [Fact]
    public void Master_page_column_is_used_when_usable_and_falls_back_to_the_single_key_otherwise()
    {
        var root = NewMapRoot("confirmed", pharmacySingleKey: true, salesInvoicePageLeaf: false);
        root["entities"]!["pharmacy"]!["pageColumn"] = new JsonObject { ["column"] = "SimPharmacyPage", ["status"] = "confirmed" };
        root["entities"]!["salesRepresentative"] = new JsonObject
        {
            ["object"] = "dbo.SimRepresentative", ["kind"] = "table", ["hostFiltered"] = false, ["status"] = "confirmed",
            ["key"] = new JsonObject { ["column"] = "SimRepId", ["status"] = "confirmed" },
            ["pageColumn"] = new JsonObject { ["column"] = "SimRepPage", ["status"] = "confirmed" },
            ["name"] = new JsonObject { ["column"] = "SimRepName", ["status"] = "confirmed" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };
        var usable = new SalesMapping(SourceMap.Parse(root.ToJsonString()).Map!, isProduction: true);
        Assert.Equal("SimPharmacyPage", usable.Pharmacy!.Key);
        Assert.Equal("SimRepPage", usable.SalesRepresentative!.Key);

        root["entities"]!["pharmacy"]!["pageColumn"]!["status"] = "unknown";
        root["entities"]!["salesRepresentative"]!["pageColumn"]!["status"] = "unknown";
        var fallback = new SalesMapping(SourceMap.Parse(root.ToJsonString()).Map!, isProduction: true);
        Assert.Equal("SimPharmacyId", fallback.Pharmacy!.Key);
        Assert.Equal("SimRepId", fallback.SalesRepresentative!.Key);
    }

    [Fact]
    public void A_changed_customer_type_maps_the_new_raw_value()
    {
        var mapper = new SalesRowMapper(NewMapping());

        var first = mapper.MapPharmacy(Row(
            ("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimPharmacyName", "داروخانه نمونه"),
            ("SimPharmacyType", "SimKindPharmacy")));
        var afterChange = mapper.MapPharmacy(Row(
            ("SimCntr", (short)31), ("SimPharmacyId", 77), ("SimPharmacyName", "داروخانه نمونه"),
            ("SimPharmacyType", "SimKindStaff")));

        Assert.Equal("SimKindPharmacy", first.Record!.Type);
        Assert.Equal("SimKindStaff", afterChange.Record!.Type);
    }


    // ---- spec 011 T043: a NULL-price line stores a zero line discount ----

    [Fact]
    public void A_null_price_sales_line_with_a_non_zero_discount_stores_zero_discount_and_contributes_nothing()
    {
        var mapper = new SalesRowMapper(Mapping());

        var mapped = mapper.MapLine(Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 321), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 4m), ("SimLineAmount", null), ("SimDisc", 250m)));

        Assert.Null(mapped.RejectReason);
        Assert.Equal(4m, mapped.Record!.Quantity);
        Assert.Equal(0m, mapped.Record.GrossAmount);
        Assert.Equal(0m, mapped.Record.LineDiscount);
        Assert.True(mapped.Record.PriceWasNull);
        Assert.Null(mapped.Warning);
    }

    [Fact]
    public void A_null_price_sales_line_still_rejects_an_invalid_or_negative_discount()
    {
        var mapper = new SalesRowMapper(Mapping());
        SourceRow RowWithDiscount(object? discount) => Row(
            ("SimYear", (short)1404), ("SimCntr", (short)31), ("SimSerial", 1250),
            ("SimItemId", 322), ("SimPrd", 501), ("SimRowGuid", Guid.NewGuid()),
            ("SimQty", 4m), ("SimLineAmount", null), ("SimDisc", discount));

        Assert.Equal(SalesRowMapper.AmountInvalid, mapper.MapLine(RowWithDiscount("bad")).RejectReason);
        Assert.Equal(SalesRowMapper.DiscountNegative, mapper.MapLine(RowWithDiscount(-1m)).RejectReason);
    }
}
