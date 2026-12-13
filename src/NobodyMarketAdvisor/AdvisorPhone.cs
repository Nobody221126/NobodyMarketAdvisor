using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using FrameWork;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace NobodyMarketAdvisor;

public sealed partial class AdvisorPhone : MonoBehaviour
{
    private const string IconName = "NobodyMarketAdvisor.Shortcut";
    private const string EShopGuid = "com.nobodymobileeshop.plugin";
    private const string EShopIconName = "NobodyMobileEShop.Shortcut";
    private const float ScanInterval = 0.25f;
    private PhonePanel? _phone;
    private RectTransform? _desktop;
    private GameObject? _icon;
    private Sprite? _shortcutArt;
    private bool _shortcutArtAttempted;
    private GameObject? _panel;
    private Text? _date;
    private AdvisorSnapshot? _snapshot;
    private AdvisorMarket? _marketFilter;
    private int? _vendorFilter;
    private string _filterName = "All markets";
    private RectTransform? _listContent;
    private RectTransform? _filterContent;
    private ScrollRect? _listScroll;
    private ScrollRect? _filterScroll;
    private GameObject? _filterMenu;
    private Text? _filterLabel;
    private Font? _font;
    private const float FilterHeight = 54f;
    private Text? _pinLabel;
    private Text? _reminderLabel;
    private float _nextScan;
    private float _nextCaptureRetry;
    private string? _warning;

    public AdvisorPhone(IntPtr pointer) : base(pointer) { }

    public void Update()
    {
        try
        {
            // Do not consume Escape: the phone owns its ordinary close behavior.
            if (_panel != null && _panel.activeSelf && Input.GetKeyDown(KeyCode.Escape))
                CloseMarket();
            if (_panel != null && (_phone == null || !_phone.isShowing ||
                !_phone.gameObject.activeInHierarchy || _desktop == null || !_desktop.gameObject.activeInHierarchy))
                CloseMarket();

            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + ScanInterval;
            UIManager? ui = GameManager.Instance?.GetUIManager();
            var panels = ui?.panelInstanceDic;
            BasePanel? basePanel = null;
            if (panels != null && panels.TryGetValue(PanelName.PhonePanel, out BasePanel found))
                basePanel = found;
            PhonePanel? phone = basePanel != null && basePanel.isShowing && basePanel.gameObject.activeInHierarchy
                ? basePanel.TryCast<PhonePanel>() : null;
            RectTransform? desktop = phone?.desktop == null ? null : RectOf(phone.desktop);
            if (phone == null || desktop == null)
            {
                RemoveUi();
                return;
            }
            if (_phone != phone || _desktop != desktop)
            {
                RemoveUi();
                _phone = phone;
                _desktop = desktop;
            }
            if (!desktop.gameObject.activeInHierarchy) return;
            PlaceShortcut(phone, desktop);
            if (_panel != null && _panel.activeSelf)
            {
                ApplyLoadedWholesaleStyle();
                DateTime? currentDate = AdvisorData.ReadDate(GameManager.Instance);
                if ((_snapshot == null && Time.unscaledTime >= _nextCaptureRetry) ||
                    (_snapshot != null && currentDate != _snapshot.Date))
                    RefreshSnapshot(false);
            }
        }
        catch (Exception ex) { WarnOnce($"phone update failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    public void OnDestroy()
    {
        RemoveUi();
        ReleaseWholesaleStyle();
        if (_shortcutArt != null)
        {
            Texture2D texture = _shortcutArt.texture;
            Object.Destroy(_shortcutArt);
            if (texture != null) Object.Destroy(texture);
        }
    }

    private void PlaceShortcut(PhonePanel phone, RectTransform desktop)
    {
        Button? dbay = phone.taohuoBtn;
        RectTransform? source = dbay == null ? null : RectOf(dbay.gameObject);
        if (source == null || !source.IsChildOf(desktop)) return;
        Bounds2 template = RelativeBox(desktop, source);
        if (template.Width <= 0 || template.Height <= 0) return;
        Bounds2? shopBox = null;
        List<Bounds2> occupied = new();
        foreach (Component button in desktop.GetComponentsInChildren(Il2CppType.Of<Button>(), true))
        {
            if (button.gameObject.name == IconName || (_panel != null && button.transform.IsChildOf(_panel.transform))) continue;
            RectTransform? rect = RectOf(button.gameObject);
            if (rect == null || rect == desktop) continue;
            Bounds2 box = RelativeBox(desktop, rect);
            if (box.Width > 0 && box.Height > 0)
            {
                occupied.Add(box);
                if (button.gameObject.name == EShopIconName && button.gameObject.activeInHierarchy)
                    shopBox = box;
            }
        }
        // A registered eShop with an unavailable setting may still be loading.
        // Remove the tile from the hierarchy so eShop's inactive-inclusive scan
        // cannot mistake it for an occupied cell while it is placing its icon.
        if (shopBox == null && WaitForEShop())
        {
            RemoveShortcut();
            return;
        }
        Rect dr = desktop.rect;
        Bounds2 bounds = new(dr.xMin, dr.yMin, dr.xMax, dr.yMax);
        Bounds2? chosen = null;
        // Preserve our current position unless another app takes it.
        if (_icon != null && RectOf(_icon) is RectTransform current)
        {
            Bounds2 existing = RelativeBox(desktop, current);
            if (Fits(existing, bounds, occupied) &&
                (shopBox == null || Follows(existing, shopBox.Value))) chosen = existing;
        }
        if (chosen == null && shopBox != null)
        {
            Bounds2 anchor = shopBox.Value;
            float gap = Math.Max(3f, template.Height * 0.36f);
            float horizontal = template.Width + gap;
            float vertical = template.Height + gap;
            float xTolerance = template.Width * .15f;
            float yTolerance = template.Height * .35f;
            List<float> columns = new() { anchor.CenterX };
            List<float> rows = new() { anchor.CenterY };
            // Reuse the real app centers before extrapolating any missing cells.
            foreach (Bounds2 box in occupied)
            {
                if (box.Width < template.Width * .6f || box.Width > template.Width * 1.4f ||
                    box.Height < template.Height * .6f || box.Height > template.Height * 1.4f) continue;
                AddDistinct(columns, box.CenterX, xTolerance);
                if (box.CenterY < anchor.CenterY - yTolerance) AddDistinct(rows, box.CenterY, yTolerance);
            }
            columns.Sort();
            float observedPitch = float.MaxValue;
            for (int i = 1; i < columns.Count; i++)
            {
                float dx = columns[i] - columns[i - 1];
                if (dx >= template.Width * .8f && dx <= horizontal * 1.8f)
                    observedPitch = Math.Min(observedPitch, dx);
            }
            if (observedPitch < float.MaxValue) horizontal = observedPitch;
            for (int offset = -16; offset <= 16; offset++)
                AddDistinct(columns, anchor.CenterX + offset * horizontal, xTolerance);
            columns.Sort();
            rows.Sort((a, b) => b.CompareTo(a));
            float bottomRow = rows[rows.Count - 1];
            for (int row = 1; row <= 8; row++) AddDistinct(rows, bottomRow - row * vertical, yTolerance);
            rows.Sort((a, b) => b.CompareTo(a));
            foreach (float y in rows)
            {
                foreach (float x in columns)
                {
                    Bounds2 candidate = Bounds2.Centered(x, y, template.Width, template.Height);
                    if (Follows(candidate, anchor) && Fits(candidate, bounds, occupied)) { chosen = candidate; break; }
                }
                if (chosen != null) break;
            }
        }
        if (chosen == null && shopBox == null)
        {
            // Search columns on the native row first, then successive rows.
            // Reserve label height as well as the icon, just as eShop does.
            float gap = Math.Max(3f, template.Height * 0.36f);
            for (int row = 0; row < 8 && chosen == null; row++)
            {
                float y = template.CenterY - row * (template.Height + gap);
                for (int column = 0; column < 16 && chosen == null; column++)
                {
                    int offset = column == 0 ? 0 : (column + 1) / 2 * (column % 2 == 1 ? 1 : -1);
                    float x = template.CenterX + offset * (template.Width + gap);
                    Bounds2 candidate = Bounds2.Centered(x, y, template.Width, template.Height);
                    if (Fits(candidate, bounds, occupied)) chosen = candidate;
                }
            }
        }
        if (chosen == null)
        {
            if (_icon != null) _icon.SetActive(false);
            WarnOnce("no free phone desktop slot for Market.");
            return;
        }
        if (_icon == null) CreateShortcut(desktop, dbay!, template);
        RectTransform iconRect = RectOf(_icon!)!;
        Bounds2 slot = chosen.Value;
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(.5f, .5f);
        iconRect.sizeDelta = new Vector2(slot.Width, slot.Height);
        iconRect.anchoredPosition = new Vector2(slot.CenterX, slot.CenterY) - dr.center;
        _icon!.SetActive(true);
        _warning = null;
    }

    // Older eShop versions have no option: a registered plugin is expected to show its icon.
    private static bool WaitForEShop()
    {
        bool registered = false;
        try
        {
            var chainloader = IL2CPPChainloader.Instance;
            if (chainloader == null || !chainloader.Plugins.TryGetValue(EShopGuid, out var info)) return false;
            registered = true;
            if (info?.Instance is BasePlugin plugin &&
                plugin.Config.TryGetEntry<bool>("Display", "ShowPhoneEShopIcon", out ConfigEntry<bool> entry) && entry != null)
                return entry.Value;
            return true;
        }
        catch (Exception) { return registered; }
    }

    [HideFromIl2Cpp]
    private static void AddDistinct(List<float> values, float value, float tolerance)
    {
        foreach (float existing in values) if (Math.Abs(existing - value) <= tolerance) return;
        values.Add(value);
    }

    [HideFromIl2Cpp]
    private static bool Follows(Bounds2 candidate, Bounds2 anchor)
    {
        float tolerance = Math.Min(candidate.Height, anchor.Height) * .35f;
        float dy = candidate.CenterY - anchor.CenterY;
        return dy < -tolerance || (Math.Abs(dy) <= tolerance && candidate.CenterX > anchor.CenterX + tolerance);
    }

    private void RemoveShortcut()
    {
        if (_icon == null) return;
        _icon.SetActive(false);
        _icon.transform.SetParent(null, false);
        Object.Destroy(_icon);
        _icon = null;
    }

    [HideFromIl2Cpp]
    private void CreateShortcut(RectTransform desktop, Button dbay, Bounds2 template)
    {
        GameObject tile = NewRect(IconName, desktop);
        try
        {
            LayoutElement layout = new(tile.AddComponent(Il2CppType.Of<LayoutElement>()).Pointer);
            layout.ignoreLayout = true;
            Image face = ImageBox(tile.transform, "Face", .035f, .035f, .965f, .965f, Color.white);
            Sprite? art = GetShortcutArt();
            if (art != null)
            {
                face.sprite = art;
                face.preserveAspect = true;
            }
            else
            {
                face.color = new Color32(39, 36, 26, 255);
                ImageBox(face.transform, "Bar1", .18f, .20f, .32f, .46f, Gold);
                ImageBox(face.transform, "Bar2", .43f, .20f, .57f, .66f, Gold);
                ImageBox(face.transform, "Bar3", .68f, .20f, .82f, .83f, Gold);
            }
            CreateShortcutLabel(tile.transform, desktop, dbay, template);
            face.raycastTarget = true;
            Button button = new(tile.AddComponent(Il2CppType.Of<Button>()).Pointer);
            button.targetGraphic = face;
            button.onClick.AddListener((UnityAction)OpenMarket);
            _icon = tile;
            AdvisorPlugin.Logger.LogInfo("Market shortcut added to phone desktop.");
        }
        catch { Object.Destroy(tile); throw; }
    }

    private Sprite? GetShortcutArt()
    {
        if (_shortcutArtAttempted) return _shortcutArt;
        _shortcutArtAttempted = true;
        Texture2D? texture = null;
        try
        {
            using Stream stream = typeof(AdvisorPhone).Assembly.GetManifestResourceStream("NobodyMarketAdvisor.market-shortcut.png")
                ?? throw new InvalidOperationException("Market shortcut artwork is missing from the DLL.");
            using BinaryReader reader = new(stream);
            var png = new Il2CppStructArray<byte>(reader.ReadBytes(checked((int)stream.Length)));
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, png, true))
                throw new InvalidOperationException("Unity could not decode the Market shortcut artwork.");
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f));
            if (sprite == null) throw new InvalidOperationException("Unity could not create the Market shortcut sprite.");
            sprite.name = "Market shortcut";
            _shortcutArt = sprite;
        }
        catch (Exception ex)
        {
            if (texture != null) Object.Destroy(texture);
            WarnOnce($"shortcut appearance unavailable: {ex.GetType().Name}: {ex.Message}");
        }
        return _shortcutArt;
    }

    [HideFromIl2Cpp]
    private static void CreateShortcutLabel(Transform tile, RectTransform desktop, Button dbay, Bounds2 template)
    {
        foreach (Component component in dbay.GetComponentsInChildren(Il2CppType.Of<Text>(), true))
        {
            Text source = new(component.Pointer);
            if (!source.enabled || !source.gameObject.activeInHierarchy || source.font == null ||
                string.IsNullOrWhiteSpace(source.text) || RectOf(source.gameObject) is not { } sourceRect) continue;
            Bounds2 box = RelativeBox(desktop, sourceRect);
            if (box.Width <= 0 || box.Height <= 0) continue;
            Text label = TextBox(tile, "Label",
                (box.Left - template.Left) / template.Width, (box.Bottom - template.Bottom) / template.Height,
                (box.Right - template.Left) / template.Width, (box.Top - template.Bottom) / template.Height,
                "Market", source.font, source.fontSize, source.alignment, source.color);
            label.fontStyle = source.fontStyle;
            label.resizeTextForBestFit = source.resizeTextForBestFit;
            label.resizeTextMinSize = source.resizeTextMinSize;
            label.resizeTextMaxSize = source.resizeTextMaxSize;
            return;
        }

        int size = Mathf.Clamp(Mathf.RoundToInt(template.Height * .18f), 10, 28);
        TextBox(tile, "Label", 0, -.28f, 1, -.025f, "Market", FindFont(dbay), size, TextAnchor.MiddleCenter, Color.white);
    }

    private void OpenMarket()
    {
        if (_desktop == null || !_desktop.gameObject.activeInHierarchy || _phone == null || !_phone.isShowing) return;
        try
        {
            RequestWholesaleStyle();
            if (_panel == null) CreatePanel();
            ApplyLoadedWholesaleStyle();
            RefreshSnapshot(true);
            UpdateOrdersBadge();
            SyncOptions();
            _panel!.transform.SetAsLastSibling();
            _panel.SetActive(true);
            string observation = _snapshot == null
                ? "data=unavailable"
                : $"date={_snapshot.Date:yyyy-MM-dd} rows={_snapshot.Rows.Count}";
            AdvisorPlugin.Logger.LogInfo($"Market opened on phone: {observation}");
        }
        catch (Exception ex) { WarnOnce($"market open failed: {ex.GetType().Name}: {ex.Message}"); CloseMarket(); }
    }

    private void RefreshSnapshot(bool resetScroll)
    {
        AdvisorSnapshot? snapshot = null;
        try { snapshot = AdvisorData.Capture(); }
        catch (Exception ex) { WarnOnce($"market data unavailable: {ex.GetType().Name}: {ex.Message}"); }
        _snapshot = snapshot;
        _nextCaptureRetry = Time.unscaledTime + 2f;
        if (snapshot != null && _marketFilter != null)
        {
            bool exists = false;
            foreach (AdvisorListing row in snapshot.Rows)
                if (row.Market == _marketFilter && (_vendorFilter == null || row.VendorId == _vendorFilter))
                { exists = true; break; }
            if (!exists) { _marketFilter = null; _vendorFilter = null; _filterName = "All markets"; }
        }
        RenderListings(resetScroll);
        if (_filterMenu != null && _filterMenu.activeSelf) BuildFilters();
    }

    private void ToggleFilters()
    {
        if (_filterMenu == null) return;
        bool show = !_filterMenu.activeSelf;
        if (show) BuildFilters();
        _filterMenu.SetActive(show);
        if (show) _filterMenu.transform.SetAsLastSibling();
    }

    private void BuildFilters()
    {
        if (_filterContent == null) return;
        ClearChildren(_filterContent);
        int index = 0;
        AddFilter(ref index, "All markets", null, null);
        AddFilter(ref index, "Clothing", AdvisorMarket.Clothing, null);
        AddFilter(ref index, "Electronics", AdvisorMarket.Electronics, null);
        HashSet<(AdvisorMarket, int)> seen = new();
        if (_snapshot != null)
        {
            foreach (AdvisorListing row in _snapshot.Rows)
            {
                if (!seen.Add((row.Market, row.VendorId))) continue;
                AddFilter(ref index, row.VendorName, row.Market, row.VendorId);
            }
        }
        _filterContent.sizeDelta = new Vector2(0, index * FilterHeight);
        if (_filterScroll != null) _filterScroll.verticalNormalizedPosition = 1f;
    }

    [HideFromIl2Cpp]
    private void AddFilter(ref int index, string label, AdvisorMarket? market, int? vendor)
    {
        AddListItem(_filterContent!, "Filter", index++, FilterHeight, label, (UnityAction)(() =>
        {
            _marketFilter = market; _vendorFilter = vendor; _filterName = label;
            if (_filterMenu != null) _filterMenu.SetActive(false);
            RenderListings(true);
        }));
    }

    [HideFromIl2Cpp]
    private void AddListItem(RectTransform content, string name, int index, float height, string value, UnityAction? action)
    {
        GameObject item = CreateListRow(content, name + index, index, height);
        Image background = ImageBox(item.transform, "Background", 0, 0, 1, 1, new Color(.15f, .14f, .125f, 1));
        Text label = TextBox(item.transform, "Text", .025f, .03f, .975f, .97f, value, _font,
            action == null ? 18 : 17, TextAnchor.MiddleLeft, new Color(.92f, .89f, .82f, 1));
        label.resizeTextMinSize = 12;
        if (action != null) AddButton(background, action);
    }

    private static void ClearChildren(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform child = parent.GetChild(i);
            child.gameObject.SetActive(false);
            child.SetParent(null, false);
            Object.Destroy(child.gameObject);
        }
    }

    [HideFromIl2Cpp]
    private static ScrollRect CreateScroll(Transform parent, string name, float left, float bottom, float right, float top,
        out RectTransform content)
    {
        GameObject root = NewRect(name, parent);
        Stretch(RectOf(root)!, left, bottom, right, top);
        Image hit = ImageBox(root.transform, "Hit", 0, 0, 1, 1, new Color(.10f, .095f, .09f, 1));
        hit.raycastTarget = true;
        GameObject viewport = NewRect("Viewport", root.transform);
        RectTransform viewportRect = RectOf(viewport)!;
        Stretch(viewportRect, 0, 0, 1, 1);
        viewport.AddComponent(Il2CppType.Of<RectMask2D>());
        GameObject body = NewRect("Content", viewport.transform);
        content = RectOf(body)!;
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(.5f, 1); content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0, 0);
        ScrollRect scroll = new(root.AddComponent(Il2CppType.Of<ScrollRect>()).Pointer);
        scroll.viewport = viewportRect; scroll.content = content;
        scroll.horizontal = false; scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 35f;
        return scroll;
    }

    private void SyncOptions()
    {
        if (_pinLabel != null) SetOptionState(_pinLabel, AdvisorPlugin.PinToHud.Value);
        if (_reminderLabel != null) SetOptionState(_reminderLabel, AdvisorPlugin.DailyReminder.Value);
    }

    private void ToggleHud()
    {
        AdvisorPlugin.PinToHud.Value = !AdvisorPlugin.PinToHud.Value;
        SyncOptions();
    }

    private void ToggleReminder()
    {
        AdvisorPlugin.DailyReminder.Value = !AdvisorPlugin.DailyReminder.Value;
        SyncOptions();
    }

    private void CloseMarket()
    {
        if (_filterMenu != null) _filterMenu.SetActive(false);
        if (_panel != null) _panel.SetActive(false);
        ResetOrderPages();
    }
    private void RemoveUi()
    {
        if (_panel != null) { _panel.SetActive(false); Object.Destroy(_panel); }
        RemoveShortcut();
        ClearPanelFields();
        _snapshot = null;
        _phone = null; _desktop = null;
    }

    private void ClearPanelFields()
    {
        _panel = null; _date = null; _listContent = null; _filterContent = null; _listScroll = null;
        _filterScroll = null; _filterMenu = null; _filterLabel = null; _font = null;
        _pinLabel = null; _reminderLabel = null;
        _orderView = null;
        _titleArt = null; _backgroundArt = null;
        _panelSeparators.Clear();
        _listingHighlights.Clear();
        ClearOrderPages();
        _styleApplied = false;
    }
    private void WarnOnce(string message)
    {
        if (_warning == message) return;
        _warning = message;
        AdvisorPlugin.Logger.LogWarning("Market: " + message);
    }

    private static readonly Color Gold = new Color32(212, 149, 37, 255);
    internal static GameObject NewRect(string name, Transform parent)
    {
        GameObject go = new(name, new[] { Il2CppType.Of<RectTransform>() });
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return go;
    }
    internal static RectTransform? RectOf(GameObject go)
    {
        Component? c = go.GetComponent(Il2CppType.Of<RectTransform>());
        return c == null ? null : new RectTransform(c.Pointer);
    }
    internal static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
    {
        rect.anchorMin = new Vector2(left, bottom); rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
    internal static Image ImageBox(Transform parent, string name, float l, float b, float r, float t, Color color)
    {
        GameObject go = NewRect(name, parent); Stretch(RectOf(go)!, l, b, r, t);
        go.AddComponent(Il2CppType.Of<CanvasRenderer>());
        Image image = new(go.AddComponent(Il2CppType.Of<Image>()).Pointer);
        image.color = color; image.raycastTarget = false;
        return image;
    }
    internal static Text TextBox(Transform parent, string name, float l, float b, float r, float t, string value, Font? font, int size, TextAnchor align, Color color)
    {
        GameObject go = NewRect(name, parent); Stretch(RectOf(go)!, l, b, r, t);
        go.AddComponent(Il2CppType.Of<CanvasRenderer>());
        Text text = new(go.AddComponent(Il2CppType.Of<Text>()).Pointer);
        text.font = font; text.fontSize = size; text.alignment = align; text.color = color;
        text.raycastTarget = false; text.supportRichText = false; text.resizeTextForBestFit = true; text.resizeTextMinSize = 8; text.resizeTextMaxSize = size; text.text = value;
        return text;
    }
    internal static Font? FindFont(Button button)
    {
        foreach (Component c in button.GetComponentsInChildren(Il2CppType.Of<Text>(), true))
        {
            Text t = new(c.Pointer); if (t.font != null) return t.font;
        }
        var builtin = Resources.GetBuiltinResource(Il2CppType.Of<Font>(), "Arial.ttf");
        return builtin == null ? null : new Font(builtin.Pointer);
    }
    private readonly record struct Bounds2(float Left, float Bottom, float Right, float Top)
    {
        internal float Width => Right - Left; internal float Height => Top - Bottom;
        internal float CenterX => (Left + Right) / 2; internal float CenterY => (Bottom + Top) / 2;
        internal Bounds2 Label => new(Left, Bottom - Height * .28f, Right, Top);
        internal static Bounds2 Centered(float x, float y, float w, float h) => new(x-w/2, y-h/2, x+w/2, y+h/2);
        internal bool Contains(Bounds2 b) => Left <= b.Left && Bottom <= b.Bottom && Right >= b.Right && Top >= b.Top;
        internal bool Overlaps(Bounds2 b) => Left < b.Right && Right > b.Left && Bottom < b.Top && Top > b.Bottom;
    }
    private static bool Fits(Bounds2 candidate, Bounds2 desktop, List<Bounds2> occupied)
    {
        Bounds2 footprint = candidate.Label;
        if (!desktop.Contains(footprint)) return false;
        foreach (Bounds2 other in occupied) if (footprint.Overlaps(other.Label)) return false;
        return true;
    }
    private static Bounds2 RelativeBox(RectTransform parent, RectTransform child)
    {
        Rect r = child.rect;
        Vector3 a = parent.InverseTransformPoint(child.TransformPoint(r.xMin, r.yMin, 0));
        Vector3 b = parent.InverseTransformPoint(child.TransformPoint(r.xMin, r.yMax, 0));
        Vector3 c = parent.InverseTransformPoint(child.TransformPoint(r.xMax, r.yMin, 0));
        Vector3 d = parent.InverseTransformPoint(child.TransformPoint(r.xMax, r.yMax, 0));
        return new Bounds2(Mathf.Min(Mathf.Min(a.x,b.x),Mathf.Min(c.x,d.x)), Mathf.Min(Mathf.Min(a.y,b.y),Mathf.Min(c.y,d.y)),
            Mathf.Max(Mathf.Max(a.x,b.x),Mathf.Max(c.x,d.x)), Mathf.Max(Mathf.Max(a.y,b.y),Mathf.Max(c.y,d.y)));
    }
}
