using System;
using HarmonyLib;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Text;

namespace WildeHumanMod.Tech
{
    /// <summary>
    /// 王尔德科技树（Wild Network）多线分支与集装箱宿舍每日房租联动
    /// </summary>
    public static class WildeTechTree
    {
        public const string TabId = "wilde_hr";

        // 纵向主干：文化部人脉
        public const string Ministry1 = "wilde_hr_ministry_1";
        public const string Ministry2 = "wilde_hr_ministry_2";
        public const string Ministry3 = "wilde_hr_ministry_3";

        // 平行分支一：仓库再利用（集装箱宿舍与房租）
        public const string Dorm1 = "wilde_hr_dorm_1";
        public const string Dorm2 = "wilde_hr_dorm_2";
        public const string Dorm3 = "wilde_hr_dorm_3";

        // 平行分支二：赤脚医生（在库用药与一次性伪造品）
        public const string Doctor1 = "wilde_hr_doctor_1";
        public const string Doctor2 = "wilde_hr_doctor_2";

        private static bool _registered;

        public static void RegisterAll()
        {
            if (_registered) return;
            if (!PlayerStore.HasInstance) return;

            var modId = ModEntry.ModId;
            ModHelper.SetNetworkTabLabel(TabId, () => WildeText.Get("wilde_tech_tab"));

            // --- 纵向主干：文化部人脉（共享同一 subtitle 分组排成一排） ---
            const string groupMinistry = "wilde_hr_group_ministry";
            const string groupDorm = "wilde_hr_group_dorm";
            const string groupDoctor = "wilde_hr_group_doctor";

            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Ministry1,
                cost: 300,
                subtitle: groupMinistry,
                title: () => WildeText.Get("wilde_tech_ministry1_title"),
                description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_ministry1_desc")),
                onUnlock: () => OnUpgradeUnlocked(Ministry1),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_ministry_1",
                prerequisites: null,
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_ministry"),
                alreadyBought: null,
                recommended: true
            );

            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Ministry2,
                cost: 800,
                subtitle: groupMinistry,
                title: () => WildeText.Get("wilde_tech_ministry2_title"),
                description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_ministry2_desc")),
                onUnlock: () => OnUpgradeUnlocked(Ministry2),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_ministry_2",
                prerequisites: new[] { Ministry1 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_ministry"),
                alreadyBought: null,
                recommended: false
            );

            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Ministry3,
                cost: 2000,
                subtitle: groupMinistry,
                title: () => WildeText.Get("wilde_tech_ministry3_title"),
                description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_ministry3_desc")),
                onUnlock: () => OnUpgradeUnlocked(Ministry3),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_ministry_3",
                prerequisites: new[] { Ministry2 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_ministry"),
                alreadyBought: null,
                recommended: false
            );

            // --- 平行分支一：仓库再利用 ---
            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Dorm1,
                cost: 250,
                subtitle: groupDorm,
                title: () => WildeText.Get("wilde_tech_dorm1_title"),
                description: () =>
                {
                    var ls = WildeBalanceConfig.Current.LifeSupport;
                    return WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_dorm1_desc", ls.DormLv1Capacity, ls.DormLv1WeeklyRent));
                },
                onUnlock: () => OnUpgradeUnlocked(Dorm1),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_dorm_1",
                prerequisites: new[] { Ministry1 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_dorm"),
                alreadyBought: null,
                recommended: true
            );

            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Dorm2,
                cost: 600,
                subtitle: groupDorm,
                title: () => WildeText.Get("wilde_tech_dorm2_title"),
                description: () =>
                {
                    var ls = WildeBalanceConfig.Current.LifeSupport;
                    var totalCap = ls.DormLv1Capacity + ls.DormLv2AdditionalCapacity;
                    return WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_dorm2_desc", ls.DormLv2AdditionalCapacity, totalCap, ls.DormLv2AdditionalWeeklyRent));
                },
                onUnlock: () => OnUpgradeUnlocked(Dorm2),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_dorm_2",
                prerequisites: new[] { Dorm1 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_dorm"),
                alreadyBought: null,
                recommended: false
            );

            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Dorm3,
                cost: 1500,
                subtitle: groupDorm,
                title: () => WildeText.Get("wilde_tech_dorm3_title"),
                description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_dorm3_desc")),
                onUnlock: () => OnUpgradeUnlocked(Dorm3),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_dorm_3",
                prerequisites: new[] { Dorm2 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_dorm"),
                alreadyBought: null,
                recommended: false
            );

            // --- 平行分支二：赤脚医生 ---
            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Doctor1,
                cost: 350,
                subtitle: groupDoctor,
                title: () => WildeText.Get("wilde_tech_doctor1_title"),
                description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_doctor1_desc")),
                onUnlock: () => OnUpgradeUnlocked(Doctor1),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_doctor_1",
                prerequisites: new[] { Ministry1 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_doctor"),
                alreadyBought: null,
                recommended: false
            );

            ModHelper.AddNetworkUpgrade(
                modId: modId,
                id: Doctor2,
                cost: 900,
                subtitle: groupDoctor,
                title: () => WildeText.Get("wilde_tech_doctor2_title"),
                description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_tech_doctor2_desc")),
                onUnlock: () => OnUpgradeUnlocked(Doctor2),
                tab: TabId,
                iconKey: $"{modId}:wilde_icon_doctor_2",
                prerequisites: new[] { Doctor1 },
                cooldownDays: 0,
                subtitleLabel: () => WildeText.Get("wilde_tech_group_doctor"),
                alreadyBought: null,
                recommended: false
            );

            _registered = true;
            if (WildeModSettings.DebugLogEnabled)
            {
                Debug.Log($"[{ModEntry.ModDisplayName}] 王尔德科技树（Wild Network）3 大分支共 8 个节点注册完成。");
            }
        }

        public static void UnregisterAll()
        {
            if (!_registered) return;
            ModHelper.RemoveNetworkUpgrades(ModEntry.ModId);
            _registered = false;
        }

        public static bool IsUnlocked(string upgradeId)
        {
            return ModHelper.IsNetworkUpgradeUnlocked(upgradeId);
        }

        public static bool IsMinistry1Unlocked => IsUnlocked(Ministry1);
        public static bool IsDoctor1Unlocked => IsUnlocked(Doctor1);
        public static bool IsDoctor2Unlocked => IsUnlocked(Doctor2);

        public static int GetMinistryTier()
        {
            if (IsUnlocked(Ministry3)) return 3;
            if (IsUnlocked(Ministry2)) return 2;
            if (IsUnlocked(Ministry1)) return 1;
            return 0;
        }

        public static int GetDormTier()
        {
            if (IsUnlocked(Dorm3)) return 3;
            if (IsUnlocked(Dorm2)) return 2;
            if (IsUnlocked(Dorm1)) return 1;
            return 0;
        }

        /// <summary>
        /// 获取当前集装箱宿舍庇护床位上限（全部数值读取自 wilde_balance.json）
        /// </summary>
        public static int GetDormCapacity()
        {
            var ls = WildeBalanceConfig.Current.LifeSupport;
            int tier = GetDormTier();
            if (tier >= 3 && ls.DormLv3UnlimitedCapacity) return int.MaxValue;
            if (tier >= 2) return ls.DormLv1Capacity + ls.DormLv2AdditionalCapacity;
            if (tier >= 1) return ls.DormLv1Capacity;
            return 0;
        }

        /// <summary>
        /// 获取当前集装箱宿舍每周附加房租（合并入下一次房东收租：再利用 1 +15，再利用 2 额外 +35 累计 +50）
        /// </summary>
        public static int GetDormWeeklyRent()
        {
            var ls = WildeBalanceConfig.Current.LifeSupport;
            int tier = GetDormTier();
            int rent = 0;
            if (tier >= 1) rent += ls.DormLv1WeeklyRent;
            if (tier >= 2) rent += ls.DormLv2AdditionalWeeklyRent;
            return rent;
        }

        public static void HandleNetworkUpgradeUnlockedHook(string upgradeId)
        {
            if (string.IsNullOrEmpty(upgradeId)) return;
            if (upgradeId == Ministry1)
            {
                WildeSaveRepository.Current.IsSystemUnlocked = true;
                WildeSaveRepository.MarkDirty();
                WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId, force: true);
            }
        }

        private static void OnUpgradeUnlocked(string upgradeId)
        {
            if (WildeModSettings.DebugLogEnabled)
            {
                Debug.Log(
                    $"[{ModEntry.ModDisplayName}] 科技节点已解锁: {upgradeId} | " +
                    $"人脉Lv={GetMinistryTier()}, 宿舍Lv={GetDormTier()}(床位={GetDormCapacity()}, 周租=+{GetDormWeeklyRent()}), " +
                    $"医生1={IsDoctor1Unlocked}, 医生2={IsDoctor2Unlocked}"
                );
            }

            if (upgradeId == Ministry1)
            {
                WildeSaveRepository.Current.IsSystemUnlocked = true;
                WildeSaveRepository.MarkDirty();
                WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId, force: true);
            }

            if (upgradeId == Ministry1 ||
                upgradeId == Ministry2 ||
                upgradeId == Ministry3 ||
                upgradeId == Doctor1 ||
                upgradeId == Doctor2)
            {
                try
                {
                    WildeHumanMod.Employees.WildeEmployeeContainerService.RebindAllLoadedContainers();
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// 将集装箱宿舍周租加成无缝合并入原版房东每周租金（PlayerStore.GetRentValue）
    /// </summary>
    [HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.GetRentValue))]
    public static class Patch_PlayerStore_GetRentValue
    {
        private static void Postfix(ref int __result)
        {
            int extraWeeklyRent = WildeTechTree.GetDormWeeklyRent();
            if (extraWeeklyRent > 0)
            {
                __result += extraWeeklyRent;
            }
        }
    }
}
