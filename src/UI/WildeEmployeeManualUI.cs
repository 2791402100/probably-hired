using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Operations;
using WildeHumanMod.Story;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;

namespace WildeHumanMod.UI
{
    /// <summary>
    /// 《员工管理手册》（原版平板多页签 BeginTabs + 类名册头像卡片 UI）：
    /// - 页签 1 [在册名册]：高清 NPC 头像 + 四色状态名 + 派遣费/属性 + ▲/▼/顶 顺位调整 + 辞退二次确认警告；
    /// - 页签 2 [外派在途]：在途外派倒计时、雇主阵营与归还小费/待归还列表；
    /// - 页签 3 [维生与宿舍]：能量/饮水池续航、发放机耗电、床位占用、周租与四叶草发夹光环；
    /// - 页签 4+：自动挂载所有 L2/L3 子 Mod 通过 RegisterManualTab 注册的专属管理页签。
    /// </summary>
    public class WildeEmployeeManualUI : MonoBehaviour
    {
        public const string WindowId = "wilde_employee_manual_tablet";
        public const string DismissConfirmWindowId = "wilde_dismiss_confirm_tablet";

        private static GameObject _hostObject;
        private static WildeEmployeeManualUI _instance;

        public static void EnsureInstalled()
        {
            if (_instance != null) return;
            _hostObject = new GameObject("WildeHumanMod_EmployeeManualHost");
            DontDestroyOnLoad(_hostObject);
            _instance = _hostObject.AddComponent<WildeEmployeeManualUI>();
        }

        public static void TearDown()
        {
            Close();
            WildeToast.Clear();
            if (_hostObject != null)
            {
                Destroy(_hostObject);
                _hostObject = null;
                _instance = null;
            }
        }

        public static bool IsOpen()
        {
            var mgr = CustomUIManager.Instance;
            return mgr != null && mgr.IsOpen(WindowId);
        }

        public static void Close()
        {
            var mgr = CustomUIManager.Instance;
            if (mgr != null && mgr.IsOpen(WindowId))
            {
                mgr.CloseWindow(WindowId);
            }
        }

        public static void Toggle()
        {
            if (_instance == null) EnsureInstalled();
            if (IsOpen()) Close();
            else Open();
        }

        public static void Open()
        {
            if (_instance == null) EnsureInstalled();
            RebuildTabletWindow();
        }

        private void Update()
        {
            WildeToast.Tick();
            WildeLifeSupportService.PumpPendingAutoConverts();
            if (Input.GetKeyDown(KeyCode.F10))
            {
                Toggle();
            }
        }

        public static void RebuildTabletWindow()
        {
            var mgr = CustomUIManager.Instance;
            if (mgr == null)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] CustomUIManager 尚未就绪，无法打开员工管理手册。");
                return;
            }

            try
            {
                if (mgr.IsOpen(WindowId)) mgr.CloseWindow(WindowId);

                WildeLifeSupportService.SyncPriorityListIntegrity();
                var save = WildeSaveRepository.Current;
                var bal = WildeBalanceConfig.Current;

                var b = CustomUIManager.Window(WindowId, WildeText.Get("wilde_manual_title"), "paper")
                    .SetSize(800f, 590f)
                    .Center()
                    .SetDraggable(true)
                    .SetCloseOnEscape(true);

                // 原生多页签结构：在册名册 + 外派在途 + 维生与宿舍 + 子 Mod 动态扩展页签
                b.BeginTabs();

                BuildRosterTab(b, save, bal);
                BuildDeploymentsTab(b, save);
                BuildFacilityTab(b, save, bal);

                if (ModEntry.DispatchRegistry != null)
                {
                    foreach (var tab in ModEntry.DispatchRegistry.ManualTabs)
                    {
                        string title = WildeText.Get("wilde_manual_tab_ext");
                        try { title = tab.title?.Invoke() ?? title; } catch { }
                        b.BeginTab(title);
                        try
                        {
                            tab.build?.Invoke(b);
                        }
                        catch (Exception ex)
                        {
                            // T2-13：防止子 Mod 页签中途抛异常导致内部 BeginRow/BeginColumn 未闭合
                            try { b.AddWarning(WildeText.Get("wilde_ui_manual_tab_error", ex.Message)); } catch { }
                            Debug.LogWarning($"[{ModEntry.ModDisplayName}] 子 Mod 扩展页签 '{title}' 渲染异常: {ex.Message}");
                        }
                        finally
                        {
                            try { b.End(); } catch { }
                        }
                    }
                }

                b.EndTabs();

                // 底部公共操作栏
                b.BeginRow(8f, TextAnchor.MiddleRight);
                b.AddFlexibleSpace();
                b.AddButton(WildeText.Get("wilde_manual_btn_refresh"), RebuildTabletWindow, "btn_manual_refresh");
                b.AddCloseButton(null, "btn_manual_close");
                b.End();

                b.Show();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 构建员工管理手册失败: {ex}");
            }
        }

        private static void BuildRosterTab(CustomUIBuilder b, WildeSaveState save, WildeBalanceConfig bal)
        {
            b.BeginTab(WildeText.Get("wilde_manual_tab_roster"));
            int dormCap = WildeTechTree.GetDormCapacity();

            b.AddHeader(WildeText.Get("wilde_manual_roster_header"));
            b.BeginScroll(415f);
            b.AddLabel(WildeLaborMarket.Status);

            if (save.PriorityList.Count == 0)
            {
                b.AddSpace(16f);
                b.AddLabel(WildeText.JoinPipeForLabel(WildeText.Get("wilde_manual_roster_empty")));
            }
            else
            {
                int livingRank = 0;
                for (int i = 0; i < save.PriorityList.Count; i++)
                {
                    int index = i;
                    string empId = save.PriorityList[index];
                    if (!save.Employees.TryGetValue(empId, out var emp) || emp == null) continue;

                    WildeEmployeeContainerService.EnsurePortraitKey(emp);
                    Sprite portrait = LaborDispatchRegistry.ResolveVisualSprite(emp.PortraitKey, emp.SourceModId);

                    bool isDead = emp.VisualTier == EmployeeVisualTier.Grey_Dead;
                    bool occupiesBed = !emp.BypassBedLimit;
                    bool hasBed = true;
                    if (!isDead && occupiesBed)
                    {
                        livingRank++;
                        hasBed = livingRank <= dormCap;
                    }

                    b.BeginPanel(0f, 0f, TextAnchor.MiddleLeft, 8f, 6f, $"emp_card_{index}");
                    b.BeginRow(10f, TextAnchor.MiddleLeft);

                    if (portrait != null)
                        b.AddImage(portrait, 56f, 56f, $"emp_portrait_{index}");
                    else
                        b.AddImage("wilde_employee_container", 40f, 56f, $"emp_portrait_fallback_{index}");

                    b.BeginColumn(3f, TextAnchor.MiddleLeft);

                    string tierRich = emp.VisualTier switch
                    {
                        EmployeeVisualTier.Green_Comfort => $"<color=#4EE44E>{WildeText.Get("wilde_manual_tier_green")}</color>",
                        EmployeeVisualTier.Red_Discomfort => $"<color=#FF5555>{WildeText.Get("wilde_manual_tier_red")}</color>",
                        EmployeeVisualTier.Grey_Dead => $"<color=#888888>{WildeText.Get("wilde_manual_tier_grey")}</color>",
                        _ => $"<color=#E6E6E6>{WildeText.Get("wilde_manual_tier_normal")}</color>"
                    };

                    string nameRich = (isDead || emp.IsDeployed)
                        ? $"<color=#99A3AD>{emp.DisplayName}</color>"
                        : $"<b>{emp.DisplayName}</b>";

                    bool isPendingReturn = save.PendingReturns != null && save.PendingReturns.Contains(empId);
                    string deployBadge = isPendingReturn
                        ? $"  <color=#52F2C2>{WildeText.Get("wilde_manual_st_returning")}</color>"
                        : (emp.IsDeployed ? $"  <color=#8FB2D9>{WildeText.Get("wilde_manual_st_deployed")}</color>" : "");

                    string bedBadge = isDead
                        ? $"  <color=#888888>{WildeText.Get("wilde_manual_st_dead")}</color>"
                        : (!occupiesBed
                            ? $"  <color=#76E5FC>{WildeText.Get("wilde_manual_st_bedfree")}</color>"
                            : (hasBed
                                ? $"  <color=#52F2C2>{WildeText.Get("wilde_manual_st_bedok")}</color>"
                                : $"  <color=#FF5555>{WildeText.Get("wilde_manual_st_nobed", emp.ConsecutiveNoBedDays)}</color>"));

                    b.AddLabel($"#{index + 1}  {tierRich} {nameRich}{bedBadge}{deployBadge}");

                    string contract = emp.ContractDaysRemaining < 0
                        ? WildeText.Get("wilde_manual_contract_forever")
                        : WildeText.Get("wilde_manual_contract_days", emp.ContractDaysRemaining);
                    string careLimit = $"{emp.CareItemsUsedToday}/{bal.SatisfactionAndDefection.CareItemMaxUsesPerDay}";
                    b.AddLabel(WildeText.Get(
                        "wilde_manual_row_stats",
                        WildeDispatchEconomy.GetPermanentDailyPrice(emp),
                        $"{emp.Satisfaction}/100",
                        emp.HungerValue,
                        emp.HydrationValue,
                        emp.FatigueDaysRemaining,
                        contract,
                        careLimit
                    ));

                    b.AddLabel(WildeEmployeeGrowthService.Progress(emp, wrap: true));
                    string extras = BuildExtraStatusLine(emp);
                    if (!string.IsNullOrEmpty(extras)) b.AddLabel(extras);

                    b.End();
                    b.AddFlexibleSpace();

                    b.BeginRow(4f, TextAnchor.MiddleRight);
                    if (index > 0)
                    {
                        b.AddButton("▲", () => MoveAndRefresh(index, index - 1), $"btn_up_{index}");
                        b.AddButton(WildeText.Get("wilde_manual_btn_top"), () => MoveAndRefresh(index, 0), $"btn_top_{index}");
                    }
                    if (index < save.PriorityList.Count - 1)
                    {
                        b.AddButton("▼", () => MoveAndRefresh(index, index + 1), $"btn_down_{index}");
                    }
                    if (!emp.IsDeployed && !isDead)
                    {
                        var capturedEmp = emp;
                        b.AddButton(WildeText.Get("wilde_manual_btn_dismiss"), () => ShowDismissConfirmDialog(capturedEmp), $"btn_dismiss_{index}");
                    }
                    b.End();

                    b.End();
                    b.End();
                }
            }

            b.End(); // End Scroll
            b.End(); // End Tab
        }

        private static void BuildDeploymentsTab(CustomUIBuilder b, WildeSaveState save)
        {
            b.BeginTab(WildeText.Get("wilde_manual_tab_deploy", save.Deployments.Count));
            b.AddHeader(WildeText.Get("wilde_manual_deploy_header"));
            b.BeginScroll(415f);

            if (save.Deployments.Count == 0 && save.PendingReturns.Count == 0)
            {
                b.AddSpace(12f);
                b.AddLabel(WildeText.Get("wilde_manual_deploy_empty"));
            }
            else
            {
                int idx = 0;
                foreach (var dep in save.Deployments)
                {
                    if (dep == null) continue;
                    save.Employees.TryGetValue(dep.EmployeeId, out var emp);
                    string empName = emp != null ? emp.DisplayName : dep.EmployeeId;
                    string factionLabel = WildePricingAndDeploymentService.GetFactionLabel(dep.BuyerFaction);
                    string riskBadge = dep.BuyerRiskFlag
                        ? $"<color=#FF5555>{WildeText.Get("wilde_manual_deploy_badge_risk")}</color>"
                        : "";

                    b.BeginPanel(0f, 0f, TextAnchor.MiddleLeft, 8f, 6f, $"dep_card_{idx++}");
                    b.AddLabel(WildeText.Get(
                        "wilde_manual_deploy_row",
                        $"<b>{empName}</b>",
                        $"<color=#76E5FC>{factionLabel}</color>",
                        riskBadge
                    ));
                    b.AddLabel(WildeText.Get("wilde_manual_deploy_days", dep.DaysRemaining, dep.DaysTotal, dep.TotalPaidAmount));
                    b.End();
                }

                if (save.PendingReturns.Count > 0)
                {
                    b.AddSpace(8f);
                    b.AddHeader(WildeText.Get("wilde_manual_pending_header", save.PendingReturns.Count));
                    foreach (var empId in save.PendingReturns)
                    {
                        save.Employees.TryGetValue(empId, out var emp);
                        string empName = emp != null ? emp.DisplayName : empId;
                        b.AddLabel(WildeText.Get("wilde_manual_pending_row", $"<color=#52F2C2>{empName}</color>"));
                    }
                }
            }

            b.End();
            b.End();
        }

        private static void BuildFacilityTab(CustomUIBuilder b, WildeSaveState save, WildeBalanceConfig bal)
        {
            b.BeginTab(WildeText.Get("wilde_manual_tab_facility"));
            var ls = bal.LifeSupport;
            int dormCap = WildeTechTree.GetDormCapacity();

            int livingTotal = 0;
            int deployedLiving = 0;
            foreach (var empId in save.PriorityList)
            {
                if (!save.Employees.TryGetValue(empId, out var e) || e == null) continue;
                if (e.VisualTier == EmployeeVisualTier.Grey_Dead) continue;
                livingTotal++;
                if (e.IsDeployed) deployedLiving++;
            }
            int inStoreLiving = livingTotal - deployedLiving;

            float dailyKcal = inStoreLiving * ls.DailyNeedKcal;
            int dailyWaterMl = inStoreLiving * ls.DailyNeedWaterMl;
            string daysKcal = dailyKcal > 0
                ? WildeText.Get("wilde_manual_contract_days", (save.LifeSupportEnergyKcal / dailyKcal).ToString("0.#"))
                : "—";
            string daysWater = dailyWaterMl > 0
                ? WildeText.Get("wilde_manual_contract_days", ((float)save.LifeSupportWaterMl / dailyWaterMl).ToString("0.#"))
                : "—";
            string capText = dormCap == int.MaxValue ? WildeText.Get("wilde_manual_unlimited") : dormCap.ToString();
            bool hasRelic = WildeStarterAndSanyeService.IsPlayerHoldingSanyeRelic();

            int netLv = WildeLifeSupportService.GetEffectiveNetworkUpgradeLevel();
            int maxLv = WildeLifeSupportService.GetMaxUpgradeLevel();
            int maxKcal = WildeLifeSupportService.GetMaxEnergyKcalForLevel(netLv);
            int maxWater = WildeLifeSupportService.GetMaxWaterMlForLevel(netLv);

            b.AddHeader(WildeText.Get("wilde_manual_fac_pool_header", netLv, maxLv));
            b.AddLabel(WildeText.Get(
                "wilde_manual_fac_kcal",
                $"<b>{save.LifeSupportEnergyKcal:N0}</b>",
                $"{maxKcal:N0}",
                $"{dailyKcal:N0} kcal",
                daysKcal
            ));
            b.AddLabel(WildeText.Get(
                "wilde_manual_fac_water",
                $"<b>{save.LifeSupportWaterMl:N0}</b>",
                $"{maxWater:N0}",
                $"{dailyWaterMl:N0} mL",
                daysWater
            ));
            b.AddLabel(WildeText.Get("wilde_manual_fac_power", $"<b>{ls.DispenserDailyPowerCost}</b>", maxLv));

            b.AddSpace(10f);
            b.AddHeader(WildeText.Get("wilde_manual_fac_dorm_header"));
            b.AddLabel(WildeText.Get(
                "wilde_manual_fac_bed",
                $"<b>{livingTotal}</b>",
                $"<b>{capText}</b>",
                inStoreLiving,
                deployedLiving
            ));
            b.AddLabel(WildeText.Get("wilde_manual_fac_rent", $"<b>{WildeTechTree.GetDormWeeklyRent()}</b>"));

            if (dormCap != int.MaxValue && livingTotal > dormCap)
            {
                b.AddWarning(WildeText.Get("wilde_manual_fac_bed_warn", livingTotal - dormCap, ls.NoBedInsomniaTriggerDays));
            }

            b.AddSpace(10f);
            b.AddHeader(WildeText.Get("wilde_manual_fac_tech_header"));
            string unlockedText = WildeText.Get("wilde_manual_unlocked");
            string lockedText = WildeText.Get("wilde_manual_locked");
            b.AddLabel(WildeText.Get(
                "wilde_manual_fac_tech_row",
                WildeTechTree.GetMinistryTier(),
                WildeTechTree.GetDormTier(),
                WildeTechTree.IsDoctor1Unlocked ? unlockedText : lockedText,
                WildeTechTree.IsDoctor2Unlocked ? unlockedText : lockedText
            ));
            string relicState = hasRelic
                ? $"<color=#4EE44E>{WildeText.Get("wilde_manual_relic_active", bal.SatisfactionAndDefection.SanyeRelicDefectionReduction.ToString("P0"))}</color>"
                : WildeText.Get("wilde_manual_relic_none");
            b.AddLabel(WildeText.Get("wilde_manual_fac_relic_row", relicState));

            b.End();
        }

        private static string BuildExtraStatusLine(EmployeeContainerData emp)
        {
            var parts = new List<string>();
            if (emp.HasDrugOverdoseInjury)
                parts.Add($"<color=#FF5555>{WildeText.Get("wilde_manual_extra_overdose")}</color>");
            if (emp.HasInsomniaDebuff)
                parts.Add($"<color=#FFAA44>{WildeText.Get("wilde_manual_extra_insomnia")}</color>");
            if (emp.HasSentinelSyndrome)
                parts.Add($"<color=#BB86FC>{WildeText.Get("wilde_manual_extra_sentinel", emp.SentinelSafeDaysRemaining)}</color>");
            if (emp.Tags != null && emp.Tags.Count > 0)
            {
                var localizedTags = new List<string>(emp.Tags.Count);
                for (int i = 0; i < emp.Tags.Count; i++)
                {
                    localizedTags.Add(WildeClientOperationsService.GetTagDisplayName(emp.Tags[i]));
                }
                parts.Add(WildeText.Get("wilde_manual_extra_tags", string.Join(" / ", localizedTags)));
            }
            return string.Join("  |  ", parts);
        }

        private static void ShowDismissConfirmDialog(EmployeeContainerData emp)
        {
            if (emp == null) return;
            var mgr = CustomUIManager.Instance;
            if (mgr == null) return;

            try
            {
                if (mgr.IsOpen(DismissConfirmWindowId)) mgr.CloseWindow(DismissConfirmWindowId);

                var repCfg = WildeBalanceConfig.Current.ReputationPenalties;
                float scaleDays = Mathf.Max(1f, repCfg.EarlyDismissContractScaleDays);
                int estPenalty = emp.ContractDaysRemaining < 0
                    ? repCfg.EarlyDismissMax
                    : Mathf.Clamp(
                        Mathf.RoundToInt(Mathf.Lerp(repCfg.EarlyDismissMin, repCfg.EarlyDismissMax, emp.ContractDaysRemaining / scaleDays)),
                        repCfg.EarlyDismissMin,
                        repCfg.EarlyDismissMax
                    );

                bool isSanye = string.Equals(emp.EmployeeId, WildeStarterAndSanyeService.SanyeEmployeeId, StringComparison.OrdinalIgnoreCase);

                var b = CustomUIManager.Window(DismissConfirmWindowId, WildeText.Get("wilde_manual_dismiss_title"), "overlay")
                    .SetSize(520f, isSanye ? 280f : 250f)
                    .Center()
                    .SetDraggable(true)
                    .SetCloseOnEscape(true);

                b.AddWarning(WildeText.Get("wilde_manual_dismiss_warn", emp.DisplayName));
                b.AddSpace(6f);
                b.AddLabel(WildeText.JoinPipeForLabel(WildeText.Get(
                    "wilde_manual_dismiss_body",
                    $"<color=#FF5555><b>-{estPenalty}</b></color>"
                )));

                if (isSanye)
                {
                    b.AddSpace(4f);
                    b.AddLabel($"<color=#FFAA44>{WildeText.Get("wilde_manual_dismiss_sanye")}</color>");
                }

                b.AddSpace(10f);
                b.BeginRow(8f, TextAnchor.MiddleRight);
                b.AddFlexibleSpace();
                b.AddButton(WildeText.Get("wilde_manual_dismiss_cancel"), () => mgr.CloseWindow(DismissConfirmWindowId), "btn_dismiss_cancel");
                b.AddButton(WildeText.Get("wilde_manual_dismiss_confirm", estPenalty), () =>
                {
                    mgr.CloseWindow(DismissConfirmWindowId);
                    WildePricingAndDeploymentService.DismissEmployeeEarly(emp.EmployeeId);
                    RebuildTabletWindow();
                }, "btn_dismiss_confirm");
                b.End();

                b.Show();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 显示辞退二次确认框失败: {ex.Message}");
            }
        }

        private static void MoveAndRefresh(int from, int to)
        {
            var list = WildeSaveRepository.Current.PriorityList;
            if (from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to) return;

            var empId = list[from];
            list.RemoveAt(from);
            list.Insert(to, empId);
            WildeSaveRepository.MarkDirty();

            RebuildTabletWindow();
        }
    }
}
