using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Operations;
using WildeHumanMod.Text;

namespace WildeHumanMod.UI
{
    /// <summary>
    /// 员工档案箱重构 UI（v0.9.16，严格对齐 DOSSIER_UI_AESTHETIC_REVIEW.md v1.0 定稿规格）：
    /// - 192×256 像素档案夹，挂于原版 PixelWindow(Classic, HideBorder) 内，夹壳自挂拖动、沿用原版右上角 ×；
    /// - 同时实现 PixelElement, MachineryStorageOwner, GraphNodeStorage，按原序暴露
    ///   [SlotSupply1, SlotSupply2, SlotToy, BriefcaseGrid]，与旧版 MachineryPanelRow 的 SaveManager BFS 节点编号 100% 一致；
    /// - 完整落地 DECISIONS #4 五锚点区块槽（含 L2/L3 通用分页 ExtraPageTab）与 T2-14 UiRouteMode。
    /// </summary>
    public partial class WildeDossierPanel : PixelElement, MachineryStorageOwner, GraphNodeStorage
    {
        public const int TotalWidth = 192;
        public const int TotalHeight = 256;
        private const int ContentOriginX = 12;
        private const int ContentOriginY = 20;
        private const int ContentWidth = 168;
        private const int MidSectionY = 70;
        private const int MidSectionHeight = 94;
        private const int VitalsHeight = 60;
        private const int StampAreaY = 134;
        private const int StampAreaHeight = 30;
        private const int BriefcaseGridWidth = 6;
        private const int BriefcaseGridHeight = 4;

        // 定稿色板（DOSSIER_UI_AESTHETIC_REVIEW.md §3 & §4.2）
        public static readonly Color ColRule = MachineryStyle.Hex("181a19");
        public static readonly Color ColPaper = MachineryStyle.Hex("d5d2b8");
        public static readonly Color ColPaperFold = MachineryStyle.Hex("b9b59c");
        public static readonly Color ColPaperHi = MachineryStyle.Hex("e2dfc8");
        public static readonly Color ColInk = MachineryStyle.Hex("201e24");
        public static readonly Color ColInkSub = MachineryStyle.Hex("4a463f");
        public static readonly Color ColDisabled = MachineryStyle.Hex("79746e");
        public static readonly Color ColNameBg = MachineryStyle.Hex("292334");
        public static readonly Color ColPortraitBg = MachineryStyle.Hex("8b897a");
        public static readonly Color ColDeadPortraitTint = MachineryStyle.Hex("8c8780");

        public static readonly Color ColBarOk = MachineryStyle.PROGRESS_FILL;          // #9CDB73
        public static readonly Color ColBarWarn = MachineryStyle.PROGRESS_FILL_WARNING; // #DBA873
        public static readonly Color ColBarDanger = MachineryStyle.PROGRESS_FILL_DANGER; // #CC4849

        public static readonly Color ColLedNormal = MachineryStyle.Hex("d9d9d9");
        public static readonly Color ColLedComfort = MachineryStyle.PROGRESS_FILL;
        public static readonly Color ColLedDiscomfort = MachineryStyle.PROGRESS_FILL_DANGER;
        public static readonly Color ColLedDead = MachineryStyle.Hex("3a3a3a");

        public static readonly Color ColStampCyan = MachineryStyle.Hex("285e62");
        public static readonly Color ColStampOrange = MachineryStyle.Hex("8a4512");
        public static readonly Color ColStampRed = MachineryStyle.Hex("8e2a2a");
        public static readonly Color ColStampGray = MachineryStyle.Hex("55514b");

        private static bool _loggedTitleHeight;
        private static Sprite _cachedPillSliced;
        private static readonly Dictionary<Sprite, (Vector2 Anchor, string Source)> PortraitHeadAnchorCache =
            new Dictionary<Sprite, (Vector2, string)>();
        private static readonly HashSet<Sprite> LoggedPortraitDiagSprites = new HashSet<Sprite>();

        public static void ClearPortraitAnchorCache()
        {
            PortraitHeadAnchorCache.Clear();
            LoggedPortraitDiagSprites.Clear();
        }

        private readonly List<GraphNodeStorage> _parents = new List<GraphNodeStorage>();
        private readonly GameItem _ownerItem;
        private readonly PixelWindow _hostWindow;
        private readonly Action<GameSlotInventory> _onUseSlot;

        // 4 个原生持久化槽位（严格固定顺序 2/3/4/5 无损对齐）+ L1-1 追加 5 个身体装备槽（Strict Post-Briefcase BFS Append）
        public GameSlotInventory SlotSupply1 { get; }
        public GameSlotInventory SlotSupply2 { get; }
        public GameSlotInventory SlotToy { get; }
        public GameGridInventory BriefcaseGrid { get; }
        public GameSlotInventory SlotEquipHead { get; }
        public GameSlotInventory SlotEquipTorso { get; }
        public GameSlotInventory SlotEquipArms { get; }
        public GameSlotInventory SlotEquipLegs { get; }
        public GameSlotInventory SlotEquipGeneral { get; }

        // PixelElement 接口状态
        public bool canResize => false;
        public int widthPixels { get; private set; } = TotalWidth;
        public int heightPixels { get; private set; } = TotalHeight;
        public TreeNodeRender handler { get; }
        public RectTransform rectTransform => handler.rectTransform;
        public TreeNodeRender inner { get; }

        // GraphNodeStorage 接口状态（L1-1 严格追加在 BriefcaseGrid 之后，保障老存档 BFS 拓扑 0~5 无损兼容）
        public List<GraphNodeStorage> parents => new List<GraphNodeStorage>(_parents);
        public List<GraphNodeStorage> children => new List<GraphNodeStorage>
        {
            SlotSupply1, SlotSupply2, SlotToy, BriefcaseGrid,
            SlotEquipHead, SlotEquipTorso, SlotEquipArms, SlotEquipLegs, SlotEquipGeneral
        };

        // 根视觉层（相对于 window top=0, left=0 排布）
        private readonly TreeNodeRender _dossierRoot;
        private readonly TreeNodeRender _shellBg;
        private readonly TreeNodeRender _contentRoot;

        // 区 1：顶部身份头
        private readonly TreeNodeRender _portraitBg;
        private readonly TreeNodeRender _portraitViewport;
        private readonly TreeNodeRender _portraitImg;
        private readonly TreeNodeRender _portraitFrame;
        private readonly TreeNodeRender _ledNode;
        private readonly DossierTipHotspot _ledTip;
        private readonly TreeNodeRender _nameBarBg;
        private readonly TreeNodeRender _nameText;
        private readonly TreeNodeRender _headerBadgeRoot;
        private readonly List<GameObject> _dynamicHeaderBadges = new List<GameObject>();
        private int _stampPageIndex;
        private int _customSubPageIndex;

        private readonly TreeNodeRender _valContractText;
        private readonly TreeNodeRender _valWageText;
        private readonly TreeNodeRender _valCareText;
        private readonly DossierTipHotspot _wageTip;

        // 中段切换页容器（页 0 = 主档案页，页 1 = 专业小皮箱，页 2+ = 子 Mod 通用分页）
        private readonly TreeNodeRender _mainMidRoot;
        private readonly TreeNodeRender _vitalsBox;
        private readonly TreeNodeRender _defaultVitalsRoot;
        private readonly TreeNodeRender _overrideVitalsRoot;
        private readonly MachineryProgressBar _barSat;
        private readonly MachineryProgressBar _barFood;
        private readonly MachineryProgressBar _barWater;
        private readonly TreeNodeRender _valSatText;
        private readonly TreeNodeRender _valFoodText;
        private readonly TreeNodeRender _valWaterText;
        private readonly DossierTipHotspot _tipSat;
        private readonly DossierTipHotspot _tipFood;
        private readonly DossierTipHotspot _tipWater;
        private readonly TreeNodeRender _fatigueText;
        private readonly TreeNodeRender _sentinelIcon;
        private readonly TreeNodeRender _sentinelText;

        private readonly TreeNodeRender _stampBox;
        private readonly TreeNodeRender _stampContainer;
        private readonly List<GameObject> _dynamicStamps = new List<GameObject>();

        // 专业小皮箱中段页
        private readonly TreeNodeRender _briefcaseMidRoot;
        private readonly TreeNodeRender _briefcaseTitleText;

        // 子 Mod 通用分页中段画布与装备槽隐藏停靠区
        private readonly TreeNodeRender _customMidRoot;
        private readonly TreeNodeRender _equipSlotParkingRoot;

        // 区 4：底部固定实操区
        private readonly TreeNodeRender _slotFrame1;
        private readonly TreeNodeRender _slotFrame2;
        private readonly TreeNodeRender _slotFrame3;
        private readonly DossierTipHotspot _slotLock2;
        private readonly DossierTipHotspot _slotLock3;
        private readonly MachineryButton _btnUse1;
        private readonly MachineryButton _btnUse2;
        private readonly TreeNodeRender _sealNode;
        private readonly TreeNodeRender _sealText;
        private readonly TreeNodeRender _bottomActionHost;
        private MachineryButton _activeBottomActionBtn;

        // 右缘翻页书签耳容器
        private readonly TreeNodeRender _tabsRoot;
        private readonly List<GameObject> _dynamicTabs = new List<GameObject>();

        // 分页状态（"main" | "briefcase" | "ext:<owner>:<sectionId>"）
        private string _activePageId = "main";
        private EmployeeContainerData _lastEmp;
        private int _lastMinistryTier = 1;
        private bool _lastDoctor1;
        private bool _suppressSlotRefresh;


        public void RepositionBriefcaseGrid()
        {
            if (BriefcaseGrid == null) return;
            if (BriefcaseGrid.inventoryShape == null ||
                BriefcaseGrid.inventoryShape.width != BriefcaseGridWidth ||
                BriefcaseGrid.inventoryShape.height != BriefcaseGridHeight)
            {
                BriefcaseGrid.SetShape(BriefcaseGridWidth, BriefcaseGridHeight);
            }
            BriefcaseGrid.Validate();
            int bx = (ContentWidth - BriefcaseGrid.widthPixels) / 2;
            BriefcaseGrid.handler.rectTransform.anchoredPosition = new Vector2(bx, -20f);
        }

        public void RefreshData(EmployeeContainerData emp, int ministryTier, bool doctor1Unlocked)
        {
            bool prevSuppress = _suppressSlotRefresh;
            _suppressSlotRefresh = true;
            try
            {
                RefreshDataCore(emp, ministryTier, doctor1Unlocked);
            }
            finally
            {
                _suppressSlotRefresh = prevSuppress;
            }
        }

        private void RefreshDataCore(EmployeeContainerData emp, int ministryTier, bool doctor1Unlocked)
        {
            _lastEmp = emp;
            _lastMinistryTier = ministryTier;
            _lastDoctor1 = doctor1Unlocked;

            UnitTypeDefinition unitType = null;
            if (emp != null && ModEntry.DispatchRegistry != null)
            {
                ModEntry.DispatchRegistry.TryGetUnitType(emp.UnitTypeId, out unitType);
            }

            bool isDead = emp != null && emp.VisualTier == EmployeeVisualTier.Grey_Dead;
            bool isBound = emp != null;
            var bal = WildeBalanceConfig.Current;

            // 1. 立绘 1:1 证件照裁切（56×64）
            RefreshPortrait(emp, isDead);

            // 2. 四态 LED 与悬停说明
            RefreshLed(emp, bal);

            // 3. 姓名条与 HeaderBadge 锚点（安全字符截断，防撞徽标且不被 TMP 高度裁空）
            string rawName = isBound ? emp.DisplayName : WildeText.Get("wilde_ui_container_unbound");
            _nameText.text.text = TrimDisplayName(rawName, 8);
            RefreshHeaderBadges(emp, unitType);

            // 4. 三条属性信息行
            if (!isBound)
            {
                _valContractText.text.text = "—";
                _valWageText.text.text = "—";
                _valCareText.text.text = "—";
                _wageTip.TooltipText = string.Empty;
            }
            else
            {
                _valContractText.text.text = emp.ContractDaysRemaining < 0
                    ? WildeText.Get("wilde_dossier_val_contract_life")
                    : WildeText.Get("wilde_dossier_val_contract_days", emp.ContractDaysRemaining);
                _valWageText.text.text = WildeText.Get("wilde_dossier_val_wage", WildeDispatchEconomy.GetPermanentDailyPrice(emp));
                int maxCare = bal.SatisfactionAndDefection.CareItemMaxUsesPerDay;
                _valCareText.text.text = WildeText.Get("wilde_dossier_val_care", emp.CareItemsUsedToday, maxCare);
                _wageTip.TooltipText = emp.VisualTier == EmployeeVisualTier.Green_Comfort
                    ? WildeText.Get("wilde_dossier_led_comfort", Mathf.RoundToInt(bal.PricingAndEconomy.ComfortPriceBonus * 100f))
                    : WildeText.Get("wilde_dossier_val_wage", WildeDispatchEconomy.GetPermanentDailyPrice(emp));
            }

            // 5. 维生框（T2-14 UiRouteMode + VitalsOverride 区块槽）
            RefreshVitalsSection(emp, unitType, isDead, bal);

            // 6. 印章墙（红→橙→青→灰，不旋转，种子 0/1px 错位 + StampWall 区块槽）
            RefreshStampWall(emp, unitType, isDead);

            // 7. 槽位锁定态与居中
            bool tier2 = ministryTier >= 2;
            SetSlotLockState(SlotSupply2, _slotLock2, !tier2);
            SetSlotLockState(SlotToy, _slotLock3, !tier2);
            CenterSlotInFrame(SlotSupply1, _slotFrame1);
            CenterSlotInFrame(SlotSupply2, _slotFrame2);
            CenterSlotInFrame(SlotToy, _slotFrame3);

            // 8. 药品槽使用按钮（34×16，未解锁赤脚医生 1 时明确标注「需医1」并 SetDisabled 禁用，悬停提示随解锁状态实时刷新）
            string useShort = WildeText.Get("wilde_dossier_btn_use_short");
            string lockShort = WildeText.Get("wilde_dossier_btn_lock_short");
            string useTip = WildeText.Get(doctor1Unlocked
                ? "wilde_ui_container_btn_use_tip"
                : "wilde_ui_container_btn_use_locked_tip");
            _btnUse1.SetText(doctor1Unlocked ? useShort : lockShort);
            _btnUse1.SetDescription(useTip);
            _btnUse1.SetDisabled(!doctor1Unlocked);
            _btnUse2.SetText(doctor1Unlocked ? useShort : lockShort);
            _btnUse2.SetDescription(useTip);
            _btnUse2.SetDisabled(!doctor1Unlocked);
            _btnUse2.SetHidden(!tier2);

            // 9. 右下角契约状态章
            RefreshContractSeal(emp, isDead);

            // 10. 右下角子 Mod BottomAction 锚点 (116, 204, 52, 16)
            RefreshBottomAction(emp, unitType);

            // 11. 通用分页书签耳（主档案 + 人脉 3 小皮箱 + 子 Mod ExtraPageTab）
            RefreshPageTabsAndActiveContent(emp, unitType, ministryTier);

            Validate();
        }

        private static void ApplyBar(MachineryProgressBar bar, TreeNodeRender valText, DossierTipHotspot tip, float ratio, string text, Color color, string tooltip)
        {
            bar.SetValue(ratio);
            bar.SetColor(color);
            valText.text.text = text;
            tip.TooltipText = tooltip;
        }

        private static Color PickStatusColor(int value)
        {
            if (value < 25) return ColBarDanger;
            if (value < 60) return ColBarWarn;
            return ColBarOk;
        }

        private static string FormatVerticalTabLabel(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return "•";
            string s = label.Trim();
            if (s.Length <= 1) return s;
            return $"{s[0]}\n{s[1]}";
        }

        private static Sprite LoadUiSprite(string key)
        {
            try
            {
                return CustomUIManager.Instance?.GetModSprite(ModEntry.ModId, key, true);
            }
            catch
            {
                return null;
            }
        }

        private static void SetSpriteOrFlat(TreeNodeRender node, Sprite sp, Color fallbackColor)
        {
            if (sp != null)
            {
                node.image.sprite = sp;
                node.image.type = Image.Type.Simple;
                node.image.color = Color.white;
                node.image.enabled = true;
            }
            else if (fallbackColor.a > 0f)
            {
                MachineryStyle.SetFlat(node, fallbackColor);
            }
            else
            {
                node.image.enabled = false;
            }
        }

        private static TreeNodeRender CreateFlatNode(TreeNodeRender parent, int x, int y, int w, int h, Color color)
        {
            var n = TreeNodeRender.Instantiate().SetParent(parent);
            MachineryStyle.SetFlat(n, color);
            n.image.raycastTarget = false;
            MachineryStyle.Place(n, x, y, w, h);
            return n;
        }

        private static TreeNodeRender CreateBorderedBox(TreeNodeRender parent, int x, int y, int w, int h, Color fill, Color border)
        {
            var outer = CreateFlatNode(parent, x, y, w, h, border);
            CreateFlatNode(outer, 1, 1, Math.Max(0, w - 2), Math.Max(0, h - 2), fill);
            return outer;
        }

        private static TreeNodeRender CreateIconNode(TreeNodeRender parent, int x, int y, int w, int h, string spriteKey, Color tint)
        {
            var n = TreeNodeRender.Instantiate().SetParent(parent);
            Sprite sp = LoadUiSprite(spriteKey);
            if (sp != null)
            {
                n.image.sprite = sp;
                n.image.type = Image.Type.Simple;
                n.image.color = tint;
                n.image.enabled = true;
            }
            else
            {
                MachineryStyle.SetFlat(n, tint);
            }
            n.image.raycastTarget = false;
            MachineryStyle.Place(n, x, y, w, h);
            return n;
        }

        private static TreeNodeRender CreateTextNode(TreeNodeRender parent, int x, int y, int w, int h, int fontSize, Color color, HorizontalAlignmentOptions align)
        {
            var n = TreeNodeRender.InstantiateText().SetParent(parent);
            MachineryStyle.InitText(n, fontSize, color, align, uppercase: false);
            MachineryStyle.Place(n, x, y, w, h);
            return n;
        }

        private static DossierTipHotspot CreateTipHotspot(TreeNodeRender parent, int x, int y, int w, int h)
        {
            var spot = new DossierTipHotspot(w, h);
            spot.handler.SetParent(parent);
            MachineryStyle.Place(spot.handler, x, y, w, h);
            return spot;
        }

        public static void AttachHoverTip(TreeNodeRender parent, int x, int y, int w, int h, string tooltipText)
        {
            if (parent == null || string.IsNullOrEmpty(tooltipText)) return;
            var spot = CreateTipHotspot(parent, x, y, Math.Max(4, w), Math.Max(4, h));
            spot.TooltipText = tooltipText;
        }

        private static string BuildStatusCauseTooltip(string label, string tipKey)
        {
            if (string.IsNullOrWhiteSpace(tipKey) || !WildeText.HasKey(tipKey))
            {
                return label ?? string.Empty;
            }
            return $"{label}\n{WildeText.Get(tipKey)}";
        }

        private static string BuildBodyDiscomfortTooltip(EmployeeContainerData emp, string label)
        {
            if (WildeLifeSupportService.TryGetWaterDiscomfortInfo(emp, out int days, out int badPurity) &&
                badPurity >= 0 &&
                WildeText.HasKey("wilde_tip_cause_body_discomfort_detail"))
            {
                string waterName = WaterFeatureHelper.GetWaterDisplayName(badPurity);
                if (string.IsNullOrEmpty(waterName))
                {
                    waterName = WaterFeatureHelper.GUTTERFLOW_WATER_DISPLAY;
                }
                string pct = $"{badPurity / 100f:0.#}%";
                return $"{label}\n{WildeText.Get("wilde_tip_cause_body_discomfort_detail", waterName, pct, Math.Max(1, days))}";
            }
            return BuildStatusCauseTooltip(label, WildeBalanceConfig.GetStatusCauseTipKey("body_discomfort", "wilde_tip_cause_body_discomfort"));
        }

        private static void ClearObjects(List<GameObject> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) UnityEngine.Object.Destroy(list[i]);
            }
            list.Clear();
        }

        private static void ClearChildren(TreeNodeRender node)
        {
            if (node == null || node.rectTransform == null) return;
            for (int i = node.rectTransform.childCount - 1; i >= 0; i--)
            {
                var child = node.rectTransform.GetChild(i);
                if (child != null) UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        private static string TrimDisplayName(string name, int maxChars)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            if (name.Length <= maxChars) return name;
            return name.Substring(0, Math.Max(1, maxChars - 1)) + "…";
        }

        /// <summary>
        /// 彻底隐藏 PixelWindow(Classic) 顶部原生拖拽横条（topDragBorder）与标题背景，
        /// 仅保留右上角原版关闭按钮 ×（零反射，纯 Unity Transform 遍历）。
        /// </summary>
        private void SuppressVanillaChrome()
        {
            if (_hostWindow?.handler?.rectTransform == null) return;
            var rh = RenderHandler.current;
            Transform root = _hostWindow.handler.rectTransform;
            for (int i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (child == null) continue;
                var node = child.GetComponent<TreeNodeRender>();
                if (node == null || node == _hostWindow.inner) continue;

                if (node.text != null)
                {
                    node.text.enabled = false;
                    node.text.raycastTarget = false;
                    node.gameObject.SetActive(false);
                }
                if (node.image != null && node.image.sprite != null)
                {
                    var sp = node.image.sprite;
                    string spName = sp.name ?? string.Empty;
                    bool isCloseBtn = spName.IndexOf("button_x", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isCloseBtn) continue;

                    bool isVanillaBorder =
                        (rh != null && (sp == rh.borderOutsideTopRounded || sp == rh.borderOutsideTopRoundedCrop ||
                                        sp == rh.outside || sp == rh.outsideCrop || sp == rh.fill)) ||
                        spName.IndexOf("border_top", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        spName.IndexOf("text_background", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        spName.IndexOf("outside", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (isVanillaBorder)
                    {
                        node.image.enabled = false;
                        node.image.raycastTarget = false;
                        node.gameObject.SetActive(false);
                    }
                }
            }
        }

        // === PixelElement / GraphNodeStorage / MachineryStorageOwner 实现 ===

        public void Validate()
        {
            int th = _hostWindow != null ? _hostWindow.titleHeight : 14;
            if (!_loggedTitleHeight && _hostWindow != null)
            {
                _loggedTitleHeight = true;
                Debug.Log($"[{ModEntry.ModDisplayName}] WildeDossierPanel 实测原版 PixelWindow.titleHeight = {th}px（总窗锁定 {TotalWidth}×{TotalHeight}）");
            }

            widthPixels = TotalWidth;
            heightPixels = Math.Max(64, TotalHeight - th);
            MachineryStyle.Place(inner, 0, 0, widthPixels, heightPixels);
            // 上移 +titleHeight 使 192×256 夹壳完美覆盖窗口顶边与原版右上角 × 暗区
            _dossierRoot.rectTransform.anchoredPosition = new Vector2(0f, th);
            SuppressVanillaChrome();
        }

        public void ResizePixels(int width, int height)
        {
            Validate();
        }

        public bool Attach(PixelElement element) => false;
        public bool Detach(PixelElement element) => false;
        public int XClamp(int x) => 0;
        public int YClamp(int y) => 0;
        public int WidthPixelsClamp(int width) => widthPixels;
        public int HeightPixelsClamp(int height) => heightPixels;

        public void RelinkStorage()
        {
            // 4 个持久化槽位生命周期固定与本面板一致
        }

        public bool AddParent(GraphNodeStorage node)
        {
            if (node == null || _parents.Contains(node)) return false;
            _parents.Add(node);
            return true;
        }

        public bool RemoveParent(GraphNodeStorage node)
        {
            return node != null && _parents.Remove(node);
        }

        public bool MayHaveValidInventorySlot(GameItem item)
        {
            if (item == null) return false;
            if (SlotSupply1.MayHaveValidInventorySlot(item)) return true;
            if (_lastMinistryTier >= 2 && SlotSupply2.MayHaveValidInventorySlot(item)) return true;
            if (_lastMinistryTier >= 2 && SlotToy.MayHaveValidInventorySlot(item)) return true;
            if (_lastMinistryTier >= 3 && BriefcaseGrid.MayHaveValidInventorySlot(item)) return true;
            if (SlotEquipHead != null && SlotEquipHead.MayHaveValidInventorySlot(item)) return true;
            if (SlotEquipTorso != null && SlotEquipTorso.MayHaveValidInventorySlot(item)) return true;
            if (SlotEquipArms != null && SlotEquipArms.MayHaveValidInventorySlot(item)) return true;
            if (SlotEquipLegs != null && SlotEquipLegs.MayHaveValidInventorySlot(item)) return true;
            if (SlotEquipGeneral != null && SlotEquipGeneral.MayHaveValidInventorySlot(item)) return true;
            return false;
        }

        public SlotMarker TryFindOneValidInventorySlot(GameItem item)
        {
            if (item == null) return null;
            var s = SlotSupply1.TryFindOneValidInventorySlot(item);
            if (s != null) return s;
            if (_lastMinistryTier >= 2)
            {
                s = SlotSupply2.TryFindOneValidInventorySlot(item);
                if (s != null) return s;
                s = SlotToy.TryFindOneValidInventorySlot(item);
                if (s != null) return s;
            }
            if (_lastMinistryTier >= 3)
            {
                s = BriefcaseGrid.TryFindOneValidInventorySlot(item);
                if (s != null) return s;
            }
            s = SlotEquipHead?.TryFindOneValidInventorySlot(item);
            if (s != null) return s;
            s = SlotEquipTorso?.TryFindOneValidInventorySlot(item);
            if (s != null) return s;
            s = SlotEquipArms?.TryFindOneValidInventorySlot(item);
            if (s != null) return s;
            s = SlotEquipLegs?.TryFindOneValidInventorySlot(item);
            if (s != null) return s;
            s = SlotEquipGeneral?.TryFindOneValidInventorySlot(item);
            if (s != null) return s;
            return null;
        }

        /// <summary>
        /// 原生悬停提示透明热区（实现官方 TooltipListener，零额外开销）
        /// </summary>
        private sealed class DossierTipHotspot : PixelElement, TooltipListener
        {
            public string TooltipText { get; set; } = string.Empty;
            public bool canResize => false;
            public int widthPixels { get; }
            public int heightPixels { get; }
            public TreeNodeRender handler { get; }
            public RectTransform rectTransform => handler.rectTransform;
            public TreeNodeRender inner => handler;

            public DossierTipHotspot(int w, int h)
            {
                widthPixels = w;
                heightPixels = h;
                handler = TreeNodeRender.Instantiate(this, "DossierTipHotspot");
                handler.image.sprite = MachineryStyle.White;
                handler.image.color = new Color(1f, 1f, 1f, 0f);
                handler.image.enabled = true;
                handler.image.raycastTarget = true;
            }

            public bool HasTooltip() => !string.IsNullOrEmpty(TooltipText);
            public RichText GetTooltip() => new RichTextBuilder().Add(TooltipText).Build();
            public RichText GetTooltipAdvanced() => GetTooltip();

            public void Validate() { }
            public void ResizePixels(int width, int height) { }
            public bool Attach(PixelElement element) => false;
            public bool Detach(PixelElement element) => false;
            public int XClamp(int x) => 0;
            public int YClamp(int y) => 0;
            public int WidthPixelsClamp(int width) => widthPixels;
            public int HeightPixelsClamp(int height) => heightPixels;
        }
    }
}
