using System;
using System.Linq;
using NobodyMarketAdvisor;

static class Program
{
    private static int _checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        _checks++;
        Console.WriteLine("PASS: " + name);
    }

    private static RecommendationInput Item(string id, decimal? total = 900m, int? units = 10,
        decimal? reference = 120m, QuoteAvailability availability = QuoteAvailability.Available,
        QuoteFreshness freshness = QuoteFreshness.Fresh, decimal? trend = null) =>
        new(id, total, units, reference, availability, freshness, trend);

    private static void Main()
    {
        var basic = DailyRecommendations.Calculate(new[] { Item("basic") });
        Check(basic.Items[0].CostYuanPerUnit == 90m && basic.Items[0].GrossMarginYuanPerUnit == 30m,
            "900 / 10 gives 90 cost and 30 margin at 120 reference");
        Check(basic.RankedEligible.Count == 1 && basic.Items[0].Input.Trend == null,
            "missing trend stays unknown without excluding an item");

        var result = DailyRecommendations.Calculate(new[] {
            Item("missing-quote", total: null), Item("missing-reference", reference: null),
            Item("stale", freshness: QuoteFreshness.Stale),
            Item("unavailable", availability: QuoteAvailability.Unavailable),
            Item("unknown-availability", availability: QuoteAvailability.Unknown),
            Item("unknown-freshness", freshness: QuoteFreshness.Unknown),
            Item("zero-units", units: 0), Item("missing-units", units: null),
            Item("negative-price", total: -1m),
            Item("low", reference: 100m), Item("tie-first"), Item("high", reference: 140m),
            Item("tie-second"), Item("negative-margin", reference: 80m),
            Item("trend", reference: 90m, trend: 2m)
        });
        Check(result.Items.Count == 15, "all items retained for UI");
        Check(result.Items[0].Input.VendorTotalYuan == null && result.Items[0].CostYuanPerUnit == null,
            "missing quote remains unknown");
        Check(result.Items[1].Input.MarketReferenceYuanPerUnit == null && result.Items[1].GrossMarginYuanPerUnit == null,
            "missing reference remains unknown");
        Check(result.Items.Take(9).All(x => !x.Eligible), "stale, unavailable, unknown and invalid inputs excluded");
        Check(result.Items[6].CostYuanPerUnit == null && result.Items[7].CostYuanPerUnit == null,
            "zero or missing units do not divide");
        Check(result.RankedEligible.Select(x => x.Input.ItemId).SequenceEqual(
            new[] { "high", "tie-first", "tie-second", "low", "trend", "negative-margin" }),
            "descending profit with stable ties and negative margins");
        Check(result.Items.Single(x => x.Input.ItemId == "trend").Input.Trend == 2m,
            "explicit trend retained without affecting sorting");
        var capped = WholesalePricing.Calculate(100, 10, 100, .1f, 0);
        Check(capped is { Subtotal: 1000, Rate: 90f, Total: 900 }, "single lot 1000 => 900 capped example");
        Check(WholesalePricing.Calculate(13, 50, 65, .1f, 0) is { Subtotal: 650, Rate: 90f, Total: 585 },
            "single lot 650 => 585 capped example");
        var uncapped = WholesalePricing.Calculate(20, 10, 100, .5f, 35);
        Check(uncapped is { VolumeTier: 2, FriendshipTier: 3, Rate: 95f, Total: 190 }, "uncapped volume and friendship tiers");
        Check(WholesalePricing.Calculate(21, 10, 100, .5f, 35) is { Rate: 95f, Total: 199 }, "native float result truncates fractional yuan");
        Check(WholesalePricing.Calculate(3, 10, 100, 0f, 0) is { Rate: 100f, Total: 30 }, "zero cap gives no rebate");
        Check(WholesalePricing.Calculate(100, 10, 10, 1f, 0) is { Rate: 0f, Total: 1000 }, "native zero-rate branch returns subtotal");
        Check(WholesalePricing.Calculate(null, 10, 100, .1f, 0) == null &&
            WholesalePricing.Calculate(10, 0, 100, .1f, 0) == null &&
            WholesalePricing.Calculate(10, 10, 0, .1f, 0) == null &&
            WholesalePricing.Calculate(10, 10, 100, float.NaN, 0) == null &&
            WholesalePricing.Calculate(int.MaxValue, 2, 100, .1f, 0) == null,
            "unknown, invalid and overflowing inputs are rejected");
        CheckOrderEstimates();
        CheckOrderCheckpoints();
        CheckOrderHistoryFilters();
        CheckBayardDay("day 1", new[] { 164, 100, 13 }, new[] { 116.40m, 42.00m, 11.30m });
        CheckBayardDay("day 2 offsite", new[] { 179, 97, 12 }, new[] { 102.90m, 44.70m, 12.20m });
        CheckReminderHistory();
        Console.WriteLine($"All {_checks} checks passed.");
    }

    private static void CheckOrderEstimates()
    {
        var tvga = new WholesaleOrderTerms(1152, 10, 2000, .15f, 100, 2100);
        Check(WholesalePricing.EstimateOrder(tvga, 10) is { Total: 9792, DiscountPercent: 15f, Profit: 11208 },
            "TVGA one pack matches the Apr 25 native quote and reports the profit for the whole order");
        Check(WholesalePricing.EstimateOrder(tvga, 20) is { Total: 19584, Profit: 22416 },
            "TVGA two packs report two-pack cost and profit");

        var msb = new WholesaleOrderTerms(873, 10, 2000, .15f, 100, 1080);
        Check(WholesalePricing.EstimateOrder(msb, 10) is { Total: 7507, DiscountPercent: 14f, Profit: 3293 } &&
            WholesalePricing.EstimateOrder(msb, 20) is { Total: 14840, DiscountPercent: 15f, Profit: 6760 },
            "MSB crosses a discount tier and preserves native truncation instead of doubling the first quote");
        Check(WholesalePricing.EstimateOrder(msb, 0) == null &&
            WholesalePricing.EstimateOrder(msb, 19) == null &&
            WholesalePricing.EstimateOrder(msb, 2_147_483_640) == null,
            "order estimates require complete packs and reject a subtotal that overflows");
        Check(WholesalePricing.EstimateOrder(msb with { SellingPricePerUnit = 700 }, 10) is { Profit: -507 },
            "the order estimate keeps a loss as a negative profit");
    }

    private static void CheckOrderCheckpoints()
    {
        const string otherSave = "{\"money\":186658,\"wareHouseData\":{\"items\":[]}}";
        const string paidSave = "{\"money\":135659,\"wareHouseData\":{\"items\":[]}}";
        var firstTime = AdvisorPurchaseTime.FromGameClock(169, 8 * 3600 + 30 * 60 + 45);
        var secondTime = AdvisorPurchaseTime.FromGameClock(169, 9 * 3600 + 5 * 60);
        Check(firstTime?.Format() == "Day 169 08:30" && secondTime?.Format() == "Day 169 09:05" &&
            AdvisorPurchaseTime.FromGameClock(169, -1) == null,
            "purchase times use the day counter and the in-game minute in 24-hour format");
        var order = new AdvisorOrder(Guid.NewGuid(), 20016, 40200, "TVGA Feforce", "Stellar Computers",
            30, 50999, 2000, false, firstTime);
        var book = AdvisorOrderBook.ReadFromSave(otherSave);
        Check(book.CanTrade && book.Orders.Count == 0 && book.AppendToSave(otherSave) == otherSave,
            "older checkpoints load with an empty queue and keep their original save data");
        book.Record(order);
        string paid = book.AppendToSave(paidSave);
        var reloaded = AdvisorOrderBook.ReadFromSave(paid);
        using var checkpoint = System.Text.Json.JsonDocument.Parse(paid);
        Check(reloaded.Orders.Single() == order && reloaded.PendingUnits == 30 &&
            checkpoint.RootElement.GetProperty("money").GetInt32() == 135659,
            "a charge and its pending order are carried by the same checkpoint");
        Check(AdvisorOrderBook.ReadFromSave(otherSave).Orders.Count == 0,
            "loading a different checkpoint does not inherit pending purchases");

        reloaded.MarkDelivered(0);
        var delivered = AdvisorOrderBook.ReadFromSave(reloaded.AppendToSave(paidSave));
        Check(delivered.PendingUnits == 0 && delivered.Orders.Single().Delivered && delivered.Contains(order.Id) &&
            delivered.Orders.Single().PurchasedAt == firstTime,
            "a delivered order keeps its confirmation identity and original purchase time");
        bool duplicateRejected = false;
        try { delivered.Record(order); }
        catch (InvalidOperationException) { duplicateRejected = true; }
        Check(duplicateRejected && delivered.Orders.Count == 1, "reusing a paid confirmation cannot create another order");

        string legacySave = "{\"money\":135659,\"" + AdvisorOrderBook.SaveKey +
            "\":[{\"Id\":\"5bf6dd40-e354-4cbc-a30d-4d4aa9287cfc\",\"ItemId\":20016,\"VendorId\":40200," +
            "\"Product\":\"TVGA Feforce\",\"Shop\":\"Stellar Computers\",\"Quantity\":30," +
            "\"Total\":50999,\"UnitCost\":2000,\"Delivered\":true}]}";
        var legacy = AdvisorOrderBook.ReadFromSave(legacySave);
        Check(legacy.CanTrade && legacy.Orders.Single() is { Delivered: true, PurchasedAt: null, HiddenFromHistory: false },
            "a 0.4.0 order loads with no purchase time");
        delivered.Record(order with { Id = Guid.NewGuid(), PurchasedAt = secondTime });
        var twoOrders = AdvisorOrderBook.ReadFromSave(delivered.AppendToSave(paidSave));
        Check(twoOrders.Orders[0].PurchasedAt == firstTime && twoOrders.Orders[1].PurchasedAt == secondTime,
            "orders of the same product retain distinct payment times after reloading");

        string unknown = "{\"money\":10,\"" + AdvisorOrderBook.SaveKey + "\":{\"future\":true}}";
        var locked = AdvisorOrderBook.ReadFromSave(unknown);
        Check(!locked.CanTrade && locked.AppendToSave("{\"money\":10}") == unknown,
            "an unknown order payload disables ordering and is preserved on save");
    }

    private static void CheckOrderHistoryFilters()
    {
        var older = new AdvisorOrder(Guid.NewGuid(), 20016, 40200, "TVGA Feforce", "Stellar Computers",
            10, 17000, 2000, true, new AdvisorPurchaseTime(168, 12 * 60));
        var delivered = older with { Id = Guid.NewGuid(), PurchasedAt = new AdvisorPurchaseTime(169, 8 * 60 + 30) };
        var waiting = delivered with { Id = Guid.NewGuid(), Delivered = false };
        var legacy = older with { Id = Guid.NewGuid(), PurchasedAt = null };
        var book = new AdvisorOrderBook();
        foreach (AdvisorOrder order in new[] { older, delivered, waiting, legacy })
            book.Record(order);

        var day = new AdvisorOrderHistoryFilter(true, 169, null);
        var dayDelivered = day with { Delivered = true };
        Check(book.Orders.Where(day.Matches).SequenceEqual(new[] { delivered, waiting }) &&
            book.Orders.Where(dayDelivered.Matches).SequenceEqual(new[] { delivered }),
            "order day and delivery status are combined");
        var noTime = new AdvisorOrderHistoryFilter(true, null, null);
        Check(book.Orders.Where(noTime.Matches).SequenceEqual(new[] { legacy }),
            "orders without a purchase time have their own day option");
        Check(book.ClearDelivered(day with { Delivered = false }) == 0,
            "Clear List cannot hide waiting orders");
        Check(book.ClearDelivered(day) == 1 && book.ClearDelivered(day) == 0 &&
            book.Orders.Where(day.Matches).SequenceEqual(new[] { waiting }),
            "Clear List hides only matching delivered orders and can be repeated");

        const string original = "{\"money\":135659,\"wareHouseData\":{\"items\":[]}}";
        var reloaded = AdvisorOrderBook.ReadFromSave(book.AppendToSave(original));
        AdvisorOrderHistoryFilter all = default;
        Check(reloaded.CanTrade && reloaded.Orders.Where(all.Matches).SequenceEqual(new[] { older, waiting, legacy }) &&
            reloaded.PendingUnits == 10 && reloaded.Contains(delivered.Id) &&
            reloaded.Orders.Single(row => row.Id == delivered.Id).PurchasedAt == delivered.PurchasedAt,
            "hidden orders stay hidden on reload and retain their purchase identity");
        reloaded.MarkDelivered(2);
        Check(reloaded.PendingUnits == 0 &&
            reloaded.Orders.Where(dayDelivered.Matches).Select(row => row.Id).SequenceEqual(new[] { waiting.Id }),
            "a waiting order remains visible when delivered after clearing the list");
    }

    private static void CheckReminderHistory()
    {
        var april26 = new DateTime(2021, 4, 26);
        var history = new AdvisorReminderHistory("malformed,2021-04-25");
        Check(history.WasShown(april26.AddDays(-1)) && !history.WasShown(april26),
            "daily reminder history keeps valid dates and skips malformed entries");
        Check(history.MarkShown(april26.AddHours(7)) && !history.MarkShown(april26.AddHours(23)),
            "daily reminder shows only once across hours and repeated toggles");

        var reloaded = new AdvisorReminderHistory(history.Serialize());
        Check(reloaded.WasShown(april26) && !reloaded.MarkShown(april26),
            "reloading the reminder history preserves the current day's notification");
        Check(reloaded.MarkShown(april26.AddDays(1)) &&
            reloaded.Serialize() == "2021-04-25,2021-04-26,2021-04-27",
            "the next in-game date permits one new reminder");
    }


    private static void CheckBayardDay(string name, int[] trade, decimal[] expectedMargins)
    {
        int[] units = { 10, 10, 50 };
        int[] msrp = { 264, 132, 23 };
        var inputs = trade.Select((price, i) => {
            var quote = WholesalePricing.Calculate(price, units[i], 2000, .15f, 100)
                ?? throw new InvalidOperationException("quote missing");
            return new RecommendationInput(i.ToString(), quote.Total, units[i], msrp[i],
                QuoteAvailability.Available, QuoteFreshness.Fresh);
        }).ToArray();
        var actual = DailyRecommendations.Calculate(inputs);
        Check(actual.Items.Select(x => x.GrossMarginYuanPerUnit).SequenceEqual(expectedMargins.Select(x => (decimal?)x)),
            name + " Bayard single-lot margins");
        Check(actual.RankedEligible.Select(x => x.Input.ItemId).SequenceEqual(new[] { "0", "1", "2" }),
            name + " Bayard descending profit");
    }

}
