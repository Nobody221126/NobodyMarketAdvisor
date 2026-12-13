using System;
using System.Collections.Generic;
using System.Globalization;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace NobodyMarketAdvisor;

public sealed partial class AdvisorPhone
{
    private static readonly Color OrderSurface = new Color32(37, 34, 24, 255);
    private static readonly Color PayFill = new Color32(223, 175, 96, 255);
    private static readonly Color PayInk = new Color32(35, 27, 14, 255);
    private readonly List<Image> _checkoutTitles = new();
    private GameObject? _marketLayout;
    private ActionButton? _reviewButton;
    private ActionButton? _ordersButton;
    private Text? _reviewIssue;
    private CheckoutPage? _checkout;
    private AdvisorCheckout? _reviewed;
    private int _lastConfirmFrame = -1;

    [HideFromIl2Cpp]
    private ActionButton CheckoutButton(Transform parent, string name, float x, float y, float width, float height,
        string label, UnityAction action, bool primary)
    {
        Image face = primary ? ScreenImage(parent, name, x, y, width, height, PayFill) :
            ScreenFrame(parent, name, x, y, width, height, OrderSurface);
        Button button = AddButton(face, action);
        int size = Mathf.RoundToInt(18 * FontScale);
        Text text = TextBox(face.transform, "Caption", .035f, 0, .965f, 1, label, _font,
            size, TextAnchor.MiddleCenter, primary ? PayInk : Paper);
        if (primary) text.fontStyle = FontStyle.Bold;
        return new ActionButton(button, text);
    }

    private void CreateOrderPages(Transform parent)
    {
        GameObject checkout = NewRect("ReviewLayout", parent);
        Stretch(RectOf(checkout)!, 0, 0, 1, 1 - StatusBand);
        Transform body = checkout.transform;
        AddCheckoutTitle(body, "Review order", 23, 214);
        ScreenText(body, "ProductLabel", 23, 105, 70, 29, "Product:", 15, Quiet);
        Text product = ScreenText(body, "ReviewProduct", 100, 105, 421, 29, "", 24, Paper);
        ScreenText(body, "ShopLabel", 23, 142, 70, 25, "Shop:", 15, Quiet);
        Text shop = ScreenText(body, "ReviewShop", 100, 142, 421, 25, "", 17, Paper);
        Separator(body, "ReviewItemsDivider", 23, 187, 498);

        ScreenText(body, "QuantityLabel", 23, 201, 235, 32, "Quantity", 17, Quiet);
        Text units = ScreenText(body, "ReviewQuantity", 260, 201, 261, 32, "", 18, Paper, TextAnchor.MiddleRight);
        Image totalFrame = ScreenFrame(body, "ReviewTotalFrame", 23, 243, 498, 73, OrderSurface);
        ScreenText(body, "TotalLabel", 35, 243, 205, 73, "Total to pay", 17, Gold);
        Text total = ScreenText(body, "ReviewTotal", 239, 243, 270, 73, "", 37, Paid, TextAnchor.MiddleRight);
        total.fontStyle = FontStyle.Bold;
        ScreenText(body, "BalanceLabel", 23, 327, 251, 35, "Cash after payment", 17, Quiet);
        Text balance = ScreenText(body, "CashAfter", 276, 327, 245, 35, "", 18, Paper, TextAnchor.MiddleRight);
        Separator(body, "ReviewBalanceDivider", 23, 371, 498);

        ScreenFrame(body, "DeliveryNote", 23, 391, 498, 91, OrderSurface);
        ScreenText(body, "DeliveryTitle", 36, 402, 472, 26, "Warehouse delivery", 17, Gold);
        ScreenText(body, "DeliveryCopy", 36, 435, 472, 31, "Arrives next time you enter your warehouse.", 16, Quiet);
        CheckoutButton(body, "CancelOrder", 23, 504, 108, 52, "Back", (UnityAction)ShowMarket, false);
        ActionButton pay = CheckoutButton(body, "PayButton", 142, 504, 379, 52, "Pay", (UnityAction)PayForOrder, true);
        Text issue = ScreenText(body, "PaymentIssue", 23, 568, 498, 46, "", 16, Loss);
        _checkout = new CheckoutPage(checkout, product, shop, units, total, balance, issue, totalFrame, pay);
        checkout.SetActive(false);

        CreateOrderHistory(parent);
    }

    private void AddCheckoutTitle(Transform parent, string label, float x, float width)
    {
        _checkoutTitles.Add(ScreenImage(parent, "TitleArt", x, 16, width, 44, TitleFill));
        ScreenText(parent, "Title", x + 10, 16, width - 20, 44, label, 26, Paper);
        Separator(parent, "HeaderDivider", 1, 74, 542);
    }

    private void SetReviewState(bool ready, string? issue)
    {
        if (_reviewButton != null) _reviewButton.Button.interactable = ready;
        if (_reviewIssue != null) _reviewIssue.text = issue ?? "";
    }

    private void UpdateOrdersBadge()
    {
        if (_ordersButton == null) return;
        int waiting = 0;
        foreach (AdvisorOrder order in AdvisorOrders.History)
            if (!order.Delivered) waiting++;
        _ordersButton.Caption.text = waiting == 0 ? "Orders" : $"Orders · {waiting}";
    }

    private void ResetOrderPages()
    {
        _reviewed = null;
        _checkout?.Root.SetActive(false);
        _orderHistory?.Root.SetActive(false);
        _marketLayout?.SetActive(true);
    }

    private void ShowMarket()
    {
        ResetOrderPages();
        UpdateOrdersBadge();
        RenderOrderQuote();
    }

    private void ReviewOrder()
    {
        if (_checkout == null || _marketLayout?.activeSelf != true || _selectedOrderItem is not { } listing) return;
        var result = AdvisorOrders.Review(listing, _quantity);
        if (result.Checkout is not { } order)
        {
            SetReviewState(false, result.Issue);
            return;
        }
        _filterMenu?.SetActive(false);
        _marketLayout.SetActive(false);
        _checkout.Root.SetActive(true);
        PresentCheckout(order, null);
    }

    [HideFromIl2Cpp]
    private void PresentCheckout(AdvisorCheckout order, string? issue)
    {
        if (_checkout == null) return;
        _reviewed = order;
        _checkout.Product.text = order.Listing.Name;
        _checkout.Shop.text = order.Listing.VendorName;
        _checkout.Quantity.text = QuantityText(order.Quantity);
        _checkout.Total.text = Money(order.Quote.Total);
        _checkout.Balance.text = Money((long)order.CashAfter);
        _checkout.Issue.text = issue ?? "";
        _checkout.Pay.Caption.text = "Pay " + Money(order.Quote.Total);
        _checkout.Pay.Button.interactable = true;
    }

    private void PayForOrder()
    {
        if (_checkout?.Root.activeSelf != true || _reviewed is not { } review ||
            Time.frameCount == _lastConfirmFrame) return;

        _lastConfirmFrame = Time.frameCount;
        _checkout.Pay.Button.interactable = false;
        AdvisorCheckoutResult result;
        try { result = AdvisorOrders.Confirm(review); }
        catch (Exception ex)
        {
            WarnOnce($"Market confirmation failed: {ex.GetType().Name}: {ex.Message}");
            result = new(null, "Payment could not be confirmed. Check Orders before trying again.");
        }
        if (result.Placed) { OpenOrders(); return; }
        if (result.Checkout != null) { PresentCheckout(result.Checkout, result.Issue); return; }
        _reviewed = null;
        _checkout.Issue.text = result.Issue ?? "";
    }

    private static string QuantityText(int quantity) =>
        quantity.ToString("N0", CultureInfo.InvariantCulture) + (quantity == 1 ? " item" : " items");

    private void ClearOrderPages()
    {
        _marketLayout = null;
        _checkoutTitles.Clear();
        _reviewed = null;
        _reviewButton = null;
        _ordersButton = null;
        _reviewIssue = null;
        _checkout = null;
        _orderHistory = null;
    }

    private sealed record ActionButton(Button Button, Text Caption);
    private sealed record CheckoutPage(GameObject Root, Text Product, Text Shop, Text Quantity, Text Total,
        Text Balance, Text Issue, Image TotalFrame, ActionButton Pay);
}
