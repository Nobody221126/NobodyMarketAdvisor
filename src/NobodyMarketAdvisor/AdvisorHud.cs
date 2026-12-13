using System;
using System.Collections.Generic;
using System.Globalization;
using FrameWork;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace NobodyMarketAdvisor;

public sealed class AdvisorHud : MonoBehaviour
{
    private const float ScanInterval = 0.5f;
    private const float QuoteInterval = 10f;
    private const float ReminderSeconds = 8f;
    private const int PinnedOfferLimit = 3;

    private GameMainPanel? _host;
    private GameObject? _card;
    private Image? _background;
    private Image? _titleArt;
    private Image? _divider;
    private Text? _heading;
    private Text? _dateLabel;
    private Text? _stockHeading;
    private Text? _empty;
    private readonly List<OfferRow> _rows = new(PinnedOfferLimit);
    private AdvisorReminderHistory? _history;
    private DateTime _date;
    private float _nextScan;
    private float _nextQuote;
    private float _reminderUntil;
    private IReadOnlyList<AdvisorListing>? _offers;
    private AsyncOperationHandle<GameObject>? _styleHandle;
    private bool _styleRequested;
    private bool _styleApplied;
    private string? _warning;

    public AdvisorHud(IntPtr pointer) : base(pointer) { }

    public void Update()
    {
        float now = Time.unscaledTime;
        if (now < _nextScan) return;
        _nextScan = now + ScanInterval;

        try
        {
            Refresh(now);
            _warning = null;
        }
        catch (Exception ex)
        {
            HideCard();
            string warning = $"{ex.GetType().Name}: {ex.Message}";
            if (_warning != warning)
                AdvisorPlugin.Logger.LogWarning($"Market HUD unavailable: {warning}");
            _warning = warning;
        }
    }

    public void OnDestroy()
    {
        ClearCard();
        if (_styleHandle is { } handle && handle.IsValid())
            Addressables.Release(handle);
        _styleHandle = null;
    }

    private void Refresh(float now)
    {
        bool pinned = AdvisorPlugin.PinToHud.Value;
        bool reminders = AdvisorPlugin.DailyReminder.Value;
        if (!reminders) _reminderUntil = 0;
        if (!pinned && !reminders)
        {
            HideCard();
            return;
        }

        var game = GameManager.Instance;
        var ui = game?.GetUIManager();
        var panels = ui?.panelInstanceDic;
        if (ui == null || ui.CurrentCorePanel != PanelName.GameMainPanel || panels == null ||
            !panels.TryGetValue(PanelName.GameMainPanel, out BasePanel current) ||
            current == null || !current.isShowing || !current.gameObject.activeInHierarchy ||
            current.TryCast<GameMainPanel>() is not GameMainPanel host ||
            AdvisorData.ReadDate(game) is not DateTime date)
        {
            _nextQuote = 0;
            HideCard();
            return;
        }

        if (host != _host)
        {
            ClearCard();
            _host = host;
        }
        if (_date != date)
        {
            _date = date;
            _nextQuote = 0;
            _reminderUntil = 0;
        }

        _history ??= new AdvisorReminderHistory(AdvisorPlugin.ReminderDates.Value);
        bool due = reminders && !_history.WasShown(date);
        bool showingReminder = reminders && now < _reminderUntil;
        if (!pinned && !due && !showingReminder)
        {
            HideCard();
            return;
        }

        if (now >= _nextQuote)
        {
            var snapshot = AdvisorData.Capture();
            _offers = snapshot != null && snapshot.Date == date ? SelectOffers(snapshot) : null;
            _nextQuote = now + (_offers == null ? ScanInterval : QuoteInterval);
        }
        if (_offers == null)
        {
            HideCard();
            return;
        }

        bool showNewReminder = due && _offers.Count > 0;
        if (!pinned && !showNewReminder && !showingReminder)
        {
            HideCard();
            return;
        }

        if (_card == null) CreateCard(host);
        ApplyLoadedStyle();
        SetText(_heading!, showNewReminder || showingReminder ? "Market update" : "Market");
        SetText(_dateLabel!, date.ToString("MMM d", CultureInfo.InvariantCulture));
        ShowOffers(_offers, game?.GetPlayerManager()?.GetWarehouseSystem);
        if (!_card!.activeSelf) _card.SetActive(true);

        if (showNewReminder && _history.MarkShown(date))
        {
            _reminderUntil = now + ReminderSeconds;
            AdvisorPlugin.ReminderDates.Value = _history.Serialize();
            AdvisorPlugin.Logger.LogInfo($"Market reminder shown: date={date:yyyy-MM-dd}");
        }
    }

    [HideFromIl2Cpp]
    private static IReadOnlyList<AdvisorListing> SelectOffers(AdvisorSnapshot snapshot)
    {
        var offers = new List<AdvisorListing>(PinnedOfferLimit);
        foreach (AdvisorListing row in snapshot.Rows)
        {
            if (row.MarginPerUnit <= 0m) continue;
            offers.Add(row);
            if (offers.Count == PinnedOfferLimit) break;
        }
        return offers;
    }

    [HideFromIl2Cpp]
    private void ShowOffers(IReadOnlyList<AdvisorListing> offers, WarehouseSystem? warehouse)
    {
        bool hasOffers = offers.Count > 0;
        _stockHeading!.gameObject.SetActive(hasOffers);
        _empty!.gameObject.SetActive(!hasOffers);
        bool warehouseReady = warehouse?.warehouseModel is { isHave: true };
        for (int i = 0; i < _rows.Count; i++)
        {
            OfferRow row = _rows[i];
            bool visible = i < offers.Count;
            if (row.Root.activeSelf != visible) row.Root.SetActive(visible);
            if (!visible) continue;

            AdvisorListing offer = offers[i];
            int? stock = warehouseReady ? warehouse!.GetItemCount(offer.ItemId) : null;
            SetText(row.Product, offer.Name);
            SetText(row.Profit, FormattableString.Invariant($"Est. profit +¥{offer.MarginPerUnit:N2}/item"));
            SetText(row.Stock, stock?.ToString("N0", CultureInfo.InvariantCulture) ?? "—");
        }
    }

    private static void SetText(Text label, string text)
    {
        if (label.text != text) label.text = text;
    }

    private void CreateCard(GameMainPanel host)
    {
        GameObject card = AdvisorPhone.NewRect("NobodyMarketAdvisor.Hud", host.transform);
        _card = card;
        card.SetActive(false);
        try
        {
            AdvisorPhone.Stretch(AdvisorPhone.RectOf(card)!, .745f, .405f, .98f, .625f);
            var button = host.EndTheDayBtn ?? host.gohomeBtn;
            Font? font = button == null
                ? Resources.GetBuiltinResource(Il2CppType.Of<Font>(), "Arial.ttf")?.TryCast<Font>()
                : AdvisorPhone.FindFont(button);
            if (font == null) throw new InvalidOperationException("The gameplay font is unavailable.");
            Transform root = card.transform;
            _background = AdvisorPhone.ImageBox(root, "Background", 0, 0, 1, 1, AdvisorPhone.Screen);
            _titleArt = AdvisorPhone.ImageBox(root, "TitleArt", .046f, .78f, .455f, .951f, AdvisorPhone.TitleFill);
            _divider = AdvisorPhone.ImageBox(root, "Divider", .047f, .755f, .954f, .763f, AdvisorPhone.Edge);
            _heading = HudText(root, "Heading", .066f, .78f, .435f, .95f, "", font, 27, AdvisorPhone.Paper);
            _dateLabel = HudText(root, "Date", .54f, .785f, .94f, .935f, "", font, 19, AdvisorPhone.Quiet,
                TextAnchor.MiddleRight);
            _stockHeading = HudText(root, "StockHeading", .74f, .631f, .94f, .746f, "In stock", font, 18,
                AdvisorPhone.Quiet, TextAnchor.MiddleRight);
            _empty = HudText(root, "Empty", .06f, .54f, .94f, .70f, "No profitable offers for this date.", font, 21,
                AdvisorPhone.Quiet);

            for (int i = 0; i < PinnedOfferLimit; i++)
            {
                GameObject offer = AdvisorPhone.NewRect($"Offer{i}", root);
                float top = .628f - .184f * i;
                AdvisorPhone.Stretch(AdvisorPhone.RectOf(offer)!, .058f, top - .184f, .94f, top);
                Transform row = offer.transform;
                Text product = HudText(row, "Product", 0, .45f, .79f, 1, "", font, 24, AdvisorPhone.Paper);
                Text profit = HudText(row, "Profit", 0, .02f, .79f, .46f, "", font, 18, AdvisorPhone.Quiet);
                Text stock = HudText(row, "Stock", .80f, .45f, 1, 1, "", font, 24, AdvisorPhone.Paper,
                    TextAnchor.MiddleRight);
                stock.fontStyle = FontStyle.Bold;
                _rows.Add(new OfferRow(offer, product, profit, stock));
            }
        }
        catch
        {
            ClearCard();
            throw;
        }
    }

    private static Text HudText(Transform parent, string name, float left, float bottom, float right, float top,
        string value, Font font, int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        Text label = AdvisorPhone.TextBox(parent, name, left, bottom, right, top, value, font, size, alignment, color);
        label.resizeTextMinSize = 14;
        return label;
    }

    private void ApplyLoadedStyle()
    {
        if (_styleApplied) return;
        try
        {
            if (!_styleRequested)
            {
                _styleRequested = true;
                _styleHandle = AdvisorPhone.LoadWholesalePrefab();
            }
            if (_styleHandle is not { } handle || !handle.IsDone) return;
            _styleApplied = true;
            if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                throw new InvalidOperationException("PurchasePanel asset lookup failed.");

            var art = AdvisorPhone.ReadWholesaleStyle(handle.Result);
            AdvisorPhone.CopyImage(art.Background, _background!);
            AdvisorPhone.CopyImage(art.Title, _titleArt!);
            AdvisorPhone.CopyImage(art.Divider, _divider!);
            foreach (Component component in _card!.GetComponentsInChildren(Il2CppType.Of<Text>(), true))
                new Text(component.Pointer).font = art.Font;
        }
        catch (Exception ex)
        {
            _styleApplied = true;
            AdvisorPlugin.Logger.LogWarning($"Market HUD appearance unavailable: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void HideCard()
    {
        if (_card != null && _card.activeSelf) _card.SetActive(false);
        if (_host == null || !_host.isShowing) _nextQuote = 0;
    }

    private void ClearCard()
    {
        if (_card != null) Object.Destroy(_card);
        _card = null;
        _background = null;
        _titleArt = null;
        _divider = null;
        _heading = null;
        _dateLabel = null;
        _stockHeading = null;
        _empty = null;
        _rows.Clear();
        _styleApplied = false;
        _host = null;
        _offers = null;
        _nextQuote = 0;
    }

    private sealed record OfferRow(GameObject Root, Text Product, Text Profit, Text Stock);
}
