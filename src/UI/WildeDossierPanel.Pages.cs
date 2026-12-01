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
    }
}
