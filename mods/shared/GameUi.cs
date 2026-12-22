using System;
using HarmonyLib;
using UnhollowerRuntimeLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Compiled into each mod that needs it (see build.sh), so every mod stays a single DLL.
namespace TaleUi
{
    /// <summary>
    /// One modal window drawn with sprites, fonts and labels the game already ships (loaded at runtime, nothing bundled),
    /// at fixed top-left based coordinates in the game's 1920x1080 UI space.
    /// </summary>
    internal static class Window
    {
        internal const float Width = 1540f, Height = 829f;
        private const int SortingOrder = 9990; // above every UILayer.UI panel, below UILayer.UITop (10000) and toasts (10300)

        private static GameObject _root;
        private static Action _onCloseRequest;
        private static int _pollFrame = -1, _closedFrame = -1;
        private static bool _focused, _wasFocused;

        internal static InputField Search;
        internal static bool IsOpen => _root != null;

        /// <summary>Opens the paper window over a game panel. onCloseRequest runs for X, Esc and right click.</summary>
        internal static Transform Open(GameObject host, string title, string subtitle, Action onCloseRequest)
        {
            Close();
            Ui.LoadFonts(host);
            _onCloseRequest = onCloseRequest;
            _focused = _wasFocused = false;

            _root = Ui.Node("__ModWindow", host.transform);
            Ui.Stretch(_root);
            _root.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
            // Game panels contain nested canvases and effects that would draw through a plain child.
            var canvas = _root.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            MatchHostCanvas(canvas, host);
            canvas.sortingOrder = SortingOrder;
            _root.AddComponent<GraphicRaycaster>();
            _root.transform.SetAsLastSibling();

            var panelGo = Ui.Node("Panel", _root.transform);
            var rt = panelGo.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(Width, Height); // visible paper; the sprite's drop shadow extends beyond it
            var panel = panelGo.transform;
            Ui.SpriteImage(panel, "Bg", Ui.BigSprite("Texture/BG/huodebg"), 0f, 0f, 1584f, 944f, new Color(0.75f, 0.73f, 0.70f, 1f));
            Ui.AtlasImage(panel, "TitleBg", "Common", "titlebg", 26f, 16f, 330f, 78f);
            Ui.Label(panel, title, 36f, 16f, 300f, 74f, 32, Ui.Paper, TextAnchor.MiddleCenter).font = Ui.TitleFont;
            Ui.Label(panel, subtitle, 372f, 22f, 1040f, 64f, 18, Ui.DimInk, TextAnchor.MiddleLeft);
            Ui.Clickable(Ui.AtlasImage(panel, "Close", "Common", "tuichu", 1452f, 24f, 59f, 59f), "Close", onCloseRequest);
            return panel;
        }

        internal static void Close()
        {
            if (_root != null)
            {
                _closedFrame = Time.frameCount;
                UnityEngine.Object.Destroy(_root);
            }
            _root = null;
            _onCloseRequest = null;
            Search = null;
        }

        /// <summary>
        /// The game polls its hotkeys with Input.GetKeyDown no matter which input field has focus, so typing in a search box
        /// opens other panels. Called in place of those pollers: true = the window owns the keyboard this frame.
        /// Also turns Esc / right click into a close request for the window only, not for the panel behind it.
        /// </summary>
        internal static bool CaptureKeys()
        {
            int frame = Time.frameCount;
            if (_root == null) return _closedFrame == frame;
            if (_pollFrame == frame) return true;
            _pollFrame = frame;
            _wasFocused = _focused;
            _focused = Search != null && Search.isFocused;
            bool esc = Input.GetKeyDown(KeyCode.Escape) && !_focused && !_wasFocused; // while typing, Esc only leaves the box
            if (esc || Input.GetKeyUp(KeyCode.Mouse1)) Ui.Safe("close", _onCloseRequest)();
            return true;
        }

        // A nested Canvas is culled by its own GameObject layer. new GameObject() is on Default, which the UI camera does not
        // render: the window would be invisible and, never being drawn, not even receive clicks. So take the layer from the
        // canvas hosting the panel, and the topmost sorting layer used by the panel's canvases.
        private static void MatchHostCanvas(Canvas canvas, GameObject host)
        {
            var type = Il2CppType.Of<Canvas>();
            var parents = host.GetComponentsInParent(type, true); // nearest first, includes the panel itself
            for (int i = 0; i < parents.Length; i++) RaiseSortingLayer(canvas, parents[i].Cast<Canvas>());
            canvas.gameObject.layer = parents.Length > 0 ? parents[0].gameObject.layer : host.layer;
            var children = host.GetComponentsInChildren(type, true);
            for (int i = 0; i < children.Length; i++) RaiseSortingLayer(canvas, children[i].Cast<Canvas>());
        }

        private static void RaiseSortingLayer(Canvas canvas, Canvas other)
        {
            if (SortingLayer.GetLayerValueFromID(other.sortingLayerID) > SortingLayer.GetLayerValueFromID(canvas.sortingLayerID))
                canvas.sortingLayerID = other.sortingLayerID;
        }
    }

    internal static class Ui
    {
        internal static readonly Color Ink = new Color(0.16f, 0.15f, 0.14f, 1f);
        internal static readonly Color DimInk = new Color(0.41f, 0.39f, 0.37f, 1f);
        internal static readonly Color Paper = new Color(0.94f, 0.91f, 0.84f, 1f);
        internal static readonly Color RedInk = new Color(0.62f, 0.13f, 0.10f, 1f);

        internal static Action<string> LogWarning = _ => { };
        internal static Font BodyFont, TitleFont;

        // Fonts are taken from the host panel; call again per window, scene changes may have unloaded them.
        internal static void LoadFonts(GameObject host)
        {
            BodyFont = TitleFont = null;
            var texts = host.GetComponentsInChildren(Il2CppType.Of<Text>(), true);
            for (int i = 0; i < texts.Length && (BodyFont == null || TitleFont == null); i++)
            {
                var f = texts[i].Cast<Text>().font;
                if (f == null) continue;
                if (f.name == "cuti") TitleFont = f; // brush font used for the game's panel titles
                else if (BodyFont == null) BodyFont = f;
            }
            if (BodyFont == null) BodyFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (TitleFont == null) TitleFont = BodyFont;
        }

        internal static string StripTags(string s) =>
            System.Text.RegularExpressions.Regex.Replace(s ?? string.Empty, "<[^>]*>", string.Empty).Trim();

        // --- Images ---

        internal static Sprite BigSprite(string path) => Resources.Load(path, Il2CppType.Of<Sprite>())?.TryCast<Sprite>();

        internal static Image AtlasImage(Transform parent, string name, string atlas, string sprite, float x, float y, float w, float h)
        {
            var s = SpriteTool.GetSprite(atlas, sprite);
            if (s == null) LogWarning($"sprite {atlas}/{sprite} not found");
            return SpriteImage(parent, name, s, x, y, w, h, new Color(0.80f, 0.78f, 0.74f, 1f));
        }

        internal static Image SpriteImage(Transform parent, string name, Sprite sprite, float x, float y, float w, float h, Color fallback)
        {
            var img = Box(parent, name, x, y, w, h, sprite == null ? fallback : Color.white);
            if (sprite == null) return img;
            img.sprite = sprite;
            var b = sprite.border;
            if (b.x + b.y + b.z + b.w > 0f) img.type = Image.Type.Sliced;
            return img;
        }

        internal static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var go = Node(name, parent);
            Place(go, x, y, w, h);
            var img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>Ink-framed paper card.</summary>
        internal static Image Card(Transform parent, string name, float x, float y, float w, float h) =>
            AtlasImage(parent, name, "FateFeatureCommon", "gaimingqiyunbg", x, y, w, h);

        /// <summary>Gold selection frame around a w x h parent.</summary>
        internal static GameObject Highlight(Transform parent, float w, float h) =>
            AtlasImage(parent, "Mark", "Common", "daohaodi_3", -6f, -6f, w + 12f, h + 12f).gameObject;

        // --- Text ---

        internal static Text Label(Transform parent, string content, float x, float y, float w, float h, int size, Color color, TextAnchor align)
        {
            var go = Node("Text", parent);
            Place(go, x, y, w, h);
            var t = go.AddComponent<Text>();
            t.font = BodyFont;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = content;
            return t;
        }

        /// <summary>Rich text label that shrinks long text to fit the box.</summary>
        internal static Text FitLabel(Transform parent, string content, float x, float y, float w, float h, int size, TextAnchor align)
        {
            var t = Label(parent, content, x, y, w, h, size, Ink, align);
            t.supportRichText = true;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 12;
            t.resizeTextMaxSize = size;
            return t;
        }

        // --- Controls ---

        internal static Button Clickable(Image img, string what, Action onClick)
        {
            img.raycastTarget = true;
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var c = btn.colors;
            c.highlightedColor = new Color(0.86f, 0.83f, 0.76f, 1f);
            c.pressedColor = new Color(0.72f, 0.69f, 0.62f, 1f);
            c.selectedColor = Color.white;
            c.disabledColor = new Color(1f, 1f, 1f, 0.35f);
            btn.colors = c;
            btn.onClick.AddListener(Safe(what, onClick));
            return btn;
        }

        internal static Button PaperButton(Transform parent, string label, float x, float y, float w, float h, int size, Color color, Action onClick)
        {
            var bg = AtlasImage(parent, label, "Common", "renwuzhongleifaguang1", x, y, w, h);
            Label(bg.transform, label, 0f, 0f, w, h, size, color, TextAnchor.MiddleCenter);
            return Clickable(bg, label, onClick);
        }

        /// <summary>Adds the button that opens a mod's window to the top center of a game panel, once.</summary>
        internal static void EntryButton(GameObject host, string name, string label, Action onClick)
        {
            if (host.transform.Find(name) != null) return;
            LoadFonts(host);
            var btn = PaperButton(host.transform, label, 0f, 0f, 240f, 84f, 24, Ink, onClick);
            btn.gameObject.name = name;
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -6f);
        }

        internal static Button SmallButton(Transform parent, string label, float x, float y, float w, float h, Action onClick)
        {
            var bg = AtlasImage(parent, label, "Common", "jingjiebg", x, y, w, h);
            Label(bg.transform, label, 0f, 0f, w, h, 18, Ink, TextAnchor.MiddleCenter);
            return Clickable(bg, label, onClick);
        }

        /// <summary>
        /// Borderless list row: hairline below, tint on hover. Contents go on the returned image; the caller sets position and height.
        /// </summary>
        internal static Image Row(Transform parent, string name, float w, float h, bool selected, Action onClick)
        {
            var row = Box(parent, name, 0f, 0f, w, h, Color.white);
            var line = Box(row.transform, "Line", 0f, 0f, 0f, 0f, new Color(0.16f, 0.15f, 0.14f, 0.18f)).GetComponent<RectTransform>();
            line.anchorMin = line.pivot = Vector2.zero;
            line.anchorMax = new Vector2(1f, 0f);
            line.sizeDelta = new Vector2(0f, 1f);
            SetRowSelected(Clickable(row, name, onClick), selected);
            return row;
        }

        internal static void SetRowSelected(Button row, bool selected)
        {
            var c = row.colors;
            c.normalColor = c.selectedColor = new Color(0.60f, 0.43f, 0.12f, selected ? 0.30f : 0f);
            c.highlightedColor = new Color(0.60f, 0.43f, 0.12f, selected ? 0.36f : 0.14f);
            c.pressedColor = new Color(0.60f, 0.43f, 0.12f, 0.42f);
            c.disabledColor = Color.clear;
            c.fadeDuration = 0f; // a new row would otherwise fade in from the image's white
            row.colors = c;
        }

        /// <summary>Opaque tint for a row that is being dragged over others; undone by SetRowSelected.</summary>
        internal static void SetRowDragged(Button row)
        {
            var c = row.colors;
            c.normalColor = c.selectedColor = c.highlightedColor = c.pressedColor = new Color(0.80f, 0.71f, 0.54f, 1f);
            row.colors = c;
        }

        /// <summary>Left-button drag on a control inside a scroll list. The list keeps the mouse wheel but no longer pans by dragging.</summary>
        internal static void Draggable(GameObject go, ScrollRect list, Action<PointerEventData> onBegin, Action onEnd)
        {
            try
            {
                var trigger = go.AddComponent<EventTrigger>();
                Listen(trigger, EventTriggerType.BeginDrag, e =>
                {
                    if (e.button == PointerEventData.InputButton.Left) onBegin(e);
                });
                Listen(trigger, EventTriggerType.EndDrag, _ => onEnd());
                Listen(trigger, EventTriggerType.Scroll, e => list.OnScroll(e)); // EventTrigger swallows the wheel otherwise
            }
            catch (Exception ex)
            {
                LogWarning($"dragging disabled: {ex}");
            }
        }

        private static void Listen(EventTrigger trigger, EventTriggerType type, Action<PointerEventData> handler)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener((Action<BaseEventData>)(e => Safe(type.ToString(), () => handler(e.Cast<PointerEventData>()))()));
            trigger.triggers.Add(entry);
        }

        /// <summary>Mouse position from the top-left corner of a node with a top-left pivot, y down.</summary>
        internal static Vector2 MouseIn(RectTransform rt, Camera camera)
        {
            var mouse = Input.mousePosition;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, new Vector2(mouse.x, mouse.y), camera, out Vector2 local);
            return new Vector2(local.x, -local.y);
        }

        internal static InputField SearchBox(Transform parent, string placeholder, float x, float y, float w, float h, Action onChanged)
        {
            var box = AtlasImage(parent, "Search", "Common", "jingjiebg", x, y, w, h);
            box.raycastTarget = true;
            var text = Label(box.transform, string.Empty, 16f, 2f, w - 32f, h - 4f, 18, Ink, TextAnchor.MiddleLeft);
            text.supportRichText = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var input = box.gameObject.AddComponent<InputField>();
            input.targetGraphic = box;
            input.textComponent = text;
            input.placeholder = Label(box.transform, placeholder, 16f, 2f, w - 32f, h - 4f, 18, new Color(0.51f, 0.49f, 0.46f, 1f), TextAnchor.MiddleLeft);
            input.customCaretColor = true;
            input.caretColor = Ink;
            input.selectionColor = new Color(0.72f, 0.58f, 0.30f, 0.5f);
            var changed = Safe("search", onChanged);
            input.onValueChanged.AddListener((Action<string>)(_ => changed()));
            return input;
        }

        /// <summary>Vertical scroll area with the game's gold scrollbar on its right; position children in ScrollRect.content.</summary>
        internal static ScrollRect ScrollList(Transform parent, float x, float y, float w, float h)
        {
            var view = Box(parent, "List", x, y, w, h, Color.clear);
            view.raycastTarget = true; // drag / wheel target
            view.gameObject.AddComponent<RectMask2D>();
            var content = Node("Content", view.transform);
            Place(content, 0f, 0f, w, h);

            var track = AtlasImage(parent, "Bar", "Common", "ladongtiaodi", x + w + 5f, y, 6f, h);
            track.raycastTarget = true;
            var handle = AtlasImage(track.transform, "Handle", "Common", "ladongtiao", 0f, 0f, 11f, 90f);
            handle.raycastTarget = true;
            var hrt = Stretch(handle.gameObject);
            hrt.offsetMin = new Vector2(-3f, 0f);
            hrt.offsetMax = new Vector2(3f, 0f);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = hrt;
            bar.targetGraphic = handle;

            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view.GetComponent<RectTransform>();
            scroll.content = content.GetComponent<RectTransform>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 45f;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return scroll;
        }

        /// <summary>Sets the content height and scrolls to offset (clamped).</summary>
        internal static void SetScroll(ScrollRect scroll, float contentHeight, float offset)
        {
            float view = scroll.viewport.sizeDelta.y;
            contentHeight = Mathf.Max(view, contentHeight);
            scroll.StopMovement();
            scroll.content.sizeDelta = new Vector2(scroll.content.sizeDelta.x, contentHeight);
            scroll.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(offset, 0f, contentHeight - view));
        }

        internal static Slider HSlider(Transform parent, float x, float y, float w, float min, float max, Action<float> onChanged)
        {
            var hit = Box(parent, "Slider", x, y, w, 28f, Color.clear);
            hit.raycastTarget = true;
            AtlasImage(hit.transform, "Track", "Common", "ladongtiaodiheng", 0f, 10f, w, 8f);
            var area = Stretch(Node("Area", hit.transform));
            area.offsetMin = new Vector2(22f, 4f);
            area.offsetMax = new Vector2(-22f, -4f);
            var handle = AtlasImage(area, "Handle", "Common", "ladongtiaoheng", 0f, 0f, 44f, 20f);
            handle.raycastTarget = true;
            var hrt = handle.GetComponent<RectTransform>();
            hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.anchoredPosition = Vector2.zero;
            hrt.sizeDelta = new Vector2(44f, 0f); // the Slider drives the anchors

            var slider = hit.gameObject.AddComponent<Slider>();
            slider.targetGraphic = handle;
            slider.handleRect = hrt;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = true;
            slider.onValueChanged.AddListener(onChanged);
            return slider;
        }

        // Exceptions thrown inside an Il2Cpp delegate are swallowed silently; surface them.
        internal static Action Safe(string what, Action a) => () =>
        {
            try { a?.Invoke(); }
            catch (Exception ex)
            {
                LogWarning($"{what} failed: {ex}");
                UITipItem.AddTip("操作失败，详见 MelonLoader 日志", 2f);
            }
        };

        // --- Nodes ---

        internal static GameObject Node(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            go.layer = parent.gameObject.layer;
            return go;
        }

        /// <summary>Top-left based coordinates, y down.</summary>
        internal static void Place(GameObject go, float x, float y, float w, float h)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.localScale = Vector3.one;
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        internal static RectTransform Stretch(GameObject go)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        internal static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i).gameObject;
                child.SetActive(false); // Destroy is deferred to the end of the frame
                UnityEngine.Object.Destroy(child);
            }
        }
    }

    // World map hotkeys (skills, breakthrough, bag, next month, ...).
    [HarmonyPatch(typeof(MapWorldMgr), nameof(MapWorldMgr.FastKey))]
    internal static class Patch_MapWorldMgr_FastKey
    {
        private static bool Prefix() => !Window.CaptureKeys();
    }

    // Esc / right click closing of the game's own panels.
    [HarmonyPatch(typeof(UIFastClose), nameof(UIFastClose.LateUpdate))]
    internal static class Patch_UIFastClose_LateUpdate
    {
        private static bool Prefix() => !Window.CaptureKeys();
    }
}
