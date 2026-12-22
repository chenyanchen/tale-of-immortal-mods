using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using MelonLoader;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using GradeData = DataWorld.World.PlayerLogData.GradeData;

[assembly: MelonInfo(typeof(FateEditor.FateEditorMod), "FateEditor", "1.1.0", "chenyanchen")]

namespace FateEditor
{
    public class FateEditorMod : MelonMod
    {
        internal static MelonLogger.Instance Log;

        public override void OnApplicationStart()
        {
            Log = LoggerInstance;
            Log.Msg("Loaded (逆天改命 panel: button to replace/add/remove the fate of any reached grade).");
        }
    }

    // Each breakthrough grade owns one 逆天改命 slot: g.data.world.playerLog.upGrade[grade].luck (0 = empty, which the
    // game's own 逆天改命 panel already handles). Mirrors the built-in GM command shezhinitiangaiming: delete the old luck,
    // write the slot, then UnitActionLuckAdd with fateFeatureGrade = slot grade (its OnCreate also swaps out lower levels
    // of the same upgrade chain, e.g. 小跟屁虫 -> 中跟屁虫).
    internal static class FateOps
    {
        internal const int FirstGrade = 2; // 筑基: the first breakthrough that grants a 逆天改命

        internal static WorldUnitBase Player => g.world?.playerUnit;

        internal static int CurrentGrade => Player?.data?.dynUnitData?.GetGrade() ?? 0;

        internal static string GradeName(int grade) => GameTool.LS("role_grade_name" + grade);

        internal static int GetSlot(int grade)
        {
            var up = g.data?.world?.playerLog?.upGrade;
            return up != null && up.ContainsKey(grade) ? up[grade].luck : 0;
        }

        internal static void SetSlot(int grade, int luckId)
        {
            var unit = Player;
            var up = g.data.world.playerLog.upGrade;
            int old = GetSlot(grade);
            if (old != 0)
            {
                var luck = unit.GetLuck(old);
                if (luck != null) unit.CreateAction(new UnitActionLuckDel(luck), false);
            }

            GradeData slot;
            if (up.ContainsKey(grade)) slot = up[grade];
            else
            {
                slot = new GradeData { quality = 1 }; // same default as the GM command
                up[grade] = slot;
            }
            slot.luck = luckId;

            if (luckId != 0)
            {
                var add = new UnitActionLuckAdd(luckId) { fateFeatureGrade = grade };
                unit.CreateAction(add, false);
            }
        }

        // The breakthrough roll's own pool (grade range, conditions, mutex groups, upgrade chains), ignoring the slot's
        // current fate so it does not block its own replacement; minus never-rolled (weight 0) and already-owned entries.
        internal static List<ConfFateFeatureItem> Candidates(int grade)
        {
            var unit = Player;
            var result = new List<ConfFateFeatureItem>();
            int cur = GetSlot(grade);
            var ignore = new Il2CppSystem.Collections.Generic.List<int>();
            if (cur != 0) ignore.Add(cur);

            var items = g.conf.fateFeature.GetItems(unit, grade, ignore);
            if (items == null) return result;
            var seen = new HashSet<int>();
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it == null || !seen.Add(it.id) || it.id == cur) continue;
                if (it.weightBase + it.weightQuility <= 0) continue;
                if (unit.GetLuck(it.id) != null) continue;
                if (g.conf.roleCreateFeature.GetItem(it.id) == null) continue;
                result.Add(it);
            }
            return result;
        }

        internal static string Name(int luckId)
        {
            var conf = g.conf.roleCreateFeature.GetItem(luckId);
            return conf == null ? luckId.ToString() : GameTool.LS(conf.name);
        }

        internal static int Level(int luckId) => g.conf.roleCreateFeature.GetItem(luckId)?.level ?? 0;

        // The ink illustration shown by the game's breakthrough event; null for the few entries without one.
        internal static Sprite Illustration(int luckId)
        {
            string picture = g.conf.fateFeature.GetItem(luckId)?.picture;
            return string.IsNullOrEmpty(picture) || picture == "0" ? null : FatePanel.BigSprite("Texture/Fortuitous/" + picture);
        }

        // Effect text in TextMeshPro markup, built the way the game's own "pick a new 逆天改命" dialog does it.
        internal static string Tips(int luckId)
        {
            var conf = g.conf.roleCreateFeature.GetItem(luckId);
            if (conf == null) return string.Empty;
            try
            {
                var data = Player?.GetLuck(luckId)?.luckData
                    ?? new DataUnit.LuckData { id = luckId, duration = ConfRoleCreateFeatureEx.duration(conf) };
                return ConfRoleCreateFeatureEx.tips(conf, Player, data, 1) ?? string.Empty; // 1 = colors for paper background
            }
            catch (Exception ex)
            {
                FateEditorMod.Log?.Warning($"tips({luckId}) failed: {ex.Message}");
                return GameTool.LS(conf.tips);
            }
        }

        internal static string PlainText(string s) =>
            Regex.Replace(s ?? string.Empty, "<[^>]*>", string.Empty).Replace("\\n", " ").Trim();
    }

    // Look and layout: everything is drawn with sprites, fonts and illustrations the game already ships (loaded at runtime,
    // nothing is bundled), at fixed coordinates in the game's 1920x1080 UI space. Left: one card per reached grade.
    // Middle: searchable candidates. Right: illustration + full text of the selection, and the confirm button.
    internal static class FatePanel
    {
        private const string ButtonName = "__FateModButton";
        private const string ModalName = "__FateModModal";
        private const int SortingOrder = 9990; // above every UILayer.UI panel, below UILayer.UITop (10000) and toasts (10300)
        private const float SlotStep = 74f, RowStep = 90f, RowHeight = 84f, ListWidth = 664f, ListHeight = 630f;

        private static readonly Color Ink = new Color(0.16f, 0.15f, 0.14f, 1f);
        private static readonly Color DimInk = new Color(0.41f, 0.39f, 0.37f, 1f);
        private static readonly Color Paper = new Color(0.94f, 0.91f, 0.84f, 1f);
        // 逆天改命 tiers are RoleCreateFeature.level 4 / 5 / 6.
        private static readonly KeyValuePair<string, int>[] Tiers =
        {
            new KeyValuePair<string, int>("全部", 0), new KeyValuePair<string, int>("入门", 4),
            new KeyValuePair<string, int>("进阶", 5), new KeyValuePair<string, int>("精通", 6),
        };

        private class Row
        {
            public GameObject Go;
            public int Id;
            public int Level;
            public string Search;
        }

        private static UIFateFeature _ui;
        private static GameObject _modal;
        private static Font _font, _titleFont;
        private static GameObject _richTextProto; // the game's own TextMeshPro description label (renders <sprite> value icons)

        private static Transform _panel, _slots, _content, _detail, _tabs;
        private static RectTransform _contentRt;
        private static GameObject _rowMark;
        private static ScrollRect _scroll;
        private static InputField _search;
        private static Text _count;
        private static readonly List<Row> _rows = new List<Row>();
        private static int _grade, _tier;

        private static int _pollFrame = -1, _closedFrame = -1;
        private static bool _focused, _wasFocused;

        // --- Lifecycle ---

        internal static void OnUpdateUI(UIFateFeature ui)
        {
            if (ui == null) return;
            _ui = ui;
            try
            {
                if (ui.transform.Find(ButtonName) != null) return;
                LoadFonts(ui);
                var btn = PaperButton(ui.transform, ButtonName, "修改逆天改命", 0f, 0f, 240f, 84f, 24, Ink, Open);
                var rt = btn.GetComponent<RectTransform>();
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -6f);
            }
            catch (Exception ex)
            {
                FateEditorMod.Log?.Error($"OnUpdateUI failed: {ex}");
            }
        }

        internal static void OnDestroyUI(UIFateFeature ui)
        {
            if (_ui != ui) return;
            Close();
            _ui = null;
        }

        internal static void Close()
        {
            if (_modal != null) UnityEngine.Object.Destroy(_modal);
            _modal = null;
            _search = null;
            _rows.Clear();
        }

        // The game polls its hotkeys with Input.GetKeyDown no matter which input field has focus, so typing "x" in the search
        // box opened the skill panel. Called in place of those pollers: true = the modal owns the keyboard this frame.
        // Also handles Esc / right click, which must close only the modal and not the 逆天改命 panel behind it.
        internal static bool CaptureKeys()
        {
            int frame = Time.frameCount;
            if (_modal == null) return _closedFrame == frame;
            if (_pollFrame == frame) return true;
            _pollFrame = frame;
            _wasFocused = _focused;
            _focused = _search != null && _search.isFocused;
            bool esc = Input.GetKeyDown(KeyCode.Escape) && !_focused && !_wasFocused; // while typing, Esc only leaves the box
            if (esc || Input.GetKeyUp(KeyCode.Mouse1))
            {
                _closedFrame = frame;
                Close();
            }
            return true;
        }

        // --- Modal ---

        private static void Open()
        {
            Close();
            if (_ui == null) return;
            LoadFonts(_ui); // scene changes may have unloaded them
            _focused = _wasFocused = false;

            _modal = NewNode(ModalName, _ui.transform);
            Stretch(_modal);
            _modal.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.6f);
            // The fate panel has nested canvases / effects (figure, 金丹 list) that would draw through a plain child.
            var canvas = _modal.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            MatchHostCanvas(canvas);
            canvas.sortingOrder = SortingOrder;
            _modal.AddComponent<GraphicRaycaster>();
            _modal.transform.SetAsLastSibling();

            var panel = NewNode("Panel", _modal.transform);
            var prt = panel.GetComponent<RectTransform>();
            prt.anchorMin = prt.anchorMax = prt.pivot = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(1540f, 829f); // visible paper; the sprite's drop shadow extends beyond it
            _panel = panel.transform;

            SpriteImage(_panel, "Bg", BigSprite("Texture/BG/huodebg"), 0f, 0f, 1584f, 944f, new Color(0.75f, 0.73f, 0.70f, 1f));
            AtlasImage(_panel, "TitleBg", "Common", "titlebg", 26f, 16f, 330f, 78f);
            Label(_panel, "修改逆天改命", 36f, 16f, 300f, 74f, 32, Paper, TextAnchor.MiddleCenter).font = _titleFont;
            Label(_panel, "每个已达到的境界各有一条，可选范围与原版突破时相同", 372f, 22f, 900f, 64f, 18, DimInk, TextAnchor.MiddleLeft);
            Clickable(AtlasImage(_panel, "Close", "Common", "tuichu", 1452f, 24f, 59f, 59f), "Close", Close);

            int top = FateOps.CurrentGrade;
            if (top < FateOps.FirstGrade)
            {
                Label(_panel, "尚未突破至筑基，暂无逆天改命", 0f, 112f, 1540f, 600f, 26, DimInk, TextAnchor.MiddleCenter);
                return;
            }

            _slots = Group("Slots", 0f, 0f);
            BuildToolbar();
            BuildList();
            _detail = Group("Detail", 1062f, 112f);

            _tier = 0;
            SelectGrade(_grade >= FateOps.FirstGrade && _grade <= top ? _grade : top);
        }

        private static void SelectGrade(int grade)
        {
            _grade = grade;
            RefreshSlots();
            RefreshCandidates();
            ShowDetail(FateOps.GetSlot(grade));
        }

        private static void Apply(int luckId, string toast)
        {
            try
            {
                FateOps.SetSlot(_grade, luckId);
                UITipItem.AddTip(toast, 2f);
            }
            catch (Exception ex)
            {
                FateEditorMod.Log?.Error($"SetSlot({_grade}, {luckId}) failed: {ex}");
                UITipItem.AddTip("修改失败，详见 MelonLoader 日志", 2f);
            }
            try { _ui?.UpdateUI(); } catch (Exception ex) { FateEditorMod.Log?.Warning($"UpdateUI failed: {ex.Message}"); }
            if (_modal == null) return;
            _modal.transform.SetAsLastSibling();
            SelectGrade(_grade);
        }

        // --- Left: grades ---

        private static void RefreshSlots()
        {
            Clear(_slots);
            int top = FateOps.CurrentGrade;
            for (int g = FateOps.FirstGrade; g <= top; g++)
            {
                int grade = g;
                float y = 112f + (g - FateOps.FirstGrade) * SlotStep;
                var card = AtlasImage(_slots, "Slot" + g, "FateFeatureCommon", "gaimingqiyunbg", 36f, y, 300f, 68f);
                Clickable(card, "slot " + g, () => SelectGrade(grade));
                Label(card.transform, FateOps.GradeName(g), 16f, 0f, 70f, 68f, 22, Ink, TextAnchor.MiddleCenter);
                int luck = FateOps.GetSlot(g);
                if (luck != 0) Plate(card.transform, luck, 98f, 12f, 1.45f);
                else Label(card.transform, "（空）", 98f, 0f, 161f, 68f, 18, DimInk, TextAnchor.MiddleCenter);
                if (g == _grade) Highlight(card.transform, 300f, 68f);
            }
        }

        // --- Middle: search, tier tabs, candidate list ---

        private static void BuildToolbar()
        {
            var box = AtlasImage(_panel, "Search", "Common", "jingjiebg", 356f, 112f, 300f, 42f);
            box.raycastTarget = true;
            var text = Label(box.transform, string.Empty, 16f, 2f, 268f, 38f, 18, Ink, TextAnchor.MiddleLeft);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            var hint = Label(box.transform, "搜索名称或效果", 16f, 2f, 268f, 38f, 18, new Color(0.51f, 0.49f, 0.46f, 1f), TextAnchor.MiddleLeft);
            _search = box.gameObject.AddComponent<InputField>();
            _search.targetGraphic = box;
            _search.textComponent = text;
            _search.placeholder = hint;
            _search.customCaretColor = true;
            _search.caretColor = Ink;
            _search.selectionColor = new Color(0.72f, 0.58f, 0.30f, 0.5f);
            _search.onValueChanged.AddListener((Action<string>)(_ => ApplyFilter()));

            _tabs = Group("Tabs", 672f, 112f);
            _count = Label(_panel, string.Empty, 960f, 112f, 62f, 42f, 16, DimInk, TextAnchor.MiddleRight);
        }

        private static void RefreshTabs()
        {
            Clear(_tabs);
            for (int i = 0; i < Tiers.Length; i++)
            {
                int tier = Tiers[i].Value;
                bool on = tier == _tier;
                var bg = AtlasImage(_tabs, "Tab" + tier, "Common", "mingzibgda", i * 72f, 3f, 68f, 36f);
                if (!on) bg.color = Color.clear; // still receives clicks
                Clickable(bg, "tab " + tier, () => { _tier = tier; ApplyFilter(); });
                Label(bg.transform, Tiers[i].Key, 0f, 0f, 68f, 36f, 18, on ? Paper : Ink, TextAnchor.MiddleCenter);
            }
        }

        private static void BuildList()
        {
            var view = NewNode("List", _panel);
            Place(view, 356f, 166f, ListWidth, ListHeight);
            view.AddComponent<Image>().color = Color.clear; // drag / wheel target
            view.AddComponent<RectMask2D>();
            var content = NewNode("Content", view.transform);
            Place(content, 0f, 0f, ListWidth, ListHeight);
            _content = content.transform;
            _contentRt = content.GetComponent<RectTransform>();

            var track = AtlasImage(_panel, "Bar", "Common", "ladongtiaodi", 1031f, 166f, 6f, ListHeight);
            track.raycastTarget = true;
            var handle = AtlasImage(track.transform, "Handle", "Common", "ladongtiao", 0f, 0f, 11f, 90f);
            handle.raycastTarget = true;
            var hrt = handle.GetComponent<RectTransform>();
            hrt.anchorMin = Vector2.zero;
            hrt.anchorMax = Vector2.one;
            hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.offsetMin = new Vector2(-3f, 0f);
            hrt.offsetMax = new Vector2(3f, 0f);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = hrt;
            bar.targetGraphic = handle;

            _scroll = view.AddComponent<ScrollRect>();
            _scroll.viewport = view.GetComponent<RectTransform>();
            _scroll.content = _contentRt;
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 45f;
            _scroll.verticalScrollbar = bar;
            _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }

        private static void RefreshCandidates()
        {
            Clear(_content);
            _rows.Clear();
            _rowMark = null;
            foreach (var it in FateOps.Candidates(_grade))
            {
                int id = it.id;
                string tips = FateOps.Tips(id);
                var bg = NewNode("Row" + id, _content).AddComponent<Image>();
                bg.color = new Color(0f, 0f, 0f, 0.06f);
                Place(bg.gameObject, 0f, 0f, ListWidth, RowHeight);
                var row = new Row
                {
                    Go = bg.gameObject,
                    Id = id,
                    Level = FateOps.Level(id),
                    Search = FateOps.Name(id) + " " + FateOps.PlainText(tips),
                };
                Clickable(bg, "row " + id, () => { ShowDetail(id); MarkRow(row); });
                Plate(bg.transform, id, 10f, 22f, 1.3f);
                RichLabel(bg.transform, tips, 168f, 6f, 484f, 72f, 18, false);
                _rows.Add(row);
            }
            ApplyFilter();
        }

        private static void ApplyFilter()
        {
            string q = (_search.text ?? string.Empty).Trim();
            int shown = 0;
            foreach (var row in _rows)
            {
                bool on = (_tier == 0 || row.Level == _tier) &&
                    (q.Length == 0 || row.Search.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                row.Go.SetActive(on);
                if (on) row.Go.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, -RowStep * shown++);
            }
            _contentRt.sizeDelta = new Vector2(ListWidth, Mathf.Max(ListHeight, shown * RowStep));
            _scroll.StopMovement();
            _contentRt.anchoredPosition = Vector2.zero;
            _count.text = shown + " 条";
            RefreshTabs();
        }

        private static void MarkRow(Row row)
        {
            if (_rowMark != null) UnityEngine.Object.Destroy(_rowMark);
            _rowMark = Highlight(row.Go.transform, ListWidth, RowHeight);
        }

        // --- Right: detail of the current fate or the picked candidate ---

        private static void ShowDetail(int luckId)
        {
            Clear(_detail);
            int cur = FateOps.GetSlot(_grade);
            string gradeName = FateOps.GradeName(_grade);
            if (luckId == 0)
            {
                Label(_detail, $"{gradeName}的逆天改命为空\n从列表中挑选一条添加", 0f, 0f, 442f, 276f, 22, DimInk, TextAnchor.MiddleCenter);
                return;
            }

            bool isCurrent = luckId == cur;
            string name = FateOps.Name(luckId);
            var art = FateOps.Illustration(luckId);
            if (art != null) SpriteImage(_detail, "Art", art, 0f, 0f, 442f, 276f, Color.clear);
            else Label(_detail, name, 0f, 0f, 442f, 276f, 56, DimInk, TextAnchor.MiddleCenter).font = _titleFont;

            Plate(_detail, luckId, 0f, 290f, 1.6f);
            string state = isCurrent ? $"{gradeName} · 当前" : cur == 0 ? $"{gradeName} · 当前为空" : $"{gradeName} · 当前：{FateOps.Name(cur)}";
            Label(_detail, state, 192f, 290f, 250f, 48f, 18, DimInk, TextAnchor.MiddleLeft);
            RichLabel(_detail, FateOps.Tips(luckId), 0f, 354f, 442f, 236f, 20, true);

            if (isCurrent)
                PaperButton(_detail, "Remove", "移除", 110f, 600f, 222f, 90f, 24, new Color(0.62f, 0.13f, 0.10f, 1f),
                    () => Apply(0, $"已移除{gradeName}的逆天改命"));
            else
                PaperButton(_detail, "Confirm", cur == 0 ? "添加此命" : "更换为此命", 110f, 600f, 222f, 90f, 24, Ink,
                    () => Apply(luckId, $"{gradeName}：已改为「{name}」"));
        }

        // --- Building blocks from game assets ---

        // The game's 命格 name plate: tier background + tier-colored name (same calls as UIAddLuckItem, minus its particle
        // effects, which would not be clipped by the scroll list).
        private static void Plate(Transform parent, int luckId, float x, float y, float scale)
        {
            var conf = g.conf.roleCreateFeature.GetItem(luckId);
            float w = 111f * scale, h = 30f * scale;
            var bg = SpriteImage(parent, "Plate", conf == null ? null : SpriteTool.GetLuckBG(conf), x, y, w, h, Ink);
            bg.type = Image.Type.Simple;
            var color = conf == null ? Paper : CommonTool.StrToColor(GameTool.LevelToColor(conf.level, 2));
            Label(bg.transform, FateOps.Name(luckId), 0f, 0f, w, h, Mathf.RoundToInt(16f * scale), color, TextAnchor.MiddleCenter);
        }

        private static GameObject Highlight(Transform parent, float w, float h) =>
            AtlasImage(parent, "Mark", "Common", "daohaodi_3", -6f, -6f, w + 12f, h + 12f).gameObject;

        private static Button PaperButton(Transform parent, string name, string label, float x, float y, float w, float h,
            int size, Color color, Action onClick)
        {
            var bg = AtlasImage(parent, name, "Common", "renwuzhongleifaguang1", x, y, w, h);
            Label(bg.transform, label, 0f, 0f, w, h, size, color, TextAnchor.MiddleCenter);
            return Clickable(bg, name, onClick);
        }

        private static Button Clickable(Image img, string what, Action onClick)
        {
            img.raycastTarget = true;
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var c = btn.colors;
            c.highlightedColor = new Color(0.86f, 0.83f, 0.76f, 1f);
            c.pressedColor = new Color(0.72f, 0.69f, 0.62f, 1f);
            c.selectedColor = Color.white;
            btn.colors = c;
            btn.onClick.AddListener(Safe(what, onClick));
            return btn;
        }

        // Exceptions thrown inside an Il2Cpp delegate are swallowed silently; surface them.
        private static Action Safe(string what, Action a) => () =>
        {
            try { a(); }
            catch (Exception ex)
            {
                FateEditorMod.Log?.Error($"click {what} failed: {ex}");
                UITipItem.AddTip("操作失败，详见 MelonLoader 日志", 2f);
            }
        };

        private static Image AtlasImage(Transform parent, string name, string atlas, string sprite, float x, float y, float w, float h)
        {
            var s = SpriteTool.GetSprite(atlas, sprite);
            if (s == null) FateEditorMod.Log?.Warning($"sprite {atlas}/{sprite} not found");
            return SpriteImage(parent, name, s, x, y, w, h, new Color(0.80f, 0.78f, 0.74f, 1f));
        }

        private static Image SpriteImage(Transform parent, string name, Sprite sprite, float x, float y, float w, float h, Color fallback)
        {
            var go = NewNode(name, parent);
            Place(go, x, y, w, h);
            var img = go.AddComponent<Image>();
            img.raycastTarget = false;
            if (sprite == null)
            {
                img.color = fallback;
                return img;
            }
            img.sprite = sprite;
            var b = sprite.border;
            if (b.x + b.y + b.z + b.w > 0f) img.type = Image.Type.Sliced;
            return img;
        }

        internal static Sprite BigSprite(string path) =>
            Resources.Load(path, UnhollowerRuntimeLib.Il2CppType.Of<Sprite>())?.TryCast<Sprite>();

        private static Text Label(Transform parent, string content, float x, float y, float w, float h, int size, Color color, TextAnchor align)
        {
            var go = NewNode("Text", parent);
            Place(go, x, y, w, h);
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = content;
            return t;
        }

        // Effect description with the game's inline value icons. shrink: fit long text by size; otherwise cut with an ellipsis.
        private static void RichLabel(Transform parent, string tips, float x, float y, float w, float h, int size, bool shrink)
        {
            if (_richTextProto == null)
            {
                var plain = Label(parent, FateOps.PlainText(tips), x, y, w, h, size, Ink, shrink ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
                plain.verticalOverflow = VerticalWrapMode.Truncate;
                return;
            }
            var go = UnityEngine.Object.Instantiate(_richTextProto, parent).Cast<GameObject>();
            go.name = "Desc";
            go.SetActive(true);
            Place(go, x, y, w, h);
            var t = go.GetComponent(UnhollowerRuntimeLib.Il2CppType.Of<TextMeshProUGUI>()).Cast<TextMeshProUGUI>();
            t.raycastTarget = false;
            t.richText = true;
            t.color = Ink;
            t.enableWordWrapping = true;
            t.alignment = shrink ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.fontSize = size;
            t.enableAutoSizing = shrink;
            if (shrink)
            {
                t.fontSizeMax = size;
                t.fontSizeMin = 13f;
            }
            t.text = tips;
        }

        private static void LoadFonts(UIFateFeature ui)
        {
            _font = _titleFont = null;
            var texts = ui.gameObject.GetComponentsInChildren(UnhollowerRuntimeLib.Il2CppType.Of<Text>(), true);
            for (int i = 0; i < texts.Length && (_font == null || _titleFont == null); i++)
            {
                var f = texts[i].Cast<Text>().font;
                if (f == null) continue;
                if (f.name == "cuti") _titleFont = f; // brush font of the panel's vertical poem
                else if (_font == null) _font = f;
            }
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (_titleFont == null) _titleFont = _font;

            if (_richTextProto != null) return;
            try
            {
                // "Pick a new 逆天改命" dialog: its label carries the right TextMeshPro font, material and sprite asset.
                var prefab = Resources.Load("UI/FateFeatureResetLow", UnhollowerRuntimeLib.Il2CppType.Of<GameObject>())?.TryCast<GameObject>();
                var labels = prefab?.GetComponentsInChildren(UnhollowerRuntimeLib.Il2CppType.Of<TextMeshProUGUI>(), true);
                if (labels != null && labels.Length > 0) _richTextProto = labels[0].gameObject;
            }
            catch (Exception ex) { FateEditorMod.Log?.Warning($"TextMeshPro label unavailable: {ex.Message}"); }
            if (_richTextProto == null) FateEditorMod.Log?.Warning("description icons disabled: TextMeshPro label not found");
        }

        // A nested Canvas is culled by its own GameObject layer. new GameObject() is on Default, which the UI camera does not
        // render: the modal would be invisible and, never being drawn, not even receive clicks. So take the layer from the
        // canvas hosting the panel, and the topmost sorting layer used by the panel's canvases.
        private static void MatchHostCanvas(Canvas canvas)
        {
            var type = UnhollowerRuntimeLib.Il2CppType.Of<Canvas>();
            Canvas host = null;
            var parents = _ui.gameObject.GetComponentsInParent(type, true); // nearest first, includes the panel itself
            for (int i = 0; i < parents.Length; i++)
            {
                var c = parents[i].Cast<Canvas>();
                if (host == null) host = c;
                RaiseSortingLayer(canvas, c);
            }
            var children = _ui.gameObject.GetComponentsInChildren(type, true);
            for (int i = 0; i < children.Length; i++) RaiseSortingLayer(canvas, children[i].Cast<Canvas>());
            canvas.gameObject.layer = (host != null ? host.gameObject : _ui.gameObject).layer;
        }

        private static void RaiseSortingLayer(Canvas canvas, Canvas other)
        {
            if (SortingLayer.GetLayerValueFromID(other.sortingLayerID) > SortingLayer.GetLayerValueFromID(canvas.sortingLayerID))
                canvas.sortingLayerID = other.sortingLayerID;
        }

        private static Transform Group(string name, float x, float y)
        {
            var go = NewNode(name, _panel);
            Place(go, x, y, 0f, 0f);
            return go.transform;
        }

        private static GameObject NewNode(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            go.layer = parent.gameObject.layer;
            return go;
        }

        // Top-left based coordinates, y down.
        private static void Place(GameObject go, float x, float y, float w, float h)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.localScale = Vector3.one;
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void Stretch(GameObject go)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private static void Clear(Transform t)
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
        private static bool Prefix() => !FatePanel.CaptureKeys();
    }

    // Esc / right click closing of the game's own panels.
    [HarmonyPatch(typeof(UIFastClose), nameof(UIFastClose.LateUpdate))]
    internal static class Patch_UIFastClose_LateUpdate
    {
        private static bool Prefix() => !FatePanel.CaptureKeys();
    }

    [HarmonyPatch(typeof(UIFateFeature), nameof(UIFateFeature.UpdateUI))]
    internal static class Patch_UIFateFeature_UpdateUI
    {
        private static void Postfix(UIFateFeature __instance) => FatePanel.OnUpdateUI(__instance);
    }

    [HarmonyPatch(typeof(UIFateFeature), nameof(UIFateFeature.DestroyUI))]
    internal static class Patch_UIFateFeature_DestroyUI
    {
        private static void Prefix(UIFateFeature __instance) => FatePanel.OnDestroyUI(__instance);
    }
}
