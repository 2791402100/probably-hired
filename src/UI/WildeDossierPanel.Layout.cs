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
    public partial class WildeDossierPanel
    {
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
            _dossierRoot = CreateDossierSectionRoot(inner, 0, 0, TotalWidth, TotalHeight);

            // 夹壳底图（192×256）—— 方案 ①：自挂原版拖动/置顶/FixBounds 回调
            _shellBg = TreeNodeRender.Instantiate().SetParent(_dossierRoot);
            SetSpriteOrFlat(_shellBg, LoadUiSprite("wilde_dossier_shell"), MachineryStyle.Hex("3f4540"));
            MachineryStyle.Place(_shellBg, 0, 0, TotalWidth, TotalHeight);
            InstallShellDragHandlers(_shellBg);

            // 书签耳层置于夹壳之上、紧贴夹壳外右缘 x=190，确保完整露出不被夹壳遮挡
            _tabsRoot = CreateDossierSectionRoot(_dossierRoot, 0, 0, TotalWidth + 16, TotalHeight);

            // 内容区容器 (12, 20, 168, 224)
            _contentRoot = CreateDossierSectionRoot(_dossierRoot, ContentOriginX, ContentOriginY, ContentWidth, 224);

            // === 区 1：顶部身份头 ===
            _portraitBg = CreateFlatNode(_contentRoot, 1, 1, 56, 64, ColPortraitBg);
            _portraitViewport = CreateDossierSectionRoot(_contentRoot, 1, 1, 56, 64);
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

            _headerBadgeRoot = CreateDossierSectionRoot(_contentRoot, 138, 2, 28, 8);

            // 3 条信息属性行 (y = 16, 29, 42)
            BuildInfoRow(16, "wilde_dossier_icon_contract", WildeText.Get("wilde_dossier_lbl_contract"), out _valContractText);
            BuildInfoRow(29, "wilde_dossier_icon_coin", WildeText.Get("wilde_dossier_lbl_wage"), out _valWageText);
            BuildInfoRow(42, "wilde_dossier_icon_care", WildeText.Get("wilde_dossier_lbl_care"), out _valCareText);
            _wageTip = CreateTipHotspot(_contentRoot, 64, 29, 104, 11);

            // === 中段页 0：主档案（维生框 + 印章区）===
            _mainMidRoot = CreateDossierSectionRoot(_contentRoot, 0, MidSectionY, ContentWidth, MidSectionHeight);

            _vitalsBox = CreateBorderedBox(_mainMidRoot, 0, 0, ContentWidth, VitalsHeight, ColPaper, ColRule);

            _defaultVitalsRoot = CreateDossierSectionRoot(_vitalsBox, 0, 0, ContentWidth, VitalsHeight);

            _overrideVitalsRoot = CreateDossierSectionRoot(_vitalsBox, 0, 0, ContentWidth, VitalsHeight);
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
            _stampContainer = CreateDossierSectionRoot(_stampBox, 3, 3, ContentWidth - 6, StampAreaHeight - 6);

            // === 中段页 1：专业小皮箱 6×4（纯物品栏，无使用按钮）===
            _briefcaseMidRoot = CreateDossierSectionRoot(_contentRoot, 0, MidSectionY, ContentWidth, MidSectionHeight);
            CreateBorderedBox(_briefcaseMidRoot, 0, 0, ContentWidth, MidSectionHeight, ColPaper, ColRule);
            _briefcaseTitleText = CreateTextNode(_briefcaseMidRoot, 4, 3, ContentWidth - 8, 11, 8, ColInkSub, HorizontalAlignmentOptions.Center);
            _briefcaseTitleText.text.text = WildeText.Get("wilde_dossier_briefcase_title");

            BriefcaseGrid.handler.SetParent(_briefcaseMidRoot);
            RepositionBriefcaseGrid();
            _briefcaseMidRoot.gameObject.SetActive(false);

            // === 中段页 2+：子 Mod 通用分页画布 ===
            _customMidRoot = CreateDossierSectionRoot(_contentRoot, 0, MidSectionY, ContentWidth, MidSectionHeight);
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
            _bottomActionHost = CreateDossierSectionRoot(_contentRoot, 116, 204, 52, 16);

            WireDossierInteractions();
            Validate();
        }

        private static TreeNodeRender CreateDossierSectionRoot(TreeNodeRender parent, int x, int y, int width, int height)
        {
            var node = TreeNodeRender.Instantiate().SetParent(parent);
            node.image.enabled = false;
            node.image.raycastTarget = false;
            MachineryStyle.Place(node, x, y, width, height);
            return node;
        }

        private void WireDossierInteractions()
        {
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
    }
}
