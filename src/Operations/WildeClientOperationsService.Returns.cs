using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Api;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Story;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;
using WildeHumanMod.UI;

namespace WildeHumanMod.Operations
{
    public static partial class WildeClientOperationsService
    {
        #region 3. 原生队首归还（单人<=3 / 集体>3，防重复交接 + 多槽位物品放回）

        /// <summary>
        /// 可选子 Mod 回归对白接管委托（返回 null 或空串则回退 L1 默认对白；参数：归还员工列表、是否集体、阵营短码、待结算小费总额）。
        /// </summary>
        public static Func<List<EmployeeContainerData>, bool, string, int, string> CustomReturnDialogueResolver { get; set; }

        public static StoreClient CreateReturnClient(List<string> empIds, bool isCollective)
        {
            if (empIds == null || empIds.Count == 0) return null;
            var save = WildeSaveRepository.Current;
            var bal = WildeBalanceConfig.Current.Operations;
            int repCount = Math.Min(empIds.Count, Math.Max(1, Math.Min(3, bal.BatchReturnMaxRepresentatives)));

            var names = new List<string>();
            var empObjects = new List<EmployeeContainerData>();
            string firstPortrait = string.Empty;
            foreach (var id in empIds)
            {
                if (save.Employees.TryGetValue(id, out var e) && e != null)
                {
                    if (e.VisualTier == EmployeeVisualTier.Grey_Dead) continue;
                    WildeEmployeeContainerService.EnsurePortraitKey(e);
                    if (string.IsNullOrEmpty(firstPortrait))
                    {
                        firstPortrait = e.PortraitKey;
                    }
                    empObjects.Add(e);
                    names.Add(e.DisplayName);
                }
            }

            bool securityHandover = IsDeceasedReturn(save, empIds[0]);
            string speaker = empIds.Count > 1
                ? WildeText.Get("wilde_return_group", string.Join(WildeText.Get("wilde_roster_separator"), names), repCount)
                : (names.Count > 0 ? names[0] : WildeText.Get("wilde_return_staff"));
            if (securityHandover)
            {
                speaker = WildeText.Get("wilde_return_security_officer");
                firstPortrait = SpriteDict.GetRandomSecOffSpriteName();
                if (string.IsNullOrEmpty(firstPortrait)) firstPortrait = SpriteDict.GetRandomSecSpriteName();
            }
            bool handedOver = false;

            var client = new StoreClient();
            client.identifier = $"wilde_return_{string.Join("_", empIds)}";
            client.AddTag("wilde_client_return");
            client.displayName = speaker;
            client.realName = speaker;
            if (!string.IsNullOrEmpty(firstPortrait))
            {
                client.spriteName = firstPortrait;
                client.possibleSprites = new List<string> { firstPortrait };
            }
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            client.isBargainAvailable = false;
            client.dismissable = false;
            client.nonShootable = true;

            void DoHandoverOnce()
            {
                if (handedOver) return;
                handedOver = true;
                try { ExecuteReturnHandover(empIds); }
                catch (Exception ex)
                {
                    Debug.LogError($"[{ModEntry.ModDisplayName}] Return handover failed: {ex}");
                }
                finally { DismissClientSafely(client); }
            }

            string returnFaction = (empObjects.Count > 0 && !string.IsNullOrEmpty(empObjects[0].LastDeploymentFaction))
                ? empObjects[0].LastDeploymentFaction
                : "FACTION_LOWER_LEVEL";
            string returnFactionCode = GetFactionShortCode(returnFaction);

            int totalPendingTip = 0;
            for (int i = 0; i < empObjects.Count; i++)
            {
                if (empObjects[i] != null && empObjects[i].PendingReturnTip > 0)
                {
                    totalPendingTip += empObjects[i].PendingReturnTip;
                }
            }

            string returnText = null;
            try
            {
                if (!securityHandover) returnText = CustomReturnDialogueResolver?.Invoke(empObjects, isCollective, returnFactionCode, totalPendingTip);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] CustomReturnDialogueResolver 异常，回退 L1 默认回归台词: {ex.Message}");
                returnText = null;
            }

            if (securityHandover)
            {
                returnText = empIds.Count == 1
                    ? WildeText.Get("wilde_return_security_single")
                    : WildeText.Get("wilde_return_security_batch", empIds.Count);
            }
            else if (string.IsNullOrEmpty(returnText))
            {
                string returnPrefix = isCollective
                    ? $"wilde_line_return_batch_{returnFactionCode}"
                    : $"wilde_line_return_solo_{returnFactionCode}";
                int returnVariantCount = isCollective ? 2 : 3;
                object returnArg = isCollective
                    ? (object)empIds.Count
                    : (names.Count > 0 ? names[0] : speaker);
                returnText = WildeText.Pick(returnPrefix, returnVariantCount, returnArg);

                if (totalPendingTip > 0)
                {
                    string tipKey = $"wilde_line_return_tip_{returnFactionCode}";
                    if (!WildeText.HasKey(tipKey)) tipKey = "wilde_line_return_tip_ll";
                    string tipLine = WildeText.Get(tipKey, totalPendingTip);
                    if (!string.IsNullOrEmpty(tipLine))
                    {
                        returnText = $"{returnText}|{tipLine}";
                    }
                }
            }

            var dlg = WildeText.BuildMultiSentenceDialogue(speaker, returnText, DoHandoverOnce);

            client.tryInterceptDismiss = () =>
            {
                if (handedOver) DismissClientSafely(client);
                else DoHandoverOnce();
                return true;
            };
            client.OnArrival = () =>
            {
                // 终极防重守卫：若此批次所有员工已被更早的归还客户交接完成，直接静默离场，绝不重复播台词
                var curSave = WildeSaveRepository.Current;
                bool anyPending = false;
                if (curSave?.PendingReturns != null)
                {
                    foreach (var id in empIds)
                    {
                        if (curSave.PendingReturns.Contains(id))
                        {
                            anyPending = true;
                            break;
                        }
                    }
                }
                if (!anyPending)
                {
                    handedOver = true;
                    client.mainDialogue = null;
                    foreach (var id in empIds) QueuedReturnEmployeeIds.Remove(id);
                    DismissClientSafely(client);
                    return;
                }

                if (!securityHandover && empObjects.Count > 1)
                {
                    WildeCompanionVisualService.ShowCollectiveReturnCompanions(empObjects);
                }
            };
            client.OnDismiss = () =>
            {
                foreach (var id in empIds) QueuedReturnEmployeeIds.Remove(id);
            };
            client.mainDialogue = dlg;
            client.CompleteClientCreation(true);
            return client;
        }

        private static void ExecuteReturnHandover(List<string> empIds)
        {
            var save = WildeSaveRepository.Current;
            int handedCount = 0;

            foreach (var id in empIds)
            {
                QueuedReturnEmployeeIds.Remove(id);
                if (!save.PendingReturns.Contains(id)) continue;
                if (!save.Employees.TryGetValue(id, out var emp) || emp == null) continue;
                if (EmployeeUnitAvailability.IsSuspended(emp)) continue;
                bool providerReturn = save.PendingUnitDispatchReturns.TryGetValue(id, out var deployment);
                var handler = providerReturn ? ModEntry.UnitDispatchHooks?.Get(emp) : null;
                if (providerReturn && handler == null) continue;

                GameItem container = null;
                try
                {
                    container = providerReturn ? handler.RestoreReturn(emp, deployment) :
                        WildeEmployeeContainerService.SpawnEmployeeContainer(emp, moveToFrontCounter: false);
                    if (container != null)
                    {
                        ModHelper.MoveItemToFrontCounter(container);
                        if (container.parentInventory == null && EmporiumEntry.Instance != null)
                            GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, container);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[{ModEntry.ModDisplayName}] Return placement failed for {id}: {ex}");
                }
                if (!WildeUnitDeploymentService.CompletePlacedReturn(save, emp, container))
                {
                    if (container is GameItemElement element && element.IsDestroyed())
                        WildeEmployeeContainerService.ForgetContainerBinding(container);
                    else
                        WildeEmployeeContainerService.UnbindAndSafeDestroyContainer(container);
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] Return remains pending for {id}: no dossier placement.");
                    continue;
                }

                handedCount++;
                try
                {
                    RestoreSnapshotItemsIntoContainer(container, emp.InternalGridItems ?? new List<InternalSlotItemSnapshot>());
                    emp.InternalGridItems?.Clear();
                    WildeEquipmentTagService.SyncEquipmentTags(emp, container);
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[{ModEntry.ModDisplayName}] Return contents could not be fully restored for {id}: {ex}");
                }

                int pendingTip = Math.Max(0, emp.PendingReturnTip);
                if (pendingTip > 0)
                {
                    emp.PendingReturnTip = 0;
                    ModHelper.AddCredit(pendingTip, true);
                    if (PlayerStore.HasInstance)
                    {
                        PlayerStore.Instance.AddNightLog(
                            WildeText.Get(
                                "wilde_brief_tip_return",
                                emp.DisplayName,
                                pendingTip,
                                WildePricingAndDeploymentService.GetFactionLabel(emp.LastDeploymentFaction)
                            ),
                            "#633710"
                        );
                    }
                }

            }

            if (handedCount == 0) return;
            WildeLifeSupportService.RefreshAllDispenserVisuals();

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(WildeText.Get("wilde_brief_return_handover", handedCount), "#145046");
            }
        }

        /// <summary>
        /// B7：按槽位类型与空位依次放回随身剩物（含 L1-1 装备槽位与耐久恢复），放不下再安全送往前台，避免多件物品互相覆盖
        /// </summary>
        private static void RestoreSnapshotItemsIntoContainer(GameItem container, List<InternalSlotItemSnapshot> snapshots)
        {
            var invs = GraphUtils.FindAllChildrenType<GameInventory>(container, null, null);

            foreach (var snap in snapshots)
            {
                if (snap == null || string.IsNullOrEmpty(snap.ItemId)) continue;
                try
                {
                    var item = ModHelper.SpawnItem(snap.ItemId);
                    if (item == null) continue;
                    ModHelper.SetItemOwnerShip(item, true);
                    if (snap.StackCount > 1)
                    {
                        try { item.SetAmount(snap.StackCount); } catch { }
                    }

                    if (!string.IsNullOrEmpty(snap.EquipSlot))
                    {
                        if (snap.EquipmentDurability >= 0)
                        {
                            WildeEquipmentTagService.SetItemDurability(item, snap.EquipmentDurability);
                        }
                        var eqSlot = WildeEmployeeContainerService.GetEquipmentSlot(container, snap.EquipSlot);
                        if (eqSlot != null && eqSlot.childItem == null &&
                            (eqSlot.mayInventoryAddItemFunc == null || eqSlot.mayInventoryAddItemFunc(item, eqSlot)) &&
                            eqSlot.UncheckedAccept(item))
                        {
                            continue;
                        }
                    }

                    WildeDailyBriefing.MoveItemWithOverflowFallback(item, invs);
                }
                catch { }
            }
            WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
        }

        #endregion

        #region 4. 队尾续约（零硬编码倍率 + 击毙防重复容器 + 零卡死退出护栏）

        public static void CloseRenewalWindowSafely()
        {
            _suppressRenewalOnCloseDismiss = true;
            try
            {
                var mgr = CustomUIManager.Instance;
                if (mgr != null && mgr.GetWindow(RenewalWindowId) != null)
                {
                    mgr.CloseWindow(RenewalWindowId);
                }
            }
            catch { }
            finally
            {
                _suppressRenewalOnCloseDismiss = false;
            }
        }

        /// <summary>
        /// 当玩家在员工手册辞退、孕期解约或其他渠道退场时，若该员工正处于柜台续约流程，立即关闭续约弹窗并送离柜台，避免卡死。
        /// </summary>
        public static void DismissRenewalClientIfActive(string empId)
        {
            if (string.IsNullOrEmpty(empId)) return;
            if (_activeRenewalClient == null ||
                !string.Equals(_activeRenewalEmpId, empId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var targetClient = _activeRenewalClient;
            CloseRenewalWindowSafely();
            _activeRenewalClient = null;
            _activeRenewalEmpId = null;
            DismissClientSafely(targetClient);
        }

        public static StoreClient CreateRenewalClient(string empId)
        {
            var save = WildeSaveRepository.Current;
            save.Employees.TryGetValue(empId, out var emp);
            string speaker = emp != null ? emp.DisplayName : WildeText.Get("wilde_return_expiring");

            var client = new StoreClient();
            client.identifier = $"wilde_renewal_{empId}";
            client.AddTag("wilde_client_renewal");
            client.displayName = WildeText.Get("wilde_renewal_title", speaker);
            client.realName = speaker;
            if (emp != null)
            {
                WildeEmployeeContainerService.EnsurePortraitKey(emp);
                if (!string.IsNullOrEmpty(emp.PortraitKey))
                {
                    client.spriteName = emp.PortraitKey;
                    client.possibleSprites = new List<string> { emp.PortraitKey };
                }
            }
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            client.isBargainAvailable = false;
            client.dismissable = true;

            var dlg = WildeText.BuildMultiSentenceDialogue(
                speaker,
                WildeText.Get("wilde_line_renewal_greeting", emp?.Satisfaction ?? 60),
                () => OpenRenewalChoicePanel(empId, client)
            );

            client.mainDialogue = dlg;
            client.OnArrival = () =>
            {
                var curSave = WildeSaveRepository.Current;
                if (curSave == null ||
                    !curSave.PendingRenewals.Contains(empId) ||
                    !curSave.Employees.TryGetValue(empId, out var curEmp) ||
                    curEmp == null ||
                    EmployeeUnitAvailability.IsSuspended(curEmp) ||
                    curEmp.VisualTier == EmployeeVisualTier.Grey_Dead ||
                    curEmp.IsDeployed)
                {
                    client.mainDialogue = null;
                    DismissClientSafely(client);
                    return;
                }

                _activeRenewalClient = client;
                _activeRenewalEmpId = empId;
            };
            client.OnDismiss = () =>
            {
                bool wasActive = ReferenceEquals(_activeRenewalClient, client);
                if (wasActive)
                {
                    CloseRenewalWindowSafely();
                    _activeRenewalClient = null;
                    _activeRenewalEmpId = null;
                }

                var curSave = WildeSaveRepository.Current;
                if (curSave != null &&
                    curSave.PendingRenewals.Contains(empId) &&
                    curSave.Employees.TryGetValue(empId, out var curEmp) &&
                    curEmp != null &&
                    curEmp.VisualTier != EmployeeVisualTier.Grey_Dead)
                {
                    try
                    {
                        WildeToast.Show(WildeText.Get("wilde_toast_renew_deferred", curEmp.DisplayName),
                            RenderHandler.ColorPalette.LightOrange);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[{ModEntry.ModDisplayName}] Renewal notification failed: {ex.Message}");
                    }
                }
            };
            client.onShotDead = () =>
            {
                if (ReferenceEquals(_activeRenewalClient, client))
                {
                    CloseRenewalWindowSafely();
                    _activeRenewalClient = null;
                    _activeRenewalEmpId = null;
                }
                if (emp != null) HandleEmployeeClientShotDead(emp);
                save.PendingRenewals.Remove(empId);
            };
            client.CompleteClientCreation(true);
            return client;
        }

        private static void OpenRenewalChoicePanel(string empId, StoreClient activeClient)
        {
            var mgr = CustomUIManager.Instance;
            var save = WildeSaveRepository.Current;
            if (PlayerStore.HasInstance &&
                PlayerStore.Instance.currentClientInstance?.GetClientBlueprint() != activeClient)
            {
                return;
            }
            if (mgr == null || !save.PendingRenewals.Contains(empId) || !save.Employees.TryGetValue(empId, out var emp) ||
                emp == null || EmployeeUnitAvailability.IsSuspended(emp))
            {
                DismissClientSafely(activeClient);
                return;
            }

            _activeRenewalClient = activeClient;
            _activeRenewalEmpId = empId;

            var ops = WildeBalanceConfig.Current.Operations;
            int renew7 = WildeDispatchEconomy.GetRenewalPrice(emp, ops.RenewalCostMultiplier7d);
            int renew14 = WildeDispatchEconomy.GetRenewalPrice(emp, ops.RenewalCostMultiplier14d);
            int renewLife = WildeDispatchEconomy.GetRenewalPrice(emp, ops.RenewalCostMultiplierLifetime);
            int tier = WildeTechTree.GetMinistryTier();
            int currentCash = PlayerStore.HasInstance ? PlayerStore.Instance.GetCash() : 0;

            try
            {
                CloseRenewalWindowSafely();

                var b = CustomUIManager.Window(RenewalWindowId, WildeText.Get("wilde_ui_renew_window_title", emp.DisplayName), "overlay")
                    .SetSize(620f, 300f)
                    .Center()
                    .SetDraggable(true)
                    .SetCloseOnEscape(true)
                    .OnClose(() =>
                    {
                        if (!_suppressRenewalOnCloseDismiss)
                        {
                            DismissClientSafely(activeClient);
                        }
                    });

                b.AddHeader(WildeText.Get("wilde_ui_renew_header", emp.DisplayName, WildeDispatchEconomy.GetRenewalBase(emp), emp.Satisfaction));
                b.AddLabel(WildeText.JoinPipeForLabel(WildeText.Get("wilde_ui_renew_prompt")));
                b.AddLabel(WildeText.Get("wilde_ui_renew_cash", currentCash), "lbl_renew_status");
                b.AddSpace(8f);

                b.BeginRow(6f, TextAnchor.MiddleRight);
                b.AddFlexibleSpace();
                b.AddButton(WildeText.Get("wilde_ui_renew_7", renew7), () => TryConfirmRenewal(emp, 7, renew7, activeClient), "btn_ren_7");
                if (tier >= 2) b.AddButton(WildeText.Get("wilde_ui_renew_14", renew14), () => TryConfirmRenewal(emp, 14, renew14, activeClient), "btn_ren_14");
                if (tier >= 3) b.AddButton(WildeText.Get("wilde_ui_renew_life", renewLife), () => TryConfirmRenewal(emp, -1, renewLife, activeClient), "btn_ren_life");
                b.End();

                b.AddSpace(6f);

                b.BeginRow(6f, TextAnchor.MiddleRight);
                b.AddFlexibleSpace();
                b.AddButton(WildeText.Get("wilde_ui_renew_defer"), () =>
                {
                    if (IsCurrentRenewal(emp, activeClient)) DismissClientSafely(activeClient);
                }, "btn_ren_defer");
                b.AddButton(WildeText.Get("wilde_ui_renew_peace"), () =>
                {
                    if (!IsCurrentRenewal(emp, activeClient)) return;
                    try
                    {
                        WildePricingAndDeploymentService.PeacefulEndContract(emp.EmployeeId);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[{ModEntry.ModDisplayName}] 和平解约执行异常: {ex}");
                    }
                    finally
                    {
                        CloseRenewalWindowSafely();
                        DismissClientSafely(activeClient);
                    }
                }, "btn_ren_peace");
                b.End();

                b.Show();
            }
            catch
            {
                CloseRenewalWindowSafely();
                DismissClientSafely(activeClient);
            }
        }

        private static bool IsCurrentRenewal(EmployeeContainerData emp, StoreClient client)
        {
            var save = WildeSaveRepository.Current;
            return client != null && ReferenceEquals(client, _activeRenewalClient) && PlayerStore.HasInstance &&
                ReferenceEquals(client, PlayerStore.Instance.currentClientInstance?.GetClientBlueprint()) &&
                emp != null && emp.ContractDaysRemaining == 0 && !emp.IsDeployed &&
                !EmployeeUnitAvailability.IsSuspended(emp) &&
                emp.VisualTier != EmployeeVisualTier.Grey_Dead && save.PendingRenewals.Contains(emp.EmployeeId) &&
                save.Employees.TryGetValue(emp.EmployeeId, out var current) && ReferenceEquals(current, emp);
        }

        private static void TryConfirmRenewal(EmployeeContainerData emp, int days, int cost, StoreClient activeClient)
        {
            if (!IsCurrentRenewal(emp, activeClient)) return;
            if (!PlayerStore.Instance.HasCredit(cost))
            {
                string failMsg = WildeText.Get("wilde_brief_renew_fail", cost, PlayerStore.Instance.GetCash());
                PlayerStore.Instance.AddNightLog(failMsg, "#683813");
                WildeToast.Show(failMsg, RenderHandler.ColorPalette.LightOrange);
                try
                {
                    var statusEl = CustomUIManager.Instance?.GetElement(RenewalWindowId, "lbl_renew_status");
                    statusEl?.SetText($"<color=#FF7755>{failMsg}</color>");
                }
                catch { }
                return;
            }

            try
            {
                // Vanilla changes the balance before playing UI audio. Keep the debit independent of the UI.
                ModHelper.AddCredit(-cost, false);
                emp.ContractDaysRemaining = days;
                WildeSaveRepository.Current.PendingRenewals.Remove(emp.EmployeeId);
                WildeSaveRepository.MarkDirty();

                if (PlayerStore.HasInstance)
                {
                    string term = days < 0
                        ? WildeText.Get("wilde_manual_contract_forever")
                        : WildeText.Get("wilde_manual_contract_days", days);
                    PlayerStore.Instance.AddNightLog(
                        WildeText.Get("wilde_brief_renew_done", emp.DisplayName, term, cost),
                        "#204523"
                    );
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 确认续约执行异常: {ex}");
            }
            finally
            {
                CloseRenewalWindowSafely();
                DismissClientSafely(activeClient);
            }
        }

        /// <summary>
        /// B5：击毙员工类来访者时，优先把店内现存容器就地转灰字，仅在无现存容器时才新建，防止重复容器
        /// </summary>
        private static void HandleEmployeeClientShotDead(EmployeeContainerData emp)
        {
            if (emp == null || EmployeeUnitAvailability.IsSuspended(emp)) return;
            emp.VisualTier = EmployeeVisualTier.Grey_Dead;
            emp.IsDeployed = false;

            WildePricingAndDeploymentService.ApplyReputationPenalty(
                WildeBalanceConfig.Current.ReputationPenalties.NeglectDeathInStore,
                WildeText.Get("wilde_return_counter_loss", emp.DisplayName)
            );
            WildeStarterAndSanyeService.DropSanyeRelicIfEligible(emp);

            GameItem existingContainer = null;
            foreach (var c in WildeLifeSupportService.FindAllStoreItemsWithTag(WildeItemIds.TagEmployeeContainer))
            {
                if (string.Equals(WildeEmployeeContainerService.GetEmployeeId(c), emp.EmployeeId, StringComparison.OrdinalIgnoreCase))
                {
                    existingContainer = c;
                    break;
                }
            }

            if (existingContainer != null)
            {
                WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(existingContainer);
            }
            else
            {
                WildeEmployeeContainerService.SpawnEmployeeContainer(emp, moveToFrontCounter: true);
            }

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(WildeText.Get("wilde_brief_client_shot", emp.DisplayName), "#741E24");
            }
        }

        #endregion
    }
}
