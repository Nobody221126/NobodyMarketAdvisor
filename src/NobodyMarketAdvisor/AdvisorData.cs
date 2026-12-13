using System;
using System.Collections.Generic;
using System.Globalization;
using FrameWork;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace NobodyMarketAdvisor;

internal enum AdvisorMarket { Clothing = 1, Electronics = 2 }
internal sealed record AdvisorListing(int ItemId, string Name, AdvisorMarket Market, int VendorId,
    string VendorName, WholesaleOrderTerms OrderTerms, decimal LotCost,
    decimal MarginPerUnit, bool? IsBestSeller, int? SellingDaysLeft)
{
    public int UnitsPerLot => OrderTerms.UnitsPerLot;
    public decimal SuggestedUnitPrice => OrderTerms.SellingPricePerUnit;
}
internal sealed record AdvisorSnapshot(DateTime Date, IReadOnlyList<AdvisorListing> Rows);

internal static class AdvisorData
{
    internal static DateTime? ReadDate(GameManager? game)
    {
        var data = game?.GetSaveManager()?.basedata;
        if (data == null || data.year is < 1 or > 9999 || data.month is < 1 or > 12 ||
            data.day < 1 || data.day > DateTime.DaysInMonth(data.year, data.month))
            return null;
        return new DateTime(data.year, data.month, data.day);
    }

    internal static AdvisorSnapshot? Capture()
    {
        try
        {
            var game = GameManager.Instance;
            if (ReadDate(game) is not DateTime date) return null;

            var player = game?.GetPlayerManager();
            var playerData = player?.GetPlayerDataSystem;
            var purchase = player?.GetPurchaseSystem;
            var goods = purchase?.purchaseModel?.PurchaseGoodDic;
            var configs = game?.GetDataManager();
            if (playerData == null || purchase == null || goods == null || configs == null)
                return null;

            int volume = OptionValue.MoneyDiscount;
            float cap = OptionValue.MaxDiscount;
            var daysByItem = ReadSellingDays(game);
            var vendors = new Dictionary<int, (int? Friendship, string Name)>();
            var inputs = new List<RecommendationInput>();
            var metadata = new Dictionary<string, (int Id, string Name, AdvisorMarket Market, int VendorId,
                string VendorName, WholesaleOrderTerms OrderTerms, bool? IsBestSeller, int? SellingDaysLeft)>();
            foreach (var pair in goods)
            {
                try
                {
                    int id = pair.Key;
                    var item = pair.Value;
                    if (id <= 0 || item == null || item.configid != id) continue;
                    var config = item._itemGoodsConfig ?? item.itemGoodsConfig ?? configs.GetItemConfig(id);
                    if (config == null || config.itemID != id || config.npcID <= 0 || config.itemBoxful <= 0 ||
                        (config.itemType != 1 && config.itemType != 2)) continue;

                    int vendorId = config.npcID;
                    if (!vendors.TryGetValue(vendorId, out var vendor))
                    {
                        int? friendship = null;
                        try { friendship = playerData.GetNPCPersionShip(vendorId); } catch (Exception) { }
                        vendor = (friendship, ReadVendorName(configs, vendorId));
                        vendors.Add(vendorId, vendor);
                    }
                    if (vendor.Friendship is not int storeFriendship) continue;
                    if (ReadOrderTerms(purchase, config, storeFriendship, volume, cap) is not WholesaleOrderTerms terms ||
                        WholesalePricing.EstimateOrder(terms, terms.UnitsPerLot) is not WholesaleOrderEstimate quote)
                        continue;

                    string key = id.ToString(CultureInfo.InvariantCulture);
                    string name = Localize(config.itemName) ?? $"Item {key}";
                    bool? bestSeller = ReadBestSeller(purchase, id);
                    int? remaining = bestSeller == true && daysByItem.TryGetValue(id, out int days) ? days : null;
                    inputs.Add(new RecommendationInput(key, quote.Total, config.itemBoxful, terms.SellingPricePerUnit,
                        QuoteAvailability.Available, QuoteFreshness.Fresh));
                    metadata.Add(key, (id, name, (AdvisorMarket)config.itemType, vendorId, vendor.Name,
                        terms, bestSeller, remaining));
                }
                catch (Exception) { /* One malformed native record must not discard other listings. */ }
            }

            var ranked = DailyRecommendations.Calculate(inputs).RankedEligible;
            var rows = new List<AdvisorListing>(ranked.Count);
            foreach (var result in ranked)
            {
                if (result.GrossMarginYuanPerUnit is not decimal margin) continue;
                var source = result.Input;
                var info = metadata[source.ItemId];
                rows.Add(new AdvisorListing(info.Id, info.Name, info.Market, info.VendorId, info.VendorName,
                    info.OrderTerms, source.VendorTotalYuan!.Value, margin, info.IsBestSeller, info.SellingDaysLeft));
            }
            return new AdvisorSnapshot(date, rows);
        }
        catch (Exception ex)
        {
            AdvisorPlugin.Logger.LogWarning($"Advisor data unavailable: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    internal static WholesaleOrderTerms? ReadLiveOrderTerms(PlayerManager player, AdvisorListing listing)
    {
        var purchase = player.GetPurchaseSystem;
        var playerData = player.GetPlayerDataSystem;
        var goods = purchase?.purchaseModel?.PurchaseGoodDic;
        if (purchase == null || playerData == null || goods == null ||
            !goods.TryGetValue(listing.ItemId, out PurchaseGoodItem item) || item == null ||
            item.configid != listing.ItemId) return null;

        var config = item._itemGoodsConfig ?? item.itemGoodsConfig;
        if (config == null || config.itemID != listing.ItemId || config.npcID != listing.VendorId ||
            config.itemType != (int)listing.Market || config.itemBoxful != listing.UnitsPerLot) return null;

        return ReadOrderTerms(purchase, config, playerData.GetNPCPersionShip(config.npcID),
            OptionValue.MoneyDiscount, OptionValue.MaxDiscount);
    }

    private static WholesaleOrderTerms? ReadOrderTerms(PurchaseSystem purchase, ItemGoodsConfig config,
        int friendship, int volume, float cap)
    {
        float retail = (1f + config.gpm * 0.01f) * config.basePrice;
        if (!float.IsFinite(retail) || retail < 0f || retail >= 2147483648f) return null;
        return new WholesaleOrderTerms(purchase.GetTradePrice(config.itemID), config.itemBoxful,
            volume, cap, friendship, Mathf.FloorToInt(retail));
    }

    private static string? Localize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var args = new Il2CppReferenceArray<Il2CppSystem.Object>(1);
            args[0] = (Il2CppSystem.String)raw;
            string translated = LanguageTools.Inst.GetLanguage(args);
            if (!string.IsNullOrWhiteSpace(translated)) return translated.Trim();
        }
        catch (Exception) { }
        return raw.Trim();
    }

    private static string ReadVendorName(FrameWork.DataManager configs, int vendorId)
    {
        try
        {
            var npc = configs.GetNpcInfo(vendorId);
            if (npc != null && npc.npcid == vendorId)
            {
                string? name = Localize(npc.tanBanName);
                if (string.IsNullOrWhiteSpace(name) || int.TryParse(name, out _))
                    name = Localize(npc.npcName);
                if (!string.IsNullOrWhiteSpace(name) && !int.TryParse(name, out _)) return name;
            }
        }
        catch (Exception) { }
        return $"Vendor {vendorId.ToString(CultureInfo.InvariantCulture)}";
    }

    private static Dictionary<int, int> ReadSellingDays(GameManager? game)
    {
        var days = new Dictionary<int, int>();
        try
        {
            var events = game?.GetPlayerManager()?.GetOnLineShopSystem?._model?.OnLineEventDic;
            if (events == null) return days;
            foreach (var pair in events)
            {
                try
                {
                    var entry = pair.Value;
                    if (entry == null || entry.remanTime <= 0) continue;
                    var config = entry._config;
                    if (config == null || config.eventID != entry.eventId || config.upreferenceItemList == null)
                        continue;
                    int remaining = entry.remanTime;
                    var items = config.upreferenceItemList;
                    for (int i = 0; i < items.Count; i++)
                    {
                        int id = items[i];
                        if (id > 0 && (!days.TryGetValue(id, out int previous) || remaining > previous))
                            days[id] = remaining;
                    }
                }
                catch (Exception) { }
            }
        }
        catch (Exception) { }
        return days;
    }

    private static bool? ReadBestSeller(PurchaseSystem purchase, int itemId)
    {
        try { return purchase.isBestSell(itemId); }
        catch (Exception) { return null; }
    }
}
