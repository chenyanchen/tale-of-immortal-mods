using System;
using System.Collections.Generic;
using HarmonyLib;
using MelonLoader;
using UnhollowerBaseLib;
using UnityEngine;
using UnityEngine.UI;

[assembly: MelonInfo(typeof(PrefixEditor.PrefixEditorMod), "PrefixEditor", "1.0.0", "chenyanchen")]

namespace PrefixEditor
{
    public class PrefixEditorMod : MelonMod
    {
        internal static MelonLogger.Instance Log;

        public override void OnApplicationStart()
        {
            Log = LoggerInstance;
            Log.Msg("Loaded (martial realize prefix editor: click any prefix to edit/replace/delete, or use toolbar to add/max/undo).");
        }
    }

    internal static class RealizeSession
    {
        private const string ToolbarName = "__PrefixModToolbar";
        private const string HitboxName = "__PrefixModHitbox";
        private const string ModalName = "__PrefixModModal";

        // Applied by CreateText/SetLayoutSize: sizes passed to them are pre-scale (14 -> 20; the game's own body text is 16).
        private const float UiScale = 1.4f;

        private static readonly string[] TierNames = { "", "白", "绿", "蓝", "紫", "橙", "红" };
        private static readonly Color[] TierColors =
        {
            Color.white,
            new Color(0.88f, 0.88f, 0.88f, 1f), // 1 白
            new Color(0.45f, 0.88f, 0.45f, 1f), // 2 绿
            new Color(0.42f, 0.75f, 1.00f, 1f), // 3 蓝
            new Color(0.80f, 0.52f, 1.00f, 1f), // 4 紫
            new Color(1.00f, 0.70f, 0.28f, 1f), // 5 橙
            new Color(1.00f, 0.38f, 0.38f, 1f), // 6 红
        };
        private static readonly string[] TierHex = { "#FFFFFF", "#E0E0E0", "#73E073", "#6BBFFF", "#CC85FF", "#FFB347", "#FF6161" };

        private static UIMartialRealize _ui;
        private static bool _pendingInit;
        private static int[] _originalValues;
        private static Button _undoBtn;
        private static Text _undoText;
        private static Text _countHintText;
        private static ModalController _modal;

        internal static bool IsModalOpen => _modal != null && _modal.Root != null && _modal.Root.activeSelf;

        internal static void OnInitDataPrefix(UIMartialRealize ui)
        {
            CloseModal();
            _pendingInit = true;
        }

        internal static void OnDestroyUI(UIMartialRealize ui)
        {
            if (_ui == ui)
            {
                CloseModal();
                _ui = null;
                _pendingInit = false;
                _originalValues = null;
                _undoBtn = null;
                _undoText = null;
                _countHintText = null;
            }
        }

        internal static bool OnUpdate(UIMartialRealize ui)
        {
            if (_ui != ui || !IsModalOpen)
                return true;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CloseModal();
                return false;
            }
            return true;
        }

        internal static void OnUpdateUI(UIMartialRealize ui)
        {
            if (ui == null || ui.martialData == null) return;
            if (_pendingInit || _ui != ui)
            {
                CloseModal();
                _ui = ui;
                _pendingInit = false;
                _originalValues = ReadRawValues(ui.martialData);
            }

            try
            {
                EnsureToolbar(ui);
                UpdateToolbarState(ui);
                AttachRowHitboxes(ui);
                BringModOverlaysToFront(ui);
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Error($"OnUpdateUI failed: {ex}");
            }
        }

        private static Font GetGameFont(UIMartialRealize ui)
        {
            if (ui != null)
            {
                // Not textTitle: it is the only text here using the heavy display font; prefix rows and buttons share textName's.
                if (ui.textName != null && ui.textName.font != null) return ui.textName.font;
                if (ui.textOK != null && ui.textOK.font != null) return ui.textOK.font;
            }
            return Resources.GetBuiltinResource<Font>("Arial.ttf");
        }

        private static int[] ReadRawValues(DataProps.MartialData martialData)
        {
            var arr = martialData?.data?.values;
            if (arr == null) return null;
            int len = arr.Length;
            var copy = new int[len];
            for (int i = 0; i < len; i++)
                copy[i] = arr[i];
            return copy;
        }

        private static bool HasChanges(UIMartialRealize ui)
        {
            if (_originalValues == null) return false;
            var cur = ui?.martialData?.data?.values;
            if (cur == null || cur.Length != _originalValues.Length) return true;
            for (int i = 0; i < _originalValues.Length; i++)
            {
                if (cur[i] != _originalValues[i]) return true;
            }
            return false;
        }

        private static void EnsureToolbar(UIMartialRealize ui)
        {
            var existing = ui.transform.Find(ToolbarName);
            if (existing != null)
            {
                if (_undoBtn == null)
                {
                    var undoTf = existing.Find("BtnUndo");
                    if (undoTf != null)
                    {
                        _undoBtn = undoTf.GetComponent<Button>();
                        _undoText = undoTf.GetComponentInChildren<Text>();
                    }
                }
                if (_countHintText == null)
                {
                    var hintTf = existing.Find("Hint");
                    if (hintTf != null)
                        _countHintText = hintTf.GetComponent<Text>();
                }
                return;
            }

            Font font = GetGameFont(ui);
            var barGo = CreatePanel(ToolbarName, ui.transform, new Color(0.09f, 0.10f, 0.13f, 0.92f));
            var barRt = barGo.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.5f, 1f);
            barRt.anchorMax = new Vector2(0.5f, 1f);
            barRt.pivot = new Vector2(0.5f, 1f);
            barRt.anchoredPosition = new Vector2(0f, -14f);
            barRt.sizeDelta = new Vector2(640f, 44f) * UiScale;
            AddOutline(barGo, new Color(0.76f, 0.62f, 0.34f, 0.75f));

            var hlg = barGo.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(12, 12, 6, 6);
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            var title = CreateText("Title", barGo.transform, "词条修改", font, 16, new Color(0.95f, 0.80f, 0.42f, 1f), TextAnchor.MiddleLeft);
            SetLayoutSize(title.gameObject, prefWidth: 74f);

            var addBtn = CreateButton("BtnAdd", barGo.transform, "+ 添加词条", font, 14,
                new Color(0.18f, 0.42f, 0.30f, 1f), Color.white, () => OpenModal(ui, -1));
            SetLayoutSize(addBtn.gameObject, prefWidth: 96f);

            var maxBtn = CreateButton("BtnMaxAll", barGo.transform, "全部满红", font, 14,
                new Color(0.55f, 0.22f, 0.20f, 1f), Color.white, () => MaxAllPrefixes(ui));
            SetLayoutSize(maxBtn.gameObject, prefWidth: 88f);

            _undoBtn = CreateButton("BtnUndo", barGo.transform, "撤销", font, 14,
                new Color(0.28f, 0.30f, 0.36f, 1f), Color.white, () => UndoAll(ui));
            SetLayoutSize(_undoBtn.gameObject, prefWidth: 64f);
            _undoText = _undoBtn.GetComponentInChildren<Text>();

            _countHintText = CreateText("Hint", barGo.transform, "点击下方词条可替换 / 调品质 / 删除", font, 13,
                new Color(0.76f, 0.78f, 0.82f, 1f), TextAnchor.MiddleRight);
            SetLayoutSize(_countHintText.gameObject, flexWidth: 1f);
        }

        private static void UpdateToolbarState(UIMartialRealize ui)
        {
            if (_undoBtn != null)
            {
                bool changed = HasChanges(ui);
                _undoBtn.interactable = changed;
                if (_undoText != null)
                    _undoText.color = changed ? Color.white : new Color(0.55f, 0.55f, 0.58f, 1f);
            }
            if (_countHintText != null)
            {
                int total = ui.prefixDatas != null ? ui.prefixDatas.Count : 0;
                int unlocked = ui.prefixDatasUnlock != null ? ui.prefixDatasUnlock.Count : 0;
                _countHintText.text = $"词条 {total} 条（已解锁 {unlocked}）· 点击词条编辑";
            }
        }

        private static Transform GetActivePrefixRoot(UIMartialRealize ui)
        {
            if (ui.goPrefixRoot != null && ui.goPrefixRoot.activeInHierarchy && ui.goPrefixRoot.transform.childCount > 0)
                return ui.goPrefixRoot.transform;
            if (ui.goPrefixRoot_En != null && ui.goPrefixRoot_En.activeInHierarchy && ui.goPrefixRoot_En.transform.childCount > 0)
                return ui.goPrefixRoot_En.transform;
            if (ui.goPrefixRoot != null && ui.goPrefixRoot.activeInHierarchy)
                return ui.goPrefixRoot.transform;
            if (ui.goPrefixRoot_En != null && ui.goPrefixRoot_En.activeInHierarchy)
                return ui.goPrefixRoot_En.transform;
            return ui.goPrefixRoot != null ? ui.goPrefixRoot.transform : null;
        }

        private static void AttachRowHitboxes(UIMartialRealize ui)
        {
            var root = GetActivePrefixRoot(ui);
            if (root == null || ui.prefixDatas == null) return;

            int activeIdx = 0;
            int prefixCount = ui.prefixDatas.Count;
            for (int c = 0; c < root.childCount && activeIdx < prefixCount; c++)
            {
                var child = root.GetChild(c);
                if (child == null || !child.gameObject.activeSelf) continue;

                int slotIndex = activeIdx++;
                var oldHitbox = child.Find(HitboxName);
                if (oldHitbox != null)
                    UnityEngine.Object.Destroy(oldHitbox.gameObject);

                var hitGo = new GameObject(HitboxName);
                hitGo.transform.SetParent(child, false);

                var rt = hitGo.AddComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;

                var le = hitGo.AddComponent<LayoutElement>();
                le.ignoreLayout = true;

                var img = hitGo.AddComponent<Image>();
                img.color = Color.white;
                img.raycastTarget = true;

                var btn = hitGo.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.transition = Selectable.Transition.ColorTint;
                var colors = btn.colors;
                colors.normalColor = new Color(1f, 0.86f, 0.45f, 0.01f);
                colors.highlightedColor = new Color(1f, 0.86f, 0.45f, 0.16f);
                colors.pressedColor = new Color(1f, 0.86f, 0.45f, 0.28f);
                colors.selectedColor = new Color(1f, 0.86f, 0.45f, 0.08f);
                colors.fadeDuration = 0.08f;
                btn.colors = colors;

                int capturedSlot = slotIndex;
                btn.onClick.AddListener((Action)(() => OpenModal(ui, capturedSlot)));
            }
        }

        private static void BringModOverlaysToFront(UIMartialRealize ui)
        {
            var bar = ui.transform.Find(ToolbarName);
            if (bar != null) bar.SetAsLastSibling();
            if (_modal != null && _modal.Root != null)
                _modal.Root.transform.SetAsLastSibling();
        }

        private static void OpenModal(UIMartialRealize ui, int slotIndex)
        {
            if (ui == null || ui.martialData == null) return;
            if (ui.cq != null && !ui.cqEnd)
            {
                UITipItem.AddTip("参悟动画播放中，请稍候再编辑", 1.5f);
                return;
            }
            CloseModal();
            try
            {
                _modal = new ModalController(ui, slotIndex, GetGameFont(ui));
                _modal.Build();
            }
            catch (Exception ex)
            {
                PrefixEditorMod.Log?.Error($"OpenModal failed: {ex}");
                CloseModal();
            }
        }

        internal static void CloseModal()
        {
            if (_modal != null)
            {
                _modal.Dispose();
                _modal = null;
            }
        }

        private static void MaxAllPrefixes(UIMartialRealize ui)
        {
            var parsed = PrefixValuesCodec.Parse(ReadRawValues(ui?.martialData));
            if (parsed == null || parsed.Prefixes.Count == 0) return;

            int skillType = (int)ui.martialData.martialType;
            int baseID = ui.martialData.baseID;
            var confPrefix = g.conf.battleSkillPrefixValue;

            for (int i = 0; i < parsed.Prefixes.Count; i++)
            {
                var entry = parsed.Prefixes[i];
                var item = confPrefix.GetItem(skillType, baseID, entry.Number);
                GetTierRange(item, out _, out int maxTier);
                entry.PrefixLevel = PrefixValuesCodec.EncodePrefixLevel(maxTier, 100);
                parsed.Prefixes[i] = entry;
            }

            ApplyValues(ui, PrefixValuesCodec.Build(parsed), "已将全部词条升至最高品质满值");
        }

        private static void UndoAll(UIMartialRealize ui)
        {
            if (_originalValues == null || !HasChanges(ui)) return;
            var copy = new int[_originalValues.Length];
            Array.Copy(_originalValues, copy, _originalValues.Length);
            ApplyValues(ui, copy, "已撤销本次词条修改");
        }

        internal static void ApplyValues(UIMartialRealize ui, int[] newValues, string toast)
        {
            if (ui == null || ui.martialData == null || ui.martialData.data == null || newValues == null)
                return;

            var il2Arr = new Il2CppStructArray<int>(newValues.Length);
            for (int i = 0; i < newValues.Length; i++)
                il2Arr[i] = newValues[i];
            ui.martialData.data.SetValues(il2Arr);

            // If this martial is currently equipped on the player, rebuild its WorldUnitEquip effects immediately.
            try
            {
                var player = g.world?.playerUnit;
                string soleID = ui.martialData.data.soleID;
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

            // Refresh UIMartialRealize and parent UIPlayerInfo if open.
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

            if (!string.IsNullOrEmpty(toast))
                UITipItem.AddTip(toast, 1.5f);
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
            catch
            {
                minTier = 1;
                maxTier = 6;
            }
        }

        internal static string FormatPrefixPreview(
            DataProps.MartialData martialData,
            ConfBattleSkillPrefixValueItem item,
            int prefixLevel,
            out int resolvedLevel,
            out string plainText)
        {
            resolvedLevel = 1;
            plainText = string.Empty;
            if (martialData == null || item == null) return string.Empty;

            var valueData = new BattleSkillValueData(martialData);
            resolvedLevel = PrefixValuesCodec.Clamp(
                g.conf.battleSkillPrefixValue.PrefixLevelToLevel(prefixLevel, valueData, item), 1, 6);

            var sp = new SkillPrefixData();
            sp.index = 0;
            sp.prefixValueItem = item;
            sp.prefixLevel = prefixLevel;
            sp.level = resolvedLevel;

            string raw = GameTool.LS(item.desc);
            if (string.IsNullOrEmpty(raw))
                raw = item.desc ?? string.Empty;

            string rich;
            try
            {
                rich = UIMartialInfoTool.GetDescRichText(sp, raw, valueData, string.Empty, string.Empty, 1, true);
            }
            catch
            {
                rich = raw;
            }

            string normalized = PrefixValuesCodec.ToUguiRichText(rich);
            plainText = PrefixValuesCodec.StripRichText(normalized);
            string colorHex = TierHex[PrefixValuesCodec.Clamp(resolvedLevel, 1, 6)];
            return $"<color={colorHex}>{normalized}</color>";
        }

        // --- UGUI Builder Helpers ---

        internal static GameObject CreatePanel(string name, Transform parent, Color bgColor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            img.color = bgColor;
            return go;
        }

        internal static Outline AddOutline(GameObject go, Color color)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(1.2f, -1.2f);
            return outline;
        }

        internal static Text CreateText(string name, Transform parent, string content, Font font, int fontSize, Color color, TextAnchor align)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = Mathf.RoundToInt(fontSize * UiScale);
            t.color = color;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            t.text = content;
            return t;
        }

        internal static Button CreateButton(string name, Transform parent, string label, Font font, int fontSize, Color bgColor, Color textColor, Action onClick)
        {
            var go = CreatePanel(name, parent, bgColor);
            var img = go.GetComponent<Image>();

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.ColorTint;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.16f, 1.16f, 1.16f, 1f);
            colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.65f);
            colors.fadeDuration = 0.08f;
            btn.colors = colors;

            if (onClick != null)
                btn.onClick.AddListener((Action)onClick);

            var txt = CreateText("Label", go.transform, label, font, fontSize, textColor, TextAnchor.MiddleCenter);
            var trt = txt.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(4f, 2f);
            trt.offsetMax = new Vector2(-4f, -2f);
            return btn;
        }

        internal static LayoutElement SetLayoutSize(GameObject go, float minWidth = -1f, float prefWidth = -1f, float flexWidth = -1f, float minHeight = -1f, float prefHeight = -1f, float flexHeight = -1f)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (minWidth >= 0f) le.minWidth = minWidth * UiScale;
            if (prefWidth >= 0f) le.preferredWidth = prefWidth * UiScale;
            if (flexWidth >= 0f) le.flexibleWidth = flexWidth;
            if (minHeight >= 0f) le.minHeight = minHeight * UiScale;
            if (prefHeight >= 0f) le.preferredHeight = prefHeight * UiScale;
            if (flexHeight >= 0f) le.flexibleHeight = flexHeight;
            return le;
        }

        private sealed class CandidateRow
        {
            public ConfBattleSkillPrefixValueItem Item;
            public int MinTier;
            public int MaxTier;
            public string PlainSearchText;
            public bool BlockedByDuplicate;
            public GameObject RowGo;
            public Image BgImage;
        }

        private sealed class ModalController
        {
            private readonly UIMartialRealize _ui;
            private readonly int _slotIndex; // -1 = Add Mode, >= 0 = Edit Mode
            private readonly Font _font;
            private readonly ParsedMartialValues _parsed;
            private readonly HashSet<int> _otherSlotNumbers = new HashSet<int>();
            private readonly List<CandidateRow> _candidates = new List<CandidateRow>();

            public GameObject Root { get; private set; }

            private ConfBattleSkillPrefixValueItem _selectedItem;
            private int _selectedTier = 6;
            private int _selectedRoll = 100;

            private Text _previewText;
            private Text _metaText;
            private readonly Button[] _tierButtons = new Button[7];
            private readonly Image[] _tierButtonImages = new Image[7];
            private Slider _rollSlider;
            private Text _rollValueText;
            private InputField _searchInput;
            private Text _matchCountText;
            private Button _saveBtn;
            private bool _suppressSlider;

            public ModalController(UIMartialRealize ui, int slotIndex, Font font)
            {
                _ui = ui;
                _slotIndex = slotIndex;
                _font = font;
                _parsed = PrefixValuesCodec.Parse(ReadRawValues(ui.martialData));
            }

            public void Build()
            {
                if (_parsed == null) return;

                for (int i = 0; i < _parsed.Prefixes.Count; i++)
                {
                    if (i != _slotIndex)
                        _otherSlotNumbers.Add(_parsed.Prefixes[i].Number);
                }

                // Initialize selection state
                if (_slotIndex >= 0 && _slotIndex < _parsed.Prefixes.Count)
                {
                    var cur = _parsed.Prefixes[_slotIndex];
                    _selectedItem = g.conf.battleSkillPrefixValue.GetItem(
                        (int)_ui.martialData.martialType, _ui.martialData.baseID, cur.Number);
                    PrefixValuesCodec.DecodePrefixLevel(cur.PrefixLevel, out _selectedTier, out _selectedRoll);
                }
                else
                {
                    _selectedTier = 6;
                    _selectedRoll = 100;
                }

                // Backdrop (blocks underlying clicks)
                Root = CreatePanel(ModalName, _ui.transform, new Color(0f, 0f, 0f, 0.68f));
                var rootRt = Root.GetComponent<RectTransform>();
                rootRt.anchorMin = Vector2.zero;
                rootRt.anchorMax = Vector2.one;
                rootRt.offsetMin = Vector2.zero;
                rootRt.offsetMax = Vector2.zero;
                Root.GetComponent<Image>().raycastTarget = true;

                // Card container
                var card = CreatePanel("Card", Root.transform, new Color(0.11f, 0.12f, 0.15f, 0.98f));
                var cardRt = card.GetComponent<RectTransform>();
                cardRt.anchorMin = new Vector2(0.5f, 0.5f);
                cardRt.anchorMax = new Vector2(0.5f, 0.5f);
                cardRt.pivot = new Vector2(0.5f, 0.5f);
                cardRt.sizeDelta = new Vector2(920f * UiScale, 1000f); // height is capped by the 1080-high canvas; the list absorbs the difference
                AddOutline(card, new Color(0.78f, 0.64f, 0.36f, 0.9f));

                var vlg = card.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(16, 16, 12, 12);
                vlg.spacing = 8f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                BuildHeader(card.transform);
                BuildPreviewBox(card.transform);
                BuildTierAndRollControls(card.transform);
                BuildSearchBar(card.transform);
                BuildCandidateList(card.transform);
                BuildFooter(card.transform);

                // Default selection for Add Mode: first non-blocked candidate
                if (_selectedItem == null)
                {
                    for (int i = 0; i < _candidates.Count; i++)
                    {
                        if (!_candidates[i].BlockedByDuplicate)
                        {
                            _selectedItem = _candidates[i].Item;
                            break;
                        }
                    }
                }

                ClampSelectionToItem();
                RefreshPreviewAndControls();
                RefreshCandidateHighlights();
                ApplySearchFilter(string.Empty);
                Root.transform.SetAsLastSibling();
            }

            private void BuildHeader(Transform parent)
            {
                var row = new GameObject("Header");
                row.transform.SetParent(parent, false);
                row.AddComponent<RectTransform>();
                SetLayoutSize(row, minHeight: 28f, prefHeight: 28f, flexHeight: 0f);

                var hlg = row.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 8f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = true;

                string titleStr = _slotIndex >= 0
                    ? $"编辑第 {_slotIndex + 1} 条词条"
                    : "添加新词条（当前功法合法词条池）";
                var title = CreateText("Title", row.transform, titleStr, _font, 18,
                    new Color(0.96f, 0.82f, 0.46f, 1f), TextAnchor.MiddleLeft);
                SetLayoutSize(title.gameObject, flexWidth: 1f);

                var closeBtn = CreateButton("BtnClose", row.transform, "×", _font, 16,
                    new Color(0.32f, 0.22f, 0.22f, 1f), Color.white, CloseModal);
                SetLayoutSize(closeBtn.gameObject, prefWidth: 28f);
            }

            private void BuildPreviewBox(Transform parent)
            {
                var box = CreatePanel("PreviewBox", parent, new Color(0.07f, 0.08f, 0.10f, 1f));
                AddOutline(box, new Color(0.35f, 0.36f, 0.42f, 0.8f));
                SetLayoutSize(box, minHeight: 62f, prefHeight: 62f, flexHeight: 0f);

                var vlg = box.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(10, 10, 6, 6);
                vlg.spacing = 2f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                _previewText = CreateText("PreviewText", box.transform, "", _font, 16, Color.white, TextAnchor.MiddleLeft);
                _previewText.resizeTextForBestFit = true;
                _previewText.resizeTextMinSize = 12;
                _previewText.resizeTextMaxSize = _previewText.fontSize;
                _previewText.verticalOverflow = VerticalWrapMode.Truncate;
                SetLayoutSize(_previewText.gameObject, minHeight: 32f, prefHeight: 32f, flexHeight: 0f);

                _metaText = CreateText("MetaText", box.transform, "", _font, 12,
                    new Color(0.66f, 0.69f, 0.75f, 1f), TextAnchor.MiddleLeft);
                SetLayoutSize(_metaText.gameObject, minHeight: 16f, prefHeight: 16f, flexHeight: 0f);
            }

            private void BuildTierAndRollControls(Transform parent)
            {
                var panel = CreatePanel("ControlsPanel", parent, new Color(0.14f, 0.15f, 0.19f, 1f));
                SetLayoutSize(panel, minHeight: 64f, prefHeight: 64f, flexHeight: 0f);

                var vlg = panel.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(10, 10, 6, 6);
                vlg.spacing = 4f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                // Row 1: Tier buttons
                var tierRow = new GameObject("TierRow");
                tierRow.transform.SetParent(panel.transform, false);
                tierRow.AddComponent<RectTransform>();
                SetLayoutSize(tierRow, minHeight: 24f, prefHeight: 24f, flexHeight: 0f);

                var thlg = tierRow.AddComponent<HorizontalLayoutGroup>();
                thlg.spacing = 6f;
                thlg.childAlignment = TextAnchor.MiddleLeft;
                thlg.childControlWidth = true;
                thlg.childControlHeight = true;
                thlg.childForceExpandWidth = false;
                thlg.childForceExpandHeight = true;

                var tierLabel = CreateText("TierLabel", tierRow.transform, "词条品质：", _font, 14,
                    new Color(0.86f, 0.88f, 0.92f, 1f), TextAnchor.MiddleLeft);
                SetLayoutSize(tierLabel.gameObject, prefWidth: 74f);

                for (int t = 1; t <= 6; t++)
                {
                    int tier = t;
                    var btn = CreateButton($"Tier_{t}", tierRow.transform, TierNames[t], _font, 14,
                        new Color(0.22f, 0.24f, 0.28f, 1f), TierColors[t], () =>
                        {
                            _selectedTier = tier;
                            RefreshPreviewAndControls();
                        });
                    SetLayoutSize(btn.gameObject, prefWidth: 54f);
                    _tierButtons[t] = btn;
                    _tierButtonImages[t] = btn.GetComponent<Image>();
                }

                var spacer = new GameObject("Spacer");
                spacer.transform.SetParent(tierRow.transform, false);
                spacer.AddComponent<RectTransform>();
                SetLayoutSize(spacer, flexWidth: 1f);

                var maxThisBtn = CreateButton("BtnMaxTierRoll", tierRow.transform, "拉满(红100%)", _font, 12,
                    new Color(0.55f, 0.24f, 0.20f, 1f), new Color(1f, 0.90f, 0.55f, 1f), () =>
                    {
                        GetTierRange(_selectedItem, out _, out int maxT);
                        _selectedTier = maxT;
                        _selectedRoll = 100;
                        RefreshPreviewAndControls();
                    });
                SetLayoutSize(maxThisBtn.gameObject, prefWidth: 96f);

                // Row 2: Roll slider + presets
                var rollRow = new GameObject("RollRow");
                rollRow.transform.SetParent(panel.transform, false);
                rollRow.AddComponent<RectTransform>();
                SetLayoutSize(rollRow, minHeight: 24f, prefHeight: 24f, flexHeight: 0f);

                var rhlg = rollRow.AddComponent<HorizontalLayoutGroup>();
                rhlg.spacing = 6f;
                rhlg.childAlignment = TextAnchor.MiddleLeft;
                rhlg.childControlWidth = true;
                rhlg.childControlHeight = true;
                rhlg.childForceExpandWidth = false;
                rhlg.childForceExpandHeight = true;

                var rollLabel = CreateText("RollLabel", rollRow.transform, "档内数值：", _font, 14,
                    new Color(0.86f, 0.88f, 0.92f, 1f), TextAnchor.MiddleLeft);
                SetLayoutSize(rollLabel.gameObject, prefWidth: 74f);

                _rollSlider = CreateSlider("RollSlider", rollRow.transform);
                SetLayoutSize(_rollSlider.gameObject, flexWidth: 1f);
                _rollSlider.onValueChanged.AddListener((Action<float>)(v =>
                {
                    if (_suppressSlider) return;
                    _selectedRoll = PrefixValuesCodec.Clamp(Mathf.RoundToInt(v), 1, 100);
                    RefreshPreviewAndControls();
                }));

                _rollValueText = CreateText("RollVal", rollRow.transform, "100%", _font, 13,
                    new Color(0.98f, 0.86f, 0.45f, 1f), TextAnchor.MiddleCenter);
                SetLayoutSize(_rollValueText.gameObject, prefWidth: 74f);

                var bMin = CreateButton("RollMin", rollRow.transform, "最低", _font, 12,
                    new Color(0.24f, 0.26f, 0.30f, 1f), Color.white, () => { _selectedRoll = 1; RefreshPreviewAndControls(); });
                SetLayoutSize(bMin.gameObject, prefWidth: 44f);

                var bMid = CreateButton("RollMid", rollRow.transform, "50%", _font, 12,
                    new Color(0.24f, 0.26f, 0.30f, 1f), Color.white, () => { _selectedRoll = 50; RefreshPreviewAndControls(); });
                SetLayoutSize(bMid.gameObject, prefWidth: 44f);

                var bMax = CreateButton("RollMax", rollRow.transform, "满值", _font, 12,
                    new Color(0.22f, 0.44f, 0.30f, 1f), Color.white, () => { _selectedRoll = 100; RefreshPreviewAndControls(); });
                SetLayoutSize(bMax.gameObject, prefWidth: 46f);
            }

            private void BuildSearchBar(Transform parent)
            {
                var row = new GameObject("SearchRow");
                row.transform.SetParent(parent, false);
                row.AddComponent<RectTransform>();
                SetLayoutSize(row, minHeight: 28f, prefHeight: 28f, flexHeight: 0f);

                var hlg = row.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 6f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = true;

                _searchInput = CreateInputField("SearchInput", row.transform, "搜索合法词条（输入关键词筛选，如：冷却、伤害、灵力、范围...）", _font);
                SetLayoutSize(_searchInput.gameObject, flexWidth: 1f);
                _searchInput.onValueChanged.AddListener((Action<string>)ApplySearchFilter);

                var clearBtn = CreateButton("BtnClearSearch", row.transform, "清空", _font, 12,
                    new Color(0.26f, 0.28f, 0.33f, 1f), Color.white, () =>
                    {
                        _searchInput.text = string.Empty;
                        ApplySearchFilter(string.Empty);
                    });
                SetLayoutSize(clearBtn.gameObject, prefWidth: 48f);

                _matchCountText = CreateText("MatchCount", row.transform, "", _font, 12,
                    new Color(0.70f, 0.74f, 0.80f, 1f), TextAnchor.MiddleRight);
                SetLayoutSize(_matchCountText.gameObject, prefWidth: 110f);
            }

            private void BuildCandidateList(Transform parent)
            {
                var container = CreatePanel("ListContainer", parent, new Color(0.08f, 0.09f, 0.11f, 1f));
                AddOutline(container, new Color(0.30f, 0.32f, 0.38f, 0.8f));
                SetLayoutSize(container, minHeight: 340f, prefHeight: 480f, flexHeight: 1f);

                // Viewport
                var viewport = new GameObject("Viewport");
                viewport.transform.SetParent(container.transform, false);
                var vpRt = viewport.AddComponent<RectTransform>();
                vpRt.anchorMin = Vector2.zero;
                vpRt.anchorMax = Vector2.one;
                vpRt.offsetMin = new Vector2(4f, 4f);
                vpRt.offsetMax = new Vector2(-18f, -4f);
                var vpImg = viewport.AddComponent<Image>();
                vpImg.color = new Color(0f, 0f, 0f, 0.01f);
                viewport.AddComponent<RectMask2D>();

                // Content
                var content = new GameObject("Content");
                content.transform.SetParent(viewport.transform, false);
                var contentRt = content.AddComponent<RectTransform>();
                contentRt.anchorMin = new Vector2(0f, 1f);
                contentRt.anchorMax = new Vector2(1f, 1f);
                contentRt.pivot = new Vector2(0.5f, 1f);
                contentRt.anchoredPosition = Vector2.zero;
                contentRt.sizeDelta = Vector2.zero;

                var vlg = content.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(4, 4, 4, 4);
                vlg.spacing = 4f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = false;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                var csf = content.AddComponent<ContentSizeFitter>();
                csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                // Vertical Scrollbar
                var sbGo = CreatePanel("Scrollbar", container.transform, new Color(0.15f, 0.16f, 0.20f, 1f));
                var sbRt = sbGo.GetComponent<RectTransform>();
                sbRt.anchorMin = new Vector2(1f, 0f);
                sbRt.anchorMax = new Vector2(1f, 1f);
                sbRt.pivot = new Vector2(1f, 0.5f);
                sbRt.offsetMin = new Vector2(-14f, 4f);
                sbRt.offsetMax = new Vector2(-2f, -4f);

                var handleGo = CreatePanel("Handle", sbGo.transform, new Color(0.55f, 0.48f, 0.34f, 0.85f));
                var handleRt = handleGo.GetComponent<RectTransform>();
                handleRt.anchorMin = Vector2.zero;
                handleRt.anchorMax = Vector2.one;
                handleRt.offsetMin = Vector2.zero;
                handleRt.offsetMax = Vector2.zero;

                var scrollbar = sbGo.AddComponent<Scrollbar>();
                scrollbar.direction = Scrollbar.Direction.BottomToTop;
                scrollbar.handleRect = handleRt;
                scrollbar.targetGraphic = handleGo.GetComponent<Image>();

                var sr = container.AddComponent<ScrollRect>();
                sr.viewport = vpRt;
                sr.content = contentRt;
                sr.horizontal = false;
                sr.vertical = true;
                sr.movementType = ScrollRect.MovementType.Clamped;
                sr.scrollSensitivity = 36f;
                sr.verticalScrollbar = scrollbar;
                sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

                // Populate legal prefix pool for (martialType, baseID)
                var pool = g.conf.battleSkillPrefixValue.GetItems((int)_ui.martialData.martialType, _ui.martialData.baseID);
                var seen = new HashSet<int>();
                if (pool != null)
                {
                    for (int i = 0; i < pool.Count; i++)
                    {
                        var item = pool[i];
                        if (item == null || !seen.Add(item.number)) continue;
                        if (string.IsNullOrEmpty(item.desc) || item.desc == "0") continue;

                        GetTierRange(item, out int minT, out int maxT);
                        int previewLevel = PrefixValuesCodec.EncodePrefixLevel(maxT, 100);
                        string rich = FormatPrefixPreview(_ui.martialData, item, previewLevel, out _, out string plain);
                        if (string.IsNullOrEmpty(plain)) continue;

                        bool alreadyOnOtherSlot = _otherSlotNumbers.Contains(item.number);
                        bool blocked = alreadyOnOtherSlot && item.multi == 0;

                        string tag = "";
                        if (_selectedItem != null && _selectedItem.number == item.number)
                            tag = "<color=#FFD966>[当前]</color> ";
                        else if (blocked)
                            tag = "<color=#FF7777>[已有·不可重复]</color> ";
                        else if (alreadyOnOtherSlot)
                            tag = "<color=#8CC8FF>[已有·可叠加]</color> ";

                        var rowGo = CreatePanel($"Cand_{item.number}", content.transform, new Color(0.14f, 0.15f, 0.19f, 1f));
                        var rowRt = rowGo.GetComponent<RectTransform>();
                        rowRt.sizeDelta = new Vector2(0f, 38f * UiScale);
                        var rowBg = rowGo.GetComponent<Image>();

                        var btn = rowGo.AddComponent<Button>();
                        btn.targetGraphic = rowBg;
                        btn.interactable = !blocked;
                        var colors = btn.colors;
                        colors.normalColor = Color.white;
                        colors.highlightedColor = new Color(1.22f, 1.18f, 1.08f, 1f);
                        colors.pressedColor = new Color(0.88f, 0.88f, 0.88f, 1f);
                        colors.disabledColor = new Color(0.65f, 0.65f, 0.65f, 0.55f);
                        btn.colors = colors;

                        var label = CreateText("Text", rowGo.transform, $"{tag}{rich}", _font, 14, Color.white, TextAnchor.MiddleLeft);
                        label.resizeTextForBestFit = true;
                        label.resizeTextMinSize = 11;
                        label.resizeTextMaxSize = label.fontSize;
                        label.verticalOverflow = VerticalWrapMode.Truncate;
                        var lrt = label.GetComponent<RectTransform>();
                        lrt.anchorMin = Vector2.zero;
                        lrt.anchorMax = Vector2.one;
                        lrt.offsetMin = new Vector2(10f, 2f);
                        lrt.offsetMax = new Vector2(-10f, -2f);

                        var cand = new CandidateRow
                        {
                            Item = item,
                            MinTier = minT,
                            MaxTier = maxT,
                            PlainSearchText = $"{item.number} {plain}",
                            BlockedByDuplicate = blocked,
                            RowGo = rowGo,
                            BgImage = rowBg
                        };
                        _candidates.Add(cand);

                        var capturedItem = item;
                        btn.onClick.AddListener((Action)(() =>
                        {
                            _selectedItem = capturedItem;
                            ClampSelectionToItem();
                            RefreshPreviewAndControls();
                            RefreshCandidateHighlights();
                        }));
                    }
                }
            }

            private void BuildFooter(Transform parent)
            {
                var row = new GameObject("Footer");
                row.transform.SetParent(parent, false);
                row.AddComponent<RectTransform>();
                SetLayoutSize(row, minHeight: 32f, prefHeight: 32f, flexHeight: 0f);

                var hlg = row.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 8f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = true;

                if (_slotIndex >= 0)
                {
                    bool canDelete = _parsed.Prefixes.Count > 1;
                    var delBtn = CreateButton("BtnDelete", row.transform, "删除此词条", _font, 13,
                        new Color(0.55f, 0.18f, 0.18f, 1f), Color.white, () =>
                        {
                            if (_parsed.Prefixes.Count <= 1)
                            {
                                UITipItem.AddTip("至少保留 1 条词条", 1.5f);
                                return;
                            }
                            _parsed.Prefixes.RemoveAt(_slotIndex);
                            var vals = PrefixValuesCodec.Build(_parsed);
                            CloseModal();
                            ApplyValues(_ui, vals, "已删除词条");
                        });
                    delBtn.interactable = canDelete;
                    SetLayoutSize(delBtn.gameObject, prefWidth: 96f);
                }

                var note = CreateText("PoolNote", row.transform, "列表以最高档满值预览 · 点选后可调品质/数值", _font, 12,
                    new Color(0.62f, 0.65f, 0.72f, 1f), TextAnchor.MiddleLeft);
                SetLayoutSize(note.gameObject, flexWidth: 1f);

                var cancelBtn = CreateButton("BtnCancel", row.transform, "取消", _font, 13,
                    new Color(0.28f, 0.30f, 0.35f, 1f), Color.white, CloseModal);
                SetLayoutSize(cancelBtn.gameObject, prefWidth: 72f);

                string saveLabel = _slotIndex >= 0 ? "保存修改" : "确认添加";
                _saveBtn = CreateButton("BtnSave", row.transform, saveLabel, _font, 13,
                    new Color(0.18f, 0.48f, 0.32f, 1f), Color.white, SaveAndClose);
                SetLayoutSize(_saveBtn.gameObject, prefWidth: 96f);
            }

            private void SaveAndClose()
            {
                if (_selectedItem == null) return;
                if (_otherSlotNumbers.Contains(_selectedItem.number) && _selectedItem.multi == 0)
                {
                    UITipItem.AddTip("该词条不可重复添加", 1.5f);
                    return;
                }

                ClampSelectionToItem();
                int encoded = PrefixValuesCodec.EncodePrefixLevel(_selectedTier, _selectedRoll);
                var entry = new PrefixEntry(_selectedItem.number, encoded);

                string toast;
                if (_slotIndex >= 0 && _slotIndex < _parsed.Prefixes.Count)
                {
                    _parsed.Prefixes[_slotIndex] = entry;
                    toast = "词条已修改";
                }
                else
                {
                    _parsed.Prefixes.Add(entry);
                    toast = "已添加新词条";
                }
                if (_otherSlotNumbers.Contains(_selectedItem.number))
                    toast += "（叠加时条件/门槛数值也会叠加，可能更难触发）";

                var vals = PrefixValuesCodec.Build(_parsed);
                CloseModal();
                ApplyValues(_ui, vals, toast);
            }

            private void ClampSelectionToItem()
            {
                GetTierRange(_selectedItem, out int minT, out int maxT);
                _selectedTier = PrefixValuesCodec.Clamp(_selectedTier, minT, maxT);
                _selectedRoll = PrefixValuesCodec.Clamp(_selectedRoll, 1, 100);
            }

            private void RefreshPreviewAndControls()
            {
                if (_selectedItem == null)
                {
                    if (_previewText != null) _previewText.text = "<color=#AAAAAA>当前功法没有可添加的新词条</color>";
                    if (_metaText != null) _metaText.text = "";
                    if (_saveBtn != null) _saveBtn.interactable = false;
                    return;
                }

                GetTierRange(_selectedItem, out int minT, out int maxT);
                _selectedTier = PrefixValuesCodec.Clamp(_selectedTier, minT, maxT);
                int prefixLevel = PrefixValuesCodec.EncodePrefixLevel(_selectedTier, _selectedRoll);

                string preview = FormatPrefixPreview(_ui.martialData, _selectedItem, prefixLevel, out int resolvedTier, out _);
                if (_previewText != null) _previewText.text = preview;

                bool isPerfect = _selectedTier == maxT && _selectedRoll == 100;
                if (_metaText != null)
                {
                    string perfectTag = isPerfect ? " · <color=#FFD966>完美满值</color>" : "";
                    _metaText.text = $"ID {_selectedItem.number} | 品质：{TierNames[resolvedTier]}（允许 {TierNames[minT]}~{TierNames[maxT]}）| 数值：{_selectedRoll}%（prefixLevel={prefixLevel}）{perfectTag}";
                }

                for (int t = 1; t <= 6; t++)
                {
                    bool allowed = t >= minT && t <= maxT;
                    bool active = t == _selectedTier;
                    if (_tierButtons[t] != null)
                        _tierButtons[t].interactable = allowed;
                    if (_tierButtonImages[t] != null)
                    {
                        _tierButtonImages[t].color = active
                            ? new Color(0.42f, 0.36f, 0.22f, 1f)
                            : (allowed ? new Color(0.20f, 0.22f, 0.27f, 1f) : new Color(0.13f, 0.14f, 0.17f, 0.6f));
                    }
                }

                if (_rollSlider != null)
                {
                    _suppressSlider = true;
                    _rollSlider.value = _selectedRoll;
                    _suppressSlider = false;
                }
                if (_rollValueText != null)
                    _rollValueText.text = isPerfect ? "100% 完美" : $"{_selectedRoll}%";
                if (_saveBtn != null)
                    _saveBtn.interactable = true;
            }

            private void RefreshCandidateHighlights()
            {
                int selNum = _selectedItem != null ? _selectedItem.number : -1;
                for (int i = 0; i < _candidates.Count; i++)
                {
                    var c = _candidates[i];
                    if (c.BgImage == null) continue;
                    bool isSel = c.Item.number == selNum;
                    c.BgImage.color = isSel
                        ? new Color(0.32f, 0.28f, 0.16f, 1f)
                        : (c.BlockedByDuplicate ? new Color(0.11f, 0.11f, 0.13f, 0.8f) : new Color(0.15f, 0.16f, 0.20f, 1f));
                }
            }

            private void ApplySearchFilter(string query)
            {
                string q = (query ?? string.Empty).Trim();
                int shown = 0;
                for (int i = 0; i < _candidates.Count; i++)
                {
                    var c = _candidates[i];
                    bool match = q.Length == 0 ||
                                 c.PlainSearchText.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (c.RowGo != null) c.RowGo.SetActive(match);
                    if (match) shown++;
                }
                if (_matchCountText != null)
                    _matchCountText.text = $"显示 {shown} / {_candidates.Count} 条";
            }

            private Slider CreateSlider(string name, Transform parent)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.AddComponent<RectTransform>();

                var bg = CreatePanel("Background", go.transform, new Color(0.08f, 0.09f, 0.12f, 1f));
                var bgRt = bg.GetComponent<RectTransform>();
                bgRt.anchorMin = new Vector2(0f, 0.35f);
                bgRt.anchorMax = new Vector2(1f, 0.65f);
                bgRt.offsetMin = Vector2.zero;
                bgRt.offsetMax = Vector2.zero;

                var fillArea = new GameObject("FillArea");
                fillArea.transform.SetParent(go.transform, false);
                var faRt = fillArea.AddComponent<RectTransform>();
                faRt.anchorMin = new Vector2(0f, 0.35f);
                faRt.anchorMax = new Vector2(1f, 0.65f);
                faRt.offsetMin = new Vector2(6f, 0f);
                faRt.offsetMax = new Vector2(-6f, 0f);

                var fill = CreatePanel("Fill", fillArea.transform, new Color(0.84f, 0.68f, 0.32f, 1f));
                var fillRt = fill.GetComponent<RectTransform>();
                fillRt.anchorMin = Vector2.zero;
                fillRt.anchorMax = Vector2.one;
                fillRt.offsetMin = Vector2.zero;
                fillRt.offsetMax = Vector2.zero;

                var handleArea = new GameObject("HandleArea");
                handleArea.transform.SetParent(go.transform, false);
                var haRt = handleArea.AddComponent<RectTransform>();
                haRt.anchorMin = new Vector2(0f, 0.12f);
                haRt.anchorMax = new Vector2(1f, 0.88f);
                haRt.offsetMin = new Vector2(7f, 0f);
                haRt.offsetMax = new Vector2(-7f, 0f);

                var handle = CreatePanel("Handle", handleArea.transform, new Color(0.98f, 0.88f, 0.58f, 1f));
                var hRt = handle.GetComponent<RectTransform>();
                hRt.sizeDelta = new Vector2(14f, 0f);

                var slider = go.AddComponent<Slider>();
                slider.fillRect = fillRt;
                slider.handleRect = hRt;
                slider.targetGraphic = handle.GetComponent<Image>();
                slider.direction = Slider.Direction.LeftToRight;
                slider.minValue = 1f;
                slider.maxValue = 100f;
                slider.wholeNumbers = true;
                slider.value = _selectedRoll;
                return slider;
            }

            private InputField CreateInputField(string name, Transform parent, string placeholderStr, Font font)
            {
                var go = CreatePanel(name, parent, new Color(0.08f, 0.09f, 0.12f, 1f));
                AddOutline(go, new Color(0.36f, 0.38f, 0.46f, 0.9f));

                var textComp = CreateText("Text", go.transform, string.Empty, font, 14, Color.white, TextAnchor.MiddleLeft);
                textComp.supportRichText = false;
                textComp.horizontalOverflow = HorizontalWrapMode.Overflow;
                textComp.verticalOverflow = VerticalWrapMode.Truncate;
                var trt = textComp.GetComponent<RectTransform>();
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = new Vector2(10f, 2f);
                trt.offsetMax = new Vector2(-10f, -2f);

                var ph = CreateText("Placeholder", go.transform, placeholderStr, font, 14,
                    new Color(0.52f, 0.55f, 0.62f, 1f), TextAnchor.MiddleLeft);
                ph.supportRichText = false;
                var prt = ph.GetComponent<RectTransform>();
                prt.anchorMin = Vector2.zero;
                prt.anchorMax = Vector2.one;
                prt.offsetMin = new Vector2(10f, 2f);
                prt.offsetMax = new Vector2(-10f, -2f);

                var input = go.AddComponent<InputField>();
                input.targetGraphic = go.GetComponent<Image>();
                input.textComponent = textComp;
                input.placeholder = ph;
                input.customCaretColor = true;
                input.caretColor = new Color(0.98f, 0.85f, 0.45f, 1f);
                input.selectionColor = new Color(0.32f, 0.52f, 0.82f, 0.45f);
                return input;
            }

            public void Dispose()
            {
                if (Root != null)
                {
                    UnityEngine.Object.Destroy(Root);
                    Root = null;
                }
            }
        }
    }

    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.InitData))]
    internal static class Patch_UIMartialRealize_InitData
    {
        private static void Prefix(UIMartialRealize __instance)
        {
            RealizeSession.OnInitDataPrefix(__instance);
        }
    }

    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.UpdateUI))]
    internal static class Patch_UIMartialRealize_UpdateUI
    {
        private static void Postfix(UIMartialRealize __instance)
        {
            RealizeSession.OnUpdateUI(__instance);
        }
    }

    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.Update))]
    internal static class Patch_UIMartialRealize_Update
    {
        private static bool Prefix(UIMartialRealize __instance)
        {
            return RealizeSession.OnUpdate(__instance);
        }
    }

    [HarmonyPatch(typeof(UIMartialRealize), nameof(UIMartialRealize.DestroyUI))]
    internal static class Patch_UIMartialRealize_DestroyUI
    {
        private static void Prefix(UIMartialRealize __instance)
        {
            RealizeSession.OnDestroyUI(__instance);
        }
    }
}
