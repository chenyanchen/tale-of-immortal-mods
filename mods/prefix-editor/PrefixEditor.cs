using System;
using System.Collections.Generic;
using HarmonyLib;
using MelonLoader;
using TaleUi;
using UnhollowerBaseLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(PrefixEditor.PrefixEditorMod), "PrefixEditor", "1.1.0", "chenyanchen")]

namespace PrefixEditor
{
    public class PrefixEditorMod : MelonMod
    {
        internal static MelonLogger.Instance Log;

        public override void OnApplicationStart()
        {
            Log = LoggerInstance;
            Log.Msg("Loaded (martial realize prefix editor: click any prefix, or the button on top of the panel).");
        }
    }

    // Reads and writes the prefixes of the martial shown in the game's 参悟 panel.
    internal static class Martial
    {
        internal static int[] ReadValues(DataProps.MartialData martial)
        {
            var arr = martial?.data?.values;
            if (arr == null) return null;
            var copy = new int[arr.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = arr[i];
            return copy;
        }

        internal static ConfBattleSkillPrefixValueItem GetItem(DataProps.MartialData martial, int number) =>
            g.conf.battleSkillPrefixValue.GetItem((int)martial.martialType, martial.baseID, number);

        // Every prefix this martial can roll in the original game.
        internal static List<ConfBattleSkillPrefixValueItem> Pool(DataProps.MartialData martial)
        {
            var result = new List<ConfBattleSkillPrefixValueItem>();
            var pool = g.conf.battleSkillPrefixValue.GetItems((int)martial.martialType, martial.baseID);
            var seen = new HashSet<int>();
            for (int i = 0; pool != null && i < pool.Count; i++)
            {
                var item = pool[i];
                if (item == null || !seen.Add(item.number)) continue;
                if (string.IsNullOrEmpty(item.desc) || item.desc == "0") continue;
                result.Add(item);
            }
            return result;
        }

        internal static void GetTierRange(ConfBattleSkillPrefixValueItem item, out int minTier, out int maxTier)
        {
            minTier = 1;
            maxTier = 6;
            if (item == null) return;
            try
            {
                var mm = g.conf.battleSkillValue.GetMinMaxLevel(item);
                if (mm != null && mm.Length >= 2 && mm[0] >= 1 && mm[1] >= mm[0])
                {
                    minTier = PrefixValuesCodec.Clamp(mm[0], 1, 6);
                    maxTier = PrefixValuesCodec.Clamp(mm[1], minTier, 6);
                }
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Warning($"GetMinMaxLevel({item.number}) failed: {ex.Message}");
            }
        }

        // Prefix text for a UGUI Text, colored by tier for paper background like the game's own 参悟 list.
        internal static string Describe(DataProps.MartialData martial, ConfBattleSkillPrefixValueItem item, int prefixLevel)
        {
            var valueData = new BattleSkillValueData(martial);
            int level = PrefixValuesCodec.Clamp(g.conf.battleSkillPrefixValue.PrefixLevelToLevel(prefixLevel, valueData, item), 1, 6);
            var prefix = new SkillPrefixData { index = 0, prefixValueItem = item, prefixLevel = prefixLevel, level = level };

            string text = GameTool.LS(item.desc);
            if (string.IsNullOrEmpty(text)) text = item.desc ?? string.Empty;
            try
            {
                text = UIMartialInfoTool.GetDescRichText(prefix, text, valueData, string.Empty, string.Empty, 1, true);
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Warning($"GetDescRichText({item.number}) failed: {ex.Message}");
            }
            // Not ColorUtility.ToHtmlStringRGB: its Unhollower wrapper throws ArrayTypeMismatchException.
            Color c = CommonTool.StrToColor(GameTool.LevelToColor(level, 1));
            return $"<color=#{Hex(c.r)}{Hex(c.g)}{Hex(c.b)}>{PrefixValuesCodec.ToUguiRichText(text)}</color>";
        }

        private static string Hex(float channel) =>
            PrefixValuesCodec.Clamp((int)Math.Round(channel * 255f), 0, 255).ToString("X2");

        internal static void Write(UIMartialRealize ui, int[] values)
        {
            var data = ui.martialData.data;
            var arr = new Il2CppStructArray<int>(values.Length);
            for (int i = 0; i < values.Length; i++) arr[i] = values[i];
            data.SetValues(arr);

            // If this martial is currently equipped on the player, rebuild its WorldUnitEquip effects immediately.
            try
            {
                var player = g.world?.playerUnit;
                string soleID = data.soleID;
                if (player != null && !string.IsNullOrEmpty(soleID) && player.allEquips != null && player.allEquips.ContainsKey(soleID))
                {
                    player.DestroyEquip(soleID);
                    player.CreateEquip<WorldUnitEquipMartial>(soleID);
                    player.UpdateConf();
                }
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Warning($"Refresh equipped martial failed (will apply on re-equip/reload): {ex.Message}");
            }

            ui.UpdateUI();
            try
            {
                var playerInfo = g.ui?.GetUI<UIPlayerInfo>(UIType.PlayerInfo);
                if (playerInfo != null)
                {
                    playerInfo.uiSkill?.UpdateUI(false);
                    playerInfo.uiProperty?.UpdateUI();
                }
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Warning($"Refresh UIPlayerInfo failed: {ex.Message}");
            }
        }
    }

    // Entry points added to the game's 参悟 panel: one button on top, plus clickable prefix rows.
    internal static class RealizePanel
    {
        private const string ButtonName = "__PrefixModButton";
        private const string HitboxName = "__PrefixModHitbox";

        private static UIMartialRealize _ui;
        private static bool _pendingInit;

        // Values when the panel was opened; 还原 goes back to these even after saving.
        internal static int[] OriginalValues { get; private set; }

        internal static void OnInitData()
        {
            Window.Close();
            _pendingInit = true;
        }

        internal static void OnUpdateUI(UIMartialRealize ui)
        {
            if (ui == null || ui.martialData == null) return;
            if (_pendingInit || _ui != ui)
            {
                Window.Close();
                _ui = ui;
                _pendingInit = false;
                OriginalValues = Martial.ReadValues(ui.martialData);
            }

            try
            {
                if (ui.transform.Find(ButtonName) == null)
                {
                    Ui.LogWarning = s => PrefixEditorMod.Log?.Warning(s);
                    Ui.LoadFonts(ui.gameObject);
                    var btn = Ui.PaperButton(ui.transform, "修改词条", 0f, 0f, 240f, 84f, 24, Ui.Ink, () => Open(ui, 0));
                    btn.gameObject.name = ButtonName;
                    var rt = btn.GetComponent<RectTransform>();
                    rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
                    rt.anchoredPosition = new Vector2(0f, -6f);
                }
                AttachRowHitboxes(ui);
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Error($"OnUpdateUI failed: {ex}");
            }
        }

        private static void Open(UIMartialRealize ui, int slot)
        {
            if (ui.martialData == null) return;
            if (ui.cq != null && !ui.cqEnd)
            {
                UITipItem.AddTip("参悟动画播放中，请稍候再编辑", 1.5f);
                return;
            }
            Editor.Open(ui, slot);
        }

        private static void AttachRowHitboxes(UIMartialRealize ui)
        {
            var root = ActivePrefixRoot(ui);
            if (root == null || ui.prefixDatas == null) return;

            int slot = 0;
            for (int c = 0; c < root.childCount && slot < ui.prefixDatas.Count; c++)
            {
                var row = root.GetChild(c);
                if (!row.gameObject.activeSelf) continue;
                int captured = slot++;
                if (row.Find(HitboxName) != null) continue;

                // Only the text columns: the game's own "keep this prefix" toggle sits left of them and must stay clickable.
                var hit = Ui.Box(row, HitboxName, 0f, 0f, 0f, 0f, Color.white);
                var rt = hit.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0.5f, 0f);
                rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(1040f, 0f);
                hit.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                var btn = Ui.Clickable(hit, "prefix row", () => Open(ui, captured));
                var colors = btn.colors;
                colors.normalColor = colors.selectedColor = new Color(0f, 0f, 0f, 0f);
                colors.highlightedColor = new Color(0.55f, 0.40f, 0.12f, 0.14f);
                colors.pressedColor = new Color(0.55f, 0.40f, 0.12f, 0.26f);
                btn.colors = colors;
            }
        }

        private static Transform ActivePrefixRoot(UIMartialRealize ui)
        {
            if (ui.goPrefixRoot != null && ui.goPrefixRoot.activeInHierarchy) return ui.goPrefixRoot.transform;
            if (ui.goPrefixRoot_En != null && ui.goPrefixRoot_En.activeInHierarchy) return ui.goPrefixRoot_En.transform;
            return ui.goPrefixRoot?.transform;
        }
    }

    // The workbench. Left: all prefixes of the martial. Middle: legal prefix pool. Right: tier and roll of the selected one.
    // Everything edits a draft; only 保存修改 writes to the save data.
    internal static class Editor
    {
        private const int Blank = int.MinValue; // draft slot whose prefix has not been picked yet; dropped on save
        // Both lists share top, row height and font size, so rows line up and can be compared across.
        private const float ListY = 164f, RowH = 40f, SlotW = 500f, SlotTextW = 448f, RowW = 540f, RowTextW = 436f;
        private const int RowFont = 19;
        private static readonly string[] TierNames = { "", "白", "绿", "蓝", "紫", "橙", "红" };

        private class Candidate
        {
            public ConfBattleSkillPrefixValueItem Item;
            public string Search;
            public GameObject Go;
            public Button Button;
            public Text Text, Tag;
            public CanvasGroup Group;
        }

        private static UIMartialRealize _ui;
        private static ParsedMartialValues _draft;
        private static int _slot;
        private static float _discardUntil;

        private static ScrollRect _slotList, _candidateList;
        private static readonly List<Button> _slotRows = new List<Button>();
        private static readonly List<Text> _slotTexts = new List<Text>(); // parallel to _slotRows
        private static readonly List<Candidate> _candidates = new List<Candidate>();

        // Row being dragged (-1 = none), where it would land, and where inside the row it was grabbed.
        private static int _dragFrom = -1, _dragTo;
        private static float _dragGrab;
        private static Camera _dragCamera;

        private static Text _slotCount, _count, _slotTitle, _preview, _tierHint, _rollText, _note;
        private static readonly Button[] _tierButtons = new Button[7];
        private static GameObject _tierMark;
        private static Slider _slider;
        private static bool _settingSlider;
        private static Button _deleteButton;

        private static List<PrefixEntry> Prefixes => _draft.Prefixes;
        private static bool HasSelection => _slot >= 0 && _slot < Prefixes.Count && Prefixes[_slot].Number != Blank;
        private static DataProps.MartialData MartialData => _ui.martialData;

        internal static void Open(UIMartialRealize ui, int slot)
        {
            _ui = ui;
            _draft = PrefixValuesCodec.Parse(Martial.ReadValues(ui.martialData));
            if (_draft == null)
            {
                UITipItem.AddTip("无法识别此功法的词条数据", 2f);
                return;
            }
            _discardUntil = 0f;
            _dragFrom = -1;

            string name = Ui.StripTags(ui.textName?.text);
            var panel = Window.Open(ui.gameObject, "修改词条",
                (name.Length > 0 ? name + "　·　" : "") + "先选左侧词条，再从中间换词条或在右侧调数值；点「保存修改」后才生效", RequestClose);
            BuildSlots(panel);
            BuildCandidates(panel);
            BuildDetail(panel);
            Select(slot);
        }

        private static void RequestClose()
        {
            if (IsDirty() && Time.unscaledTime > _discardUntil)
            {
                _discardUntil = Time.unscaledTime + 3f;
                UITipItem.AddTip("有未保存的修改，再关闭一次将放弃", 2.5f);
                return;
            }
            Window.Close();
        }

        // --- Draft ---

        private static int[] BuildValues() => PrefixValuesCodec.Build(new ParsedMartialValues
        {
            Header = _draft.Header,
            Prefixes = Prefixes.FindAll(p => p.Number != Blank),
            Tail = _draft.Tail,
        });

        private static bool IsDirty()
        {
            var saved = Martial.ReadValues(MartialData);
            var draft = BuildValues();
            if (saved == null || saved.Length != draft.Length) return true;
            for (int i = 0; i < draft.Length; i++)
                if (saved[i] != draft[i]) return true;
            return false;
        }

        private static bool UsedElsewhere(int number)
        {
            for (int i = 0; i < Prefixes.Count; i++)
                if (i != _slot && Prefixes[i].Number == number) return true;
            return false;
        }

        private static void Save()
        {
            if (!Prefixes.Exists(p => p.Number != Blank))
            {
                UITipItem.AddTip("至少保留 1 条词条", 1.5f);
                return;
            }
            if (!IsDirty())
            {
                UITipItem.AddTip("没有需要保存的修改", 1.5f);
                return;
            }
            var values = BuildValues();
            Window.Close();
            Martial.Write(_ui, values);
            UITipItem.AddTip("词条已保存", 1.5f);
        }

        private static void Restore()
        {
            var original = PrefixValuesCodec.Parse(RealizePanel.OriginalValues);
            if (original == null) return;
            _draft = original;
            Select(Mathf.Min(_slot, Prefixes.Count - 1));
            UITipItem.AddTip(IsDirty() ? "已还原为打开参悟界面时的词条，保存后生效" : "已还原", 2f);
        }

        private static void MaxAll()
        {
            for (int i = 0; i < Prefixes.Count; i++)
                if (Prefixes[i].Number != Blank) SetLevel(i, 6, 100);
            Select(_slot);
        }

        private static void AddSlot()
        {
            int blank = Prefixes.FindIndex(p => p.Number == Blank);
            if (blank < 0)
            {
                Prefixes.Add(new PrefixEntry(Blank, 0));
                blank = Prefixes.Count - 1;
            }
            Select(blank);
        }

        private static void DeleteSlot()
        {
            if (Prefixes.Count <= 1)
            {
                UITipItem.AddTip("至少保留 1 条词条", 1.5f);
                return;
            }
            Prefixes.RemoveAt(_slot);
            Select(Mathf.Min(_slot, Prefixes.Count - 1));
        }

        private static void Pick(ConfBattleSkillPrefixValueItem item)
        {
            if (_slot < 0 || _slot >= Prefixes.Count) return;
            int tier = 6, roll = 100;
            if (HasSelection) PrefixValuesCodec.DecodePrefixLevel(Prefixes[_slot].PrefixLevel, out tier, out roll);
            Prefixes[_slot] = new PrefixEntry(item.number, 0);
            SetLevel(_slot, tier, roll);
            Select(_slot);
        }

        // Tier is clamped to what the prefix can roll in the original game.
        private static void SetLevel(int slot, int tier, int roll)
        {
            var entry = Prefixes[slot];
            Martial.GetTierRange(Martial.GetItem(MartialData, entry.Number), out int min, out int max);
            entry.PrefixLevel = PrefixValuesCodec.EncodePrefixLevel(PrefixValuesCodec.Clamp(tier, min, max), roll);
            Prefixes[slot] = entry;
        }

        // Changes one of tier / roll (0 = keep) of the selected prefix.
        private static void Adjust(int tier, int roll)
        {
            if (!HasSelection) return;
            PrefixValuesCodec.DecodePrefixLevel(Prefixes[_slot].PrefixLevel, out int curTier, out int curRoll);
            SetLevel(_slot, tier == 0 ? curTier : tier, roll == 0 ? curRoll : roll);
            RefreshDetail();
        }

        private static string Describe(PrefixEntry entry)
        {
            if (entry.Number == Blank) return "从中间列表选择一条词条";
            var item = Martial.GetItem(MartialData, entry.Number);
            return item == null ? $"未知词条 #{entry.Number}" : Martial.Describe(MartialData, item, entry.PrefixLevel);
        }

        private static void Select(int slot)
        {
            _slot = slot;
            RefreshSlots();
            RefreshCandidates();
            RefreshDetail();
        }

        // --- Left ---

        private static void BuildSlots(Transform panel)
        {
            _slotCount = Ui.Label(panel, string.Empty, 36f, 112f, 300f, 42f, 20, Ui.Ink, TextAnchor.MiddleLeft);
            Ui.SmallButton(panel, "+ 添加词条", 396f, 112f, 140f, 42f, AddSlot);
            _slotRows.Clear();
            _slotTexts.Clear();
            _slotList = Ui.ScrollList(panel, 36f, ListY, SlotW, 13f * RowH);
            Ui.PaperButton(panel, "全部拉满", 66f, 716f, 200f, 90f, 22, Ui.Ink, MaxAll);
            Ui.PaperButton(panel, "还原", 306f, 716f, 200f, 90f, 22, Ui.Ink, Restore);
        }

        private static void RefreshSlots()
        {
            var content = _slotList.content;
            float scroll = content.anchoredPosition.y;
            // Rows are reused: recreating them on every click would flicker.
            for (int i = _slotRows.Count - 1; i >= Prefixes.Count; i--)
            {
                _slotRows[i].gameObject.SetActive(false); // Destroy is deferred to the end of the frame
                UnityEngine.Object.Destroy(_slotRows[i].gameObject);
                _slotRows.RemoveAt(i);
                _slotTexts.RemoveAt(i);
            }
            for (int i = _slotRows.Count; i < Prefixes.Count; i++)
            {
                int slot = i;
                var row = Ui.Row(content, "Slot" + i, SlotW, RowH, false, () =>
                {
                    if (_dragFrom < 0) Select(slot); // releasing a drag over its own row also clicks it
                });
                Ui.Draggable(row.gameObject, _slotList, e => BeginDrag(slot, e), EndDrag);
                Ui.Label(row.transform, (i + 1).ToString(), 0f, 0f, 40f, RowH, RowFont, Ui.DimInk, TextAnchor.MiddleCenter);
                _slotRows.Add(row.GetComponent<Button>());
                _slotTexts.Add(Ui.Label(row.transform, string.Empty, 46f, 0f, SlotTextW, RowH, RowFont, Ui.Ink, TextAnchor.MiddleLeft));
            }

            float selectedTop = 0f, selectedBottom = 0f, y = 0f;
            for (int i = 0; i < Prefixes.Count; i++)
            {
                _slotTexts[i].text = Describe(Prefixes[i]);
                Ui.SetRowSelected(_slotRows[i], i == _slot);
                float h = PlaceRow(_slotRows[i].gameObject, _slotTexts[i], y, SlotW, SlotTextW);
                if (i == _slot)
                {
                    selectedTop = y;
                    selectedBottom = y + h;
                }
                y += h;
            }
            _slotCount.text = $"当前词条　{Prefixes.Count} 条　<size=15><color=#696360>拖动可排序</color></size>";

            // Keep the scroll position, but make sure the selected row is visible.
            scroll = Mathf.Min(Mathf.Max(scroll, selectedBottom - _slotList.viewport.sizeDelta.y), selectedTop);
            Ui.SetScroll(_slotList, y, scroll);
        }

        private static void BeginDrag(int slot, PointerEventData e)
        {
            if (slot >= Prefixes.Count) return;
            _dragCamera = e.pressEventCamera;
            _dragGrab = Ui.MouseIn(_slotRows[slot].GetComponent<RectTransform>(), _dragCamera).y;
            _dragFrom = _dragTo = slot;
            _slotRows[slot].transform.SetAsLastSibling(); // draw above the rows it passes
            Ui.SetRowDragged(_slotRows[slot]);
        }

        /// <summary>Per frame while the window is open: moves the dragged row and opens a gap where it would land.</summary>
        internal static void Tick()
        {
            if (_dragFrom < 0 || !Window.IsOpen) return;
            var content = _slotList.content;
            float view = _slotList.viewport.sizeDelta.y, total = content.sizeDelta.y;

            // Scroll when the mouse is near the upper or lower edge of the list.
            float scroll = content.anchoredPosition.y;
            float inView = Ui.MouseIn(content, _dragCamera).y - scroll;
            float step = 480f * Time.unscaledDeltaTime;
            if (inView < RowH * 0.6f) scroll -= step;
            else if (inView > view - RowH * 0.6f) scroll += step;
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(scroll, 0f, Mathf.Max(0f, total - view)));

            var dragged = _slotRows[_dragFrom].GetComponent<RectTransform>();
            float h = dragged.sizeDelta.y;
            float top = Mathf.Clamp(Ui.MouseIn(content, _dragCamera).y - _dragGrab, 0f, Mathf.Max(0f, total - h));
            dragged.anchoredPosition = new Vector2(0f, -top);

            // It lands before the first row whose middle, with the dragged row taken out, is below its top edge.
            float y = 0f;
            _dragTo = 0;
            for (int i = 0; i < Prefixes.Count; i++)
            {
                if (i == _dragFrom) continue;
                var row = _slotRows[i].GetComponent<RectTransform>();
                bool before = y + row.sizeDelta.y / 2f <= top;
                row.anchoredPosition = new Vector2(0f, -(before ? y : y + h));
                if (before) _dragTo++;
                y += row.sizeDelta.y;
            }
        }

        private static void EndDrag()
        {
            if (_dragFrom < 0) return;
            var entry = Prefixes[_dragFrom];
            Prefixes.RemoveAt(_dragFrom);
            Prefixes.Insert(_dragTo, entry);
            _dragFrom = -1;
            Select(_dragTo);
        }

        // One line of text per row; long texts wrap and get a taller row instead of a smaller font.
        private static float PlaceRow(GameObject row, Text text, float y, float rowW, float textW)
        {
            float h = Mathf.Max(RowH, Mathf.Ceil(text.preferredHeight) + 10f);
            Ui.Place(row, 0f, y, rowW, h);
            text.rectTransform.sizeDelta = new Vector2(textW, h);
            return h;
        }

        // --- Middle ---

        private static void BuildCandidates(Transform panel)
        {
            Window.Search = Ui.SearchBox(panel, "搜索词条，如：冷却、伤害、灵力", 564f, 112f, 420f, 42f, () => FilterCandidates(true));
            _count = Ui.Label(panel, string.Empty, 994f, 112f, 104f, 42f, 16, Ui.DimInk, TextAnchor.MiddleRight);
            _candidateList = Ui.ScrollList(panel, 564f, ListY, RowW, 16f * RowH);

            _candidates.Clear();
            foreach (var item in Martial.Pool(MartialData))
            {
                Martial.GetTierRange(item, out _, out int maxTier);
                string text = Martial.Describe(MartialData, item, PrefixValuesCodec.EncodePrefixLevel(maxTier, 100));
                string plain = Ui.StripTags(text);
                if (plain.Length == 0) continue;

                var picked = item;
                var bg = Ui.Row(_candidateList.content, "Prefix" + item.number, RowW, RowH, false, () => Pick(picked));
                var row = new Candidate { Item = item, Search = plain, Go = bg.gameObject, Button = bg.GetComponent<Button>() };
                row.Text = Ui.Label(bg.transform, text, 12f, 0f, RowTextW, RowH, RowFont, Ui.Ink, TextAnchor.MiddleLeft);
                row.Tag = Ui.Label(bg.transform, string.Empty, RowW - 88f, 0f, 84f, RowH, 15, Ui.DimInk, TextAnchor.MiddleCenter);
                row.Group = bg.gameObject.AddComponent<CanvasGroup>();
                _candidates.Add(row);
            }
            FilterCandidates(true);
        }

        private static void RefreshCandidates()
        {
            int current = HasSelection ? Prefixes[_slot].Number : Blank;
            foreach (var c in _candidates)
            {
                bool used = UsedElsewhere(c.Item.number);
                bool blocked = used && c.Item.multi == 0;
                c.Button.interactable = !blocked;
                c.Group.alpha = blocked ? 0.45f : 1f;
                Ui.SetRowSelected(c.Button, c.Item.number == current);
                c.Tag.text = c.Item.number == current ? "当前" : blocked ? "不可重复" : used ? "可叠加" : string.Empty;
            }
        }

        private static void FilterCandidates(bool toTop)
        {
            string q = (Window.Search.text ?? string.Empty).Trim();
            int shown = 0;
            float y = 0f;
            foreach (var c in _candidates)
            {
                bool on = q.Length == 0 || c.Search.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                c.Go.SetActive(on);
                if (!on) continue;
                shown++;
                y += PlaceRow(c.Go, c.Text, y, RowW, RowTextW);
            }
            _count.text = shown + " 条";
            Ui.SetScroll(_candidateList, y, toTop ? 0f : _candidateList.content.anchoredPosition.y);
        }

        // --- Right ---

        private static void BuildDetail(Transform panel)
        {
            const float x = 1132f, w = 372f;
            var card = Ui.Card(panel, "Preview", x, 112f, w, 180f);
            _slotTitle = Ui.Label(card.transform, string.Empty, 22f, 14f, w - 44f, 26f, 16, Ui.DimInk, TextAnchor.MiddleLeft);
            _preview = Ui.FitLabel(card.transform, string.Empty, 22f, 46f, w - 44f, 118f, 22, TextAnchor.UpperLeft);

            Ui.Label(panel, "品质", x, 306f, 80f, 36f, 20, Ui.Ink, TextAnchor.MiddleLeft);
            _tierHint = Ui.Label(panel, string.Empty, x + 70f, 306f, w - 70f, 36f, 16, Ui.DimInk, TextAnchor.MiddleLeft);
            for (int t = 1; t <= 6; t++)
            {
                int tier = t;
                var chip = Ui.AtlasImage(panel, "Tier" + t, "Common", "daojukuang_" + t, x + (t - 1) * 63f, 350f, 56f, 56f);
                Ui.Label(chip.transform, TierNames[t], 0f, 0f, 56f, 56f, 22,
                    CommonTool.StrToColor(GameTool.LevelToColor(t, 1)), TextAnchor.MiddleCenter);
                _tierButtons[t] = Ui.Clickable(chip, "tier", () => Adjust(tier, 0));
            }
            _tierMark = Ui.Highlight(_tierButtons[1].transform, 56f, 56f);

            Ui.Label(panel, "数值", x, 436f, 80f, 36f, 20, Ui.Ink, TextAnchor.MiddleLeft);
            _rollText = Ui.Label(panel, string.Empty, x + 70f, 436f, w - 70f, 36f, 20, Ui.Ink, TextAnchor.MiddleLeft);
            _slider = Ui.HSlider(panel, x, 478f, w, 1f, 100f, v =>
            {
                if (!_settingSlider) Adjust(0, PrefixValuesCodec.Clamp(Mathf.RoundToInt(v), 1, 100));
            });
            Ui.SmallButton(panel, "最低", x, 520f, 74f, 40f, () => Adjust(0, 1));
            Ui.SmallButton(panel, "一半", x + 82f, 520f, 74f, 40f, () => Adjust(0, 50));
            Ui.SmallButton(panel, "满值", x + 164f, 520f, 74f, 40f, () => Adjust(0, 100));
            Ui.SmallButton(panel, "最高品质满值", x + 246f, 520f, 126f, 40f, () => Adjust(6, 100));
            _note = Ui.Label(panel, string.Empty, x, 580f, w, 70f, 16, Ui.RedInk, TextAnchor.UpperLeft);

            _deleteButton = Ui.PaperButton(panel, "删除此条", x - 8f, 716f, 180f, 90f, 22, Ui.RedInk, DeleteSlot);
            Ui.PaperButton(panel, "保存修改", x + 180f, 716f, 200f, 90f, 24, Ui.Ink, Save);
        }

        // Updates in place: rebuilding would interrupt a slider drag.
        private static void RefreshDetail()
        {
            bool valid = _slot >= 0 && _slot < Prefixes.Count;
            var item = HasSelection ? Martial.GetItem(MartialData, Prefixes[_slot].Number) : null;
            string text = valid ? Describe(Prefixes[_slot]) : "从左侧选择或添加一条词条";
            _slotTitle.text = valid ? $"第 {_slot + 1} 条" : string.Empty;
            _preview.text = text;
            if (valid) _slotTexts[_slot].text = text;
            _deleteButton.interactable = valid && Prefixes.Count > 1;

            int min = 0, max = 0, tier = 0, roll = 1;
            if (item != null)
            {
                Martial.GetTierRange(item, out min, out max);
                PrefixValuesCodec.DecodePrefixLevel(Prefixes[_slot].PrefixLevel, out tier, out roll);
            }
            for (int t = 1; t <= 6; t++) _tierButtons[t].interactable = item != null && t >= min && t <= max;
            _tierMark.SetActive(tier > 0);
            if (tier > 0) _tierMark.transform.SetParent(_tierButtons[tier].transform, false);
            _tierHint.text = item == null ? string.Empty
                : min == max ? $"此词条只有{TierNames[min]}色品质" : $"此词条可选 {TierNames[min]} ~ {TierNames[max]}";

            _slider.interactable = item != null;
            _settingSlider = true;
            _slider.value = roll;
            _settingSlider = false;
            _rollText.text = item == null ? string.Empty : tier == max && roll == 100 ? "100%（已达上限）" : roll + "%";
            _note.text = item != null && UsedElsewhere(item.number)
                ? "已有相同词条。叠加后，触发条件和门槛数值也会一起叠加，可能更难触发。" : string.Empty;
        }
    }

    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.InitData))]
    internal static class Patch_UIMartialRealize_InitData
    {
        private static void Prefix() => RealizePanel.OnInitData();
    }

    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.UpdateUI))]
    internal static class Patch_UIMartialRealize_UpdateUI
    {
        private static void Postfix(UIMartialRealize __instance) => RealizePanel.OnUpdateUI(__instance);
    }

    // Polls Space / gamepad to skip the 参悟 animation. No DestroyUI patch: its body is shared by 81 unrelated panels
    // (identical code folding), and the window is a child of the panel anyway.
    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.Update))]
    internal static class Patch_UIMartialRealize_Update
    {
        private static bool Prefix()
        {
            if (!Window.CaptureKeys()) return true;
            Editor.Tick();
            return false;
        }
    }
}
