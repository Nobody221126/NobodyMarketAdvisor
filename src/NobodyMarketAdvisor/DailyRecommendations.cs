using System;
using System.Collections.Generic;
using System.Linq;

namespace NobodyMarketAdvisor;

// Inputs must already be verified against the native quote; no game fields are read here.
public enum QuoteAvailability { Unknown, Available, Unavailable }
public enum QuoteFreshness { Unknown, Fresh, Stale }

public sealed record RecommendationInput(
    string ItemId,
    decimal? VendorTotalYuan,
    int? UnitsPerLot,
    decimal? MarketReferenceYuanPerUnit,
    QuoteAvailability Availability,
    QuoteFreshness Freshness,
    decimal? Trend = null);

public sealed record Recommendation(
    RecommendationInput Input,
    decimal? CostYuanPerUnit,
    decimal? GrossMarginYuanPerUnit,
    bool Eligible);

public sealed record DailyRecommendationResult(
    IReadOnlyList<Recommendation> Items,
    IReadOnlyList<Recommendation> RankedEligible);

public static class DailyRecommendations
{
    public static DailyRecommendationResult Calculate(IEnumerable<RecommendationInput> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var items = inputs.Select(CalculateItem).ToArray();
        // LINQ's stable sort preserves input order for equal margins.
        var ranked = items.Where(item => item.Eligible)
            .OrderByDescending(item => item.GrossMarginYuanPerUnit)
            .ToArray();
        return new DailyRecommendationResult(items, ranked);
    }

    private static Recommendation CalculateItem(RecommendationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        decimal? cost = input.VendorTotalYuan is >= 0m && input.UnitsPerLot is > 0
            ? input.VendorTotalYuan.Value / input.UnitsPerLot.Value
            : null;
        decimal? margin = cost.HasValue && input.MarketReferenceYuanPerUnit is >= 0m
            ? input.MarketReferenceYuanPerUnit.Value - cost.Value
            : null;
        bool eligible = input.Availability == QuoteAvailability.Available
            && input.Freshness == QuoteFreshness.Fresh && margin.HasValue;
        return new Recommendation(input, cost, margin, eligible);
    }
}
