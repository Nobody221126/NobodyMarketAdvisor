using System.Collections.Generic;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace NobodyMarketAdvisor;

public sealed partial class AdvisorPhone
{
    private const float HistoryDayX = 23f;
    private const float HistoryStatusX = 277f;
    private const float HistoryFilterWidth = 244f;
    private const string NoPurchaseTime = "Time unavailable";
    private const string WaitingStatus = "Waiting for warehouse";
    private const string DeliveredStatus = "Delivered";
    private const string AllDays = "All days";
    private const string AllStatuses = "All statuses";
    private HistoryPage? _orderHistory;
    private AdvisorOrderHistoryFilter _historyFilter;
    private bool _showingDayOptions;

    private void CreateOrderHistory(Transform parent)
    {
        GameObject root = NewRect("OrdersLayout", parent);
        Stretch(RectOf(root)!, 0, 0, 1, 1 - StatusBand);
        Transform body = root.transform;
        CheckoutButton(body, "BackToMarket", 23, 16, 44, 44, "‹", (UnityAction)ShowMarket, false);
        AddCheckoutTitle(body, "Orders", 82, 118);
        ActionButton clear = CheckoutButton(body, "ClearList", 404, 16, 117, 44, "Clear List",
            (UnityAction)ClearVisibleOrders, false);
        Text day = HistoryFilterButton(body, "OrderDayFilter", HistoryDayX, AllDays, (UnityAction)(() => ToggleOrderFilter(true)));
        Text status = HistoryFilterButton(body, "DeliveryFilter", HistoryStatusX, AllStatuses, (UnityAction)(() => ToggleOrderFilter(false)));

        ScrollRect list = CreateScroll(body, "OrderHistory", HistoryDayX / DesignWidth, 1f - 922f / DesignHeight,
            521f / DesignWidth, 1f - 150f / DesignHeight, out RectTransform content);
        ScrollRect choices = CreateScroll(body, "OrderFilterMenu", 0, 0, 1, 1, out RectTransform choiceContent);
        choices.gameObject.SetActive(false);
        _orderHistory = new HistoryPage(root, list, content, clear, day, status, choices, choiceContent);
        root.SetActive(false);
    }

    private Text HistoryFilterButton(Transform body, string name, float x, string label, UnityAction action)
    {
        Image face = ScreenFrame(body, name, x, 91, HistoryFilterWidth, 45, Screen);
        AddButton(face, action);
        Text text = TextBox(face.transform, "Caption", .045f, 0, .84f, 1, label, _font, 22, TextAnchor.MiddleLeft, Paper);
        Text arrow = TextBox(face.transform, "Arrow", .85f, 0, .98f, 1, "›", _font, 23, TextAnchor.MiddleCenter, Gold);
        arrow.transform.localRotation = Quaternion.Euler(0, 0, -90f);
        return text;
    }

    private void OpenOrders()
    {
        if (_orderHistory is not { } page) return;
        _reviewed = null;
        _filterMenu?.SetActive(false);
        _marketLayout?.SetActive(false);
        _checkout?.Root.SetActive(false);
        _historyFilter = default;
        page.Choices.gameObject.SetActive(false);
        page.Root.SetActive(true);
        RenderOrderHistory(page);
    }

    private void ToggleOrderFilter(bool byDay)
    {
        if (_orderHistory is not { } page) return;
        if (page.Choices.gameObject.activeSelf && _showingDayOptions == byDay)
        {
            page.Choices.gameObject.SetActive(false);
            return;
        }

        _showingDayOptions = byDay;
        ClearChildren(page.ChoiceContent);
        int count = 0;
        if (byDay)
        {
            AddHistoryChoice(page, count++, AllDays, _historyFilter with { FilterByDay = false, Day = null });
            SortedSet<int> days = new(Comparer<int>.Create((left, right) => right.CompareTo(left)));
            bool withoutTime = _historyFilter.FilterByDay && _historyFilter.Day == null;
            if (_historyFilter.Day is int selectedDay) days.Add(selectedDay);
            foreach (AdvisorOrder order in AdvisorOrders.History)
            {
                if (order.HiddenFromHistory) continue;
                if (order.PurchaseDay is int day) days.Add(day);
                else withoutTime = true;
            }
            foreach (int day in days)
                AddHistoryChoice(page, count++, DayLabel(day), _historyFilter with { FilterByDay = true, Day = day });
            if (withoutTime)
                AddHistoryChoice(page, count++, NoPurchaseTime, _historyFilter with { FilterByDay = true, Day = null });
        }
        else
        {
            AddHistoryChoice(page, count++, AllStatuses, _historyFilter with { Delivered = null });
            AddHistoryChoice(page, count++, WaitingStatus, _historyFilter with { Delivered = false });
            AddHistoryChoice(page, count++, DeliveredStatus, _historyFilter with { Delivered = true });
        }

        ScreenPlace(page.Choices.transform, byDay ? HistoryDayX : HistoryStatusX, 139, HistoryFilterWidth,
            Mathf.Min(count, 6) * FilterHeight / FontScale);
        page.ChoiceContent.sizeDelta = new Vector2(0, count * FilterHeight);
        page.Choices.gameObject.SetActive(true);
        page.Choices.verticalNormalizedPosition = 1f;
    }

    [HideFromIl2Cpp]
    private void AddHistoryChoice(HistoryPage page, int index, string label, AdvisorOrderHistoryFilter filter)
    {
        AddListItem(page.ChoiceContent, "Choice", index, FilterHeight, label, (UnityAction)(() =>
        {
            _historyFilter = filter;
            page.Choices.gameObject.SetActive(false);
            RenderOrderHistory(page);
        }));
    }

    private void ClearVisibleOrders()
    {
        if (_orderHistory is not { } page || !page.Root.activeInHierarchy || !page.Clear.Button.interactable) return;
        page.Choices.gameObject.SetActive(false);
        AdvisorOrders.ClearDeliveredHistory(_historyFilter);
        RenderOrderHistory(page);
    }

    [HideFromIl2Cpp]
    private void RenderOrderHistory(HistoryPage page)
    {
        ClearChildren(page.Content);
        var orders = AdvisorOrders.History;
        const float height = 138f * FontScale;
        int visible = 0;
        bool canClear = false;
        for (int i = orders.Count - 1; i >= 0; i--)
        {
            AdvisorOrder order = orders[i];
            if (!_historyFilter.Matches(order)) continue;
            Transform row = CreateListRow(page.Content, $"Order{visible}", visible, height).transform;
            visible++;
            canClear |= order.Delivered;
            ImageBox(row, "Border", 0, .06f, 1, 1, Edge);
            ImageBox(row, "Surface", .002f, .07f, .998f, .99f, OrderSurface);
            TextBox(row, "Product", .025f, .72f, .75f, .96f, order.Product, _font, 24, TextAnchor.MiddleLeft, Paper);
            TextBox(row, "Quantity", .77f, .72f, .975f, .96f, QuantityText(order.Quantity), _font, 20, TextAnchor.MiddleRight, Paper);
            TextBox(row, "Shop", .025f, .52f, .58f, .73f, order.Shop, _font, 19, TextAnchor.MiddleLeft, Quiet);
            TextBox(row, "Paid", .60f, .52f, .975f, .73f, "Paid " + Money(order.Total), _font, 19, TextAnchor.MiddleRight, Quiet);
            TextBox(row, "OrderStatus", .025f, .30f, .58f, .51f,
                order.Delivered ? DeliveredStatus : WaitingStatus, _font, 20, TextAnchor.MiddleLeft, order.Delivered ? Paid : Gold);
            string? purchasedAt = order.PurchasedAt?.Format();
            TextBox(row, "PurchaseTime", .60f, .30f, .975f, .51f,
                purchasedAt ?? NoPurchaseTime, _font, 19, TextAnchor.MiddleRight, purchasedAt == null ? Quiet : Paper);
            if (!order.Delivered)
                TextBox(row, "DeliveryNote", .025f, .10f, .975f, .30f,
                    "Arrives next time you enter your warehouse.", _font, 18, TextAnchor.MiddleLeft, Quiet);
        }

        if (visible == 0)
        {
            string message = orders.Count == 0 ? "Choose a product in Market to place your first order."
                : _historyFilter == default ? "No orders to show." : "No orders match these filters.";
            AddListItem(page.Content, "NoOrders", 0, ProductRowHeight, message, null);
        }
        page.Content.sizeDelta = new Vector2(0, visible > 0 ? visible * height : ProductRowHeight);
        page.Scroll.verticalNormalizedPosition = 1f;
        page.Day.text = !_historyFilter.FilterByDay ? AllDays
            : _historyFilter.Day is int day ? DayLabel(day) : NoPurchaseTime;
        page.Status.text = _historyFilter.Delivered switch
        {
            true => DeliveredStatus,
            false => WaitingStatus,
            null => AllStatuses
        };
        page.Clear.Button.interactable = canClear;
        page.Clear.Caption.color = canClear ? Paper : Quiet;
    }

    private static string DayLabel(int day) => System.FormattableString.Invariant($"Day {day}");

    private sealed record HistoryPage(GameObject Root, ScrollRect Scroll, RectTransform Content,
        ActionButton Clear, Text Day, Text Status, ScrollRect Choices, RectTransform ChoiceContent);
}
