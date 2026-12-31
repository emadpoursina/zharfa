namespace Zharfa.Api.Tests.DataQuality;

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Zharfa.Api.DataQuality;

/// <summary>
/// T076 (data-model §3.2, R11): the fifteen rules, their issue type, record kind, field and reason, the parameters they
/// bind, and the guard rails (synced copy only, non-cancelled documents, no mabna writes). Pure: no database.
/// </summary>
public class DataQualitySqlTests
{
    private static DataQualityRule Rule(string id) => DataQualitySql.Rules.Single(rule => rule.Id == id);

    [Fact]
    public void There_are_the_twenty_nine_rule_ids_of_the_data_model()
    {
        // The twenty-four Phase 1-7 rules keep their exact order; the four Phase 8 rules from spec
        // 010 follow, and spec 011 appends SLP2 last.
        var ids = DataQualitySql.Rules.Select(rule => rule.Id).ToArray();

        Assert.Equal(
            new[]
            {
                "MV1", "MV2", "MV3", "MV4", "DU1", "BR1", "BR2", "BR3", "PI1", "DT1", "DT2", "QT1",
                "AM1", "AM2", "AM3",
                // Phase 6 (spec 008): financial rules over the synced payables, cheques and payments.
                "MV5", "BR4", "BR5", "BR6", "DT3", "DT4", "DT5", "AM4", "DU2",
                // Phase 8 (spec 010): the sales/receivables rules (T049).
                "SLP1", "SDP1", "RDP1", "RCP1",
                // Phase 8 finish (spec 011 US5): a sales line imported at zero with a NULL price.
                "SLP2",
            },
            ids);
    }

    // ---- Phase 8 (spec 010, T049): the four sales/receivables rules ----

    [Fact]
    public void Sales_line_rule_flags_a_non_cancelled_line_of_a_non_cancelled_document()
    {
        var rule = Rule("SLP1");

        Assert.Equal("sales-line-unknown-product", rule.IssueType);
        Assert.Equal("sales_line", rule.RecordKind);
        Assert.Equal("product", rule.Field);
        Assert.Contains("mabna.sales_line l JOIN mabna.sales_document d ON d.document_id = l.document_id", rule.Sql);
        Assert.Contains("NOT d.cancelled", rule.Sql);
        Assert.Contains("l.product_source_key IS NULL", rule.Sql);
        Assert.Contains("l.product_source_key IS NOT NULL AND l.product_id IS NULL", rule.Sql);
        Assert.Contains("@salesProductMapped", rule.Sql);
        Assert.Contains("'sales_line:' || l.line_id", rule.Sql);
        Assert.Contains("sales_document_id, sales_line_id", rule.Sql);
    }

    [Fact]
    public void Sales_line_unknown_product_rule_covers_return_lines_under_the_same_issue_type()
    {
        // T061: the same SLP1 issue type (no new type, no migration change) also flags non-cancelled
        // return lines in mabna.sales_return_line whose mapped product key is missing/unresolved.
        var rule = Rule("SLP1");

        Assert.Equal(DataQualityCatalog.SalesLineUnknownProduct, rule.IssueType);
        Assert.Equal("sales_line", rule.RecordKind);
        Assert.Equal("product", rule.Field);
        Assert.Equal("unknown-product", rule.Reason);

        // Return-line branch joins mabna.sales_return_line to its non-cancelled document and uses
        // the return-line mapping flag, distinct record_ref prefix and the existing scope columns.
        Assert.Contains("mabna.sales_return_line l JOIN mabna.sales_document d ON d.document_id = l.document_id", rule.Sql);
        Assert.Contains("NOT d.cancelled", rule.Sql);
        Assert.Contains("@salesReturnProductMapped", rule.Sql);
        Assert.Contains("l.product_source_key IS NOT NULL AND l.product_id IS NULL", rule.Sql);
        Assert.Contains("'sales_return_line:' || l.line_id", rule.Sql);
        Assert.Contains("'sales_line:' || l.line_id", rule.Sql);
        Assert.Contains("d.document_id, l.line_id", rule.Sql);
        Assert.Contains("sales_document_id, sales_line_id", rule.Sql);
        Assert.Contains("UNION ALL", rule.Sql);

        // SLP2 stays invoice-only (return lines reject NULL price at sync); SDP1 still covers both
        // header types through mabna.sales_document.
        Assert.DoesNotContain("sales_return_line", Rule("SLP2").Sql, StringComparison.Ordinal);
        Assert.Contains("FROM mabna.sales_document d", Rule("SDP1").Sql);
        Assert.DoesNotContain("doc_type =", Rule("SDP1").Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_validator_supplies_the_return_line_product_mapped_flag()
    {
        var validator = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "DataQualityValidator.cs"));

        Assert.Contains("[\"salesReturnProductMapped\"] = sales.SalesReturnLine?.ProductKey is not null", validator);
        Assert.Contains("@salesReturnProductMapped", Rule("SLP1").Sql);
    }

    [Fact]
    public void The_examples_sql_joins_both_line_tables_by_record_ref_prefix()
    {
        var sql = DataQualityService.ExamplesSql;

        Assert.Contains("LEFT JOIN mabna.sales_line sl ON sl.line_id = f.sales_line_id AND f.ref_prefix = 'sales_line'", sql);
        Assert.Contains("LEFT JOIN mabna.sales_return_line srl ON srl.line_id = f.sales_line_id AND f.ref_prefix = 'sales_return_line'", sql);
        Assert.Contains("LEFT JOIN mabna.product slp ON slp.product_id = coalesce(sl.product_id, srl.product_id)", sql);
        // Document number/date and pharmacy still resolve through mabna.sales_document for both kinds.
        Assert.Contains("LEFT JOIN mabna.sales_document sd ON sd.document_id = f.sales_document_id", sql);
        Assert.Contains("LEFT JOIN mabna.pharmacy php ON php.pharmacy_id = coalesce(sd.pharmacy_id, rd.pharmacy_id, rc.pharmacy_id)", sql);
    }

    private static string Seedgen() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "deploy", "seedgen.py"));

    [Fact]
    public void The_simulator_seed_has_a_final_return_line_without_product_and_keeps_its_amounts()
    {
        // T061: the simulator seeds at least one final return line with no product (unknown-product
        // rule), without changing the seeded return gross/discount totals (only the product is NULL).
        var text = Seedgen();
        var linesStart = text.IndexOf("SALES_RETURN_LINES = [", StringComparison.Ordinal);
        var linesEnd = text.IndexOf("]", linesStart, StringComparison.Ordinal);
        Assert.True(linesStart >= 0 && linesEnd > linesStart, "SALES_RETURN_LINES block is missing");
        var lines = text[linesStart..linesEnd];

        // Any tuple with a None product id, e.g. (204, 804, (1404, 1009, 1), None, 1, 500000, 1, 0).
        var unknown = Regex.Match(lines, @"\(\d+,\s*\d+,\s*\((\d+,\s*\d+,\s*\d+)\),\s*None,\s*(?<qty>\d+),\s*(?<price>\d+),\s*\d+,\s*\d+\)");
        Assert.True(unknown.Success, "no return line with a None product is seeded");
        Assert.Equal("1", unknown.Groups["qty"].Value);
        Assert.Equal("500000", unknown.Groups["price"].Value);

        // The referenced header key belongs to a final return (document number neither 0 nor blank).
        var key = unknown.Groups[1].Value;
        var keyPattern = string.Join(@",\s*", key.Split(',').Select(part => part.Trim()));
        var headerPattern = @"\(\d+,\s*\(" + keyPattern + @"\),\s*\d+,\s*\([^)]*\),\s*""(?<number>[^""]*)""";
        var header = Regex.Match(text, headerPattern);
        Assert.True(header.Success, $"final return header for key ({key}) is missing");
        Assert.NotEqual("0", header.Groups["number"].Value);
        Assert.NotEqual("", header.Groups["number"].Value);

        // The seeded return-line gross total is unchanged by the unknown product (T061 totals guard).
        var first = text.IndexOf("SALES_RETURN_LINES = [", StringComparison.Ordinal);
        var all = text[first..linesEnd];
        var quantities = Regex.Matches(all, @",\s*(?<qty>\d+),\s*(?<price>\d+),\s*\d+,\s*\d+\)")
            .Select(m => (Qty: int.Parse(m.Groups["qty"].Value), Price: int.Parse(m.Groups["price"].Value)))
            .ToList();
        Assert.Equal(6, quantities.Count);
        Assert.Equal(10_100_000, quantities.Sum(x => x.Qty * x.Price));
    }

    [Fact]
    public void Sales_document_rule_flags_the_document_once_and_covers_its_lines()
    {
        var rule = Rule("SDP1");

        Assert.Equal("sales-document-unknown-pharmacy", rule.IssueType);
        Assert.Equal("sales_document", rule.RecordKind);
        Assert.Equal("pharmacy", rule.Field);
        Assert.Contains("FROM mabna.sales_document d", rule.Sql);
        Assert.Contains("NOT d.cancelled", rule.Sql);
        Assert.Contains("d.pharmacy_source_key IS NULL", rule.Sql);
        Assert.Contains("d.pharmacy_source_key IS NOT NULL AND d.pharmacy_id IS NULL", rule.Sql);
        Assert.Contains("@salesPharmacyMapped", rule.Sql);
        Assert.Contains("'sales_document:' || d.document_id", rule.Sql);
        Assert.Contains("d.pharmacy_source_key", rule.Sql);
    }

    [Theory]
    [InlineData("RDP1", "receivable-document-unknown-pharmacy", "receivable_document", "mabna.receivable_document d")]
    [InlineData("RCP1", "receivable-cheque-unknown-pharmacy", "receivable_cheque", "mabna.receivable_cheque c")]
    public void Receivable_rules_flag_non_cancelled_rows_without_a_known_pharmacy(
        string id, string issueType, string recordKind, string from)
    {
        var rule = Rule(id);

        Assert.Equal(issueType, rule.IssueType);
        Assert.Equal(recordKind, rule.RecordKind);
        Assert.Equal("pharmacy", rule.Field);
        Assert.Contains(from, rule.Sql);
        Assert.True(
            rule.Sql.Contains("NOT d.cancelled", StringComparison.Ordinal) ||
            rule.Sql.Contains("NOT c.cancelled", StringComparison.Ordinal),
            $"rule {id} does not exclude cancelled rows");
        Assert.Contains(id == "RDP1" ? "@receivablePharmacyMapped" : "@chequePharmacyMapped", rule.Sql);
    }

    [Fact]
    public void Sales_line_null_price_rule_flags_imported_zero_price_lines_only()
    {
        var rule = Rule("SLP2");

        Assert.Equal(DataQualityCatalog.SalesLineNullPrice, rule.IssueType);
        Assert.Equal("sales_line", rule.RecordKind);
        Assert.Equal("price", rule.Field);
        Assert.Equal("null-price", rule.Reason);
        Assert.Contains("mabna.sales_line l JOIN mabna.sales_document d ON d.document_id = l.document_id", rule.Sql);
        Assert.Contains("NOT d.cancelled", rule.Sql);
        Assert.Contains("l.price_was_null", rule.Sql);
        Assert.Contains("'sales_line:' || l.line_id", rule.Sql);
        Assert.Contains("sales_document_id, sales_line_id", rule.Sql);
        Assert.Contains("d.document_id, l.line_id", rule.Sql);
        Assert.Contains("@runId", rule.Sql);
        Assert.Contains("ON CONFLICT DO NOTHING", rule.Sql);
        Assert.DoesNotContain("vat_amount", rule.Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_release2_rule_excludes_cancelled_rows_and_uses_bound_parameters_only()
    {
        foreach (var id in new[] { "SLP1", "SDP1", "RDP1", "RCP1", "SLP2" })
        {
            var rule = Rule(id);
            // The cancelled exclusion is explicit on every rule (NOT d.cancelled / NOT c.cancelled).
            Assert.True(
                rule.Sql.Contains("NOT d.cancelled", StringComparison.Ordinal) ||
                rule.Sql.Contains("NOT c.cancelled", StringComparison.Ordinal),
                $"rule {id} does not exclude cancelled rows");
            // Bound parameters only: the run id and the mapped flags; no source text in the SQL.
            Assert.Contains("@runId", rule.Sql);
            Assert.Contains("ON CONFLICT DO NOTHING", rule.Sql);
            Assert.DoesNotContain("DROP", rule.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EXEC", rule.Sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_release2_rules_store_their_scope_ids_and_the_generic_jalali_key()
    {
        // record_kind values sales_document | sales_line | receivable_document | receivable_cheque,
        // scope columns sales_document_id / sales_line_id / receivable_document_id / receivable_cheque_id
        // and pharmacy_source_key, reusing the generic jalali_key.
        Assert.Contains("sales_line_id", Rule("SLP1").Sql);
        Assert.Contains("sales_document_id", Rule("SDP1").Sql);
        Assert.Contains("receivable_document_id", Rule("RDP1").Sql);
        Assert.Contains("receivable_cheque_id", Rule("RCP1").Sql);
        Assert.All(new[] { "SLP1", "SDP1", "RDP1", "RCP1", "SLP2" }, id => Assert.Contains("jalali_key", Rule(id).Sql));
        Assert.All(new[] { "SDP1", "RDP1", "RCP1" }, id => Assert.Contains("pharmacy_source_key", Rule(id).Sql));
    }

    [Theory]
    [InlineData("MV1", "missing-values", "document", "number", "missing")]
    [InlineData("MV2", "missing-values", "document", "vendor", "missing")]
    [InlineData("MV3", "missing-values", "line", "product", "missing")]
    [InlineData("MV4", "missing-values", "line", "quantity", "missing")]
    [InlineData("DU1", "duplicate-records", "document", "number", "duplicate-number")]
    [InlineData("BR1", "broken-relationships", "document", "vendor", "not-in-master")]
    [InlineData("BR2", "broken-relationships", "line", "product", "not-in-master")]
    [InlineData("BR3", "broken-relationships", "product", "category", "not-in-master")]
    [InlineData("PI1", "inconsistent-product-ids", "product", "name", "duplicate-name")]
    [InlineData("DT1", "invalid-dates", "document", "date", "future")]
    [InlineData("DT2", "invalid-dates", "document", "date", "too-early")]
    [InlineData("QT1", "unexpected-quantities", "line", "quantity", "non-positive")]
    [InlineData("AM1", "inconsistent-amounts", "line", "discount", "discount-exceeds-gross")]
    [InlineData("AM2", "inconsistent-amounts", "line", "vat", "negative-vat")]
    [InlineData("AM3", "inconsistent-amounts", "document", "document-discount", "doc-discount-exceeds-lines")]
    [InlineData("MV5", "missing-values", "payable", "vendor", "missing")]
    [InlineData("BR4", "broken-relationships", "payable", "vendor", "not-in-master")]
    [InlineData("BR5", "broken-relationships", "payable", "vendor", "not-in-master")]
    [InlineData("BR6", "broken-relationships", "payment", "vendor", "not-in-master")]
    [InlineData("DT3", "invalid-dates", "payable", "date", "future")]
    [InlineData("DT4", "invalid-dates", "payable", "date", "too-early")]
    [InlineData("DT5", "invalid-dates", "payment", "date", "future")]
    [InlineData("AM4", "inconsistent-amounts", "payable", "amount", "remaining-exceeds-face")]
    [InlineData("DU2", "duplicate-records", "payment", "number", "duplicate-reference")]
    [InlineData("SLP2", "sales-line-null-price", "sales_line", "price", "null-price")]
    public void Each_rule_has_its_issue_type_kind_field_and_reason(string id, string issueType, string kind, string field, string reason)
    {
        var rule = Rule(id);

        Assert.Equal(issueType, rule.IssueType);
        Assert.Equal(kind, rule.RecordKind);
        Assert.Equal(field, rule.Field);
        Assert.Equal(reason, rule.Reason);
    }

    [Fact]
    public void Every_catalog_issue_type_has_at_least_one_rule()
    {
        foreach (var type in DataQualityCatalog.IssueTypes)
        {
            Assert.Contains(DataQualitySql.Rules, rule => rule.IssueType == type.Id);
        }
    }

    [Fact]
    public void Every_rule_inserts_into_the_issue_table_with_the_run_and_does_nothing_on_conflict()
    {
        foreach (var rule in DataQualitySql.Rules)
        {
            Assert.StartsWith("INSERT INTO data_quality_issue", rule.Sql, StringComparison.Ordinal);
            Assert.Contains("@runId", rule.Sql, StringComparison.Ordinal);
            Assert.Contains("ON CONFLICT DO NOTHING", rule.Sql, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("MV1", "@numberMapped")]
    [InlineData("MV2", "@vendorMapped")]
    [InlineData("MV3", "@productMapped")]
    [InlineData("MV4", "@quantityMapped")]
    [InlineData("BR3", "@categoryMapped")]
    [InlineData("MV5", "@financialVendorMapped")]
    [InlineData("BR4", "@chequeVendorMapped")]
    [InlineData("BR5", "@financialVendorMapped")]
    [InlineData("BR6", "@paymentVendorMapped")]
    public void Mapped_rules_bind_their_mapped_flag(string id, string flag)
    {
        Assert.Contains(flag, Rule(id).Sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("BR4", "payable_cheque", "@chequeVendorMapped")]
    [InlineData("BR5", "payable_document", "@financialVendorMapped")]
    [InlineData("BR6", "vendor_payment", "@paymentVendorMapped")]
    public void Every_payables_table_flags_a_non_cancelled_row_whose_vendor_is_not_in_the_master(
        string id, string table, string flag)
    {
        var sql = Rule(id).Sql;

        Assert.Contains($"'{table}:' || d.{table}_id", sql, StringComparison.Ordinal);
        Assert.Contains(
            $"FROM mabna.{table} d\nWHERE NOT d.cancelled AND {flag} AND d.vendor_source_key IS NOT NULL AND d.vendor_id IS NULL\n",
            sql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_validator_supplies_every_parameter_the_rules_name()
    {
        // The validator binds only the names it knows, so a missing one would fail every run at the database.
        var validator = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "DataQualityValidator.cs"));
        var names = DataQualitySql.Rules
            .SelectMany(rule => Regex.Matches(rule.Sql, @"@(\w+)").Select(match => match.Groups[1].Value))
            .Distinct();

        Assert.All(names, name => Assert.True(
            validator.Contains($"[\"{name}\"] =", StringComparison.Ordinal), $"@{name} is not supplied by the validator"));
    }

    [Fact]
    public void The_examples_resolve_the_record_ref_prefix_of_every_payables_and_payment_rule()
    {
        foreach (var rule in DataQualitySql.Rules.Where(rule => rule.RecordKind is "payable" or "payment"))
        {
            var prefix = Regex.Match(rule.Sql, @"'(\w+):' \|\|").Groups[1].Value;

            Assert.NotEmpty(prefix);
            Assert.Matches($@"f\.ref_prefix (= |IN \([^)]*)'{prefix}'", DataQualityService.ExamplesSql);
        }
    }

    [Theory]
    [InlineData(null, "نامشخص")]
    [InlineData(" ", "نامشخص")]
    [InlineData("1042", "نامشخص (شناسهٔ منبع: ۱۰۴۲)")]
    public void An_unlinked_vendor_shows_its_source_key_when_there_is_one(string? key, string expected)
    {
        Assert.Equal(expected, DataQualityService.UnknownVendor(key));
    }

    [Fact]
    public void Date_rules_bind_the_sync_day_and_the_earliest_key()
    {
        Assert.Contains("@todayKey", Rule("DT1").Sql, StringComparison.Ordinal);
        Assert.Contains("@earliestKey", Rule("DT2").Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void No_rule_writes_to_the_synced_copy_or_drops_anything()
    {
        string[] forbidden = ["INSERT INTO mabna", "UPDATE mabna", "DELETE FROM mabna", "TRUNCATE", "DROP"];

        foreach (var rule in DataQualitySql.Rules)
        {
            foreach (var text in forbidden)
            {
                Assert.DoesNotContain(text, rule.Sql, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Every_document_rule_except_the_product_rules_skips_cancelled_documents()
    {
        foreach (var rule in DataQualitySql.Rules.Where(rule => rule.Id is not ("PI1" or "BR3")))
        {
            // Phase 8: the receivable-cheque rule tables its own alias (c) — every rule still skips
            // cancelled rows explicitly.
            Assert.True(
                rule.Sql.Contains("NOT d.cancelled", StringComparison.Ordinal) ||
                rule.Sql.Contains("NOT c.cancelled", StringComparison.Ordinal),
                $"rule {rule.Id} does not exclude cancelled rows");
        }
    }

    [Fact]
    public void Financial_rules_carry_the_scope_columns_and_no_document_ids()
    {
        foreach (var rule in DataQualitySql.Rules.Where(rule => rule.RecordKind is "payable" or "payment"))
        {
            Assert.Contains("vendor_source_key", rule.Sql, StringComparison.Ordinal);
            Assert.Contains("jalali_key", rule.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain("INSERT INTO mabna", rule.Sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Duplicate_rule_groups_by_type_vendor_and_normalized_number()
    {
        var sql = Rule("DU1").Sql;

        Assert.Contains("PARTITION BY d.doc_type, d.vendor_source_key, mabna.fn_search_key(", sql, StringComparison.Ordinal);
        Assert.Contains("vendor_source_key IS NOT NULL", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void The_examples_table_chooses_the_party_cell_and_header_by_record_kind()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "DataQuality.tsx"));

        // No fallback from vendor to pharmacy: sales/receivable examples show the pharmacy even when
        // the API's vendor field carries «نامشخص».
        Assert.DoesNotContain("example.vendor ?? example.pharmacy", text, StringComparison.Ordinal);
        Assert.Contains("'sales_document'", text, StringComparison.Ordinal);
        Assert.Contains("'sales_line'", text, StringComparison.Ordinal);
        Assert.Contains("'receivable_document'", text, StringComparison.Ordinal);
        Assert.Contains("'receivable_cheque'", text, StringComparison.Ordinal);
        Assert.Contains("return isSalesExample(example) ? example.pharmacy ?? '—' : example.vendor ?? '—';", text, StringComparison.Ordinal);
        Assert.Contains("{partyOf(example)}", text, StringComparison.Ordinal);
        // Header switches: pharmacy for sales/receivables, vendor for purchases/financials.
        Assert.Contains("return 'داروخانه';", text, StringComparison.Ordinal);
        Assert.Contains("return 'تأمین‌کننده';", text, StringComparison.Ordinal);
        Assert.Contains("{partyHeaderOf(issue.examples)}", text, StringComparison.Ordinal);
        Assert.Contains("return 'تأمین‌کننده / داروخانه';", text, StringComparison.Ordinal);
    }
}
