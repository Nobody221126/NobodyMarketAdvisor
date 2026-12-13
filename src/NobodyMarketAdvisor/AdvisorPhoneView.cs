using System;
using System.Collections.Generic;
using System.Globalization;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Events;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace NobodyMarketAdvisor;

public sealed partial class AdvisorPhone
{
    // Positions from the approved phone mockup, scaled to the phone's 724-unit canvas.
    private const float DesignWidth = 544f;
    private const float DesignHeight = 952f;
    private const float FontScale = 724f / DesignWidth;
    private const float ProductRowHeight = 57f * FontScale;
    private const float StatusBand = 34f / DesignHeight;
    internal static readonly Color Screen = new Color32(20, 20, 17, 255);
    internal static readonly Color Paper = new Color32(255, 244, 200, 255);
    internal static readonly Color Quiet = new Color32(189, 184, 166, 255);
    internal static readonly Color Edge = new Color32(73, 69, 58, 255);
    internal static readonly Color TitleFill = new Color32(116, 85, 35, 255);
    private static readonly Color Paid = new Color32(142, 209, 95, 255);
    private static readonly Color Loss = new Color32(224, 171, 161, 255);
    private static readonly Color Highlight = new Color32(66, 51, 23, 255);

    private readonly Dictionary<int, Image> _listingHighlights = new();
    private readonly List<Image> _panelSeparators = new();
    private AdvisorListing? _selectedOrderItem;
    private int _quantity;
    private OrderView? _orderView;
    private Image? _titleArt;
    private Image? _backgroundArt;
    private AsyncOperationHandle<GameObject>? _wholesaleStyleHandle;
    private WholesaleStyle? _wholesaleStyle;
    private bool _styleRequested;
    private bool _styleApplied;

    [HideFromIl2Cpp]
    private void RenderListings(bool resetScroll)
    {
        if (_listContent == null || _date == null || _filterLabel == null) return;
        _date.text = _snapshot?.Date.ToString("MMM d", CultureInfo.InvariantCulture) ?? "";
        _filterLabel.text = _filterName;
        ClearChildren(_listContent);
        _listingHighlights.Clear();
        int count = 0;
        AdvisorListing? first = null;
        AdvisorListing? retained = null;
        if (_snapshot != null)
        {
            foreach (AdvisorListing row in _snapshot.Rows)
            {
                if (_marketFilter != null && row.Market != _marketFilter) continue;
                if (_vendorFilter != null && row.VendorId != _vendorFilter) continue;
                first ??= row;
                if (_selectedOrderItem?.ItemId == row.ItemId) retained = row;
                AddProductRow(_listContent, count++, row);
            }
        }

        if (count == 0)
        {
            string message = _snapshot == null ? "Market data unavailable. Please try again." :
                _snapshot.Rows.Count == 0 ? "No quotes available today." : "No quotes for this filter.";
            AddListItem(_listContent, "Empty", 0, ProductRowHeight, message, null);
        }
        _listContent.sizeDelta = new Vector2(0, Math.Max(1, count) * ProductRowHeight);
        SelectOrderItem(retained ?? first);
        if (resetScroll && _listScroll != null) _listScroll.verticalNormalizedPosition = 1f;
    }

    [HideFromIl2Cpp]
    private void AddProductRow(Transform list, int index, AdvisorListing row)
    {
        GameObject item = CreateListRow(list, "Product" + row.ItemId, index, ProductRowHeight);
        Image face = ImageBox(item.transform, "Background", 0, 0, 1, 1,
            index % 2 == 0 ? new Color32(22, 23, 19, 255) : new Color32(26, 27, 23, 255));
        Image highlight = ImageBox(item.transform, "Selected", 0, 0, 1, 1, Highlight);
        if (_wholesaleStyle != null) CopyImage(_wholesaleStyle.Selection, highlight);
        highlight.gameObject.SetActive(false);
        _listingHighlights.Add(row.ItemId, highlight);

        TextBox(item.transform, "ProductName", .021f, .50f, .93f, .92f,
            "Product: " + row.Name, _font, 21, TextAnchor.MiddleLeft, Paper);
        TextBox(item.transform, "ShopName", .021f, .09f, .93f, .50f,
            "Shop: " + row.VendorName, _font, 18, TextAnchor.MiddleLeft, Quiet);
        TextBox(item.transform, "Open", .945f, .12f, .997f, .88f, "›", _font, 26,
            TextAnchor.MiddleCenter, Quiet);
        ImageBox(item.transform, "Line", 0, 0, 1, .024f, Edge);
        AddButton(face, (UnityAction)(() => SelectOrderItem(row)));
    }

    [HideFromIl2Cpp]
    private void SelectOrderItem(AdvisorListing? row)
    {
        if (row == null)
            _quantity = 0;
        else if (_selectedOrderItem?.ItemId != row.ItemId ||
            WholesalePricing.EstimateOrder(row.OrderTerms, _quantity) == null)
            _quantity = row.UnitsPerLot;

        _selectedOrderItem = row;
        foreach (var (key, highlight) in _listingHighlights)
            highlight.gameObject.SetActive(key == row?.ItemId);
        RenderOrderQuote();
    }

    private void DecreaseQuantity() => ChangeQuantity(-1);
    private void IncreaseQuantity() => ChangeQuantity(1);

    private void ChangeQuantity(int direction)
    {
        if (_selectedOrderItem is not AdvisorListing row) return;
        long proposed = _quantity + (long)direction * row.UnitsPerLot;
        if (proposed < row.UnitsPerLot || proposed > AdvisorOrders.MaxQuantity ||
            WholesalePricing.EstimateOrder(row.OrderTerms, (int)proposed) == null)
            return;

        _quantity = (int)proposed;
        RenderOrderQuote();
    }

    private void RenderOrderQuote()
    {
        if (_orderView is not OrderView view) return;
        if (_selectedOrderItem is not AdvisorListing row ||
            WholesalePricing.EstimateOrder(row.OrderTerms, _quantity) is not WholesaleOrderEstimate quote)
        {
            view.Product.text = "—";
            view.Shop.text = "—";
            view.Trend.text = "";
            view.Trend.gameObject.SetActive(false);
            view.Pack.text = "";
            view.Quantity.text = "—";
            view.Total.text = "—";
            view.Profit.text = "—";
            view.Profit.color = Paper;
            view.Discount.text = "";
            view.Sale.text = "";
            SetQuantityButton(view.Less.Button, false);
            SetQuantityButton(view.More.Button, false);
            SetReviewState(false, null);
            return;
        }

        string quantity = _quantity.ToString("N0", CultureInfo.InvariantCulture);
        view.Product.text = row.Name;
        view.Shop.text = row.VendorName;
        view.Trend.text = row.IsBestSeller != true ? "" :
            row.SellingDaysLeft is int days ? $"Selling fast · {days} {(days == 1 ? "day" : "days")} left" : "Selling fast";
        view.Trend.gameObject.SetActive(row.IsBestSeller == true);
        view.Pack.text = "Sold in groups of " + row.UnitsPerLot.ToString("N0", CultureInfo.InvariantCulture);
        view.Quantity.text = quantity + " items";
        view.Total.text = Money(quote.Total);
        view.Profit.text = (quote.Profit > 0 ? "+" : "") + Money(quote.Profit);
        view.Profit.color = quote.Profit < 0 ? Loss : Paper;
        view.Discount.text = $"After {quote.DiscountPercent.ToString("0.##", CultureInfo.InvariantCulture)}% discount";
        view.Sale.text = $"If all {quantity} sell at {Money(row.OrderTerms.SellingPricePerUnit)} each";
        SetQuantityButton(view.Less.Button, _quantity > row.UnitsPerLot);
        long next = _quantity + (long)row.UnitsPerLot;
        SetQuantityButton(view.More.Button, next <= AdvisorOrders.MaxQuantity &&
            WholesalePricing.EstimateOrder(row.OrderTerms, (int)next) != null);
        string? issue = AdvisorOrders.OrderIssue(_quantity, quote.Total);
        SetReviewState(issue == null, issue);
    }

    private static string Money(long amount) =>
        (amount < 0 ? "−¥" : "¥") + Math.Abs(amount).ToString("N0", CultureInfo.InvariantCulture);

    private static void SetQuantityButton(Button button, bool enabled)
    {
        button.interactable = enabled;
        if (button.image == null) return;
        Color color = button.image.color;
        color.a = enabled ? 1f : .5f;
        button.image.color = color;
    }

    private void CreatePanel()
    {
        GameObject panel = NewRect("NobodyMarketAdvisor.Panel", _desktop!);
        try
        {
            Stretch(RectOf(panel)!, 0, 0, 1, 1);
            Image background = ImageBox(panel.transform, "Background", 0, 0, 1, 1 - StatusBand, Screen);
            background.raycastTarget = true;
            _backgroundArt = ImageBox(panel.transform, "BackgroundArt", 0, 0, 1, 1 - StatusBand, Color.clear);
            _font = _wholesaleStyle?.Font ?? (_phone?.taohuoBtn == null ? null : FindFont(_phone.taohuoBtn));

            GameObject layout = NewRect("MarketLayout", panel.transform);
            Stretch(RectOf(layout)!, 0, 0, 1, 1 - StatusBand);
            _marketLayout = layout;
            Transform body = layout.transform;
            Image back = ScreenFrame(body, "Back", 23, 16, 44, 44, Screen);
            TextBox(back.transform, "Caption", 0, 0, 1, 1, "‹", _font, 37, TextAnchor.MiddleCenter, Gold);
            AddButton(back, (UnityAction)CloseMarket);
            _titleArt = ScreenImage(body, "TitleArt", 82, 16, 122, 44, TitleFill);
            ScreenText(body, "Title", 94, 16, 101, 44, "Market", 29, Paper);
            _date = ScreenText(body, "Date", 327, 16, 76, 44, "", 16, Quiet, TextAnchor.MiddleRight);
            _ordersButton = CheckoutButton(body, "OrdersButton", 415, 16, 106, 44, "Orders", (UnityAction)OpenOrders, false);
            Separator(body, "HeaderDivider", 1, 74, 542);

            ScreenText(body, "FilterCaption", 23, 88, 44, 44, "Filter", 16, Gold);
            Image filter = ScreenFrame(body, "FilterButton", 73, 88, 448, 44, new Color32(25, 26, 23, 255));
            _filterLabel = ScreenText(body, "FilterValue", 85, 88, 400, 44, "", 16, Paper);
            Text filterArrow = ScreenText(body, "FilterArrow", 488, 97, 26, 26, "›", 20, Gold, TextAnchor.MiddleCenter);
            filterArrow.rectTransform.localEulerAngles = new Vector3(0, 0, -90);
            AddButton(filter, (UnityAction)ToggleFilters);

            _orderView = CreateOrderView(body);
            _reviewButton = CheckoutButton(body, "ReviewButton", 23, 473, 498, 53, "Review order", (UnityAction)ReviewOrder, true);
            _reviewIssue = ScreenText(body, "OrderIssue", 23, 530, 498, 21, "", 14, Loss);
            ScreenText(body, "Products", 23, 554, 498, 22, "Products", 15, Gold);
            Separator(body, "CatalogDivider", 23, 577, 498);
            _listScroll = CreateScroll(body, "Listings", 23f / DesignWidth, 1f - 882f / DesignHeight,
                521f / DesignWidth, 1f - 583f / DesignHeight, out RectTransform listContent);
            _listContent = listContent;

            _filterMenu = NewRect("FilterMenu", body);
            ScreenPlace(_filterMenu.transform, 73, 132, 448, 445);
            _filterScroll = CreateScroll(_filterMenu.transform, "FilterChoices", 0, 0, 1, 1, out RectTransform filterContent);
            _filterContent = filterContent;
            _filterMenu.SetActive(false);

            ScreenImage(body, "Footer", 1, 882, 542, 69, new Color32(27, 26, 22, 255));
            Separator(body, "FooterDivider", 1, 882, 542);
            _pinLabel = CreateFooterOption(body, "HUD", 23, (UnityAction)ToggleHud);
            _reminderLabel = CreateFooterOption(body, "Reminder", 277, (UnityAction)ToggleReminder);
            CreateOrderPages(panel.transform);
            _panel = panel;
            _styleApplied = false;
            panel.SetActive(false);
        }
        catch
        {
            Object.Destroy(panel);
            ClearPanelFields();
            throw;
        }
    }

    [HideFromIl2Cpp]
    private OrderView CreateOrderView(Transform body)
    {
        ScreenText(body, "ProductLabel", 23, 161, 66, 33, "Product:", 15, Quiet);
        Text product = ScreenText(body, "Product", 91, 161, 430, 33, "", 24, Paper);
        ScreenText(body, "ShopLabel", 23, 197, 66, 23, "Shop:", 15, Quiet);
        Text shop = ScreenText(body, "Shop", 91, 197, 239, 23, "", 17, Paper);
        Text trend = ScreenText(body, "Trend", 333, 197, 188, 23, "", 14, Gold, TextAnchor.MiddleRight);
        Separator(body, "QuantityDivider", 23, 234, 498);
        ScreenText(body, "QuantityLabel", 23, 247, 292, 23, "Quantity", 17, Gold);
        Text pack = ScreenText(body, "PackSize", 23, 273, 292, 20, "", 14, Quiet);
        ArrowView less = CreateArrow(body, "Decrease", 309, "‹", (UnityAction)DecreaseQuantity);
        ArrowView more = CreateArrow(body, "Increase", 472, "›", (UnityAction)IncreaseQuantity);
        Image quantityBackground = ScreenImage(body, "QuantityBackground", 362, 245, 107, 52, new Color32(16, 16, 12, 255));
        Text quantity = ScreenText(body, "Quantity", 362, 245, 107, 52, "", 17, Color.white, TextAnchor.MiddleCenter);
        Separator(body, "QuoteDivider", 23, 310, 498);
        Image costFrame = ScreenFrame(body, "TotalFrame", 23, 326, 253, 129, new Color32(34, 32, 23, 255));
        Image profitFrame = ScreenFrame(body, "ProfitFrame", 287, 326, 234, 129, new Color32(34, 32, 23, 255));
        ScreenText(body, "TotalLabel", 34, 336, 231, 24, "Total to pay", 16, Gold);
        ScreenText(body, "ProfitLabel", 298, 336, 212, 24, "Estimated profit", 16, Gold);
        Text total = ScreenText(body, "Total", 34, 359, 231, 53, "", 37, Paid);
        total.fontStyle = FontStyle.Bold;
        Text profit = ScreenText(body, "Profit", 298, 359, 212, 53, "", 27, Paper);
        Text discount = ScreenText(body, "Discount", 34, 416, 231, 25, "", 14, Quiet);
        Text sale = ScreenText(body, "SaleAssumption", 298, 413, 212, 34, "", 14, Quiet);
        return new OrderView(product, shop, trend, pack, quantity, total, profit, discount, sale,
            less, more, quantityBackground, costFrame, profitFrame);
    }

    [HideFromIl2Cpp]
    private ArrowView CreateArrow(Transform body, string name, float x, string glyph, UnityAction action)
    {
        Image frame = ScreenFrame(body, name, x, 245, 49, 52, new Color32(39, 33, 21, 255));
        Image art = ImageBox(frame.transform, "NativeArrow", .15f, .15f, .85f, .85f, Color.clear);
        Text placeholder = TextBox(frame.transform, "Arrow", 0, 0, 1, 1, glyph, _font, 34,
            TextAnchor.MiddleCenter, Gold);
        return new ArrowView(art, AddButton(frame, action), placeholder);
    }

    private Text CreateFooterOption(Transform body, string caption, float x, UnityAction action)
    {
        Image frame = ScreenFrame(body, caption + "Button", x, 895, 244, 44, Screen);
        AddButton(frame, action);
        ScreenText(body, caption + "Caption", x + 12, 895, 153, 44, caption, 16, Paper);
        return ScreenText(body, caption + "State", x + 166, 895, 66, 44, "", 16, Gold, TextAnchor.MiddleRight);
    }

    private static void SetOptionState(Text label, bool on)
    {
        label.text = on ? "On" : "Off";
        label.color = on ? Gold : Quiet;
    }

    private static GameObject CreateListRow(Transform content, string name, int index, float height)
    {
        GameObject item = NewRect(name, content);
        RectTransform rect = RectOf(item)!;
        rect.anchorMin = new Vector2(0, 1);
        rect.anchorMax = new Vector2(1, 1);
        rect.pivot = new Vector2(.5f, 1);
        rect.sizeDelta = new Vector2(0, height);
        rect.anchoredPosition = new Vector2(0, -index * height);
        return item;
    }

    private static Button AddButton(Image face, UnityAction action)
    {
        face.raycastTarget = true;
        Button button = new(face.gameObject.AddComponent(Il2CppType.Of<Button>()).Pointer);
        button.targetGraphic = face;
        button.onClick.AddListener(action);
        return button;
    }

    private static void ScreenPlace(Transform transform, float x, float y, float width, float height) =>
        Stretch(RectOf(transform.gameObject)!, x / DesignWidth, 1f - (y + height) / DesignHeight,
            (x + width) / DesignWidth, 1f - y / DesignHeight);

    private static Image ScreenImage(Transform parent, string name, float x, float y, float width, float height, Color color) =>
        ImageBox(parent, name, x / DesignWidth, 1f - (y + height) / DesignHeight,
            (x + width) / DesignWidth, 1f - y / DesignHeight, color);

    private static Image ScreenFrame(Transform parent, string name, float x, float y, float width, float height, Color fill)
    {
        Image frame = ScreenImage(parent, name, x, y, width, height, Edge);
        ImageBox(frame.transform, "Fill", 1 / width, 1 / height, 1 - 1 / width, 1 - 1 / height, fill);
        return frame;
    }

    private Text ScreenText(Transform parent, string name, float x, float y, float width, float height,
        string value, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
    {
        int fontSize = Mathf.RoundToInt(size * FontScale);
        Text label = TextBox(parent, name, x / DesignWidth, 1f - (y + height) / DesignHeight,
            (x + width) / DesignWidth, 1f - y / DesignHeight, value, _font, fontSize, align, color);
        label.resizeTextMinSize = Math.Min(fontSize, 14);
        return label;
    }

    private void Separator(Transform parent, string name, float x, float y, float width) =>
        _panelSeparators.Add(ScreenImage(parent, name, x, y, width, 1f, Edge));

    private void RequestWholesaleStyle()
    {
        if (_styleRequested) return;
        _styleRequested = true;
        try { _wholesaleStyleHandle = LoadWholesalePrefab(); }
        catch (Exception ex) { WarnOnce($"Wholesale appearance unavailable: {ex.GetType().Name}: {ex.Message}"); }
    }

    [HideFromIl2Cpp]
    internal static AsyncOperationHandle<GameObject> LoadWholesalePrefab()
    {
        var key = new Il2CppSystem.String(IL2CPP.ManagedStringToIl2Cpp("PurchasePanel"));
        return Addressables.LoadAssetAsync<GameObject>(key);
    }

    private void ApplyLoadedWholesaleStyle()
    {
        if (_panel == null || _styleApplied) return;
        if (_wholesaleStyle == null)
        {
            if (_wholesaleStyleHandle is not { } handle || !handle.IsDone) return;
            try
            {
                if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                    throw new InvalidOperationException("PurchasePanel asset lookup failed.");
                _wholesaleStyle = ReadWholesaleStyle(handle.Result);
            }
            catch (Exception ex)
            {
                WarnOnce($"Wholesale appearance unavailable: {ex.GetType().Name}: {ex.Message}");
                ReleaseWholesaleStyle();
                return;
            }
        }

        if (_orderView is not OrderView view) return;
        WholesaleStyle art = _wholesaleStyle;
        _font = art.Font;
        foreach (Component component in _panel.GetComponentsInChildren(Il2CppType.Of<Text>(), true))
            new Text(component.Pointer).font = art.Font;
        CopyImage(art.Background, _backgroundArt!);
        CopyImage(art.Title, _titleArt!);
        foreach (Image title in _checkoutTitles) CopyImage(art.Title, title);
        if (_checkout != null) CopyImage(art.MoneyFrame, _checkout.TotalFrame);
        CopyImage(art.Quantity, view.QuantityArt);
        CopyImage(art.MoneyFrame, view.TotalFrame);
        CopyImage(art.MoneyFrame, view.ProfitFrame);
        ApplyArrow(art.Left, view.Less);
        ApplyArrow(art.Right, view.More);
        foreach (Image divider in _panelSeparators) CopyImage(art.Divider, divider);
        foreach (Image highlight in _listingHighlights.Values) CopyImage(art.Selection, highlight);
        _styleApplied = true;
        RenderOrderQuote();
        AdvisorPlugin.Logger.LogInfo("Market controls styled from the native PurchasePanel prefab.");
    }

    [HideFromIl2Cpp]
    internal static WholesaleStyle ReadWholesaleStyle(GameObject prefab)
    {
        Transform root = prefab.transform.Find("MarketBuy") ?? throw new InvalidOperationException("MarketBuy is missing.");
        const string goods = "Scroll View/Content/GoodsBar/";
        Font font = RequiredComponent<Text>(root, "Title/Title").font;
        if (font == null) throw new InvalidOperationException("Wholesale font is missing.");
        return new WholesaleStyle(font, RequiredComponent<Image>(root, "bg"), RequiredComponent<Image>(root, "Title"),
            RequiredComponent<Image>(root, "Line"), RequiredComponent<Image>(root, goods + "Bg (1)"),
            RequiredComponent<Image>(root, goods + "Quantity"), RequiredComponent<Image>(root, "ActualMoney"),
            RequiredComponent<Image>(root, goods + "Quantity/button1"),
            RequiredComponent<Image>(root, goods + "Quantity/button2"));
    }

    [HideFromIl2Cpp]
    private static T RequiredComponent<T>(Transform parent, string path) where T : Component
    {
        Transform part = parent.Find(path);
        T? component = part == null ? null : part.gameObject.GetComponent(Il2CppType.Of<T>())?.TryCast<T>();
        return component != null ? component : throw new InvalidOperationException($"Wholesale element {path} is missing.");
    }

    internal static void CopyImage(Image from, Image to)
    {
        if (from.sprite == null) return;
        to.sprite = from.sprite;
        to.type = from.type;
        to.color = from.color;
        Transform fill = to.transform.Find("Fill");
        if (fill != null) fill.gameObject.SetActive(false);
    }

    [HideFromIl2Cpp]
    private static void ApplyArrow(Image source, ArrowView arrow)
    {
        var swap = source.gameObject.GetComponent(Il2CppType.Of<ButtonSwapSpriteTrigger>())?.TryCast<ButtonSwapSpriteTrigger>();
        if (swap == null || swap.triggerSprite == null) return;
        arrow.Art.sprite = swap.triggerSprite;
        arrow.Art.color = Color.white;
        arrow.Art.transform.localRotation = source.transform.localRotation;
        arrow.Fallback.gameObject.SetActive(false);
    }

    private void ReleaseWholesaleStyle()
    {
        if (_wholesaleStyleHandle is not { } handle) return;
        _wholesaleStyleHandle = null;
        _wholesaleStyle = null;
        try
        {
            if (handle.IsValid()) Addressables.Release(handle);
        }
        catch (Exception ex) { WarnOnce($"Wholesale appearance release failed: {ex.Message}"); }
    }

    private sealed record OrderView(Text Product, Text Shop, Text Trend, Text Pack, Text Quantity,
        Text Total, Text Profit, Text Discount, Text Sale, ArrowView Less, ArrowView More,
        Image QuantityArt, Image TotalFrame, Image ProfitFrame);

    private sealed record ArrowView(Image Art, Button Button, Text Fallback);

    internal sealed record WholesaleStyle(Font Font, Image Background, Image Title, Image Divider, Image Selection,
        Image Quantity, Image MoneyFrame, Image Left, Image Right);
}
