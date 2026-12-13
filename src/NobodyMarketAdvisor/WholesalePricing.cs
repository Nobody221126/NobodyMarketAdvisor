using System;

namespace NobodyMarketAdvisor;

public sealed record WholesaleQuote(int Subtotal, int VolumeTier, int FriendshipTier, float Rate, int Total);

public readonly record struct WholesaleOrderTerms(int PricePerUnit, int UnitsPerLot, int MoneyDiscount,
    float MaxDiscount, int Friendship, int SellingPricePerUnit);

public readonly record struct WholesaleOrderEstimate(int Total, float DiscountPercent, long Profit);

// One product only. Inputs are runtime-verified values; no retail reference is inferred.
public static class WholesalePricing
{
    public static WholesaleOrderEstimate? EstimateOrder(WholesaleOrderTerms terms, int quantity)
    {
        if (terms.UnitsPerLot <= 0 || quantity < terms.UnitsPerLot ||
            quantity % terms.UnitsPerLot != 0 || terms.SellingPricePerUnit < 0)
            return null;

        var quote = Calculate(terms.PricePerUnit, quantity, terms.MoneyDiscount, terms.MaxDiscount, terms.Friendship);
        if (quote == null || quote.Total < 0) return null;

        float discount = quote.Rate == 0f ? 0f : 100f - quote.Rate;
        long profit = (long)terms.SellingPricePerUnit * quantity - quote.Total;
        return new WholesaleOrderEstimate(quote.Total, discount, profit);
    }

    public static WholesaleQuote? Calculate(int? pricePerUnit, int? quantity, int? moneyDiscount,
        float? maxDiscount, int? friendship)
    {
        if (pricePerUnit is null or < 0 || quantity is null or <= 0 ||
            moneyDiscount is null or <= 0 || maxDiscount is null || !float.IsFinite(maxDiscount.Value) ||
            maxDiscount.Value < 0f || friendship is null or < 0) return null;
        int subtotal;
        try { subtotal = checked(pricePerUnit.Value * quantity.Value); }
        catch (OverflowException) { return null; }

        int volumeTier = subtotal / moneyDiscount.Value;
        int friendTier = (int)((float)friendship.Value / 10f);
        // The native calculation converts each truncated tier separately before adding.
        float tiers = (float)volumeTier + (float)friendTier;
        float cap = maxDiscount.Value * 100f;
        if (!float.IsFinite(cap)) return null;
        float rate = 100f - MathF.Min(tiers, cap);
        if (!float.IsFinite(rate)) return null;
        // Native zero-rate branch returns the raw subtotal.
        if (rate == 0f) return new WholesaleQuote(subtotal, volumeTier, friendTier, rate, subtotal);
        float result = (float)subtotal * (rate * 0.01f);
        // 2^31 is exactly representable in float; int.MaxValue is not.
        if (!float.IsFinite(result) || result >= 2147483648f || result < -2147483648f) return null;
        return new WholesaleQuote(subtotal, volumeTier, friendTier, rate, (int)result);
    }
}
