using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;

namespace WildeHumanMod.Operations
{
    /// <summary>
    /// 柜台多角色伴随动画服务（复用原版 StoreUIManager.secGameObject / secGameObject2 + DOTweenPath）：
    /// 1. 外派成交瞬间：员工立绘从阴影按官方 StartArrive() 走到当前雇主身侧站定，并给予 1 秒缓冲窗口；
    ///    雇主离开时触发 StartLeave() 与雇主一起走出店铺，离场后自动还原原版治安官贴图；
    /// 2. 集体归还（2~3 人同台）：第 1 人走主顾客位，第 2、3 人分别使用 secGameObject / secGameObject2 同步进场与离场。
    /// </summary>
    public static class WildeCompanionVisualService
    {
        private static bool _companionActive;
        private static bool _sec1Used;
        private static bool _sec2Used;
        private static Sprite _origSec1Sprite;
        private static Sprite _origSec2Sprite;
        private static string _origSec1Id;
        private static string _origSec2Id;
        private static float _holdLeaveUntilRealtime;

        public static bool IsCompanionActive => _companionActive;
        public static bool IsLeaveDelayPending => _holdLeaveUntilRealtime > Time.realtimeSinceStartup;

        /// <summary>
        /// 雇主外派成交瞬间调用：让被外派员工立绘按官方动画走到雇主身侧
        /// </summary>
        public static void ShowDeployedEmployeeBesideBuyer(EmployeeContainerData emp)
        {
            if (emp == null || StoreUIManager.Instance == null) return;

            var ui = StoreUIManager.Instance;
            if (ui.secGameObject == null) return;

            WildeEmployeeContainerService.EnsurePortraitKey(emp);
            Sprite sprite = ResolvePortraitSprite(emp.PortraitKey);
            if (sprite == null) return;

            try
            {
                BackupOriginalSecSlots(ui);
                ApplySpriteToSecSlot(ui.secGameObject, sprite, $"wilde_comp_{emp.EmployeeId}");

                _companionActive = true;
                _sec1Used = true;
                _sec2Used = false;
                // 给予约 1 秒视觉停留缓冲，保证能看清员工从阴影走向雇主身侧的动画
                _holdLeaveUntilRealtime = Time.realtimeSinceStartup + 1.0f;

                ui.secGameObject.StartArrive();
                // 关键：GenericClientMono.StartArrive() 内部会调用 GetRandomSecSpriteName() 覆盖贴图，
                // 必须在 StartArrive() 之后再次强制覆写为员工自己的立绘
                ApplySpriteToSecSlot(ui.secGameObject, sprite, $"wilde_comp_{emp.EmployeeId}");

                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] 伴随演出：[{emp.DisplayName}] 立绘已走向雇主身侧（缓冲 1.0s）。");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 启动外派伴随动画警告: {ex.Message}");
            }
        }

        /// <summary>
        /// 集体归还（2~3 人）进店时调用：让第 2、3 名归还员工同步站到柜台前
        /// </summary>
        public static void ShowCollectiveReturnCompanions(List<EmployeeContainerData> returningEmployees)
        {
            if (returningEmployees == null || returningEmployees.Count <= 1 || StoreUIManager.Instance == null) return;

            var ui = StoreUIManager.Instance;
            try
            {
                BackupOriginalSecSlots(ui);

                bool anySpawned = false;
                if (returningEmployees.Count >= 2 && ui.secGameObject != null)
                {
                    var emp2 = returningEmployees[1];
                    WildeEmployeeContainerService.EnsurePortraitKey(emp2);
                    var sp2 = ResolvePortraitSprite(emp2.PortraitKey);
                    if (sp2 != null)
                    {
                        ApplySpriteToSecSlot(ui.secGameObject, sp2, $"wilde_ret_{emp2.EmployeeId}");
                        ui.secGameObject.StartArrive();
                        ApplySpriteToSecSlot(ui.secGameObject, sp2, $"wilde_ret_{emp2.EmployeeId}");
                        _sec1Used = true;
                        anySpawned = true;
                    }
                }

                if (returningEmployees.Count >= 3 && ui.secGameObject2 != null)
                {
                    var emp3 = returningEmployees[2];
                    WildeEmployeeContainerService.EnsurePortraitKey(emp3);
                    var sp3 = ResolvePortraitSprite(emp3.PortraitKey);
                    if (sp3 != null)
                    {
                        ApplySpriteToSecSlot(ui.secGameObject2, sp3, $"wilde_ret_{emp3.EmployeeId}");
                        ui.secGameObject2.StartArrive();
                        ApplySpriteToSecSlot(ui.secGameObject2, sp3, $"wilde_ret_{emp3.EmployeeId}");
                        _sec2Used = true;
                        anySpawned = true;
                    }
                }

                if (anySpawned)
                {
                    _companionActive = true;
                    _holdLeaveUntilRealtime = Time.realtimeSinceStartup + 0.6f;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 启动集体归还同台立绘警告: {ex.Message}");
            }
        }

        /// <summary>
        /// 当主顾客离开（QueueClientLeaveAnimation）时，强制主副角色同向（向左 StartLeavingStore 与 DOPlayBackwards 一致），
        /// 若有 1 秒缓冲尚未结束则先协程等待再一起离开
        /// </summary>
        public static bool HandleClientLeavePrefix(StoreUIManager ui, ref bool right)
        {
            if (!_companionActive || ui == null) return true;

            // 强制主顾客走左侧离场路径（StartLeavingStore），与 GenericClientMono.StartLeave (DOPlayBackwards) 保持完全同向
            right = false;

            float remainingHold = _holdLeaveUntilRealtime - Time.realtimeSinceStartup;
            if (remainingHold > 0.05f)
            {
                _holdLeaveUntilRealtime = 0f;
                ui.StartCoroutine(DelayedLeaveCoroutine(ui, false, Mathf.Min(remainingHold, 1.2f)));
                return false;
            }

            TriggerCompanionLeave(ui);
            return true;
        }

        private static IEnumerator DelayedLeaveCoroutine(StoreUIManager ui, bool right, float delaySeconds)
        {
            yield return new WaitForSecondsRealtime(delaySeconds);
            if (ui != null)
            {
                TriggerCompanionLeave(ui);
                ui.QueueClientLeaveAnimation(right);
                yield return null;
                if (StoreClientMono.Instance != null &&
                    StoreClientMono.Instance.gameObject.activeSelf &&
                    !StoreClientMono.Instance.IsMoving())
                {
                    StoreClientMono.Instance.OnLeft();
                }
            }
        }

        private static void TriggerCompanionLeave(StoreUIManager ui)
        {
            if (!_companionActive || ui == null) return;

            try
            {
                if (_sec1Used && ui.secGameObject != null)
                {
                    ui.secGameObject.StartLeave();
                }
                if (_sec2Used && ui.secGameObject2 != null)
                {
                    ui.secGameObject2.StartLeave();
                }
            }
            catch { }

            // 延迟还原治安官原始贴图（待 DOTween 离场动画播完后清理）
            ui.StartCoroutine(RestoreSecSlotsAfterLeave(ui));
        }

        private static IEnumerator RestoreSecSlotsAfterLeave(StoreUIManager ui)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            ClearAndRestoreSecSlots(ui);
        }

        public static void ClearAndRestoreSecSlots(StoreUIManager ui = null)
        {
            ui ??= StoreUIManager.Instance;
            if (ui != null)
            {
                try
                {
                    if (_sec1Used && ui.secGameObject != null)
                    {
                        if (_origSec1Sprite != null && ui.secGameObject.image != null)
                            ui.secGameObject.image.sprite = _origSec1Sprite;
                        if (!string.IsNullOrEmpty(_origSec1Id))
                            ui.secGameObject.id = _origSec1Id;
                    }
                    if (_sec2Used && ui.secGameObject2 != null)
                    {
                        if (_origSec2Sprite != null && ui.secGameObject2.image != null)
                            ui.secGameObject2.image.sprite = _origSec2Sprite;
                        if (!string.IsNullOrEmpty(_origSec2Id))
                            ui.secGameObject2.id = _origSec2Id;
                    }
                }
                catch { }
            }

            _companionActive = false;
            _sec1Used = false;
            _sec2Used = false;
            _holdLeaveUntilRealtime = 0f;
        }

        private static void BackupOriginalSecSlots(StoreUIManager ui)
        {
            if (_origSec1Sprite == null && ui.secGameObject != null && ui.secGameObject.image != null)
            {
                _origSec1Sprite = ui.secGameObject.image.sprite;
                _origSec1Id = ui.secGameObject.id;
            }
            if (_origSec2Sprite == null && ui.secGameObject2 != null && ui.secGameObject2.image != null)
            {
                _origSec2Sprite = ui.secGameObject2.image.sprite;
                _origSec2Id = ui.secGameObject2.id;
            }
        }

        private static void ApplySpriteToSecSlot(GenericClientMono slot, Sprite sprite, string tempId)
        {
            if (slot == null || sprite == null) return;
            slot.gameObject.SetActive(true);
            slot.id = tempId;
            if (slot.image != null)
            {
                slot.image.sprite = sprite;
            }
        }

        private static Sprite ResolvePortraitSprite(string portraitKey)
        {
            if (string.IsNullOrEmpty(portraitKey)) return null;
            try
            {
                if (CustomUIManager.Instance != null)
                {
                    var modSp = CustomUIManager.Instance.GetModSprite(ModEntry.ModId, portraitKey, true);
                    if (modSp != null) return modSp;
                }
                return SpriteDict.Instance?.GetSprite(portraitKey);
            }
            catch
            {
                return null;
            }
        }
    }
}
