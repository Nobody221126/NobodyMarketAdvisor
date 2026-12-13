using System;
using System.Collections.Generic;
using System.Text.Json;

namespace NobodyMarketAdvisor;

internal sealed record AdvisorOrder(Guid Id, int ItemId, int VendorId, string Product, string Shop,
    int Quantity, int Total, int UnitCost, bool Delivered, AdvisorPurchaseTime? PurchasedAt = null,
    bool HiddenFromHistory = false)
{
    internal int? PurchaseDay => PurchasedAt is { IsValid: true } time ? time.Day : null;
}

internal readonly record struct AdvisorPurchaseTime(int Day, int MinuteOfDay)
{
    internal static AdvisorPurchaseTime? FromGameClock(int day, int seconds) =>
        day >= 0 && seconds is >= 0 and < 86400 ? new AdvisorPurchaseTime(day, seconds / 60) : null;

    internal bool IsValid => Day >= 0 && MinuteOfDay is >= 0 and < 1440;

    internal string? Format() => IsValid
        ? FormattableString.Invariant($"Day {Day} {MinuteOfDay / 60:00}:{MinuteOfDay % 60:00}")
        : null;
}

internal readonly record struct AdvisorOrderHistoryFilter(bool FilterByDay, int? Day, bool? Delivered)
{
    internal bool Matches(AdvisorOrder order) => !order.HiddenFromHistory &&
        (!FilterByDay || order.PurchaseDay == Day) &&
        (Delivered == null || order.Delivered == Delivered);
}

internal sealed class AdvisorOrderBook
{
    internal const string SaveKey = "__nobodyMarketAdvisorOrdersV1";
    private readonly List<AdvisorOrder> _orders;
    private readonly string? _unreadablePayload;

    internal AdvisorOrderBook() : this(new List<AdvisorOrder>(), null) { }

    private AdvisorOrderBook(List<AdvisorOrder> orders, string? unreadablePayload)
    {
        _orders = orders;
        _unreadablePayload = unreadablePayload;
    }

    internal bool CanTrade => _unreadablePayload == null;
    internal IReadOnlyList<AdvisorOrder> Orders => _orders;

    internal long PendingUnits
    {
        get
        {
            long total = 0;
            foreach (AdvisorOrder order in _orders)
                if (!order.Delivered) total += order.Quantity;
            return total;
        }
    }

    internal bool Contains(Guid id) => _orders.Exists(order => order.Id == id);

    internal void Record(AdvisorOrder order)
    {
        if (!CanTrade || !Valid(order) || Contains(order.Id))
            throw new InvalidOperationException("The order could not be recorded.");
        _orders.Add(order);
    }

    internal void RollBackUnpaid(Guid id)
    {
        _orders.RemoveAll(order => order.Id == id && !order.Delivered);
    }

    internal void MarkDelivered(int index)
    {
        _orders[index] = _orders[index] with { Delivered = true };
    }

    internal int ClearDelivered(AdvisorOrderHistoryFilter filter)
    {
        if (!CanTrade) return 0;
        int cleared = 0;
        for (int i = 0; i < _orders.Count; i++)
        {
            AdvisorOrder order = _orders[i];
            if (!order.Delivered || !filter.Matches(order)) continue;
            _orders[i] = order with { HiddenFromHistory = true };
            cleared++;
        }
        return cleared;
    }

    internal string AppendToSave(string json)
    {
        if (_orders.Count == 0 && _unreadablePayload == null) return json;
        ReadOnlySpan<char> body = json.AsSpan().Trim();
        if (body.Length < 2 || body[0] != '{' || body[^1] != '}')
            throw new InvalidOperationException("Expected a player save JSON object.");

        string payload = _unreadablePayload ?? JsonSerializer.Serialize(_orders);
        string separator = body[1..^1].Trim().IsEmpty ? "" : ",";
        return json.Insert(json.LastIndexOf('}'), separator + "\"" + SaveKey + "\":" + payload);
    }

    internal static AdvisorOrderBook ReadFromSave(string json)
    {
        if (!json.Contains(SaveKey, StringComparison.Ordinal)) return new AdvisorOrderBook();

        using JsonDocument document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty(SaveKey, out JsonElement payload))
            return new AdvisorOrderBook();

        try
        {
            List<AdvisorOrder>? orders = payload.Deserialize<List<AdvisorOrder>>();
            HashSet<Guid> ids = new();
            if (orders != null && orders.TrueForAll(order => Valid(order) && ids.Add(order.Id)))
                return new AdvisorOrderBook(orders, null);
        }
        catch (JsonException) { }

        // Preserve an unreadable extension if the player saves again.
        return new AdvisorOrderBook(new List<AdvisorOrder>(), payload.GetRawText());
    }

    private static bool Valid(AdvisorOrder? order) => order != null &&
        order.Id != Guid.Empty && order.ItemId > 0 && order.VendorId > 0 &&
        order.Quantity > 0 && order.Total >= 0 && order.UnitCost >= 0 &&
        !string.IsNullOrWhiteSpace(order.Product) && !string.IsNullOrWhiteSpace(order.Shop);
}
