using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using MelonLoader;
using TaleUi;
using TMPro;
using UnhollowerRuntimeLib;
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
            return string.IsNullOrEmpty(picture) || picture == "0" ? null : Ui.BigSprite("Texture/Fortuitous/" + picture);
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

    // Window contents. Left: one card per reached grade. Middle: searchable candidates. Right: illustration + full text of
    // the selection, and the confirm button.
    internal static class FatePanel
    {
        private const string ButtonName = "__FateModButton";
        private const float SlotStep = 74f, RowStep = 90f, RowHeight = 84f, ListWidth = 664f, ListHeight = 630f;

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
        private static GameObject _richTextProto; // the game's own TextMeshPro description label (renders <sprite> value icons)

        private static Transform _panel, _slots, _detail, _tabs;
        private static GameObject _rowMark;
        private static ScrollRect _scroll;
        private static Text _count;
        private static readonly List<Row> _rows = new List<Row>();
        private static int _grade, _tier;

        // --- Lifecycle ---

        internal static void OnUpdateUI(UIFateFeature ui)
        {
            if (ui == null) return;
            _ui = ui;
            try
            {
                Ui.LogWarning = s => FateEditorMod.Log?.Warning(s);
                LoadRichText();
                Ui.EntryButton(ui.gameObject, ButtonName, "修改逆天改命", Open);
            }
            catch (Exception ex)
            {
                FateEditorMod.Log?.Error($"OnUpdateUI failed: {ex}");
            }
        }

        internal static void OnDestroyUI(UIFateFeature ui)
        {
            if (_ui != ui) return;
            Window.Close();
            _ui = null;
        }

        private static void Open()
        {
            if (_ui == null) return;
            LoadRichText(); // scene changes may have unloaded it
            _panel = Window.Open(_ui.gameObject, "修改逆天改命", "每个已达到的境界各有一条，可选范围与原版突破时相同", Window.Close);

            int top = FateOps.CurrentGrade;
            if (top < FateOps.FirstGrade)
            {
                Ui.Label(_panel, "尚未突破至筑基，暂无逆天改命", 0f, 112f, 1540f, 600f, 26, Ui.DimInk, TextAnchor.MiddleCenter);
                return;
            }

            _slots = Group("Slots", 0f, 0f);
            BuildToolbar();
            _scroll = Ui.ScrollList(_panel, 356f, 166f, ListWidth, ListHeight);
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
            if (!Window.IsOpen) return;
            _panel.parent.SetAsLastSibling();
            SelectGrade(_grade);
        }

        // --- Left: grades ---

        private static void RefreshSlots()
        {
            Ui.Clear(_slots);
            int top = FateOps.CurrentGrade;
            for (int g = FateOps.FirstGrade; g <= top; g++)
            {
                int grade = g;
                float y = 112f + (g - FateOps.FirstGrade) * SlotStep;
                var card = Ui.Card(_slots, "Slot" + g, 36f, y, 300f, 68f);
                Ui.Clickable(card, "slot " + g, () => SelectGrade(grade));
                Ui.Label(card.transform, FateOps.GradeName(g), 16f, 0f, 70f, 68f, 22, Ui.Ink, TextAnchor.MiddleCenter);
                int luck = FateOps.GetSlot(g);
                if (luck != 0) Plate(card.transform, luck, 98f, 12f, 1.45f);
                else Ui.Label(card.transform, "（空）", 98f, 0f, 161f, 68f, 18, Ui.DimInk, TextAnchor.MiddleCenter);
                if (g == _grade) Ui.Highlight(card.transform, 300f, 68f);
            }
        }

        // --- Middle: search, tier tabs, candidate list ---

        private static void BuildToolbar()
        {
            Window.Search = Ui.SearchBox(_panel, "搜索名称或效果", 356f, 112f, 300f, 42f, ApplyFilter);
            _tabs = Group("Tabs", 672f, 112f);
            _count = Ui.Label(_panel, string.Empty, 960f, 112f, 62f, 42f, 16, Ui.DimInk, TextAnchor.MiddleRight);
        }

        private static void RefreshTabs()
        {
            Ui.Clear(_tabs);
            for (int i = 0; i < Tiers.Length; i++)
            {
                int tier = Tiers[i].Value;
                bool on = tier == _tier;
                var bg = Ui.AtlasImage(_tabs, "Tab" + tier, "Common", "mingzibgda", i * 72f, 3f, 68f, 36f);
                if (!on) bg.color = Color.clear; // still receives clicks
                Ui.Clickable(bg, "tab " + tier, () => { _tier = tier; ApplyFilter(); });
                Ui.Label(bg.transform, Tiers[i].Key, 0f, 0f, 68f, 36f, 18, on ? Ui.Paper : Ui.Ink, TextAnchor.MiddleCenter);
            }
        }

        private static void RefreshCandidates()
        {
            Ui.Clear(_scroll.content);
            _rows.Clear();
            _rowMark = null;
            foreach (var it in FateOps.Candidates(_grade))
            {
                int id = it.id;
                string tips = FateOps.Tips(id);
                var bg = Ui.Box(_scroll.content, "Row" + id, 0f, 0f, ListWidth, RowHeight, new Color(0f, 0f, 0f, 0.06f));
                var row = new Row
                {
                    Go = bg.gameObject,
                    Id = id,
                    Level = FateOps.Level(id),
                    Search = FateOps.Name(id) + " " + FateOps.PlainText(tips),
                };
                Ui.Clickable(bg, "row " + id, () => { ShowDetail(id); MarkRow(row); });
                Plate(bg.transform, id, 10f, 22f, 1.3f);
                RichLabel(bg.transform, tips, 168f, 6f, 484f, 72f, 18, false);
                _rows.Add(row);
            }
            ApplyFilter();
        }

        private static void ApplyFilter()
        {
            string q = (Window.Search.text ?? string.Empty).Trim();
            int shown = 0;
            foreach (var row in _rows)
            {
                bool on = (_tier == 0 || row.Level == _tier) &&
                    (q.Length == 0 || row.Search.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                row.Go.SetActive(on);
                if (on) row.Go.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, -RowStep * shown++);
            }
            Ui.SetScroll(_scroll, shown * RowStep, 0f);
            _count.text = shown + " 条";
            RefreshTabs();
        }

        private static void MarkRow(Row row)
        {
            if (_rowMark != null) UnityEngine.Object.Destroy(_rowMark);
            _rowMark = Ui.Highlight(row.Go.transform, ListWidth, RowHeight);
        }

        // --- Right: detail of the current fate or the picked candidate ---

        private static void ShowDetail(int luckId)
        {
            Ui.Clear(_detail);
            int cur = FateOps.GetSlot(_grade);
            string gradeName = FateOps.GradeName(_grade);
            if (luckId == 0)
            {
                Ui.Label(_detail, $"{gradeName}的逆天改命为空\n从列表中挑选一条添加", 0f, 0f, 442f, 276f, 22, Ui.DimInk, TextAnchor.MiddleCenter);
                return;
            }

            bool isCurrent = luckId == cur;
            string name = FateOps.Name(luckId);
            var art = FateOps.Illustration(luckId);
            if (art != null) Ui.SpriteImage(_detail, "Art", art, 0f, 0f, 442f, 276f, Color.clear);
            else Ui.Label(_detail, name, 0f, 0f, 442f, 276f, 56, Ui.DimInk, TextAnchor.MiddleCenter).font = Ui.TitleFont;

            Plate(_detail, luckId, 0f, 290f, 1.6f);
            string state = isCurrent ? $"{gradeName} · 当前" : cur == 0 ? $"{gradeName} · 当前为空" : $"{gradeName} · 当前：{FateOps.Name(cur)}";
            Ui.Label(_detail, state, 192f, 290f, 250f, 48f, 18, Ui.DimInk, TextAnchor.MiddleLeft);
            RichLabel(_detail, FateOps.Tips(luckId), 0f, 354f, 442f, 236f, 20, true);

            if (isCurrent)
                Ui.PaperButton(_detail, "移除", 110f, 600f, 222f, 90f, 24, Ui.RedInk,
                    () => Apply(0, $"已移除{gradeName}的逆天改命"));
            else
                Ui.PaperButton(_detail, cur == 0 ? "添加此命" : "更换为此命", 110f, 600f, 222f, 90f, 24, Ui.Ink,
                    () => Apply(luckId, $"{gradeName}：已改为「{name}」"));
        }

        // --- Game-style parts only this mod uses ---

        // The game's 命格 name plate: tier background + tier-colored name (same calls as UIAddLuckItem, minus its particle
        // effects, which would not be clipped by the scroll list).
        private static void Plate(Transform parent, int luckId, float x, float y, float scale)
        {
            var conf = g.conf.roleCreateFeature.GetItem(luckId);
            float w = 111f * scale, h = 30f * scale;
            var bg = Ui.SpriteImage(parent, "Plate", conf == null ? null : SpriteTool.GetLuckBG(conf), x, y, w, h, Ui.Ink);
            bg.type = Image.Type.Simple;
            var color = conf == null ? Ui.Paper : CommonTool.StrToColor(GameTool.LevelToColor(conf.level, 2));
            Ui.Label(bg.transform, FateOps.Name(luckId), 0f, 0f, w, h, Mathf.RoundToInt(16f * scale), color, TextAnchor.MiddleCenter);
        }

        // Effect description with the game's inline value icons. shrink: fit long text by size; otherwise cut with an ellipsis.
        private static void RichLabel(Transform parent, string tips, float x, float y, float w, float h, int size, bool shrink)
        {
            if (_richTextProto == null)
            {
                var plain = Ui.Label(parent, FateOps.PlainText(tips), x, y, w, h, size, Ui.Ink, shrink ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft);
                plain.verticalOverflow = VerticalWrapMode.Truncate;
                return;
            }
            var go = UnityEngine.Object.Instantiate(_richTextProto, parent).Cast<GameObject>();
            go.name = "Desc";
            go.SetActive(true);
            Ui.Place(go, x, y, w, h);
            var t = go.GetComponent(Il2CppType.Of<TextMeshProUGUI>()).Cast<TextMeshProUGUI>();
            t.raycastTarget = false;
            t.richText = true;
            t.color = Ui.Ink;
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

        private static void LoadRichText()
        {
            if (_richTextProto != null) return;
            try
            {
                // "Pick a new 逆天改命" dialog: its label carries the right TextMeshPro font, material and sprite asset.
                var prefab = Resources.Load("UI/FateFeatureResetLow", Il2CppType.Of<GameObject>())?.TryCast<GameObject>();
                var labels = prefab?.GetComponentsInChildren(Il2CppType.Of<TextMeshProUGUI>(), true);
                if (labels != null && labels.Length > 0) _richTextProto = labels[0].gameObject;
            }
            catch (Exception ex) { FateEditorMod.Log?.Warning($"TextMeshPro label unavailable: {ex.Message}"); }
            if (_richTextProto == null) FateEditorMod.Log?.Warning("description icons disabled: TextMeshPro label not found");
        }

        private static Transform Group(string name, float x, float y)
        {
            var go = Ui.Node(name, _panel);
            Ui.Place(go, x, y, 0f, 0f);
            return go.transform;
        }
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
