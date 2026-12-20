namespace Zharfa.Api.Tests.Purchasing;

using System.Linq;
using System.Numerics;
using Zharfa.Api.Purchasing;

/// <summary>
/// T048 (spec 003 US4, FR-014): pro-rata allocation of a document discount for basis lineAndDocument.
/// The rules are mirrored by mabna.fn_purchase_line_amounts; the expected values below were also checked
/// against that SQL on a throwaway PostgreSQL 18 database.
/// </summary>
public class DiscountAllocationTests
{
    [Fact]
    public void Zero_discount_allocates_nothing()
    {
        var shares = DiscountAllocator.ShareOf([("L1", 100m), ("L2", 180m)], 0m);

        Assert.Equal(new[] { 0m, 0m }, shares);
    }

    [Fact]
    public void Discount_is_split_pro_rata_by_line_amount_at_four_decimals()
    {
        // 10 × 100/280 = 3.5714 and 10 × 180/280 = 6.4286; the shares sum to the discount exactly.
        var shares = DiscountAllocator.ShareOf([("L1", 100m), ("L2", 180m)], 10m);

        Assert.Equal(new[] { 3.5714m, 6.4286m }, shares);
        Assert.Equal(10m, shares.Sum());
    }

    [Fact]
    public void Rounding_remainder_goes_to_the_largest_line()
    {
        // Three equal lines of 1 share 1/3 each: 0.3333 × 3 = 0.9999, so the largest (first) line takes the 0.0001.
        var shares = DiscountAllocator.ShareOf([("L1", 1m), ("L2", 1m), ("L3", 1m)], 1m);

        Assert.Equal(new[] { 0.3334m, 0.3333m, 0.3333m }, shares);
        Assert.Equal(1m, shares.Sum());
    }

    [Fact]
    public void A_tie_for_largest_line_goes_to_the_lowest_key()
    {
        var shares = DiscountAllocator.ShareOf([("L3", 1m), ("L1", 1m), ("L2", 1m)], 0.0001m);

        // Only the remainder moves: the lowest key (L1, at index 1) takes the single unit.
        Assert.Equal(new[] { 0m, 0.0001m, 0m }, shares);
    }

    [Fact]
    public void The_remainder_follows_the_largest_amount_not_the_first_line()
    {
        // Amounts 1, 5 and 2 (Rial). The largest is the second line; its share takes the rounding remainder.
        var shares = DiscountAllocator.ShareOf([("L1", 1m), ("L2", 5m), ("L3", 2m)], 0.0003m);

        Assert.Equal(0.0003m, shares.Sum());
        Assert.True(shares[1] >= shares[0] && shares[1] >= shares[2]);
    }

    [Fact]
    public void Zero_line_total_gives_the_whole_discount_to_the_lowest_key()
    {
        var shares = DiscountAllocator.ShareOf([("B", 0m), ("A", 0m)], 2.5m);

        Assert.Equal(new[] { 0m, 2.5m }, shares);
    }

    [Fact]
    public void Shares_always_sum_to_the_discount_exactly()
    {
        // A deterministic spread of amounts, discounts and line counts (no randomness, so failures reproduce).
        var seed = 12345u;
        for (var round = 0; round < 500; round++)
        {
            var count = 1 + (int)(Next(ref seed) % 7);
            var lines = Enumerable.Range(0, count)
                .Select(i => ($"K{Next(ref seed) % 1000:D3}-{i}", (decimal)(Next(ref seed) % 2_000_000) / 10000m))
                .ToList();
            var discount = (decimal)(Next(ref seed) % 500_000) / 10000m;

            var shares = DiscountAllocator.ShareOf(lines, discount);

            Assert.Equal(discount, shares.Sum());
            Assert.All(shares, share => Assert.Equal(share, decimal.Round(share, 4)));
        }
    }

    [Fact]
    public void Negative_line_amounts_are_allocated_too_and_still_sum_exactly()
    {
        var shares = DiscountAllocator.ShareOf([("L1", 100m), ("L2", -20m)], 4m);

        Assert.Equal(4m, shares.Sum());
    }

    [Theory]
    [InlineData(5, 10, 1)]
    [InlineData(-5, 10, -1)]
    [InlineData(4, 10, 0)]
    [InlineData(-4, 10, 0)]
    [InlineData(15, 10, 2)]
    public void Ratio_rounds_half_away_from_zero(long numerator, long denominator, long expected)
    {
        Assert.Equal(new BigInteger(expected), DiscountAllocator.RoundedRatio(numerator, denominator));
    }

    [Fact]
    public void Amounts_round_half_away_from_zero_at_four_decimals_before_allocation()
    {
        // numeric(24,4) storage rounds 0.00005 to 0.0001 (half away from zero), so the allocator does too.
        Assert.Equal(BigInteger.One, DiscountAllocator.ToUnits(0.00005m));
        Assert.Equal(new BigInteger(-1), DiscountAllocator.ToUnits(-0.00005m));
    }

    private static uint Next(ref uint state)
    {
        state = unchecked(state * 1664525u + 1013904223u);
        return state >> 8;
    }
}

// ---- Phase 8 (spec 010, T035): sales line cases mirroring the exact-share rule ----
// The sales line amount under basis lineAndDocument subtracts the same shares as purchasing; these
// cases run the shared allocator over sales-shaped line sets (docs/metrics/sales.md).

public class DiscountAllocationSalesTests
{
    private static IReadOnlyList<decimal> SharesOf(decimal docDiscount, params (string Key, decimal Amount)[] lines) =>
        DiscountAllocator.ShareOf(lines, docDiscount);

    [Fact]
    public void Many_sales_lines_split_the_document_discount_and_sum_exactly()
    {
        var shares = SharesOf(1000m,
            ("SL-1", 12000m), ("SL-2", 8000m), ("SL-3", 5000m), ("SL-4", 1000m));

        Assert.Equal(4, shares.Count);
        Assert.Equal(1000m, shares.Sum());
        // 12000/26000 of 1000 = 461.5385 (raw 461.53846 -> rounds away from zero to 461.5385).
        Assert.Equal(461.5385m, shares[0]);
    }

    [Fact]
    public void Equal_largest_sales_lines_tie_by_the_lowest_line_key()
    {
        var shares = SharesOf(1m, ("SL-2", 500m), ("SL-1", 500m));

        // Both lines are equal largest; the raw shares round to 0.0005 each and the remainder of
        // 0.0000 is added to the LOWEST key in ordinal order (SL-1, listed second).
        Assert.Equal(1m, shares.Sum());
        var byKey = new Dictionary<string, decimal>
        {
            ["SL-1"] = shares[1],
            ["SL-2"] = shares[0],
        };
        Assert.Equal(0.5000m, byKey["SL-1"]);
        Assert.Equal(0.5000m, byKey["SL-2"]);
    }

    [Fact]
    public void Zero_amount_sales_lines_take_no_share()
    {
        var shares = SharesOf(300m, ("SL-1", 0m), ("SL-2", 0m), ("SL-3", 300m));

        // Only the non-zero line can carry the discount: the remainder rule gives SL-3 the whole
        // amount (the largest line), the zero lines keep zero shares.
        Assert.Equal(0m, shares[0]);
        Assert.Equal(0m, shares[1]);
        Assert.Equal(300m, shares[2]);
        Assert.Equal(300m, shares.Sum());
    }

    [Fact]
    public void A_zero_document_discount_gives_every_sales_line_a_zero_share()
    {
        var shares = SharesOf(0m, ("SL-1", 100m), ("SL-2", 200m));

        Assert.All(shares, share => Assert.Equal(0m, share));
    }

    [Fact]
    public void Sales_shares_match_the_sql_rule_on_a_repeating_amount()
    {
        // Three equal lines, discount 100: each raw share is 33.3333, the remainder 0.0001 goes to
        // the largest line with the lowest key (all equal -> SL-1).
        var shares = SharesOf(100m, ("SL-1", 1000m), ("SL-2", 1000m), ("SL-3", 1000m));

        Assert.Equal(33.3334m, shares[0]);
        Assert.Equal(33.3333m, shares[1]);
        Assert.Equal(33.3333m, shares[2]);
        Assert.Equal(100m, shares.Sum());
    }
}
