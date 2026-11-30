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
    public class WildeDossierPanel : PixelElement, MachineryStorageOwner, GraphNodeStorage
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

        public WildeDossierPanel(
            GameItem ownerItem,
            PixelWindow hostWindow,
            GameSlotInventory slot1,
            GameSlotInventory slot2,
            GameSlotInventory slotToy,
            GameGridInventory briefcaseGrid,
            GameSlotInventory slotEquipHead,
            GameSlotInventory slotEquipTorso,
            GameSlotInventory slotEquipArms,
            GameSlotInventory slotEquipLegs,
            GameSlotInventory slotEquipGeneral,
            Action<GameSlotInventory> onUseSlot)
        {
            _ownerItem = ownerItem;
            _hostWindow = hostWindow;
            _onUseSlot = onUseSlot;

            SlotSupply1 = slot1;
            SlotSupply2 = slot2;
            SlotToy = slotToy;
            BriefcaseGrid = briefcaseGrid;
            SlotEquipHead = slotEquipHead;
            SlotEquipTorso = slotEquipTorso;
            SlotEquipArms = slotEquipArms;
            SlotEquipLegs = slotEquipLegs;
            SlotEquipGeneral = slotEquipGeneral;

            SlotSupply1.AddParent(this);
            SlotSupply2.AddParent(this);
            SlotToy.AddParent(this);
            BriefcaseGrid.AddParent(this);
            SlotEquipHead.AddParent(this);
            SlotEquipTorso.AddParent(this);
            SlotEquipArms.AddParent(this);
            SlotEquipLegs.AddParent(this);
            SlotEquipGeneral.AddParent(this);

            SlotSupply1.SetMachineryStyle();
            SlotSupply2.SetMachineryStyle();
            SlotToy.SetMachineryStyle();
            BriefcaseGrid.SetMachineryStyle();
            SlotEquipHead.SetMachineryStyle();
            SlotEquipTorso.SetMachineryStyle();
            SlotEquipArms.SetMachineryStyle();
            SlotEquipLegs.SetMachineryStyle();
            SlotEquipGeneral.SetMachineryStyle();

            handler = TreeNodeRender.Instantiate(this, "WildeDossierPanel");
            handler.image.enabled = false;
            handler.image.raycastTarget = false;
            inner = TreeNodeRender.Instantiate().SetParent(handler);
            inner.image.enabled = false;
            inner.image.raycastTarget = false;

            // 夹壳视觉根节点（会在 Validate 中向上偏移 +titleHeight，精确覆盖 192×256）
            _dossierRoot = TreeNodeRender.Instantiate().SetParent(inner);
            _dossierRoot.image.enabled = false;
            _dossierRoot.image.raycastTarget = false;
            MachineryStyle.Place(_dossierRoot, 0, 0, TotalWidth, TotalHeight);

            // 夹壳底图（192×256）—— 方案 ①：自挂原版拖动/置顶/FixBounds 回调
            _shellBg = TreeNodeRender.Instantiate().SetParent(_dossierRoot);
            SetSpriteOrFlat(_shellBg, LoadUiSprite("wilde_dossier_shell"), MachineryStyle.Hex("3f4540"));
            MachineryStyle.Place(_shellBg, 0, 0, TotalWidth, TotalHeight);
            InstallShellDragHandlers(_shellBg);

            // 书签耳层置于夹壳之上、紧贴夹壳外右缘 x=190，确保完整露出不被夹壳遮挡
            _tabsRoot = TreeNodeRender.Instantiate().SetParent(_dossierRoot);
            _tabsRoot.image.enabled = false;
            _tabsRoot.image.raycastTarget = false;
            MachineryStyle.Place(_tabsRoot, 0, 0, TotalWidth + 16, TotalHeight);

            // 内容区容器 (12, 20, 168, 224)
            _contentRoot = TreeNodeRender.Instantiate().SetParent(_dossierRoot);
            _contentRoot.image.enabled = false;
            _contentRoot.image.raycastTarget = false;
            MachineryStyle.Place(_contentRoot, ContentOriginX, ContentOriginY, ContentWidth, 224);

            // === 区 1：顶部身份头 ===
            _portraitBg = CreateFlatNode(_contentRoot, 1, 1, 56, 64, ColPortraitBg);
            _portraitViewport = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _portraitViewport.image.enabled = false;
            _portraitViewport.image.raycastTarget = false;
            MachineryStyle.Place(_portraitViewport, 1, 1, 56, 64);
            var mask = _portraitViewport.mask ?? _portraitViewport.gameObject.GetComponent<RectMask2D>() ?? _portraitViewport.gameObject.AddComponent<RectMask2D>();
            mask.enabled = true;

            _portraitImg = TreeNodeRender.Instantiate().SetParent(_portraitViewport);
            _portraitImg.image.raycastTarget = false;
            _portraitImg.image.type = Image.Type.Simple;
            _portraitImg.image.preserveAspect = false;

            _portraitFrame = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            SetSpriteOrFlat(_portraitFrame, LoadUiSprite("wilde_dossier_portrait_frame"), Color.clear);
            _portraitFrame.image.raycastTarget = false;
            MachineryStyle.Place(_portraitFrame, 0, 0, 58, 66);

            _ledNode = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            SetSpriteOrFlat(_ledNode, LoadUiSprite("wilde_dossier_led"), ColLedNormal);
            _ledNode.image.raycastTarget = false;
            MachineryStyle.Place(_ledNode, 51, 3, 6, 6);
            _ledTip = CreateTipHotspot(_contentRoot, 49, 1, 10, 10);

            // 姓名条 (64, 0, 104, 12)：右侧预留 28px 并排展示种族徽标 + 最多 2 枚子 Mod 徽标（性别/卖身客），互不替代
            _nameBarBg = CreateFlatNode(_contentRoot, 64, 0, 104, 12, ColNameBg);
            _nameText = CreateTextNode(_contentRoot, 67, -2, 70, 16, 9, ColPaper, HorizontalAlignmentOptions.Left);
            _nameText.text.overflowMode = TextOverflowModes.Overflow;

            _headerBadgeRoot = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _headerBadgeRoot.image.enabled = false;
            _headerBadgeRoot.image.raycastTarget = false;
            MachineryStyle.Place(_headerBadgeRoot, 138, 2, 28, 8);

            // 3 条信息属性行 (y = 16, 29, 42)
            BuildInfoRow(16, "wilde_dossier_icon_contract", WildeText.Get("wilde_dossier_lbl_contract"), out _valContractText);
            BuildInfoRow(29, "wilde_dossier_icon_coin", WildeText.Get("wilde_dossier_lbl_wage"), out _valWageText);
            BuildInfoRow(42, "wilde_dossier_icon_care", WildeText.Get("wilde_dossier_lbl_care"), out _valCareText);
            _wageTip = CreateTipHotspot(_contentRoot, 64, 29, 104, 11);

            // === 中段页 0：主档案（维生框 + 印章区）===
            _mainMidRoot = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _mainMidRoot.image.enabled = false;
            _mainMidRoot.image.raycastTarget = false;
            MachineryStyle.Place(_mainMidRoot, 0, MidSectionY, ContentWidth, MidSectionHeight);

            _vitalsBox = CreateBorderedBox(_mainMidRoot, 0, 0, ContentWidth, VitalsHeight, ColPaper, ColRule);

            _defaultVitalsRoot = TreeNodeRender.Instantiate().SetParent(_vitalsBox);
            _defaultVitalsRoot.image.enabled = false;
            _defaultVitalsRoot.image.raycastTarget = false;
            MachineryStyle.Place(_defaultVitalsRoot, 0, 0, ContentWidth, VitalsHeight);

            _overrideVitalsRoot = TreeNodeRender.Instantiate().SetParent(_vitalsBox);
            _overrideVitalsRoot.image.enabled = false;
            _overrideVitalsRoot.image.raycastTarget = false;
            MachineryStyle.Place(_overrideVitalsRoot, 0, 0, ContentWidth, VitalsHeight);
            _overrideVitalsRoot.gameObject.SetActive(false);

            BuildVitalsBarRow(0, "wilde_dossier_icon_heart", WildeText.Get("wilde_dossier_bar_sat"), out _barSat, out _valSatText, out _tipSat);
            BuildVitalsBarRow(1, "wilde_dossier_icon_food", WildeText.Get("wilde_dossier_bar_food"), out _barFood, out _valFoodText, out _tipFood);
            BuildVitalsBarRow(2, "wilde_dossier_icon_water", WildeText.Get("wilde_dossier_bar_water"), out _barWater, out _valWaterText, out _tipWater);

            // 第 4 行：疲惫 + 药量
            var fatigueIcon = CreateIconNode(_defaultVitalsRoot, 4, 37, 7, 7, "wilde_dossier_icon_fatigue", ColInkSub);
            _fatigueText = CreateTextNode(_defaultVitalsRoot, 14, 35, 150, 11, 7, ColInk, HorizontalAlignmentOptions.Left);

            // 第 5 行：哨兵安全期（仅哨兵综合征角色显示）
            _sentinelIcon = CreateIconNode(_defaultVitalsRoot, 4, 48, 7, 7, "wilde_dossier_icon_sentinel", ColStampCyan);
            _sentinelText = CreateTextNode(_defaultVitalsRoot, 14, 46, 150, 11, 7, ColStampCyan, HorizontalAlignmentOptions.Left);

            // 印章区 (0, 64 相对 _mainMidRoot -> 即 y=134)
            _stampBox = CreateBorderedBox(_mainMidRoot, 0, StampAreaY - MidSectionY, ContentWidth, StampAreaHeight, ColPaper, ColRule);
            _stampContainer = TreeNodeRender.Instantiate().SetParent(_stampBox);
            _stampContainer.image.enabled = false;
            _stampContainer.image.raycastTarget = false;
            MachineryStyle.Place(_stampContainer, 3, 3, ContentWidth - 6, StampAreaHeight - 6);

            // === 中段页 1：专业小皮箱 6×4（纯物品栏，无使用按钮）===
            _briefcaseMidRoot = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _briefcaseMidRoot.image.enabled = false;
            _briefcaseMidRoot.image.raycastTarget = false;
            MachineryStyle.Place(_briefcaseMidRoot, 0, MidSectionY, ContentWidth, MidSectionHeight);
            CreateBorderedBox(_briefcaseMidRoot, 0, 0, ContentWidth, MidSectionHeight, ColPaper, ColRule);
            _briefcaseTitleText = CreateTextNode(_briefcaseMidRoot, 4, 3, ContentWidth - 8, 11, 8, ColInkSub, HorizontalAlignmentOptions.Center);
            _briefcaseTitleText.text.text = WildeText.Get("wilde_dossier_briefcase_title");

            BriefcaseGrid.handler.SetParent(_briefcaseMidRoot);
            RepositionBriefcaseGrid();
            _briefcaseMidRoot.gameObject.SetActive(false);

            // === 中段页 2+：子 Mod 通用分页画布 ===
            _customMidRoot = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _customMidRoot.image.enabled = false;
            _customMidRoot.image.raycastTarget = false;
            MachineryStyle.Place(_customMidRoot, 0, MidSectionY, ContentWidth, MidSectionHeight);
            _customMidRoot.gameObject.SetActive(false);

            // 隐藏停靠区：切换页签或 ClearChildren(_customMidRoot) 前先停靠 5 装备槽，防止销毁持久化槽位
            _equipSlotParkingRoot = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _equipSlotParkingRoot.image.enabled = false;
            _equipSlotParkingRoot.image.raycastTarget = false;
            _equipSlotParkingRoot.gameObject.SetActive(false);
            ParkEquipmentSlots();

            // === 区 4：底部固定实操区 ===
            _slotFrame1 = CreateSlotHolder(0, 168, SlotSupply1, out _);
            _slotFrame2 = CreateSlotHolder(38, 168, SlotSupply2, out _slotLock2);
            _slotFrame3 = CreateSlotHolder(76, 168, SlotToy, out _slotLock3);

            // 槽 1 / 槽 2 下方各自原版 MachineryButton (34×16)
            _btnUse1 = new MachineryButton(WildeText.Get("wilde_dossier_btn_use_short"), () => _onUseSlot?.Invoke(SlotSupply1), 34, 16);
            _btnUse1.SetDescription(WildeText.Get("wilde_ui_container_btn_use_locked_tip"));
            _btnUse1.handler.SetParent(_contentRoot);
            _btnUse1.Validate();
            _btnUse1.handler.rectTransform.anchoredPosition = new Vector2(0, -204);

            _btnUse2 = new MachineryButton(WildeText.Get("wilde_dossier_btn_use_short"), () => _onUseSlot?.Invoke(SlotSupply2), 34, 16);
            _btnUse2.SetDescription(WildeText.Get("wilde_ui_container_btn_use_locked_tip"));
            _btnUse2.handler.SetParent(_contentRoot);
            _btnUse2.Validate();
            _btnUse2.handler.rectTransform.anchoredPosition = new Vector2(38, -204);

            // 右下角契约状态章 (116, 168, 52, 34)
            _sealNode = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            SetSpriteOrFlat(_sealNode, LoadUiSprite("wilde_dossier_seal"), Color.clear);
            _sealNode.image.raycastTarget = false;
            MachineryStyle.Place(_sealNode, 116, 168, 52, 34);
            _sealText = CreateTextNode(_sealNode, 2, 2, 48, 30, 9, ColInk, HorizontalAlignmentOptions.Center);

            // 右下角子 Mod BottomAction 锚点位 (116, 204, 52, 16)
            _bottomActionHost = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            _bottomActionHost.image.enabled = false;
            _bottomActionHost.image.raycastTarget = false;
            MachineryStyle.Place(_bottomActionHost, 116, 204, 52, 16);

            // 槽位物品变动时自动重新居中、同步附着 Tag 并实时刷新柜台报价与书签墨点
            WireSlotCenteringHook(SlotSupply1, _slotFrame1);
            WireSlotCenteringHook(SlotSupply2, _slotFrame2);
            WireSlotCenteringHook(SlotToy, _slotFrame3);
            BriefcaseGrid.onSlotAddItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                BriefcaseGrid.onSlotAddItemEndFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((it, inv, sl) =>
                {
                    RebuildTabsOnly();
                    NotifyOwnerSlotContentsChanged();
                })
            );
            BriefcaseGrid.onSlotRemoveItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                BriefcaseGrid.onSlotRemoveItemEndFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((it, inv, sl) =>
                {
                    RebuildTabsOnly();
                    NotifyOwnerSlotContentsChanged();
                })
            );

            WireEquipmentSlotHook(SlotEquipHead);
            WireEquipmentSlotHook(SlotEquipTorso);
            WireEquipmentSlotHook(SlotEquipArms);
            WireEquipmentSlotHook(SlotEquipLegs);
            WireEquipmentSlotHook(SlotEquipGeneral);

            // 原版双击打开容器时 ItemMouseDoubleClickHandler 会调用 SetTitle 触发原版蓝条标题；
            // 在 openCallback 中即时清除标题保持档案夹外观纯净，并刷新最新员工数据
            if (_hostWindow != null)
            {
                _hostWindow.openCallback = (Action)Delegate.Combine(_hostWindow.openCallback, (Action)(() =>
                {
                    try
                    {
                        if (_hostWindow.hasTitle) _hostWindow.SetTitle(string.Empty);
                        WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(_ownerItem);
                    }
                    catch { }
                }));
            }

            Validate();
        }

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
                _valWageText.text.text = WildeText.Get("wilde_dossier_val_wage", emp.AppearanceBasePrice);
                int maxCare = bal.SatisfactionAndDefection.CareItemMaxUsesPerDay;
                _valCareText.text.text = WildeText.Get("wilde_dossier_val_care", emp.CareItemsUsedToday, maxCare);
                _wageTip.TooltipText = emp.VisualTier == EmployeeVisualTier.Green_Comfort
                    ? WildeText.Get("wilde_dossier_led_comfort", Mathf.RoundToInt(bal.PricingAndEconomy.ComfortPriceBonus * 100f))
                    : WildeText.Get("wilde_dossier_val_wage", emp.AppearanceBasePrice);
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

        private void RefreshPortrait(EmployeeContainerData emp, bool isDead)
        {
            Sprite portrait = null;
            if (emp != null)
            {
                WildeEmployeeContainerService.EnsurePortraitKey(emp);
                portrait = LaborDispatchRegistry.ResolveVisualSprite(emp.PortraitKey, emp.SourceModId);
            }

            if (portrait == null)
            {
                Sprite sil = LoadUiSprite("wilde_dossier_silhouette");
                _portraitImg.image.sprite = sil;
                _portraitImg.image.color = Color.white;
                _portraitImg.image.enabled = sil != null;
                MachineryStyle.Place(_portraitImg, 0, 0, 56, 64);
                return;
            }

            _portraitImg.image.sprite = portrait;
            _portraitImg.image.color = isDead ? ColDeadPortraitTint : Color.white;
            _portraitImg.image.enabled = true;

            float pw = portrait.rect.width;
            float ph = portrait.rect.height;
            if (pw <= 0f || ph <= 0f)
            {
                MachineryStyle.Place(_portraitImg, 0, 0, 56, 64);
                return;
            }

            // L1-PF 世界尺度归一化取景（替代固定 0.72× 原始像素缩放）：
            // 以 72 UI px / 世界单位归一化任意 PPU 的高清美化包与自定义立绘，再以 cover 下限防止小图/异常 PPU 露底。
            float ppu = portrait.pixelsPerUnit > 0f ? portrait.pixelsPerUnit : 100f;
            float scale = 72f / ppu;
            scale = Mathf.Max(scale, 56f / pw, 64f / ph);
            int scaledW = Mathf.Max(56, Mathf.RoundToInt(pw * scale));
            int scaledH = Mathf.Max(64, Mathf.RoundToInt(ph * scale));
            _portraitImg.rectTransform.sizeDelta = new Vector2(scaledW, scaledH);

            var resolved = ResolvePortraitHeadAnchor(portrait, emp?.PortraitKey, ppu);
            Vector2 headAnchor = resolved.Anchor;
            int ax = Mathf.RoundToInt(28f - headAnchor.x * scale);
            int ay = Mathf.RoundToInt(headAnchor.y * scale - 5f);
            // 防越界露底边：确保立绘四周始终填满 56×64 视口不留空隙
            ax = Mathf.Clamp(ax, 56 - scaledW, 0);
            ay = Mathf.Clamp(ay, 0, Math.Max(0, scaledH - 64));
            _portraitImg.rectTransform.anchoredPosition = new Vector2(ax, ay);

            if (LoggedPortraitDiagSprites.Add(portrait))
            {
                float worldW = pw / ppu;
                float worldH = ph / ppu;
                float srcX = -ax / scale;
                float srcY = ay / scale;
                float srcW = 56f / scale;
                float srcH = 64f / scale;
                Debug.Log(
                    $"[{ModEntry.ModDisplayName}] [PortraitFraming] key={emp?.PortraitKey ?? ""}, name={portrait.name}, " +
                    $"rect={pw:0.#}x{ph:0.#}, ppu={ppu:0.##}, world={worldW:0.##}x{worldH:0.##}, scale={scale:0.###}, " +
                    $"anchor=({headAnchor.x:0.#},{headAnchor.y:0.#})[{resolved.Source}], " +
                    $"srcCrop=({srcX:0.#},{srcY:0.#},{srcW:0.#}x{srcH:0.#})"
                );
            }
        }

        /// <summary>
        /// 统一测算并缓存任意立绘（原版 NPC / 高分辨率美化包 / 三叶 / L2&L3 子 Mod）的头顶有效锚点 (headCenterX, headTopY)，
        /// 坐标系为 sprite.rect 左上角起算像素；回退链：可选外部校准表 → 可读纹理 alpha 扫描 → tight 边界 → 33% 启发式。
        /// </summary>
        private static (Vector2 Anchor, string Source) ResolvePortraitHeadAnchor(Sprite sprite, string portraitKey, float ppu)
        {
            if (sprite == null) return (new Vector2(28f, 6f), "null");
            if (PortraitHeadAnchorCache.TryGetValue(sprite, out var cached)) return cached;

            float pw = sprite.rect.width;
            float ph = sprite.rect.height;
            float ppuScale = ppu > 0f ? (ppu / 100f) : 1f;
            float headCenterX = pw * 0.5f;
            float headTopY = ph * 0.25f;
            string source = "heuristic";

            if (WildePortraitAnchorConfig.TryGetAnchor(portraitKey, sprite.name, out var customAnchor))
            {
                headCenterX = Mathf.Clamp01(customAnchor.HeadX) * pw;
                headTopY = Mathf.Clamp01(customAnchor.HeadY) * ph;
                var customResult = (new Vector2(headCenterX, headTopY), "override");
                PortraitHeadAnchorCache[sprite] = customResult;
                return customResult;
            }

            bool measuredByPixels = false;
            try
            {
                if (sprite.texture != null && sprite.texture.isReadable)
                {
                    Rect tr = sprite.textureRect;
                    int rx = Mathf.Clamp(Mathf.FloorToInt(tr.x), 0, sprite.texture.width - 1);
                    int ry = Mathf.Clamp(Mathf.FloorToInt(tr.y), 0, sprite.texture.height - 1);
                    int rw = Mathf.Clamp(Mathf.FloorToInt(tr.width), 1, sprite.texture.width - rx);
                    int rh = Mathf.Clamp(Mathf.FloorToInt(tr.height), 1, sprite.texture.height - ry);
                    Color32[] pixels = sprite.texture.GetPixels32();
                    int texW = sprite.texture.width;

                    int step = (rw >= 512 || rh >= 512) ? 2 : 1;
                    int minTopSearchY = (rw >= 512 || rh >= 512) ? Mathf.FloorToInt(rh * 0.55f) : 0;

                    // 先扫上部 45% 区域（大幅降低超清大图首开扫描开销）；未命中再兜底扫描余下区域
                    int topRowInTr = -1;
                    for (int y = rh - 1; y >= minTopSearchY; y -= step)
                    {
                        int rowOffset = (ry + y) * texW + rx;
                        for (int x = 0; x < rw; x += step)
                        {
                            if (pixels[rowOffset + x].a > 32)
                            {
                                topRowInTr = y;
                                break;
                            }
                        }
                        if (topRowInTr >= 0) break;
                    }
                    if (topRowInTr < 0 && minTopSearchY > 0)
                    {
                        for (int y = minTopSearchY - 1; y >= 0; y -= step)
                        {
                            int rowOffset = (ry + y) * texW + rx;
                            for (int x = 0; x < rw; x += step)
                            {
                                if (pixels[rowOffset + x].a > 32)
                                {
                                    topRowInTr = y;
                                    break;
                                }
                            }
                            if (topRowInTr >= 0) break;
                        }
                    }

                    if (topRowInTr >= 0)
                    {
                        float offsetFromRectTop = ph - (sprite.textureRectOffset.y + (topRowInTr + 1));
                        float minBottomMargin = Mathf.Min(ph * 0.5f, 32f * ppuScale);
                        headTopY = Mathf.Clamp(offsetFromRectTop, 0f, Mathf.Max(0f, ph - minBottomMargin));

                        // 取头顶向下按 PPU 归一化的头部范围（44 × ppu/100 px）内的非透明像素水平质心，确保高清与偏心立绘均能精确居中
                        int headBandPx = Mathf.Clamp(Mathf.RoundToInt(44f * ppuScale), 24, rh);
                        int scanMinY = Mathf.Max(0, topRowInTr - headBandPx);
                        double sumX = 0;
                        long countX = 0;
                        for (int y = topRowInTr; y >= scanMinY; y -= step)
                        {
                            int rowOffset = (ry + y) * texW + rx;
                            for (int x = 0; x < rw; x += step)
                            {
                                if (pixels[rowOffset + x].a > 32)
                                {
                                    sumX += (sprite.textureRectOffset.x + x);
                                    countX++;
                                }
                            }
                        }
                        if (countX > 0) headCenterX = (float)(sumX / countX);
                        measuredByPixels = true;
                        source = "alpha";
                    }
                }
            }
            catch { }

            if (!measuredByPixels)
            {
                // 不可读原版图集纹理：优先使用 Unity Tight Sprite 紧包围盒偏移；若未做 Tight 裁切则按原版 NPC 头部标准比例锚点定位
                float topFromTight = ph - (sprite.textureRectOffset.y + sprite.textureRect.height);
                float minTightOffset = 2f * ppuScale;
                float maxTightOffset = ph - Mathf.Min(ph * 0.5f, 32f * ppuScale);
                if (topFromTight > minTightOffset && topFromTight < maxTightOffset)
                {
                    headTopY = topFromTight;
                    headCenterX = sprite.textureRectOffset.x + sprite.textureRect.width * 0.5f;
                    source = "tight";
                }
                else
                {
                    // 原版 NPC 全身/半身立绘未 Tight 裁切时，头顶基准位于整图高度约 33% 处
                    float maxHeuristicTop = Mathf.Max(0f, ph - Mathf.Min(ph * 0.5f, 48f * ppuScale));
                    headTopY = Mathf.Clamp(ph * 0.33f, 0f, maxHeuristicTop);
                    headCenterX = (sprite.pivot.x > 4f * ppuScale && sprite.pivot.x < pw - 4f * ppuScale) ? sprite.pivot.x : pw * 0.5f;
                    source = "heuristic";
                }
            }

            var anchor = (new Vector2(headCenterX, headTopY), source);
            PortraitHeadAnchorCache[sprite] = anchor;
            return anchor;
        }

        private void RefreshLed(EmployeeContainerData emp, WildeBalanceConfig bal)
        {
            if (emp == null)
            {
                _ledNode.image.color = ColLedNormal;
                _ledTip.TooltipText = WildeText.Get("wilde_dossier_led_normal");
                return;
            }

            switch (emp.VisualTier)
            {
                case EmployeeVisualTier.Green_Comfort:
                    _ledNode.image.color = ColLedComfort;
                    _ledTip.TooltipText = WildeText.Get(
                        "wilde_dossier_led_comfort",
                        Mathf.RoundToInt(bal.PricingAndEconomy.ComfortPriceBonus * 100f)
                    );
                    break;
                case EmployeeVisualTier.Red_Discomfort:
                    _ledNode.image.color = ColLedDiscomfort;
                    string baseDiscomfort = WildeText.Get("wilde_dossier_led_discomfort");
                    string causes = WildeEmployeeContainerService.BuildDiscomfortCauseSummary(emp);
                    _ledTip.TooltipText = !string.IsNullOrEmpty(causes)
                        ? $"{baseDiscomfort}\n{WildeText.Get("wilde_dossier_led_causes_line", causes)}"
                        : baseDiscomfort;
                    break;
                case EmployeeVisualTier.Grey_Dead:
                    _ledNode.image.color = ColLedDead;
                    _ledTip.TooltipText = WildeText.Get("wilde_dossier_led_dead");
                    break;
                default:
                    _ledNode.image.color = ColLedNormal;
                    _ledTip.TooltipText = WildeText.Get("wilde_dossier_led_normal");
                    break;
            }
        }

        private void RefreshHeaderBadges(EmployeeContainerData emp, UnitTypeDefinition unitType)
        {
            ClearObjects(_dynamicHeaderBadges);

            // v0.9.21：种族徽标始终保留，与子 Mod HeaderBadge（最多 2 枚，如性别/卖身客）在右上角并排展示（总计最多 3 枚，绝不替代）
            var badges = new List<DossierHeaderBadgeEntry>(3);

            Sprite raceBadge = LoadUiSprite("wilde_dossier_badge_human");
            if (raceBadge != null)
            {
                string raceName = WildeClientOperationsService.GetRaceDisplayName(emp?.UnitTypeId ?? "human");
                badges.Add(new DossierHeaderBadgeEntry
                {
                    Sprite = raceBadge,
                    Tint = ColPaper,
                    Tooltip = raceName
                });
            }

            int subModAdded = 0;
            var sections = CollectMatchingSections(DossierSlotAnchor.HeaderBadge, emp, unitType);
            for (int i = 0; i < sections.Count && subModAdded < 2; i++)
            {
                try
                {
                    var items = sections[i].GetHeaderBadges?.Invoke(emp, unitType);
                    if (items == null) continue;
                    foreach (var b in items)
                    {
                        if (b?.Sprite == null) continue;
                        badges.Add(b);
                        subModAdded++;
                        if (subModAdded >= 2) break;
                    }
                }
                catch { }
            }

            int rightX = 28;
            for (int i = badges.Count - 1; i >= 0; i--)
            {
                rightX -= 8;
                var b = badges[i];
                var node = TreeNodeRender.Instantiate().SetParent(_headerBadgeRoot);
                node.image.sprite = b.Sprite;
                node.image.type = Image.Type.Simple;
                node.image.color = b.Tint;
                node.image.raycastTarget = false;
                node.image.enabled = true;
                MachineryStyle.Place(node, rightX, 0, 8, 8);
                _dynamicHeaderBadges.Add(node.gameObject);

                if (!string.IsNullOrEmpty(b.Tooltip))
                {
                    var tip = CreateTipHotspot(_headerBadgeRoot, rightX, 0, 8, 8);
                    tip.TooltipText = b.Tooltip;
                    _dynamicHeaderBadges.Add(tip.handler.gameObject);
                }
                rightX -= 2;
            }
        }

        private void RefreshVitalsSection(EmployeeContainerData emp, UnitTypeDefinition unitType, bool isDead, WildeBalanceConfig bal)
        {
            // T2-14 UiRouteMode + DECISIONS #4 VitalsOverride：
            // 若存在命中的 VitalsOverride 区块（如 L3 纯电改造体能源条），整块替换默认人类维生框
            ClearChildren(_overrideVitalsRoot);
            var overrideSections = CollectMatchingSections(DossierSlotAnchor.VitalsOverride, emp, unitType);
            bool usedOverride = false;

            if (overrideSections.Count > 0 &&
                (unitType == null || unitType.UiRouteMode != UnitUiRouteMode.GenericEmployeePanel || overrideSections[0].AppliesTo != null))
            {
                var reg = overrideSections[0];
                if (reg.BuildVitalsOverride != null)
                {
                    try
                    {
                        var ctx = CreatePageContext(_overrideVitalsRoot, ContentWidth, VitalsHeight, emp, unitType);
                        reg.BuildVitalsOverride(ctx);
                        usedOverride = _overrideVitalsRoot.rectTransform.childCount > 0;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[{ModEntry.ModDisplayName}] VitalsOverride 渲染异常，回退 L1 维生框: {ex.Message}");
                        ClearChildren(_overrideVitalsRoot);
                        usedOverride = false;
                    }
                }
            }

            _overrideVitalsRoot.gameObject.SetActive(usedOverride);
            _defaultVitalsRoot.gameObject.SetActive(!usedOverride);
            if (usedOverride) return;

            if (emp == null)
            {
                ApplyBar(_barSat, _valSatText, _tipSat, 0f, "—", ColDisabled, string.Empty);
                ApplyBar(_barFood, _valFoodText, _tipFood, 0f, "—", ColDisabled, string.Empty);
                ApplyBar(_barWater, _valWaterText, _tipWater, 0f, "—", ColDisabled, string.Empty);
                _fatigueText.text.text = "—";
                _sentinelIcon.gameObject.SetActive(false);
                _sentinelText.gameObject.SetActive(false);
                return;
            }

            if (isDead)
            {
                ApplyBar(_barSat, _valSatText, _tipSat, 0f, "—", ColDisabled, WildeText.Get("wilde_dossier_led_dead"));
                ApplyBar(_barFood, _valFoodText, _tipFood, 0f, "—", ColDisabled, WildeText.Get("wilde_dossier_led_dead"));
                ApplyBar(_barWater, _valWaterText, _tipWater, 0f, "—", ColDisabled, WildeText.Get("wilde_dossier_led_dead"));
                _fatigueText.text.text = WildeText.Get("wilde_dossier_fatigue_dead");
                _fatigueText.text.color = ColInkSub;
            }
            else
            {
                float satRatio = Mathf.Clamp01(emp.Satisfaction / 100f);
                float foodRatio = Mathf.Clamp01(emp.HungerValue / 100f);
                float waterRatio = Mathf.Clamp01(emp.HydrationValue / 100f);

                ApplyBar(_barSat, _valSatText, _tipSat, satRatio, emp.Satisfaction.ToString(), PickStatusColor(emp.Satisfaction),
                    $"{WildeText.Get("wilde_dossier_bar_sat")}: {emp.Satisfaction}/100");
                ApplyBar(_barFood, _valFoodText, _tipFood, foodRatio, $"{emp.HungerValue}%", PickStatusColor(emp.HungerValue),
                    $"{WildeText.Get("wilde_dossier_bar_food")}: {emp.HungerValue}%");
                ApplyBar(_barWater, _valWaterText, _tipWater, waterRatio, $"{emp.HydrationValue}%", PickStatusColor(emp.HydrationValue),
                    $"{WildeText.Get("wilde_dossier_bar_water")}: {emp.HydrationValue}%");

                int maxDoses = bal.ConsumablesAndDrugs.AntiFatigueMaxDosesPerCycle;
                if (emp.FatigueDaysRemaining > 0)
                {
                    _fatigueText.text.text = WildeText.Get("wilde_dossier_fatigue_days", emp.FatigueDaysRemaining, emp.AntiFatigueDosesThisCycle, maxDoses);
                    _fatigueText.text.color = ColStampOrange;
                }
                else
                {
                    _fatigueText.text.text = WildeText.Get("wilde_dossier_fatigue_ready");
                    _fatigueText.text.color = ColInk;
                }
            }

            // 哨兵综合征行：仅患病角色显示，其他角色留空（DOSSIER_UI_AESTHETIC_REVIEW.md §2.2）
            bool showSentinel = emp.HasSentinelSyndrome;
            _sentinelIcon.gameObject.SetActive(showSentinel);
            _sentinelText.gameObject.SetActive(showSentinel);
            if (showSentinel)
            {
                if (isDead)
                {
                    _sentinelIcon.image.color = ColDisabled;
                    _sentinelText.text.color = ColDisabled;
                    _sentinelText.text.text = WildeText.Get("wilde_dossier_sentinel_dead");
                }
                else if (emp.SentinelSafeDaysRemaining <= 0)
                {
                    _sentinelIcon.image.color = ColStampRed;
                    _sentinelText.text.color = ColStampRed;
                    _sentinelText.text.text = WildeText.Get("wilde_dossier_sentinel_overdue", emp.SentinelIrreversibleDamage.ToString("0"));
                }
                else
                {
                    _sentinelIcon.image.color = ColStampCyan;
                    _sentinelText.text.color = ColStampCyan;
                    _sentinelText.text.text = WildeText.Get("wilde_dossier_sentinel_safe", emp.SentinelSafeDaysRemaining);
                }
            }
        }

        private void RefreshStampWall(EmployeeContainerData emp, UnitTypeDefinition unitType, bool isDead)
        {
            ClearObjects(_dynamicStamps);
            if (emp == null) return;

            var stamps = new List<DossierStampEntry>();

            // 优先级 0：红色健康告警（逐枚挂上成因 Tooltip，数据外置 status_cause_tips）
            if (emp.HasDrugOverdoseInjury)
            {
                string lbl = WildeText.Get("wilde_dossier_stamp_overdose");
                stamps.Add(new DossierStampEntry
                {
                    Text = lbl,
                    Color = ColStampRed,
                    SortPriority = 0,
                    Tooltip = BuildStatusCauseTooltip(lbl, WildeBalanceConfig.GetStatusCauseTipKey("overdose", "wilde_tip_cause_overdose"))
                });
            }
            if (emp.HasInsomniaDebuff)
            {
                string lbl = WildeText.Get("wilde_dossier_stamp_insomnia");
                stamps.Add(new DossierStampEntry
                {
                    Text = lbl,
                    Color = ColStampRed,
                    SortPriority = 0,
                    Tooltip = BuildStatusCauseTooltip(lbl, WildeBalanceConfig.GetStatusCauseTipKey("insomnia", "wilde_tip_cause_insomnia"))
                });
            }
            if (emp.HasSentinelSyndrome && emp.SentinelSafeDaysRemaining <= 0 && !isDead)
            {
                string lbl = WildeText.Get("wilde_dossier_stamp_sentinel");
                string detail = WildeText.Get("wilde_tip_emp_sentinel", emp.SentinelSafeDaysRemaining, emp.SentinelIrreversibleDamage.ToString("0.#"));
                string cause = BuildStatusCauseTooltip(lbl, WildeBalanceConfig.GetStatusCauseTipKey("sentinel", "wilde_tip_cause_sentinel"));
                stamps.Add(new DossierStampEntry
                {
                    Text = lbl,
                    Color = ColStampRed,
                    SortPriority = 0,
                    Tooltip = $"{cause}\n{detail}"
                });
            }
            if (emp.HealthConditions != null)
            {
                if (emp.HealthConditions.Contains(HealthConditionType.Injured))
                {
                    string lbl = WildeText.Get("wilde_dossier_stamp_injured");
                    stamps.Add(new DossierStampEntry
                    {
                        Text = lbl,
                        Color = ColStampRed,
                        SortPriority = 0,
                        Tooltip = BuildStatusCauseTooltip(lbl, WildeBalanceConfig.GetStatusCauseTipKey("injured", "wilde_tip_cause_injured"))
                    });
                }
                if (emp.HealthConditions.Contains(HealthConditionType.Disease))
                {
                    string lbl = WildeText.Get("wilde_dossier_stamp_sick");
                    stamps.Add(new DossierStampEntry
                    {
                        Text = lbl,
                        Color = ColStampRed,
                        SortPriority = 0,
                        Tooltip = BuildStatusCauseTooltip(lbl, WildeBalanceConfig.GetStatusCauseTipKey("disease", "wilde_tip_cause_disease"))
                    });
                }
                if (emp.HealthConditions.Contains(HealthConditionType.BodyDiscomfort))
                {
                    string lbl = WildeText.Get("wilde_dossier_body_discomfort");
                    stamps.Add(new DossierStampEntry
                    {
                        Text = lbl,
                        Color = ColStampRed,
                        SortPriority = 0,
                        Tooltip = BuildBodyDiscomfortTooltip(emp, lbl)
                    });
                }
            }

            // 优先级 1（橙瑕疵）& 优先级 2（青中性特质）
            if (emp.Tags != null)
            {
                for (int i = 0; i < emp.Tags.Count; i++)
                {
                    string tagId = emp.Tags[i];
                    if (string.IsNullOrEmpty(tagId)) continue;
                    string tagName = WildeClientOperationsService.GetTagDisplayName(tagId);
                    bool isFlaw = false;
                    if (ModEntry.DispatchRegistry != null && ModEntry.DispatchRegistry.TryGetTagDefinition(tagId, out var td) && td != null)
                    {
                        isFlaw = !td.CanBeLiked && td.CanBeDisliked;
                    }
                    stamps.Add(new DossierStampEntry
                    {
                        Text = tagName,
                        Color = isFlaw ? ColStampOrange : ColStampCyan,
                        SortPriority = isFlaw ? 1 : 2,
                        Tooltip = WildeTagPoolConfig.BuildTagTooltip(tagId)
                    });
                }
            }

            // 优先级 3：灰归档（已故 / 到期）
            if (isDead)
                stamps.Add(new DossierStampEntry { Text = WildeText.Get("wilde_dossier_stamp_dead"), Color = ColStampGray, SortPriority = 3 });
            else if (emp.ContractDaysRemaining == 0)
                stamps.Add(new DossierStampEntry { Text = WildeText.Get("wilde_dossier_stamp_expired"), Color = ColStampGray, SortPriority = 3 });

            // 子 Mod StampWall 区块槽注入
            var extStampSections = CollectMatchingSections(DossierSlotAnchor.StampWall, emp, unitType);
            for (int i = 0; i < extStampSections.Count; i++)
            {
                try
                {
                    var extra = extStampSections[i].GetStamps?.Invoke(emp, unitType);
                    if (extra == null) continue;
                    foreach (var s in extra)
                    {
                        if (s != null && !string.IsNullOrEmpty(s.Text)) stamps.Add(s);
                    }
                }
                catch { }
            }

            // 按红→橙→青→灰稳定排序（保留 WildeTagSortService 的同级原序）
            var indexedStamps = new List<(DossierStampEntry entry, int index)>(stamps.Count);
            for (int i = 0; i < stamps.Count; i++) indexedStamps.Add((stamps[i], i));
            indexedStamps.Sort((a, b) =>
            {
                int cmp = a.entry.SortPriority.CompareTo(b.entry.SortPriority);
                return cmp != 0 ? cmp : a.index.CompareTo(b.index);
            });
            for (int i = 0; i < indexedStamps.Count; i++) stamps[i] = indexedStamps[i].entry;

            LayoutStampWallPaginated(_stampContainer, stamps, ContentWidth - 6, maxRows: 2, seedKey: emp.EmployeeId ?? string.Empty, _dynamicStamps);
        }

        private void RefreshContractSeal(EmployeeContainerData emp, bool isDead)
        {
            string text;
            Color col;
            if (isDead)
            {
                text = WildeText.Get("wilde_dossier_seal_dead");
                col = ColStampRed;
            }
            else if (emp == null || (WildeSaveRepository.Current != null && !WildeSaveRepository.Current.Employees.ContainsKey(emp.EmployeeId)))
            {
                text = WildeText.Get("wilde_dossier_seal_pending");
                col = ColInkSub;
            }
            else if (emp.ContractDaysRemaining == 0)
            {
                text = WildeText.Get("wilde_dossier_seal_expired");
                col = ColStampGray;
            }
            else if (emp.IsDeployed)
            {
                text = WildeText.Get("wilde_dossier_seal_deployed");
                col = ColStampCyan;
            }
            else
            {
                text = WildeText.Get("wilde_dossier_seal_active");
                col = ColInk;
            }

            _sealNode.image.color = col;
            _sealText.text.color = col;
            _sealText.text.text = text;
        }

        private void RefreshBottomAction(EmployeeContainerData emp, UnitTypeDefinition unitType)
        {
            if (_activeBottomActionBtn != null)
            {
                try { UnityEngine.Object.Destroy(_activeBottomActionBtn.handler.gameObject); } catch { }
                _activeBottomActionBtn = null;
            }

            var sections = CollectMatchingSections(DossierSlotAnchor.BottomAction, emp, unitType);
            for (int i = 0; i < sections.Count; i++)
            {
                try
                {
                    var entry = sections[i].GetBottomAction?.Invoke(emp, _ownerItem, unitType);
                    if (entry == null || string.IsNullOrEmpty(entry.Label)) continue;

                    var btn = new MachineryButton(entry.Label, () =>
                    {
                        try { entry.OnClick?.Invoke(); } catch { }
                    }, 52, 16);
                    if (!string.IsNullOrEmpty(entry.Tooltip)) btn.SetDescription(entry.Tooltip);
                    btn.SetDisabled(!entry.Enabled);
                    btn.handler.SetParent(_bottomActionHost);
                    btn.Validate();
                    btn.handler.rectTransform.anchoredPosition = Vector2.zero;
                    _activeBottomActionBtn = btn;
                    break; // §7 视觉护栏：仅允许一个 52×16 按钮位
                }
                catch { }
            }
        }

        private void RebuildTabsOnly()
        {
            if (_lastEmp == null && _lastMinistryTier < 3) return;
            UnitTypeDefinition ut = null;
            if (_lastEmp != null && ModEntry.DispatchRegistry != null)
                ModEntry.DispatchRegistry.TryGetUnitType(_lastEmp.UnitTypeId, out ut);
            RefreshPageTabsAndActiveContent(_lastEmp, ut, _lastMinistryTier);
        }

        private void RefreshPageTabsAndActiveContent(EmployeeContainerData emp, UnitTypeDefinition unitType, int ministryTier)
        {
            ClearObjects(_dynamicTabs);

            var pages = new List<(string id, string label, string tip, bool hasDot, DossierSectionRegistration reg)>();
            pages.Add(("main", WildeText.Get("wilde_dossier_tab_main"), string.Empty, false, null));

            if (ministryTier >= 3)
            {
                bool hasItems = BriefcaseGrid.childItems != null && BriefcaseGrid.childItems.Count > 0;
                pages.Add(("briefcase", WildeText.Get("wilde_dossier_tab_briefcase"), WildeText.Get("wilde_dossier_briefcase_title"), hasItems, null));
            }

            // 收集 L1 装备页及所有 L2/L3 子 Mod 通过 RegisterPanelSection(ExtraPageTab) 注册的通用分页（L1-1 放宽至最多 6 个）
            var extPages = CollectMatchingSections(DossierSlotAnchor.ExtraPageTab, emp, unitType);
            int extCount = 0;
            for (int i = 0; i < extPages.Count && extCount < 6; i++)
            {
                var reg = extPages[i];
                if (reg.BuildExtraPage == null) continue;
                string pid = $"ext:{reg.OwnerModId}:{reg.SectionId}";
                string lbl = WildeText.Get("wilde_manual_tab_ext");
                string tip = string.Empty;
                bool dot = false;
                try { lbl = reg.TabLabel?.Invoke() ?? lbl; } catch { }
                try { tip = reg.TabTooltip?.Invoke() ?? string.Empty; } catch { }
                try { dot = reg.HasTabIndicatorDot != null && reg.HasTabIndicatorDot(emp); } catch { }
                pages.Add((pid, lbl, tip, dot, reg));
                extCount++;
            }

            // 若当前页已不存在（如热卸载子 Mod 或未达人脉 3），回退主档案页
            bool activeFound = false;
            DossierSectionRegistration activeExtReg = null;
            for (int i = 0; i < pages.Count; i++)
            {
                if (string.Equals(pages[i].id, _activePageId, StringComparison.Ordinal))
                {
                    activeFound = true;
                    activeExtReg = pages[i].reg;
                    break;
                }
            }
            if (!activeFound)
            {
                _activePageId = "main";
                activeExtReg = null;
            }

            // 仅当存在 ≥2 页时才绘制右缘翻页书签耳；仅 1 页时保持干净的 3px 第二张纸边
            if (pages.Count >= 2)
            {
                Sprite spNorm = LoadUiSprite("wilde_dossier_tab_ear");
                Sprite spHover = LoadUiSprite("wilde_dossier_tab_ear_hover") ?? spNorm;
                Sprite spActive = LoadUiSprite("wilde_dossier_tab_ear_active") ?? spHover;

                bool compactTabs = pages.Count > 5;
                int tabY = compactTabs ? 12 : 26;
                int tabGap = compactTabs ? 2 : 3;
                int tabH = compactTabs ? Math.Max(26, (238 - (pages.Count - 1) * tabGap) / pages.Count) : 40;
                int lblY = compactTabs ? Math.Max(2, (tabH - 22) / 2) : 7;
                int lblH = Math.Min(30, tabH - lblY);

                for (int i = 0; i < pages.Count; i++)
                {
                    var p = pages[i];
                    bool isSelected = string.Equals(p.id, _activePageId, StringComparison.Ordinal);
                    string capturedId = p.id;

                    var tabSpot = new DossierTipHotspot(12, tabH) { TooltipText = p.tip };
                    var tabNode = tabSpot.handler.SetParent(_tabsRoot);
                    tabNode.InitEventHandler();
                    tabNode.image.sprite = isSelected ? spActive : spNorm;
                    tabNode.image.type = Image.Type.Simple;
                    tabNode.image.color = Color.white;
                    tabNode.image.enabled = true;
                    // 紧贴夹壳外右缘 x=190（宽 12，完整露出文字与墨点，绝不被夹壳遮挡）
                    MachineryStyle.Place(tabNode, 190, tabY, 12, tabH);

                    tabNode.eventHandler.mouseEnterFunc.Add(_ =>
                    {
                        if (!isSelected && spHover != null) tabNode.image.sprite = spHover;
                        return true;
                    });
                    tabNode.eventHandler.mouseExitFunc.Add(_ =>
                    {
                        tabNode.image.sprite = isSelected ? spActive : spNorm;
                        return true;
                    });
                    tabNode.eventHandler.mouseClickFunc.Add(_ =>
                    {
                        if (!string.Equals(_activePageId, capturedId, StringComparison.Ordinal))
                        {
                            _activePageId = capturedId;
                            _customSubPageIndex = 0;
                            try { AudioManager.Instance?.Play3("interface_click"); } catch { }
                            RefreshData(_lastEmp, _lastMinistryTier, _lastDoctor1);
                        }
                        return true;
                    });

                    // 竖排 2 字标签（10px 宽内居中留白）
                    string vLabel = FormatVerticalTabLabel(p.label);
                    var lblNode = CreateTextNode(tabNode, 1, lblY, 10, lblH, 7, isSelected ? ColInk : ColInkSub, HorizontalAlignmentOptions.Center);
                    lblNode.text.enableWordWrapping = false;
                    lblNode.text.lineSpacing = -8f;
                    lblNode.text.text = vLabel;

                    // 非空/特殊状态 2×2 墨点指示
                    if (p.hasDot)
                    {
                        CreateFlatNode(tabNode, 5, Math.Max(2, lblY - 3), 2, 2, ColInk);
                    }

                    _dynamicTabs.Add(tabNode.gameObject);
                    tabY += tabH + tabGap;
                }
            }

            // 切换中段内容显示前，务必先将持久化 5 装备槽停靠至隐藏根节点，防止 ClearChildren(_customMidRoot) 销毁槽位
            ParkEquipmentSlots();

            bool showMain = _activePageId == "main";
            bool showBrief = _activePageId == "briefcase";
            bool showCustom = !showMain && !showBrief && activeExtReg != null;

            _mainMidRoot.gameObject.SetActive(showMain);
            _briefcaseMidRoot.gameObject.SetActive(showBrief);
            _customMidRoot.gameObject.SetActive(showCustom);

            ClearChildren(_customMidRoot);
            if (showCustom)
            {
                CreateBorderedBox(_customMidRoot, 0, 0, ContentWidth, MidSectionHeight, ColPaper, ColRule);
                var innerCanvas = TreeNodeRender.Instantiate().SetParent(_customMidRoot);
                innerCanvas.image.enabled = false;
                innerCanvas.image.raycastTarget = false;
                MachineryStyle.Place(innerCanvas, 4, 4, ContentWidth - 8, MidSectionHeight - 8);
                try
                {
                    var subPages = new List<TreeNodeRender>();
                    var ctx = CreatePaginatedPageContext(innerCanvas, ContentWidth - 8, MidSectionHeight - 8, emp, unitType, subPages);
                    activeExtReg.BuildExtraPage(ctx);

                    if (subPages.Count > 1)
                    {
                        _customSubPageIndex = Mathf.Clamp(_customSubPageIndex, 0, subPages.Count - 1);
                        for (int p = 0; p < subPages.Count; p++)
                        {
                            subPages[p].gameObject.SetActive(p == _customSubPageIndex);
                        }
                        RenderMiniPager(
                            _customMidRoot,
                            ContentWidth - 34,
                            MidSectionHeight - 13,
                            _customSubPageIndex,
                            subPages.Count,
                            delta =>
                            {
                                _customSubPageIndex = Mathf.Clamp(_customSubPageIndex + delta, 0, subPages.Count - 1);
                                try { AudioManager.Instance?.Play3("interface_click"); } catch { }
                                RefreshData(_lastEmp, _lastMinistryTier, _lastDoctor1);
                            },
                            null
                        );
                    }
                    else if (subPages.Count == 1)
                    {
                        _customSubPageIndex = 0;
                        subPages[0].gameObject.SetActive(true);
                    }
                }
                catch (Exception ex)
                {
                    var errNode = CreateTextNode(innerCanvas, 0, 4, ContentWidth - 8, 24, 7, ColStampRed, HorizontalAlignmentOptions.Left);
                    errNode.text.enableWordWrapping = true;
                    errNode.text.text = WildeText.Get("wilde_ui_manual_tab_error", ex.Message);
                }
            }
        }

        private DossierPageContext CreatePaginatedPageContext(
            TreeNodeRender outerCanvas,
            int width,
            int height,
            EmployeeContainerData emp,
            UnitTypeDefinition unitType,
            List<TreeNodeRender> subPages)
        {
            // 预留底部 11px 给多页翻页器 ‹ 1/2 ›，确保内容绝不与翻页按钮重叠
            int pageUsableH = Math.Max(24, height - 11);

            TreeNodeRender SpawnPage()
            {
                var p = TreeNodeRender.Instantiate().SetParent(outerCanvas);
                p.image.enabled = false;
                p.image.raycastTarget = false;
                MachineryStyle.Place(p, 0, 0, width, height);
                subPages.Add(p);
                return p;
            }

            TreeNodeRender currentPage = SpawnPage();

            var ctx = new DossierPageContext
            {
                Employee = emp,
                ContainerItem = _ownerItem,
                UnitType = unitType,
                Canvas = currentPage,
                Width = width,
                Height = pageUsableH,
                CursorY = 0,
                RequestRefresh = () => RefreshData(_lastEmp, _lastMinistryTier, _lastDoctor1)
            };

            void EnsureSpace(int neededH)
            {
                if (ctx.CursorY > 0 && ctx.CursorY + neededH > pageUsableH)
                {
                    currentPage = SpawnPage();
                    ctx.Canvas = currentPage;
                    ctx.CursorY = 0;
                }
            }

            ctx.AddHeader = (title) =>
            {
                EnsureSpace(13);
                CreateFlatNode(currentPage, 0, ctx.CursorY, width, 11, ColNameBg);
                var t = CreateTextNode(currentPage, 3, ctx.CursorY, width - 6, 11, 8, ColPaper, HorizontalAlignmentOptions.Left);
                t.text.text = title ?? string.Empty;
                ctx.CursorY += 13;
            };

            ctx.AddKeyValue = (label, value, valueColor) =>
            {
                EnsureSpace(11);
                var l = CreateTextNode(currentPage, 0, ctx.CursorY, width / 2, 11, 7, ColInkSub, HorizontalAlignmentOptions.Left);
                l.text.text = label ?? string.Empty;
                var v = CreateTextNode(currentPage, width / 2, ctx.CursorY, width - width / 2, 11, 7, valueColor ?? ColInk, HorizontalAlignmentOptions.Right);
                v.text.text = value ?? string.Empty;
                ctx.CursorY += 11;
            };

            ctx.AddProgressBar = (label, ratio01, valueText, barColor) =>
            {
                EnsureSpace(11);
                var l = CreateTextNode(currentPage, 0, ctx.CursorY, 34, 11, 7, ColInkSub, HorizontalAlignmentOptions.Left);
                l.text.text = label ?? string.Empty;

                int barW = Math.Max(40, width - 68);
                var bar = new MachineryProgressBar(Mathf.Clamp01(ratio01), barW);
                bar.SetColor(barColor ?? PickStatusColor(Mathf.RoundToInt(Mathf.Clamp01(ratio01) * 100f)));
                bar.handler.SetParent(currentPage);
                bar.Validate();
                bar.handler.rectTransform.anchoredPosition = new Vector2(36, -(ctx.CursorY + 1));

                var v = CreateTextNode(currentPage, 38 + barW, ctx.CursorY, 28, 11, 7, ColInk, HorizontalAlignmentOptions.Right);
                v.text.text = valueText ?? string.Empty;
                ctx.CursorY += 11;
            };

            ctx.AddStamps = (entries) =>
            {
                if (entries == null) return;
                var list = new List<DossierStampEntry>(entries);
                if (list.Count == 0) return;
                EnsureSpace(13);
                var holder = TreeNodeRender.Instantiate().SetParent(currentPage);
                holder.image.enabled = false;
                holder.image.raycastTarget = false;
                MachineryStyle.Place(holder, 0, ctx.CursorY, width, Math.Max(13, pageUsableH - ctx.CursorY));
                int rows = LayoutStampList(holder, list, width, maxRows: 2, seedKey: emp?.EmployeeId ?? string.Empty, null);
                ctx.CursorY += Math.Max(1, rows) * 13;
            };

            ctx.AddSeparator = () =>
            {
                if (ctx.CursorY <= 0) return;
                if (ctx.CursorY + 4 > pageUsableH) return;
                CreateFlatNode(currentPage, 0, ctx.CursorY + 1, width, 1, ColPaperFold);
                ctx.CursorY += 4;
            };

            ctx.AddNote = (text, color) =>
            {
                EnsureSpace(12);
                var n = CreateTextNode(currentPage, 0, ctx.CursorY, width, Math.Max(12, pageUsableH - ctx.CursorY), 7, color ?? ColInkSub, HorizontalAlignmentOptions.Left);
                n.text.enableWordWrapping = true;
                n.text.verticalAlignment = VerticalAlignmentOptions.Top;
                n.text.text = text ?? string.Empty;
                ctx.CursorY += 14;
            };

            ctx.NextPage = () =>
            {
                if (ctx.CursorY > 0)
                {
                    currentPage = SpawnPage();
                    ctx.Canvas = currentPage;
                    ctx.CursorY = 0;
                }
            };

            return ctx;
        }

        private void LayoutStampWallPaginated(TreeNodeRender parent, List<DossierStampEntry> stamps, int maxWidth, int maxRows, string seedKey, List<GameObject> tracker)
        {
            if (stamps == null || stamps.Count == 0)
            {
                _stampPageIndex = 0;
                return;
            }

            Sprite pillSprite = GetSlicedPillSprite();
            const int rowH = 11;
            const int gapX = 3;
            const int gapY = 2;
            const int pagerReservedW = 32;

            // 先测量所有印章宽度，便于精准分页
            var widths = new int[stamps.Count];
            for (int i = 0; i < stamps.Count; i++)
            {
                var st = stamps[i];
                if (st == null || string.IsNullOrEmpty(st.Text)) continue;
                var probe = CreateTextNode(parent, 0, 0, 80, rowH, 7, st.Color, HorizontalAlignmentOptions.Center);
                probe.text.text = st.Text;
                int tw = MachineryStyle.TextWidth(probe);
                UnityEngine.Object.Destroy(probe.gameObject);
                widths[i] = Mathf.Clamp(tw + 8, 18, maxWidth);
            }

            List<List<(int idx, int x, int y)>> Paginate(bool reservePager)
            {
                var pages = new List<List<(int, int, int)>>();
                var curPage = new List<(int, int, int)>();
                int curX = 0;
                int curY = 0;
                int row = 0;

                for (int i = 0; i < stamps.Count; i++)
                {
                    if (widths[i] <= 0) continue;
                    int w = widths[i];
                    int rowLimit = (reservePager && row == maxRows - 1) ? Math.Max(24, maxWidth - pagerReservedW) : maxWidth;

                    if (curX > 0 && curX + w > rowLimit)
                    {
                        row++;
                        curX = 0;
                        curY += rowH + gapY;
                        rowLimit = (reservePager && row == maxRows - 1) ? Math.Max(24, maxWidth - pagerReservedW) : maxWidth;
                    }

                    if (row >= maxRows)
                    {
                        pages.Add(curPage);
                        curPage = new List<(int, int, int)>();
                        row = 0;
                        curX = 0;
                        curY = 0;
                    }

                    curPage.Add((i, curX, curY));
                    curX += w + gapX;
                }

                if (curPage.Count > 0) pages.Add(curPage);
                return pages;
            }

            var pagesLayout = Paginate(reservePager: false);
            if (pagesLayout.Count > 1)
            {
                pagesLayout = Paginate(reservePager: true);
            }
            if (pagesLayout.Count == 0) return;

            _stampPageIndex = Mathf.Clamp(_stampPageIndex, 0, pagesLayout.Count - 1);
            var activePage = pagesLayout[_stampPageIndex];
            int seed = string.IsNullOrEmpty(seedKey) ? 0 : seedKey.GetHashCode();

            for (int k = 0; k < activePage.Count; k++)
            {
                var item = activePage[k];
                var st = stamps[item.idx];
                int yJitter = ((seed + item.idx * 31) & 1);
                var node = CreateStampNode(parent, pillSprite, item.x, item.y + yJitter, widths[item.idx], rowH, st.Text, st.Color, st.Tooltip);
                tracker?.Add(node.gameObject);
            }

            if (pagesLayout.Count > 1)
            {
                int pagerY = Math.Max(0, (maxRows - 1) * (rowH + gapY));
                RenderMiniPager(
                    parent,
                    Math.Max(0, maxWidth - 30),
                    pagerY,
                    _stampPageIndex,
                    pagesLayout.Count,
                    delta =>
                    {
                        _stampPageIndex = Mathf.Clamp(_stampPageIndex + delta, 0, pagesLayout.Count - 1);
                        try { AudioManager.Instance?.Play3("interface_click"); } catch { }
                        RefreshData(_lastEmp, _lastMinistryTier, _lastDoctor1);
                    },
                    tracker
                );
            }
        }

        private void RenderMiniPager(
            TreeNodeRender parent,
            int x,
            int y,
            int currentPage,
            int totalPages,
            Action<int> onDelta,
            List<GameObject> tracker)
        {
            if (totalPages <= 1) return;

            var bg = CreateFlatNode(parent, x, y, 30, 10, ColPaperFold);
            tracker?.Add(bg.gameObject);

            bool canPrev = currentPage > 0;
            bool canNext = currentPage < totalPages - 1;

            var prev = CreateTextNode(bg, 0, 0, 8, 10, 7, canPrev ? ColInk : ColDisabled, HorizontalAlignmentOptions.Center);
            prev.text.text = "<";
            if (canPrev)
            {
                var prevHit = CreateFlatNode(bg, 0, 0, 8, 10, Color.clear);
                prevHit.InitEventHandler();
                prevHit.image.raycastTarget = true;
                prevHit.eventHandler.mouseClickFunc.Add(_ => { onDelta?.Invoke(-1); return true; });
            }

            var lbl = CreateTextNode(bg, 8, 0, 14, 10, 6, ColInkSub, HorizontalAlignmentOptions.Center);
            lbl.text.text = $"{currentPage + 1}/{totalPages}";

            var next = CreateTextNode(bg, 22, 0, 8, 10, 7, canNext ? ColInk : ColDisabled, HorizontalAlignmentOptions.Center);
            next.text.text = ">";
            if (canNext)
            {
                var nextHit = CreateFlatNode(bg, 22, 0, 8, 10, Color.clear);
                nextHit.InitEventHandler();
                nextHit.image.raycastTarget = true;
                nextHit.eventHandler.mouseClickFunc.Add(_ => { onDelta?.Invoke(1); return true; });
            }
        }

        private DossierPageContext CreatePageContext(TreeNodeRender canvas, int width, int height, EmployeeContainerData emp, UnitTypeDefinition unitType)
        {
            var ctx = new DossierPageContext
            {
                Employee = emp,
                ContainerItem = _ownerItem,
                UnitType = unitType,
                Canvas = canvas,
                Width = width,
                Height = height,
                CursorY = 0,
                RequestRefresh = () => RefreshData(_lastEmp, _lastMinistryTier, _lastDoctor1)
            };

            ctx.AddHeader = (title) =>
            {
                if (ctx.CursorY + 11 > ctx.Height) return;
                CreateFlatNode(canvas, 0, ctx.CursorY, width, 11, ColNameBg);
                var t = CreateTextNode(canvas, 3, ctx.CursorY, width - 6, 11, 8, ColPaper, HorizontalAlignmentOptions.Left);
                t.text.text = title ?? string.Empty;
                ctx.CursorY += 13;
            };

            ctx.AddKeyValue = (label, value, valueColor) =>
            {
                if (ctx.CursorY + 11 > ctx.Height) return;
                var l = CreateTextNode(canvas, 0, ctx.CursorY, width / 2, 11, 7, ColInkSub, HorizontalAlignmentOptions.Left);
                l.text.text = label ?? string.Empty;
                var v = CreateTextNode(canvas, width / 2, ctx.CursorY, width - width / 2, 11, 7, valueColor ?? ColInk, HorizontalAlignmentOptions.Right);
                v.text.text = value ?? string.Empty;
                ctx.CursorY += 11;
            };

            ctx.AddProgressBar = (label, ratio01, valueText, barColor) =>
            {
                if (ctx.CursorY + 11 > ctx.Height) return;
                var l = CreateTextNode(canvas, 0, ctx.CursorY, 34, 11, 7, ColInkSub, HorizontalAlignmentOptions.Left);
                l.text.text = label ?? string.Empty;

                int barW = Math.Max(40, width - 68);
                var bar = new MachineryProgressBar(Mathf.Clamp01(ratio01), barW);
                bar.SetColor(barColor ?? PickStatusColor(Mathf.RoundToInt(Mathf.Clamp01(ratio01) * 100f)));
                bar.handler.SetParent(canvas);
                bar.Validate();
                bar.handler.rectTransform.anchoredPosition = new Vector2(36, -(ctx.CursorY + 1));

                var v = CreateTextNode(canvas, 38 + barW, ctx.CursorY, 28, 11, 7, ColInk, HorizontalAlignmentOptions.Right);
                v.text.text = valueText ?? string.Empty;
                ctx.CursorY += 11;
            };

            ctx.AddStamps = (entries) =>
            {
                if (entries == null || ctx.CursorY + 11 > ctx.Height) return;
                var list = new List<DossierStampEntry>(entries);
                if (list.Count == 0) return;
                var holder = TreeNodeRender.Instantiate().SetParent(canvas);
                holder.image.enabled = false;
                holder.image.raycastTarget = false;
                MachineryStyle.Place(holder, 0, ctx.CursorY, width, ctx.Height - ctx.CursorY);
                int rows = LayoutStampList(holder, list, width, maxRows: 2, seedKey: emp?.EmployeeId ?? string.Empty, null);
                ctx.CursorY += Math.Max(1, rows) * 13;
            };

            ctx.AddSeparator = () =>
            {
                if (ctx.CursorY + 3 > ctx.Height) return;
                CreateFlatNode(canvas, 0, ctx.CursorY + 1, width, 1, ColPaperFold);
                ctx.CursorY += 4;
            };

            ctx.AddNote = (text, color) =>
            {
                if (ctx.CursorY + 11 > ctx.Height) return;
                var n = CreateTextNode(canvas, 0, ctx.CursorY, width, Math.Max(11, ctx.Height - ctx.CursorY), 7, color ?? ColInkSub, HorizontalAlignmentOptions.Left);
                n.text.enableWordWrapping = true;
                n.text.verticalAlignment = VerticalAlignmentOptions.Top;
                n.text.text = text ?? string.Empty;
                ctx.CursorY += 12;
            };

            return ctx;
        }

        private int LayoutStampList(TreeNodeRender parent, List<DossierStampEntry> stamps, int maxWidth, int maxRows, string seedKey, List<GameObject> tracker)
        {
            if (stamps == null || stamps.Count == 0) return 0;
            Sprite pillSprite = GetSlicedPillSprite();

            int seed = string.IsNullOrEmpty(seedKey) ? 0 : seedKey.GetHashCode();
            int curX = 0;
            int curY = 0;
            int row = 0;
            const int rowH = 11;
            const int gapX = 3;
            const int gapY = 2;

            for (int i = 0; i < stamps.Count; i++)
            {
                var st = stamps[i];
                if (st == null || string.IsNullOrEmpty(st.Text)) continue;

                // 测量标签宽
                var probe = CreateTextNode(parent, 0, 0, 80, rowH, 7, st.Color, HorizontalAlignmentOptions.Center);
                probe.text.text = st.Text;
                int tw = MachineryStyle.TextWidth(probe);
                int stampW = Mathf.Clamp(tw + 8, 18, maxWidth);

                // 判断换行或超出 maxRows 时合并 "+N"
                bool needWrap = curX > 0 && curX + stampW > maxWidth;
                if (needWrap)
                {
                    row++;
                    curX = 0;
                    curY += rowH + gapY;
                }

                if (row >= maxRows)
                {
                    UnityEngine.Object.Destroy(probe.gameObject);
                    int remain = stamps.Count - i;
                    var overflowNames = new List<string>();
                    for (int k = 0; k < stamps.Count; k++)
                    {
                        if (!string.IsNullOrEmpty(stamps[k]?.Text)) overflowNames.Add(stamps[k].Text);
                    }
                    // 在最后一行右侧补 "+N" 省略印章
                    int lastRowY = (maxRows - 1) * (rowH + gapY);
                    var badge = CreateStampNode(parent, pillSprite, Math.Max(0, maxWidth - 22), lastRowY, 22, rowH, $"+{remain}", ColStampGray, string.Join(" / ", overflowNames));
                    tracker?.Add(badge.gameObject);
                    break;
                }

                // 员工 ID 种子 0/1px 错位（不旋转，手盖质感）
                int yJitter = ((seed + i * 31) & 1);
                UnityEngine.Object.Destroy(probe.gameObject);
                var node = CreateStampNode(parent, pillSprite, curX, curY + yJitter, stampW, rowH, st.Text, st.Color, st.Tooltip);
                tracker?.Add(node.gameObject);
                curX += stampW + gapX;
            }

            return Math.Min(maxRows, row + 1);
        }

        private TreeNodeRender CreateStampNode(TreeNodeRender parent, Sprite pillSprite, int x, int y, int w, int h, string text, Color color, string tooltip)
        {
            var root = TreeNodeRender.Instantiate().SetParent(parent);
            if (pillSprite != null)
            {
                MachineryStyle.SetSliced(root, pillSprite, color);
            }
            else
            {
                MachineryStyle.SetFlat(root, ColPaperFold);
            }
            root.image.raycastTarget = false;
            MachineryStyle.Place(root, x, y, w, h);

            var txt = CreateTextNode(root, 1, 0, w - 2, h, 7, color, HorizontalAlignmentOptions.Center);
            txt.text.text = text;

            if (!string.IsNullOrEmpty(tooltip))
            {
                var tip = CreateTipHotspot(root, 0, 0, w, h);
                tip.TooltipText = tooltip;
            }
            return root;
        }

        private static Sprite GetSlicedPillSprite()
        {
            if (_cachedPillSliced != null) return _cachedPillSliced;
            Sprite raw = LoadUiSprite("wilde_dossier_pill");
            if (raw == null) return null;
            try
            {
                _cachedPillSliced = Sprite.Create(
                    raw.texture,
                    raw.rect,
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0u,
                    SpriteMeshType.FullRect,
                    new Vector4(3f, 3f, 3f, 3f)
                );
                return _cachedPillSliced;
            }
            catch
            {
                return raw;
            }
        }

        private void BuildInfoRow(int y, string iconKey, string label, out TreeNodeRender valText)
        {
            CreateIconNode(_contentRoot, 64, y + 2, 7, 7, iconKey, ColInkSub);
            var lbl = CreateTextNode(_contentRoot, 74, y, 26, 11, 8, ColInkSub, HorizontalAlignmentOptions.Left);
            lbl.text.text = label;
            valText = CreateTextNode(_contentRoot, 98, y, 70, 11, 8, ColInk, HorizontalAlignmentOptions.Left);
            CreateFlatNode(_contentRoot, 64, y + 11, 104, 1, ColPaperFold);
        }

        private void BuildVitalsBarRow(int rowIndex, string iconKey, string label, out MachineryProgressBar bar, out TreeNodeRender valText, out DossierTipHotspot tip)
        {
            int ry = 3 + rowIndex * 11;
            CreateIconNode(_defaultVitalsRoot, 4, ry + 1, 7, 7, iconKey, ColInk);

            bar = new MachineryProgressBar(0f, 96);
            bar.handler.SetParent(_defaultVitalsRoot);
            bar.Validate();
            bar.handler.rectTransform.anchoredPosition = new Vector2(13, -(ry + 1));

            valText = CreateTextNode(_defaultVitalsRoot, 111, ry, 22, 10, 7, ColInk, HorizontalAlignmentOptions.Left);
            var lblNode = CreateTextNode(_defaultVitalsRoot, 134, ry, 32, 10, 7, ColInkSub, HorizontalAlignmentOptions.Left);
            lblNode.text.text = label;

            tip = CreateTipHotspot(_defaultVitalsRoot, 4, ry, 160, 10);
        }

        private TreeNodeRender CreateSlotHolder(int x, int y, GameSlotInventory slot, out DossierTipHotspot lockOverlay)
        {
            var frame = TreeNodeRender.Instantiate().SetParent(_contentRoot);
            SetSpriteOrFlat(frame, LoadUiSprite("wilde_dossier_slot"), ColInk);
            frame.image.raycastTarget = false;
            MachineryStyle.Place(frame, x, y, 34, 34);

            slot.handler.SetParent(frame);
            slot.Validate();
            CenterSlotInFrame(slot, frame);

            // 锁定遮罩本身即 TooltipListener，杜绝父子层射线截断导致悬浮框消失
            lockOverlay = new DossierTipHotspot(34, 34)
            {
                TooltipText = WildeText.Get("wilde_dossier_slot_locked_tip")
            };
            lockOverlay.handler.SetParent(frame);
            SetSpriteOrFlat(lockOverlay.handler, LoadUiSprite("wilde_dossier_slot_locked"), ColPaperFold);
            lockOverlay.handler.image.raycastTarget = true;
            MachineryStyle.Place(lockOverlay.handler, 0, 0, 34, 34);
            lockOverlay.handler.gameObject.SetActive(false);

            return frame;
        }

        private void WireSlotCenteringHook(GameSlotInventory slot, TreeNodeRender frame)
        {
            slot.onSlotAddItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                slot.onSlotAddItemEndFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((it, inv, sl) =>
                {
                    CenterSlotInFrame(slot, frame);
                    NotifyOwnerSlotContentsChanged();
                })
            );
            slot.onSlotRemoveItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                slot.onSlotRemoveItemEndFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((it, inv, sl) =>
                {
                    CenterSlotInFrame(slot, frame);
                    NotifyOwnerSlotContentsChanged();
                })
            );
        }

        private void WireEquipmentSlotHook(GameSlotInventory slot)
        {
            if (slot == null) return;
            slot.onSlotAddItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                slot.onSlotAddItemEndFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((it, inv, sl) =>
                {
                    WildeEquipmentTagService.SyncEquipmentTags(_lastEmp, _ownerItem);
                    RebuildTabsOnly();
                    NotifyOwnerSlotContentsChanged();
                })
            );
            slot.onSlotRemoveItemEndFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                slot.onSlotRemoveItemEndFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((it, inv, sl) =>
                {
                    WildeEquipmentTagService.SyncEquipmentTags(_lastEmp, _ownerItem);
                    RebuildTabsOnly();
                    NotifyOwnerSlotContentsChanged();
                })
            );
        }

        private void ParkEquipmentSlots()
        {
            if (_equipSlotParkingRoot == null) return;
            ParkSingleEquipmentSlot(SlotEquipHead);
            ParkSingleEquipmentSlot(SlotEquipTorso);
            ParkSingleEquipmentSlot(SlotEquipArms);
            ParkSingleEquipmentSlot(SlotEquipLegs);
            ParkSingleEquipmentSlot(SlotEquipGeneral);
        }

        private void ParkSingleEquipmentSlot(GameSlotInventory slot)
        {
            if (slot?.handler == null || _equipSlotParkingRoot == null) return;
            if (slot.handler.rectTransform.parent != _equipSlotParkingRoot.rectTransform)
            {
                slot.handler.SetParent(_equipSlotParkingRoot);
            }
            slot.handler.gameObject.SetActive(false);
        }

        public static TreeNodeRender MountEquipmentSlotInFrame(TreeNodeRender parent, int x, int y, GameSlotInventory slot)
        {
            var frame = TreeNodeRender.Instantiate().SetParent(parent);
            SetSpriteOrFlat(frame, LoadUiSprite("wilde_dossier_slot"), ColInk);
            frame.image.raycastTarget = false;
            MachineryStyle.Place(frame, x, y, 34, 34);

            if (slot?.handler != null)
            {
                slot.handler.SetParent(frame);
                slot.handler.gameObject.SetActive(true);
                CenterSlotInFrame(slot, frame);
            }
            return frame;
        }

        private void NotifyOwnerSlotContentsChanged()
        {
            if (_suppressSlotRefresh || _ownerItem == null) return;
            _suppressSlotRefresh = true;
            try
            {
                WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(_ownerItem);
            }
            catch { }
            finally
            {
                _suppressSlotRefresh = false;
            }
        }

        private static void CenterSlotInFrame(GameSlotInventory slot, TreeNodeRender frame)
        {
            if (slot == null || frame == null) return;
            slot.Validate();
            int ox = 1 + Mathf.RoundToInt((32 - slot.widthPixels) / 2f);
            int oy = 1 + Mathf.RoundToInt((32 - slot.heightPixels) / 2f);
            slot.handler.rectTransform.anchoredPosition = new Vector2(ox, -oy);
        }

        private static void SetSlotLockState(GameSlotInventory slot, DossierTipHotspot lockOverlay, bool locked)
        {
            if (slot != null)
            {
                slot.handler.gameObject.SetActive(!locked);
            }
            if (lockOverlay != null)
            {
                lockOverlay.TooltipText = locked ? WildeText.Get("wilde_dossier_slot_locked_tip") : string.Empty;
                lockOverlay.handler.gameObject.SetActive(locked);
                if (locked) lockOverlay.handler.rectTransform.SetAsLastSibling();
            }
        }

        private void InstallShellDragHandlers(TreeNodeRender dragSurface)
        {
            dragSurface.InitEventHandler();
            Vector2 savedOrigin = default;
            Vector2 savedPointer = default;

            dragSurface.eventHandler.mouseDownFunc.Add(_ =>
            {
                _hostWindow?.ToFront();
                return true;
            });
            dragSurface.eventHandler.mouseBeginDragFunc.Add((PointerEventData r) =>
            {
                if (_hostWindow == null || _hostWindow.rectTransform?.parent == null) return false;
                savedOrigin = _hostWindow.rectTransform.anchoredPosition;
                savedPointer = _hostWindow.rectTransform.parent.InverseTransformPoint(r.position);
                _hostWindow.ToFront();
                return true;
            });
            dragSurface.eventHandler.mouseDragFunc.Add((PointerEventData r) =>
            {
                if (_hostWindow == null || _hostWindow.rectTransform?.parent == null) return false;
                Vector2 cur = _hostWindow.rectTransform.parent.InverseTransformPoint(r.position);
                _hostWindow.rectTransform.anchoredPosition = savedOrigin + (cur - savedPointer);
                _hostWindow.FixBounds();
                _hostWindow.ToFront();
                var p = _hostWindow.rectTransform.position;
                _hostWindow.rectTransform.position = new Vector3(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), p.z);
                return true;
            });
            dragSurface.eventHandler.mouseEndDragFunc.Add(_ =>
            {
                _hostWindow?.ToFront();
                return true;
            });
        }

        private List<DossierSectionRegistration> CollectMatchingSections(DossierSlotAnchor anchor, EmployeeContainerData emp, UnitTypeDefinition unitType)
        {
            var result = new List<DossierSectionRegistration>();
            if (ModEntry.DispatchRegistry == null) return result;
            var all = ModEntry.DispatchRegistry.DossierSections;
            for (int i = 0; i < all.Count; i++)
            {
                var reg = all[i];
                if (reg == null || reg.Anchor != anchor) continue;
                bool match = true;
                if (reg.AppliesTo != null)
                {
                    try { match = reg.AppliesTo(emp, unitType); }
                    catch { match = false; }
                }
                if (match) result.Add(reg);
            }
            if (result.Count > 1)
            {
                var ordered = new List<(DossierSectionRegistration reg, int index)>(result.Count);
                for (int i = 0; i < result.Count; i++) ordered.Add((result[i], i));
                ordered.Sort((a, b) =>
                {
                    int cmp = a.reg.Order.CompareTo(b.reg.Order);
                    return cmp != 0 ? cmp : a.index.CompareTo(b.index);
                });
                for (int i = 0; i < ordered.Count; i++) result[i] = ordered[i].reg;
            }
            return result;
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
