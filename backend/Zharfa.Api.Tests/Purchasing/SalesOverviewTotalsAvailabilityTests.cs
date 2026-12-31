namespace Zharfa.Api.Tests.Purchasing;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Purchasing;

/// <summary>
/// T077 regression (critic C2, FR-023, US5 AC, SC-003): the Overview totals query is gated per
/// figure, not on all five at once. VAT has its own source dependency (salesLine.vat), so a
/// VAT-only gap must leave net/gross/returns/discounts shown with their values, and a gap in the
/// line-amount family (net) must still show VAT — each unavailable figure is null with its own
/// unavailable entry. The first two tests build the exact maps that produce each gap and follow
/// the service's own path: availability evaluation, the totals-query gate, then the per-figure
/// assembly. Pure: no I/O beyond the committed example map (Sim* names only).
/// </summary>
public class SalesOverviewTotalsAvailabilityTests
{
    /// <summary>The merged example map (purchase + sales, Sim* names only), loaded and valid.</summary>
    private static JsonObject MergedExampleMap()
    {
        var purchase = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")))!.AsObject();
        var sales = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "sales-source-map.example.json")))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();
        return purchase;
    }

    /// <summary>
    /// Promotes every candidate status to confirmed — a usable production map — except inside the
    /// subtree at <paramref name="skipPath"/>, which stays candidate (unverified in production).
    /// </summary>
    private static JsonObject PromotedMap(params string[] skipPath)
    {
        var root = MergedExampleMap();
        var toPromote = new List<JsonObject>();
        Collect(root, []);

        foreach (var holder in toPromote)
        {
            holder["status"] = "confirmed";
        }

        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return root;

        void Collect(JsonNode? node, List<string> path)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (name, child) in obj)
                    {
                        var childPath = new List<string>(path) { name };
                        if (name == "status" && child is JsonValue value &&
                            value.TryGetValue<string>(out var status) && status == "candidate" &&
                            !IsSkipped(path))
                        {
                            toPromote.Add(obj);
                        }
                        else
                        {
                            Collect(child, childPath);
                        }
                    }

                    break;
                case JsonArray array:
                    foreach (var item in array)
                    {
                        Collect(item, path);
                    }

                    break;
            }
        }

        bool IsSkipped(List<string> path)
        {
            if (skipPath.Length == 0)
            {
                return false; // nothing is held back: the whole map is promoted
            }

            if (path.Count < skipPath.Length)
            {
                return false;
            }

            for (var i = 0; i < skipPath.Length; i++)
            {
                if (path[i] != skipPath[i])
                {
                    return false;
                }
            }

            return true;
        }
    }

    private static IReadOnlyDictionary<string, string?> ReasonsFor(JsonObject map, string? basis) =>
        SalesMetricAvailability.Evaluate(
            SourceMap.Parse(map.ToJsonString()).Map, isProduction: true, hasSucceededSync: true, salesBasis: basis);

    // ---- the VAT-only gap: net/gross/returns/discounts stay shown ----

    [Fact]
    public void A_vat_only_gap_still_shows_the_other_four_figures_with_their_values()
    {
        // A production map whose only unverified item is the invoice header tax column.
        var map = PromotedMap("entities", "salesInvoice", "tax");
        var reasons = ReasonsFor(map, basis: SalesDiscountBasis.LineAndDocument);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureVat]);
        Assert.Null(reasons[SalesMetricAvailability.FigureNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureGross]);
        Assert.Null(reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Null(reasons[SalesMetricAvailability.FigureDiscounts]);
        Assert.Null(reasons[SalesMetricAvailability.FigureComparison]); // the delta still shows

        // The totals query is worth running: four of the five figures are available.
        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());

        Assert.Equal("765000.0000", totals.Net);
        Assert.Equal("800000.0000", totals.Gross);
        Assert.Equal("35000.0000", totals.Returns);
        Assert.Equal("32000.0000", totals.Discounts);
        Assert.Null(totals.Vat);
        Assert.Null(totals.VatInvoice);
        Assert.Null(totals.VatReturn);
        Assert.Null(totals.WithTax);

        // Unavailable entries for VAT and with-tax only — no blanked figures without a reason.
        Assert.Equal(2, unavailable.Count);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureVat &&
            entry.Reason == SalesMetricAvailability.SourceItemUnverified);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureWithTax &&
            entry.Reason == SalesMetricAvailability.SourceItemUnverified);
    }

    // ---- the reverse case: the line-amount family is unverified but VAT still shows ----

    [Fact]
    public void A_net_family_gap_still_shows_vat_with_its_value()
    {
        // A production map whose unverified item is the sales basis: net/gross/returns/discounts
        // (and comparison/trend) are unverified, while VAT — independent of the basis — is available.
        var map = PromotedMap("salesDiscountBasis");
        var reasons = ReasonsFor(map, basis: null);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureNet]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureGross]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureDiscounts]);
        Assert.Null(reasons[SalesMetricAvailability.FigureVat]);

        // VAT is available, so the totals query still runs.
        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());

        Assert.Null(totals.Net);
        Assert.Null(totals.Gross);
        Assert.Null(totals.Returns);
        Assert.Null(totals.Discounts);
        Assert.Equal("10500.0000", totals.Vat);
        Assert.Equal("12000.0000", totals.VatInvoice);
        Assert.Equal("1500.0000", totals.VatReturn);
        Assert.Null(totals.WithTax);

        // One unavailable entry per blanked figure; VAT has none.
        Assert.Equal(5, unavailable.Count);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureNet);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureGross);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureReturns);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureDiscounts);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureWithTax);
        Assert.DoesNotContain(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureVat);
        Assert.All(unavailable, entry => Assert.Equal(SalesMetricAvailability.SourceItemUnverified, entry.Reason));
    }

    // ---- the all-unavailable case keeps skipping the one totals query ----

    [Fact]
    public void All_six_figures_unavailable_skips_the_totals_query()
    {
        var reasons = new Dictionary<string, string?>
        {
            [SalesMetricAvailability.FigureNet] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureGross] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureReturns] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureDiscounts] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureVat] = SalesMetricAvailability.SourceItemUnverified,
            [SalesMetricAvailability.FigureWithTax] = SalesMetricAvailability.SourceItemUnverified,
        };

        Assert.False(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, null);

        Assert.Null(totals.Net);
        Assert.Null(totals.Gross);
        Assert.Null(totals.Returns);
        Assert.Null(totals.Discounts);
        Assert.Null(totals.Vat);
        Assert.Null(totals.WithTax);
        Assert.Equal(6, unavailable.Count);
    }

    // ---- a fully available month assembles without any unavailable entry ----

    [Fact]
    public void A_fully_available_month_shows_every_figure()
    {
        var map = PromotedMap();
        var reasons = ReasonsFor(map, basis: SalesDiscountBasis.LineAndDocument);

        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());

        Assert.Equal("765000.0000", totals.Net);
        Assert.Equal("10500.0000", totals.Vat);
        Assert.Equal("775500.0000", totals.WithTax);
        Assert.Empty(unavailable);
    }

    [Fact]
    public void A_zero_tax_month_shows_vat_zero_and_with_tax_equal_to_net()
    {
        var reasons = ReasonsFor(PromotedMap(), basis: SalesDiscountBasis.LineAndDocument);
        var zeroTax = Row() with { VatInvoice = 0m, VatReturn = 0m, Vat = 0m, WithTax = 765_000m };

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, zeroTax);

        Assert.Equal("0.0000", totals.Vat);
        Assert.Equal("765000.0000", totals.WithTax);
        Assert.Equal(totals.Net, totals.WithTax);
        Assert.Empty(unavailable);
    }

    [Fact]
    public void A_stale_sales_copy_blanks_every_figure_with_resync_required()
    {
        var map = SourceMap.Parse(PromotedMap().ToJsonString()).Map;
        var reasons = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true, salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: false);

        Assert.Equal(12, reasons.Count);
        Assert.All(reasons, kv => Assert.Equal(SalesMetricAvailability.ResyncRequired, kv.Value));
        Assert.False(SalesOverviewService.ShouldRunTotalsQuery(reasons));

        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, null);
        Assert.Null(totals.WithTax);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureWithTax &&
            entry.Reason == SalesMetricAvailability.ResyncRequired);
        Assert.Equal(6, unavailable.Count);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void The_copy_format_marker_gate_requires_format_two(int? stored, bool current)
    {
        Assert.Equal(current, SalesMetricAvailability.IsCopyCurrent(stored));
    }

    [Fact]
    public void The_overview_service_reads_saved_copy_state_through_the_shared_evaluation()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesOverviewService.cs"));

        Assert.Contains("SalesCopyStateReader.ReadAsync", text, StringComparison.Ordinal);
        Assert.Contains("SalesMetricAvailability.Evaluate", text, StringComparison.Ordinal);
        Assert.Contains("with_tax", text, StringComparison.Ordinal);
        Assert.Contains("copyState.CopyCurrent", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadSalesCopyFormatAsync", text, StringComparison.Ordinal);
        Assert.DoesNotContain("StoredDataSql", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SavedSignatures", text, StringComparison.Ordinal);
    }


    // ---- spec 011 US4: customer type, non-pharmacy line and the server-side value wiring ----

    [Fact]
    public void An_unusable_header_pharmacy_key_blanks_pharmacy_figures_and_non_pharmacy_net_but_not_net_or_vat()
    {
        var map = PromotedMap("entities", "salesInvoice", "pharmacyKey");
        var reasons = ReasonsFor(map, basis: SalesDiscountBasis.LineAndDocument);

        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureActivePharmacies]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureTopPharmacies]);
        Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureNonPharmacyNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureGross]);
        Assert.Null(reasons[SalesMetricAvailability.FigureReturns]);
        Assert.Null(reasons[SalesMetricAvailability.FigureDiscounts]);
        Assert.Null(reasons[SalesMetricAvailability.FigureVat]);
        Assert.Null(reasons[SalesMetricAvailability.FigureWithTax]);
    }

    [Fact]
    public void An_unusable_pharmacy_type_or_customer_types_blanks_only_the_customer_type_figures()
    {
        foreach (var skip in new[] { new[] { "entities", "pharmacy", "type" }, new[] { "customerTypes" } })
        {
            var reasons = ReasonsFor(PromotedMap(skip), basis: SalesDiscountBasis.LineAndDocument);

            Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureActivePharmacies]);
            Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureTopPharmacies]);
            Assert.Equal(SalesMetricAvailability.SourceItemUnverified, reasons[SalesMetricAvailability.FigureNonPharmacyNet]);
            Assert.Null(reasons[SalesMetricAvailability.FigureNet]);
            Assert.Null(reasons[SalesMetricAvailability.FigureVat]);
            Assert.Null(reasons[SalesMetricAvailability.FigureWithTax]);
            Assert.Null(reasons[SalesMetricAvailability.FigureTopProducts]);
        }
    }

    [Fact]
    public void A_fully_available_month_assembles_the_non_pharmacy_figure_as_a_value_not_unavailable()
    {
        var reasons = ReasonsFor(PromotedMap(), basis: SalesDiscountBasis.LineAndDocument);

        Assert.Null(reasons[SalesMetricAvailability.FigureNonPharmacyNet]);
        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());
        Assert.Equal("765000.0000", totals.Net);
        Assert.Equal("10500.0000", totals.Vat);
        Assert.Equal("775500.0000", totals.WithTax);
        Assert.DoesNotContain(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureNonPharmacyNet);
    }

    [Fact]
    public void The_sales_service_passes_the_map_customer_type_values_to_the_server_side_functions()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "sources", "SalesOverviewService.cs"));

        Assert.Contains("CustomerTypesValues", text, StringComparison.Ordinal);
        Assert.Contains("pharmacyValues", text, StringComparison.Ordinal);
        Assert.Contains("fn_active_pharmacies(@year::smallint, @month::smallint, @pharmacyValues::text[])", text, StringComparison.Ordinal);
        Assert.Contains("fn_top_sales_pharmacies(@year::smallint, @month::smallint, @limit::int, @basis::text, @pharmacyValues::text[])", text, StringComparison.Ordinal);
        Assert.Contains("fn_non_pharmacy_net_sales(@year::smallint, @month::smallint, @basis::text, @pharmacyValues::text[])", text, StringComparison.Ordinal);
        Assert.Contains("NonPharmacyNet", text, StringComparison.Ordinal);
        Assert.Contains("FigureNonPharmacyNet", text, StringComparison.Ordinal);
        Assert.Contains("var pharmacyValues = salesMapping?.CustomerTypesValues", text, StringComparison.Ordinal);

        // Top products keeps the all-kinds definition and takes no pharmacy-values parameter.
        Assert.Contains("fn_top_sales_products(@year::smallint, @month::smallint, @limit::int, @basis::text)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("fn_top_sales_products(@year::smallint, @month::smallint, @limit::int, @basis::text, @pharmacyValues", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_classification_boundary_is_pharmacy_values_in_active_top_known_non_pharmacy_in_the_line_only()
    {
        var migration = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "migrations", "0015_sales_returns_and_tax.sql"));

        // Active and top pharmacies: the master row must exist and its type must be one of the map's
        // pharmacy values; non-pharmacy, blank/NULL type and missing master keys never count.
        Assert.Contains("JOIN mabna.pharmacy p ON p.pharmacy_id = d.pharmacy_id", migration, StringComparison.Ordinal);
        Assert.Contains("AND p.type_value = ANY(p_pharmacy_values)", migration, StringComparison.Ordinal);

        // Non-pharmacy line: every non-blank type value not in pharmacyValues (known other/staff)
        // counts; blank/NULL type and missing master keys (the JOIN excludes them) do not.
        Assert.Contains("p.type_value IS NOT NULL", migration, StringComparison.Ordinal);
        Assert.Contains("btrim(p.type_value) <> ''", migration, StringComparison.Ordinal);
        Assert.Contains("NOT (p.type_value = ANY(p_pharmacy_values))", migration, StringComparison.Ordinal);

        // Company totals keep every customer kind: fn_sales_totals has no customer-type filter.
        var totalsStart = migration.IndexOf("CREATE OR REPLACE FUNCTION mabna.fn_sales_totals(", StringComparison.Ordinal);
        var totalsEnd = migration.IndexOf("\n$$;", totalsStart, StringComparison.Ordinal);
        var totalsBody = migration[totalsStart..totalsEnd];
        Assert.DoesNotContain("type_value", totalsBody, StringComparison.Ordinal);
        Assert.DoesNotContain("pharmacy_values", totalsBody, StringComparison.Ordinal);
    }

    /// <summary>A full fn_sales_totals row; amounts chosen so every figure is distinct.</summary>
    private static SalesOverviewService.MonthTotals Row() => new(
        Gross: 800_000m,
        Returns: 35_000m,
        Net: 765_000m,
        Discounts: 32_000m,
        VatInvoice: 12_000m,
        VatReturn: 1_500m,
        Vat: 10_500m,
        WithTax: 775_500m);

    // ---- spec 011 T048–T050: per-table signatures, per-figure resync and map-reason precedence on Overview ----

    private static SourceMap Parsed(JsonObject root)
    {
        var result = SourceMap.Parse(root.ToJsonString());
        Assert.True(result.IsValid, string.Join("; ", result.Problems.Select(p => p.Code)));
        return result.Map!;
    }

    private static IReadOnlyDictionary<string, string> Snapshot(SourceMap map) =>
        SalesCopySignatures.Build(new SalesMapping(map, isProduction: true));

    private static IReadOnlyDictionary<string, string> FullSync(
        SourceMap map, IReadOnlyDictionary<string, string>? saved = null) =>
        SalesCopySignatures.UpdateAfterFullReads(
            saved, new SalesMapping(map, isProduction: true), SalesCopySignatures.Tables);

    [Fact]
    public void A_release1_only_map_with_a_stale_marker_shows_the_map_reason_not_resync_required()
    {
        var root = PromotedMap();
        var entities = root["entities"]!.AsObject();
        foreach (var name in new[]
                 {
                     "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine",
                 })
        {
            entities.Remove(name);
        }

        var map = SourceMap.Parse(root.ToJsonString()).Map!;
        var copy = new SalesCopyState(
            CopyCurrent: false,
            SavedSignatures: new Dictionary<string, string>());

        var reasons = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copyCurrent: false, copy: copy);

        Assert.All(reasons, pair => Assert.Equal(SalesMetricAvailability.SourceItemUnmapped, pair.Value));
        Assert.False(SalesOverviewService.ShouldRunTotalsQuery(reasons));
        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, null);
        Assert.Null(totals.Net);
        Assert.Contains(unavailable, entry => entry.Reason == SalesMetricAvailability.SourceItemUnmapped);
        Assert.DoesNotContain(unavailable, entry => entry.Reason == SalesMetricAvailability.ResyncRequired);
    }

    [Fact]
    public void Confirming_header_tax_after_sync_marks_vat_and_with_tax_resync_required_but_keeps_net()
    {
        var before = Parsed(PromotedMap("entities", "salesInvoice", "tax"));
        var saved = Snapshot(before);
        var after = Parsed(PromotedMap());
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        Assert.True(SyncRunner.RequiresFullSalesRead(2, new SalesMapping(after, isProduction: true), copy));
        var reasons = SalesMetricAvailability.Evaluate(
            after, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: copy);

        Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[SalesMetricAvailability.FigureVat]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[SalesMetricAvailability.FigureWithTax]);
        Assert.Null(reasons[SalesMetricAvailability.FigureNet]);

        Assert.True(SalesOverviewService.ShouldRunTotalsQuery(reasons));
        var (totals, unavailable) = SalesOverviewService.AssembleTotals(reasons, Row());
        Assert.Equal("765000.0000", totals.Net);
        Assert.Null(totals.Vat);
        Assert.Null(totals.WithTax);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureVat &&
            entry.Reason == SalesMetricAvailability.ResyncRequired);
        Assert.Contains(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureWithTax &&
            entry.Reason == SalesMetricAvailability.ResyncRequired);
        Assert.DoesNotContain(unavailable, entry => entry.Figure == SalesMetricAvailability.FigureNet);

        // After the forced full sync the signatures match and the figures are available.
        var syncedCopy = new SalesCopyState(CopyCurrent: true, SavedSignatures: FullSync(after, saved));
        Assert.False(SyncRunner.RequiresFullSalesRead(2, new SalesMapping(after, isProduction: true), syncedCopy));
        var afterSync = SalesMetricAvailability.Evaluate(
            after, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: syncedCopy);
        Assert.All(afterSync, pair => Assert.Null(pair.Value));
    }

    [Fact]
    public void Confirming_pharmacy_type_after_sync_blanks_only_customer_type_figures_with_resync_required()
    {
        var before = Parsed(PromotedMap("entities", "pharmacy", "type"));
        var saved = Snapshot(before);
        var after = Parsed(PromotedMap());
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: saved);

        var reasons = SalesMetricAvailability.Evaluate(
            after, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: copy);

        Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[SalesMetricAvailability.FigureActivePharmacies]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[SalesMetricAvailability.FigureTopPharmacies]);
        Assert.Equal(SalesMetricAvailability.ResyncRequired, reasons[SalesMetricAvailability.FigureNonPharmacyNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureNet]);
        Assert.Null(reasons[SalesMetricAvailability.FigureVat]);
        Assert.Null(reasons[SalesMetricAvailability.FigureTopProducts]);
    }

    [Fact]
    public void Blank_customer_types_everywhere_and_values_only_changes_need_no_resync()
    {
        var map = Parsed(PromotedMap());
        var copy = new SalesCopyState(CopyCurrent: true, SavedSignatures: Snapshot(map));
        var reasons = SalesMetricAvailability.Evaluate(
            map, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: copy);
        Assert.All(reasons, pair => Assert.Null(pair.Value));

        // Values-only change: same signatures, no resync, all figures available. Blank types on every
        // row are data, so the SQL returns 0 active / empty top / 0 non-pharmacy, not resync-required.
        var valuesRoot = PromotedMap();
        valuesRoot["customerTypes"]!["pharmacyValues"] = new JsonArray("SimKindPharmacy", "SimKindOther");
        var valuesMap = Parsed(valuesRoot);
        var valuesCopy = new SalesCopyState(CopyCurrent: true, SavedSignatures: Snapshot(map));
        Assert.False(SyncRunner.RequiresFullSalesRead(2, new SalesMapping(valuesMap, isProduction: true), valuesCopy));
        var valuesReasons = SalesMetricAvailability.Evaluate(
            valuesMap, isProduction: true, hasSucceededSync: true,
            salesBasis: SalesDiscountBasis.LineAndDocument, copy: valuesCopy);
        Assert.All(valuesReasons, pair => Assert.Null(pair.Value));
    }

    [Fact]
    public void The_overview_does_not_expose_saved_signatures_in_its_payload()
    {
        foreach (var property in typeof(Zharfa.Api.Purchasing.SalesOverviewResult)
                     .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            Assert.DoesNotContain("signature", property.Name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("column", property.Name, StringComparison.OrdinalIgnoreCase);
        }

        var state = new SalesCopyState(CopyCurrent: true, SavedSignatures: Snapshot(Parsed(PromotedMap())));
        Assert.DoesNotContain("Sim", state.ToString(), StringComparison.Ordinal);
    }
}
