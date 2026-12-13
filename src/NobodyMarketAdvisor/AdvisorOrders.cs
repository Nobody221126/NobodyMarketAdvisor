using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using BepInEx;
using FrameWork;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Newtonsoft.Json;

namespace NobodyMarketAdvisor;

internal sealed record AdvisorCheckout(Guid Id, Guid Session, AdvisorListing Listing,
    int Quantity, WholesaleOrderEstimate Quote, int TradePrice, float CashAfter);

internal readonly record struct AdvisorCheckoutResult(AdvisorCheckout? Checkout, string? Issue, bool Placed = false);

internal static class AdvisorOrders
{
    private const string VerifiedGameAssembly = "881F05823FF3D60499378AA33A8C2C375FC0EB31084A92EA9DD362625DFBE4D6";
    internal const int MaxQuantity = 999;
    private static readonly AdvisorOrder[] NoOrders = Array.Empty<AdvisorOrder>();
    private static AdvisorOrderBook? _book;
    private static IntPtr _owner;
    private static Guid _session;
    private static bool _installed;

    [ThreadStatic] private static ReadScope? _reading;
    [ThreadStatic] private static AdvisorOrderBook? _writing;

    internal static void Install()
    {
        Harmony? hooks = null;
        try
        {
            using var assembly = File.OpenRead(Path.Combine(Paths.GameRootPath, "GameAssembly.dll"));
            using var sha = SHA256.Create();
            if (Convert.ToHexString(sha.ComputeHash(assembly)) != VerifiedGameAssembly)
            {
                AdvisorPlugin.Logger.LogInfo("Market checkout is unavailable on this game build.");
                return;
            }

            hooks = new Harmony("com.nobodymarketadvisor.orders");
            Patch(hooks, typeof(SaveManager), nameof(SaveManager.ReadPlayerData), Type.EmptyTypes,
                nameof(BeginRead), nameof(EndRead), nameof(FinishRead));
            Patch(hooks, typeof(JsonConvert), nameof(JsonConvert.DeserializeObject),
                new[] { typeof(string), typeof(Il2CppSystem.Type) }, nameof(ReadOrders));
            Patch(hooks, typeof(SaveManager), nameof(SaveManager.SaveBaseData), Type.EmptyTypes,
                nameof(BeginWrite), finalizer: nameof(FinishWrite));
            Patch(hooks, typeof(SaveManager), nameof(SaveManager.CreateSavePathData),
                new[] { typeof(string), typeof(string) }, nameof(WriteOrders));
            Patch(hooks, typeof(WarehousePanel), nameof(WarehousePanel.ShowPanel),
                new[] { typeof(Il2CppReferenceArray<Il2CppSystem.Object>) }, postfix: nameof(WarehouseEntered));
            _installed = true;
            AdvisorPlugin.Logger.LogInfo("Market order and save hooks loaded.");
        }
        catch (Exception ex)
        {
            hooks?.UnpatchSelf();
            AdvisorPlugin.Logger.LogWarning($"Market checkout unavailable: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Patch(Harmony hooks, Type type, string name, Type[] parameters,
        string? prefix = null, string? postfix = null, string? finalizer = null)
    {
        var method = AccessTools.Method(type, name, parameters)
            ?? throw new MissingMethodException(type.FullName, name);
        hooks.Patch(method, Hook(prefix), Hook(postfix), finalizer: Hook(finalizer));
    }

    private static HarmonyMethod? Hook(string? name) => name == null ? null :
        new HarmonyMethod(AccessTools.Method(typeof(AdvisorOrders), name));

    private static AdvisorOrderBook? ActiveBook(SaveManager? save) =>
        _installed && save != null && save.Pointer == _owner ? _book : null;

    internal static IReadOnlyList<AdvisorOrder> History =>
        ActiveBook(GameManager.Instance?.GetSaveManager())?.Orders ?? NoOrders;

    internal static void ClearDeliveredHistory(AdvisorOrderHistoryFilter filter) =>
        ActiveBook(GameManager.Instance?.GetSaveManager())?.ClearDelivered(filter);

    internal static string? OrderIssue(int quantity, int total)
    {
        var game = GameManager.Instance;
        var player = game?.GetPlayerManager();
        var book = ActiveBook(game?.GetSaveManager());
        if (book == null || !book.CanTrade || player == null)
            return "Ordering is unavailable for this save.";
        return CheckOrder(player, book, quantity, total);
    }

    private static string? CheckOrder(PlayerManager player, AdvisorOrderBook book, int quantity, int total)
    {
        var model = player.GetWarehouseSystem?.warehouseModel;
        if (model == null || !model.isHave) return "Rent a warehouse to place an order.";
        if (model.isLock) return "Renew your warehouse lease to place an order.";
        if (quantity is <= 0 or > MaxQuantity || total < 0) return "Choose a valid quantity.";
        if ((long)model.ItemCount + book.PendingUnits + quantity > model.wareTotalCount)
            return "Your warehouse does not have enough space for this order.";
        var conf = player.PlayerConf;
        if (conf == null || !float.IsFinite(conf.money)) return "Cash is unavailable.";
        if ((double)conf.money < total) return "Not enough cash. Lower the quantity to continue.";
        return null;
    }

    internal static AdvisorCheckoutResult Review(AdvisorListing listing, int quantity) =>
        Prepare(listing, quantity, Guid.NewGuid());

    private static AdvisorCheckoutResult Prepare(AdvisorListing listing, int quantity, Guid id)
    {
        try
        {
            var game = GameManager.Instance;
            var player = game?.GetPlayerManager();
            var book = ActiveBook(game?.GetSaveManager());
            if (book == null || !book.CanTrade || player == null)
                return new(null, "Ordering is unavailable for this save.");
            if (AdvisorData.ReadLiveOrderTerms(player, listing) is not WholesaleOrderTerms terms ||
                WholesalePricing.EstimateOrder(terms, quantity) is not WholesaleOrderEstimate estimate)
                return new(null, "This offer changed. Select the product again.");

            string? issue = CheckOrder(player, book, quantity, estimate.Total);
            if (issue != null) return new(null, issue);
            float after = (float)((double)player.PlayerConf.money - estimate.Total);
            return new(new AdvisorCheckout(id, _session, listing, quantity, estimate, terms.PricePerUnit, after), null);
        }
        catch (Exception ex)
        {
            AdvisorPlugin.Logger.LogWarning($"Market order preview failed: {ex.GetType().Name}: {ex.Message}");
            return new(null, "The offer is unavailable. Try again.");
        }
    }

    internal static AdvisorCheckoutResult Confirm(AdvisorCheckout reviewed)
    {
        var game = GameManager.Instance;
        var book = ActiveBook(game?.GetSaveManager());
        if (book == null || !book.CanTrade || reviewed.Session != _session || book.Contains(reviewed.Id))
            return new(null, "This order review has expired.");

        var result = Prepare(reviewed.Listing, reviewed.Quantity, reviewed.Id);
        if (result.Checkout is not { } current) return result;
        if (current.Quote.Total != reviewed.Quote.Total)
            return new(current, "The price changed. Review the new total and confirm again.");

        var player = game?.GetPlayerManager()?.PlayerConf;
        if (player == null) return new(null, "Cash is unavailable.");
        var purchasedAt = AdvisorPurchaseTime.FromGameClock(player.Days, player.Seconds);
        var order = new AdvisorOrder(current.Id, current.Listing.ItemId, current.Listing.VendorId,
            current.Listing.Name, current.Listing.VendorName, current.Quantity, current.Quote.Total,
            current.TradePrice, false, purchasedAt);
        float startingCash = player.money;
        if (order.Total > 0 && current.CashAfter >= startingCash)
            return new(null, "This amount cannot be charged to the current balance.");

        book.Record(order);
        try
        {
            player.money = current.CashAfter;
        }
        catch (Exception ex)
        {
            AdvisorPlugin.Logger.LogWarning($"Market debit failed: {ex.GetType().Name}: {ex.Message}");
        }

        if (player.money != current.CashAfter)
        {
            player.money = startingCash;
            book.RollBackUnpaid(order.Id);
            return new(null, "Payment could not be completed.");
        }

        AdvisorPlugin.Logger.LogInfo($"Market order paid: item={order.ItemId}, quantity={order.Quantity}, total={order.Total}");
        return new(null, null, true);
    }

    private static void WarehouseEntered(WarehousePanel __instance)
    {
        try
        {
            var game = GameManager.Instance;
            var book = ActiveBook(game?.GetSaveManager());
            var warehouse = game?.GetPlayerManager()?.GetWarehouseSystem;
            var model = warehouse?.warehouseModel;
            if (book == null || !book.CanTrade || warehouse == null || model == null ||
                !model.isHave || model.isLock || !__instance.isShowing ||
                __instance._warehouseSystem?.Pointer != warehouse.Pointer) return;

            int delivered = 0;
            for (int index = 0; index < book.Orders.Count; index++)
            {
                AdvisorOrder order = book.Orders[index];
                if (order.Delivered || (long)model.ItemCount + order.Quantity > model.wareTotalCount) continue;
                var config = game?.GetDataManager()?.GetItemConfig(order.ItemId);
                if (config == null || config.itemID != order.ItemId || config.npcID != order.VendorId) continue;

                int before = warehouse.GetItemCount(order.ItemId);
                warehouse.AddItem(new WareItemInfo { itemmID = order.ItemId, num = order.Quantity, Durability = 100 },
                    order.UnitCost);
                if (warehouse.GetItemCount(order.ItemId) != (long)before + order.Quantity)
                    throw new InvalidOperationException("The warehouse did not accept the full order.");

                book.MarkDelivered(index);
                delivered += order.Quantity;
                AdvisorPlugin.Logger.LogInfo($"Market order delivered: item={order.ItemId}, quantity={order.Quantity}");
            }
            if (delivered > 0) __instance.RefreshPanel();
        }
        catch (Exception ex)
        {
            AdvisorPlugin.Logger.LogWarning($"Market warehouse delivery failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void BeginRead(out ReadScope? __state)
    {
        __state = _reading;
        _reading = new ReadScope();
    }

    private static void ReadOrders(string __0, Il2CppSystem.Type __1)
    {
        if (_reading == null || __1?.FullName != typeof(PlayerBaseData).FullName) return;
        try { _reading.Book = AdvisorOrderBook.ReadFromSave(__0); }
        catch (Exception ex)
        {
            _reading.Failed = true;
            AdvisorPlugin.Logger.LogWarning($"Market order data could not be read: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void EndRead(SaveManager __instance)
    {
        _owner = __instance.Pointer;
        _session = Guid.NewGuid();
        _book = _reading?.Failed == true ? null : _reading?.Book ?? new AdvisorOrderBook();
        AdvisorPlugin.Logger.LogInfo($"Market order checkpoint loaded: orders={_book?.Orders.Count ?? 0}");
    }

    private static Exception? FinishRead(Exception? __exception, ReadScope? __state)
    {
        _reading = __state;
        if (__exception != null) _book = null;
        return __exception;
    }

    private static void BeginWrite(SaveManager __instance, out AdvisorOrderBook? __state)
    {
        __state = _writing;
        _writing = ActiveBook(__instance);
    }

    private static void WriteOrders(ref string __0)
    {
        if (_writing != null) __0 = _writing.AppendToSave(__0);
    }

    private static Exception? FinishWrite(Exception? __exception, AdvisorOrderBook? __state)
    {
        _writing = __state;
        return __exception;
    }

    private sealed class ReadScope
    {
        internal AdvisorOrderBook? Book;
        internal bool Failed;
    }
}
