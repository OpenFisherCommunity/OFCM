using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rf4.Ofcm.BepInEx;

public sealed partial class OfcmOverlayUi : MonoBehaviour
{
    private sealed class ToastView
    {
        public ToastView(string message, float expiresAt)
        {
            Message = message;
            ExpiresAt = expiresAt;
        }

        public string Message { get; }
        public float ExpiresAt { get; }
    }

    private readonly List<ToastView> _toasts = new();
    private OfcmShopPresentation? _shop;
    private OfcmInteractionPresentation? _prompt;
    private float _promptExpiresAt;
    private float _panelExpiresAt;
    private GameObject? _canvasRoot;
    private GameObject? _eventSystemRoot;
    private GameObject? _panelRoot;
    private Text? _panelText;
    private GameObject? _toastRoot;
    private Text? _toastText;
    private RectTransform? _panelTextRect;
    private readonly List<GameObject> _purchaseButtons = new();
    private readonly List<GameObject> _confirmButtons = new();
    private bool _uiFailed;

    internal Action<string, string, int>? ShopPageRequested { get; set; }
    internal Func<OfcmShopPresentation, bool>? ShopIsCurrent { get; set; }
    public Action<string>? PurchaseRequested { get; set; }
    internal Func<string, UnityEngine.Object?>? GearIcon { get; set; }

    public bool IsAvailable => !_uiFailed;
    private bool _cursorOwned;
    private bool _previousCursorVisible;
    private CursorLockMode _previousCursorLockMode;

    // Some IL2CPP references report null constants for Unity enum fields.
    // Use the Unity 2022.3 values to avoid emitting invalid IL.
    private const CursorLockMode FreeCursor = (CursorLockMode)0;
    private const RenderMode OverlayMode = (RenderMode)0;
    private const CanvasScaler.ScaleMode ScaleToScreen = (CanvasScaler.ScaleMode)1;
    private const TextAnchor TopLeft = (TextAnchor)0;
    private const TextAnchor Center = (TextAnchor)4;
    private const HorizontalWrapMode WrapText = (HorizontalWrapMode)0;
    private const VerticalWrapMode ClipText = (VerticalWrapMode)0;

    public void ShowShop(string payloadJson)
    {
        var shop = OfcmUiPresentationParser.ParseShop(payloadJson);
        if (shop is null)
        {
            return;
        }
        ClearMapMenu();
        _shop = shop;
        _panelExpiresAt = Time.realtimeSinceStartup + 30f;
        OwnCursor();
        Refresh();
        RebuildPurchaseButtons();
    }

    internal void RetireDepartedShop()
    {
        if (_shop == null || ShopIsCurrent?.Invoke(_shop) != false) return;
        _shop = null;
        DestroyPurchaseButtons();
        if (_confirm == null && _mapHeading == null) ReleaseCursor();
        Refresh();
    }

    private sealed class ConfirmRequest
    {
        public ConfirmRequest(string title, string message, Action onConfirmed, float expiresAt)
        {
            Title = title;
            Message = message;
            OnConfirmed = onConfirmed;
            ExpiresAt = expiresAt;
        }

        public string Title { get; }
        public string Message { get; }
        public Action OnConfirmed { get; }
        public float ExpiresAt { get; }
    }

    private ConfirmRequest? _confirm;

    // 确认面板：用户点"确认"在主线程回调 onConfirmed；超时/取消不回调。
    public void ShowConfirm(string title, string message, Action onConfirmed, float timeoutSeconds)
    {
        ClearMapMenu();
        _confirm = new ConfirmRequest(title, message, onConfirmed, Time.realtimeSinceStartup + timeoutSeconds);
        _panelExpiresAt = Mathf.Max(_panelExpiresAt, _confirm.ExpiresAt);
        OwnCursor();
        Refresh();
        RebuildConfirmButtons();
    }

    private void CloseConfirm(bool runCallback)
    {
        var confirm = _confirm;
        _confirm = null;
        DestroyConfirmButtons();
        if (_shop is null)
        {
            ReleaseCursor();
        }
        if (runCallback)
        {
            try
            {
                confirm?.OnConfirmed.Invoke();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"OFCM confirm callback failed: {exception}");
            }
        }
    }

    private void DestroyConfirmButtons()
    {
        foreach (var button in _confirmButtons)
        {
            button.SetActive(false);
            UnityEngine.Object.Destroy(button);
        }
        _confirmButtons.Clear();
    }

    private void RebuildConfirmButtons()
    {
        DestroyConfirmButtons();
        if (_confirm is null || _panelRoot is null || _panelText is null)
        {
            return;
        }
        var confirm = _confirm;
        _confirmButtons.Add(CreateActionButton(
            _panelRoot, "确认传送", new Vector2(430f, 60f), new Vector2(150f, 44f),
            OverlayAction.Bind(confirm, () => _confirm, () => CloseConfirm(runCallback: true))));
        _confirmButtons.Add(CreateActionButton(
            _panelRoot, "取消", new Vector2(600f, 60f), new Vector2(100f, 44f),
            OverlayAction.Bind(confirm, () => _confirm, () => CloseConfirm(runCallback: false))));
    }

    public void ShowInteractionPrompt(string payloadJson) =>
        ShowInteractionPrompt(OfcmUiPresentationParser.ParseInteraction(payloadJson));

    internal void ShowInteractionPrompt(OfcmInteractionPresentation? prompt)
    {
        if (prompt is null)
        {
            return;
        }
        if (_mapHeading != null) ClosePanel();
        _prompt = prompt;
        _promptExpiresAt = Time.realtimeSinceStartup + (float)prompt.DurationSeconds;
        _panelExpiresAt = Mathf.Max(_panelExpiresAt, _promptExpiresAt);
        Refresh();
    }

    public void ShowNotification(string payloadJson)
    {
        var notification = OfcmUiPresentationParser.ParseNotification(payloadJson);
        if (notification is null)
        {
            return;
        }
        ShowNotification(notification.Message, (float)notification.DurationSeconds);
    }

    public void ShowNotification(string message, float durationSeconds)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }
        durationSeconds = Math.Clamp(durationSeconds, 1, 30);
        _toasts.Add(new ToastView(
            Truncate(message, 512),
            Time.realtimeSinceStartup + durationSeconds));
        while (_toasts.Count > 5)
        {
            _toasts.RemoveAt(0);
        }
        Refresh();
    }

    public void ShowDemo()
    {
        ShowNotification("OFCM overlay preview is active", 8);
        // Display-only demo rows have no purchase key. Real shops can use any ID prefix.
        ShowShop("""
{"shopId":"preview_shop","displayName":"OFCM Preview Shop","data":{"items":[{"displayName":"Preview Float","price":12,"currency":"coin","description":"Local overlay rendering test."},{"displayName":"Preview Rod","price":240,"currency":"coin","description":"No purchase is performed."}]}}
""");
        ShowInteractionPrompt("""
{"mapId":"preview_map","poiId":"preview_dock","kind":"shop","interaction":"ofcm.preview.shop","properties":{"displayName":"Preview Dock","prompt":"OFCM interaction overlay is working"}}
""");
    }

    public void ClearPanels()
    {
        ClosePanel();
        _toasts.Clear();
        HideToast();
    }

    private void OnDestroy()
    {
#if OFCM_RF4_25034
        RestoreStopInput();
#endif
        ReleaseCursor();
        if (_canvasRoot is not null)
        {
            Destroy(_canvasRoot);
            _canvasRoot = null;
        }
        if (_eventSystemRoot is not null)
        {
            Destroy(_eventSystemRoot);
            _eventSystemRoot = null;
        }
    }

    private void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (_prompt is not null && now >= _promptExpiresAt)
        {
            _prompt = null;
        }
        if (_confirm is not null && now >= _confirm.ExpiresAt)
        {
            _confirm = null;
            DestroyConfirmButtons();
        }
        if (_panelExpiresAt > 0f && now >= _panelExpiresAt &&
            (_shop is not null || _prompt is not null || _mapHeading != null))
        {
            ClosePanel();
        }
        _toasts.RemoveAll(toast => now >= toast.ExpiresAt);
        if (_shop is null && _confirm is null && _mapHeading == null)
        {
            ReleaseCursor();
        }
        Refresh();
    }

    private void Refresh()
    {
        if (_uiFailed)
        {
            return;
        }

        try
        {
            EnsureUi();
            if (_canvasRoot is null || _panelText is null || _toastText is null)
            {
                return;
            }

            var lines = new List<string>();
            if (_mapHeading != null) lines.Add(_mapHeading);
            if (_shop is not null)
            {
                lines.Add(_shop.Heading);
                lines.Add($"OFCM shop: {_shop.Id}");
                if (_shop.Items.Count == 0)
                {
                    lines.Add("No item presentation data supplied.");
                }
                else
                {
                    foreach (var item in _shop.Items.Take(8))
                    {
                        lines.Add(_shop.MapId.Length > 0
                            ? $"• {Truncate(item.Title, 36)}   {Truncate(item.Detail.Split('\n')[0], 32)}"
                            : $"• {item.Title}\n  {item.Detail}");
                    }
                }
                lines.Add("Purchase handling is supplied by the Mod or server adapter.");
            }
            if (_prompt is not null)
            {
                if (lines.Count > 0)
                {
                    lines.Add(string.Empty);
                }
                lines.Add(_prompt.Title);
                if (!string.IsNullOrWhiteSpace(_prompt.Detail))
                {
                    lines.Add(_prompt.Detail);
                }
            }
            if (_confirm is not null)
            {
                if (lines.Count > 0)
                {
                    lines.Add(string.Empty);
                }
                lines.Add(_confirm.Title);
                lines.Add(_confirm.Message);
            }

            if (lines.Count > 0 && _panelRoot is not null)
            {
                _panelText.text = string.Join("\n", lines);
                _panelRoot.SetActive(true);
            }
            else
            {
                HidePanel();
            }

            if (_toasts.Count > 0 && _toastRoot is not null)
            {
                _toastText.text = _toasts[^1].Message;
                _toastRoot.SetActive(true);
            }
            else
            {
                HideToast();
            }
        }
        catch (Exception exception)
        {
            _uiFailed = true;
            ClosePanel();
            HideToast();
            Debug.LogWarning($"OFCM native overlay failed: {exception}");
        }
    }

    private void EnsureUi()
    {
        if (_canvasRoot is not null)
        {
            return;
        }

        if (EventSystem.current is null)
        {
            _eventSystemRoot = new GameObject("OFCMEventSystem");
            DontDestroyOnLoad(_eventSystemRoot);
            _eventSystemRoot.AddComponent<EventSystem>();
            _eventSystemRoot.AddComponent<StandaloneInputModule>();
        }
        else
        {
            Debug.Log($"OFCM overlay using existing EventSystem: {EventSystem.current.name}");
        }

        _canvasRoot = new GameObject("OFCMOverlayCanvas");
        _canvasRoot.AddComponent<RectTransform>();
        DontDestroyOnLoad(_canvasRoot);
        var canvas = _canvasRoot.AddComponent<Canvas>();
        canvas.renderMode = OverlayMode;
        canvas.sortingOrder = 32000;
        var scaler = _canvasRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = ScaleToScreen;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        _canvasRoot.AddComponent<GraphicRaycaster>();

        _panelRoot = CreatePanel(
            "OFCMPanel",
            _canvasRoot.transform,
            new Vector2(720f, 500f),
            new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f),
            new Vector2(0f, 0f),
            true,
            out _panelText);
        _toastRoot = CreatePanel(
            "OFCMToast",
            _canvasRoot.transform,
            new Vector2(640f, 86f),
            new Vector2(1f, 1f),
            new Vector2(1f, 1f),
            new Vector2(-20f, -20f),
            false,
            out _toastText);
        _panelTextRect = _panelText.rectTransform;
        _panelTextRect.offsetMin = new Vector2(20f, 170f);
        HidePanel();
        HideToast();

        if (_panelText.font is null || _toastText.font is null)
        {
            throw new InvalidOperationException("No usable built-in UI font was found.");
        }
    }

    private GameObject CreatePanel(
        string name,
        Transform parent,
        Vector2 size,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 anchoredPosition,
        bool withCloseButton,
        out Text text)
    {
        var root = new GameObject(name);
        var rect = root.AddComponent<RectTransform>();
        root.AddComponent<CanvasRenderer>();
        var image = root.AddComponent<Image>();
        root.transform.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = anchorMax;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;

        // Image was added above.
        image.color = new Color(0.035f, 0.055f, 0.08f, 0.94f);
        image.raycastTarget = true;

        var textObject = new GameObject("Text");
        var textRect = textObject.AddComponent<RectTransform>();
        textObject.AddComponent<CanvasRenderer>();
        text = textObject.AddComponent<Text>();
        textObject.transform.SetParent(root.transform, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(20f, 16f);
        textRect.offsetMax = new Vector2(-20f, -16f);
        // Text was added above.
        text.font = LoadFont();
        text.fontSize = 20;
        text.color = Color.white;
        text.alignment = TopLeft;
        text.horizontalOverflow = WrapText;
        text.verticalOverflow = ClipText;
        text.raycastTarget = false;
        if (withCloseButton)
        {
            CreateCloseButton(root, text.font);
        }
        return root;
    }

    private void CreateCloseButton(GameObject panel, Font? font)
    {
        var buttonObject = new GameObject("Close");
        var rect = buttonObject.AddComponent<RectTransform>();
        buttonObject.AddComponent<CanvasRenderer>();
        var image = buttonObject.AddComponent<Image>();
        image.color = new Color(0.18f, 0.32f, 0.46f, 0.96f);
        var button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>(new Action(OnCloseButton)));
        buttonObject.transform.SetParent(panel.transform, false);
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-18f, 16f);
        rect.sizeDelta = new Vector2(110f, 34f);

        var textObject = new GameObject("Label");
        var labelRect = textObject.AddComponent<RectTransform>();
        textObject.AddComponent<CanvasRenderer>();
        var label = textObject.AddComponent<Text>();
        textObject.transform.SetParent(buttonObject.transform, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        label.font = font;
        label.fontSize = 16;
        label.color = Color.white;
        label.alignment = Center;
        label.text = "Close";
        label.raycastTarget = false;
    }

    private void OnCloseButton()
    {
#if OFCM_RF4_25034
        if (_stopOwner != null && !StopInputReady) return;
#endif
        ClosePanel();
    }

    private void ClosePanel()
    {
        _shop = null;
        _prompt = null;
        _confirm = null;
        DestroyConfirmButtons();
        ClearMapMenu();
        DestroyPurchaseButtons();
        HidePanel();
        ReleaseCursor();
    }

    private void RebuildPurchaseButtons()
    {
        DestroyPurchaseButtons();
        if (_panelRoot is null || _shop is null || PurchaseRequested is null)
        {
            return;
        }
        var shop = _shop;
        // A click can arrive after departure but before the scene observer has run.
        Action ForPage(Action action) => OverlayAction.Bind(shop, () => _shop, () =>
        {
            RetireDepartedShop();
            if (_shop == shop) action();
        });

        if (shop.Page > 0) _purchaseButtons.Add(CreateActionButton(_panelRoot, "Previous",
            new Vector2(310, 16), new Vector2(110, 32),
            ForPage(() => ShopPageRequested?.Invoke(shop.MapId, shop.PoiId, shop.Page - 1))));
        if (shop.Page + 1 < shop.Pages) _purchaseButtons.Add(CreateActionButton(_panelRoot, "Next",
            new Vector2(435, 16), new Vector2(110, 32),
            ForPage(() => ShopPageRequested?.Invoke(shop.MapId, shop.PoiId, shop.Page + 1))));
        var items = _shop.Items
            .Where(item => !string.IsNullOrWhiteSpace(item.Id))
            .Take(4)
            .ToList();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var label = $"Buy {item.Title}";
            var button = CreateActionButton(
                _panelRoot,
                label.Length <= 34 ? label : Truncate(label, 31),
                new Vector2(20f, 16f + index * 38f),
                new Vector2(260f, 32f),
                ForPage(() => PurchaseRequested?.Invoke(item.Id)),
                GearIcon?.Invoke(item.IconItemId));
            _purchaseButtons.Add(button);
        }
    }

    private void DestroyPurchaseButtons()
    {
        foreach (var button in _purchaseButtons)
        {
            if (button is not null)
            {
                button.SetActive(false);
                Destroy(button);
            }
        }
        _purchaseButtons.Clear();
    }

    private static GameObject CreateActionButton(
        GameObject panel,
        string labelText,
        Vector2 position,
        Vector2 size,
        Action action,
        UnityEngine.Object? icon = null)
    {
        var buttonObject = new GameObject("Action");
        var rect = buttonObject.AddComponent<RectTransform>();
        buttonObject.AddComponent<CanvasRenderer>();
        var image = buttonObject.AddComponent<Image>();
        image.color = new Color(0.10f, 0.48f, 0.34f, 0.96f);
        var button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(
            Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>(action));
        buttonObject.transform.SetParent(panel.transform, false);
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(0f, 0f);
        rect.pivot = new Vector2(0f, 0f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        var textObject = new GameObject("Label");
        var labelRect = textObject.AddComponent<RectTransform>();
        textObject.AddComponent<CanvasRenderer>();
        var label = textObject.AddComponent<Text>();
        textObject.transform.SetParent(buttonObject.transform, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        if (icon != null)
        {
            var iconObject = new GameObject("GearIcon");
            try
            {
                var iconRect = iconObject.AddComponent<RectTransform>();
                iconRect.SetParent(buttonObject.transform, false);
                iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, 0.5f);
                iconRect.anchoredPosition = new Vector2(18f, 0f);
                iconRect.sizeDelta = new Vector2(26f, 26f);
                iconObject.AddComponent<CanvasRenderer>();
                if (icon is Sprite sprite)
                {
                    var view = iconObject.AddComponent<Image>();
                    view.raycastTarget = false;
                    view.preserveAspect = true;
                    view.sprite = sprite;
                }
                else if (icon is Texture2D texture)
                {
                    var view = iconObject.AddComponent<RawImage>();
                    view.raycastTarget = false;
                    view.texture = texture;
                }
                labelRect.offsetMin = new Vector2(34f, 0f);
            }
            catch (Exception ex)
            {
                Destroy(iconObject);
                Debug.LogWarning($"OFCM icon unavailable: {ex.GetBaseException().Message}");
            }
        }
        label.font = LoadFont();
        label.fontSize = 15;
        label.color = Color.white;
        label.alignment = Center;
        label.supportRichText = false;
        label.text = labelText;
        label.raycastTarget = false;
        return buttonObject;
    }

    private static Font? LoadFont()
    {
        Font? font = null;
        try
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
        catch
        {
            // Fall through to loaded fonts.
        }
        font ??= Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault();
        return font;
    }

    private void HidePanel()
    {
        if (_panelRoot is not null)
        {
            _panelRoot.SetActive(false);
        }
    }

    private void HideToast()
    {
        if (_toastRoot is not null)
        {
            _toastRoot.SetActive(false);
        }
    }

    private void OwnCursor()
    {
        if (_cursorOwned)
        {
            return;
        }
        _previousCursorLockMode = Cursor.lockState;
#if OFCM_RF4_25034
        _previousCursorVisible = Cursor.visible;
#else
        _previousCursorVisible = _previousCursorLockMode == FreeCursor;
#endif
        Cursor.visible = true;
        Cursor.lockState = FreeCursor;
        _cursorOwned = true;
    }

    private void ReleaseCursor()
    {
        if (!_cursorOwned)
        {
            return;
        }
        Cursor.visible = _previousCursorVisible;
        Cursor.lockState = _previousCursorLockMode;
        _cursorOwned = false;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}



