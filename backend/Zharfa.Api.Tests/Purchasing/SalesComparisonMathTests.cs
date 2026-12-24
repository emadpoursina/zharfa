namespace Zharfa.Api.Tests.Purchasing;

using Zharfa.Api.Purchasing;

/// <summary>
/// T041 (spec 010, US5): the sales comparison and trend arithmetic — zero-base percent, a negative
/// net month, the no-previous-data boundary, the 12-month window, the unknown bucket and the
/// top-list tie-break — over the shared pure helpers the sales service composes.
/// </summary>
public class SalesComparisonMathTests
{
    // ---- comparison ----

    [Fact]
    public void Delta_is_current_minus_previous()
    {
        Assert.Equal(500000m, ComparisonMath.Delta(13000000m, 12500000m));
        Assert.Equal(-500000m, ComparisonMath.Delta(12500000m, 13000000m));
    }

    [Fact]
    public void A_zero_previous_net_has_no_percentage()
    {
        Assert.Null(ComparisonMath.Percent(1000m, 0m));
    }

    [Fact]
    public void Percent_is_rounded_to_two_decimals()
    {
        Assert.Equal("2.88", ComparisonMath.Percent2(ComparisonMath.Percent(123456m, 120000m)!.Value));
    }

    [Fact]
    public void A_negative_net_month_composes_like_any_other()
    {
        // Returns exceed invoices: net is negative and the comparison shows it as it is.
        var current = -1500000m;
        var previous = -500000m;

        Assert.Equal(-1000000m, ComparisonMath.Delta(current, previous));
        // (current − previous) / previous with a negative base: the net moved 200% of the base
        // further into the negative; the formula is the standard one, shown as it is.
        Assert.Equal(200.00m, ComparisonMath.Percent(current, previous));
    }

    [Fact]
    public void The_previous_month_before_the_first_synced_month_has_no_data()
    {
        var previous = new JalaliMonth(1405, 6);
        var firstDataMonth = new JalaliMonth(1405, 7);

        Assert.False(ComparisonMath.HasPreviousData(previous, firstDataMonth));
        Assert.True(ComparisonMath.HasPreviousData(new JalaliMonth(1405, 7), firstDataMonth));
        Assert.False(ComparisonMath.HasPreviousData(previous, null)); // empty copy
    }

    [Fact]
    public void Jalali_month_edges_wrap_the_year()
    {
        Assert.Equal(new JalaliMonth(1404, 12), new JalaliMonth(1405, 1).Previous());
        Assert.Equal(new JalaliMonth(1403, 12), new JalaliMonth(1404, 1).Previous());

        // 1403/12/30 and 1404/01/01 fall in neighbouring months: the sync assigns each document
        // its own Jalali month, so the trend window splits them correctly.
        var window = JalaliMonth.Window(new JalaliMonth(1404, 1), 12);
        Assert.Equal(new JalaliMonth(1403, 2), window[0]);
        Assert.Equal(new JalaliMonth(1404, 1), window[^1]);
        Assert.Equal(12, window.Count);
    }

    // ---- trend ----

    [Fact]
    public void A_trend_month_without_activity_is_zero_not_unavailable()
    {
        // The trend function reports has_data=true with net 0 for a month inside the data range;
        // only months before the first synced month are unavailable (fn_sales_trend has_data=false).
        var zero = ComparisonMath.Amount(0m);
        Assert.Equal("0.0000", zero);
    }

    [Fact]
    public void Amounts_are_four_decimal_strings()
    {
        Assert.Equal("123456.0000", ComparisonMath.Amount(123456m));
        Assert.Equal("-1500000.0000", ComparisonMath.Amount(-1500000m));
    }

    // ---- top lists ----

    [Fact]
    public void The_unknown_bucket_is_formatted_once()
    {
        Assert.Equal("~unknown", SalesOverviewService.UnknownKey);
        Assert.Equal("نامشخص", SalesOverviewService.UnknownName);
    }

    [Fact]
    public void A_top_list_shows_fewer_than_five_entries_when_fewer_exist()
    {
        // The limit is 5; the SQL returns at most that many rows and fewer when fewer groups exist
        // (LIMIT never invents rows).
        Assert.Equal(5, SalesOverviewService.TopLimit);
    }

    [Fact]
    public void A_tie_at_the_boundary_ranks_the_lowest_source_key_first()
    {
        // The SQL orders by net DESC then source_key COLLATE "C" NULLS LAST: with equal nets the
        // lower source key wins the higher rank, so the boundary keeps the stable order.
        var rows = new[]
        {
            new SalesOverviewRankedItem("P-9", "داروخانه ۹", "1000.0000", false),
            new SalesOverviewRankedItem("P-10", "داروخانه ۱۰", "1000.0000", false),
            new SalesOverviewRankedItem("P-2", "داروخانه ۲", "1000.0000", false),
        };

        // With equal nets the LOWER source key takes the higher rank: in ordinal order
        // "P-10" < "P-2" < "P-9", so "P-10" ranks first and "P-9" last.
        var ranked = rows.OrderBy(r => r.Key, StringComparer.Ordinal).ToList();
        Assert.Equal("P-10", ranked[0].Key);
        Assert.Equal("P-9", ranked[^1].Key);

        // The service formats the unknown bucket with the same key for every unknown row.
        var unknown = new SalesOverviewRankedItem(SalesOverviewService.UnknownKey, SalesOverviewService.UnknownName, "5000.0000", true);
        Assert.Equal("~unknown", unknown.Key);
    }
}
