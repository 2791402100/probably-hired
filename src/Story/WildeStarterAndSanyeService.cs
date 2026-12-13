using System;
using System.Collections.Generic;
using UnityEngine;
using WildeHumanMod.Config;
using WildeHumanMod.Data;
using WildeHumanMod.Employees;
using WildeHumanMod.Items;
using WildeHumanMod.LifeSupport;
using WildeHumanMod.Tech;
using WildeHumanMod.Text;

namespace WildeHumanMod.Story
{
    /// <summary>
    /// 开局引导启动物资包、默认引导员工“三叶”、哨兵崩溃综合征与四叶草发夹遗物光环
    /// </summary>
    public static class WildeStarterAndSanyeService
    {
        public const string StartingScenarioId = "wilde_labor_dispatch";
        public const string SanyeEmployeeId = "wilde_sanye";
        public const string SanyeClientId = "wilde_client_sanye_opening";
        public const string SanyeDialogWindowId = "wilde_sanye_opening_dialog";
        public const string SanyePortraitKey = "wilde_sanye_portrait";

        private static bool _scenarioRegistered;

        /// <summary>
        /// 向原版主菜单流派选择界面注册「劳务派遣」开局流派（跳过新手教学，自带人脉 1 与全套启动物资包）
        /// </summary>
        public static void RegisterStartingScenario()
        {
            if (_scenarioRegistered) return;
            try
            {
                ModHelper.AddStartingScenario(
                    modId: ModEntry.ModId,
                    id: StartingScenarioId,
                    title: () => WildeText.Get("wilde_scenario_title"),
                    description: () => WildeText.JoinPipeForLabel(WildeText.Get("wilde_scenario_desc")),
                    startWith: new Func<string>[]
                    {
                        () => WildeText.Get("wilde_scenario_start_1"),
                        () => WildeText.Get("wilde_scenario_start_2", WildeBalanceConfig.Current.LifeSupport.StarterBatteryChargeKj),
                        () => WildeText.Get("wilde_scenario_start_3", WildeBalanceConfig.Current.LifeSupport.StarterWaterRationCount, GetStarterNutritionPackCount()),
                        () => WildeText.Get("wilde_scenario_start_4"),
                        () => WildeText.Get("wilde_scenario_start_5")
                    },
                    onStart: OnLaborDispatchScenarioStart,
                    iconKey: $"{ModEntry.ModId}:{WildeItemIds.SpriteScenarioLaborDispatch}",
                    tag: () => WildeText.Get("wilde_scenario_tag"),
                    tagTone: StartingScenario.TagTone.Warning,
                    skipIntro: true,
                    comingSoon: false
                );
                _scenarioRegistered = true;
                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] 已注册开局流派 '{StartingScenarioId}'（劳务派遣，skipIntro=true）。");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 注册开局流派失败: {ex}");
            }
        }

        public static void UnregisterStartingScenario()
        {
            if (!_scenarioRegistered) return;
            try { ModHelper.RemoveStartingScenarios(ModEntry.ModId); } catch { }
            _scenarioRegistered = false;
        }

        private static void OnLaborDispatchScenarioStart()
        {
            try
            {
                // 确保科技树节点已在 networkUpgrade 字典中注册，再按原版流派范式直接激活人脉 1（state = 2）
                WildeTechTree.RegisterAll();
                var ministryNode = ModHelper.GetNetworkUpgrade(WildeTechTree.Ministry1);
                if (ministryNode != null)
                {
                    ministryNode.state = 2;
                }
                else if (PlayerStore.HasInstance && PlayerStore.Instance?.networkUpgrade != null &&
                         PlayerStore.Instance.networkUpgrade.TryGetValue(WildeTechTree.Ministry1, out var rawNode) &&
                         rawNode != null)
                {
                    rawNode.state = 2;
                }

                int spawned = SpawnStarterPackItems(preferMainInventory: true);
                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] 「劳务派遣」流派开局初始化完成：已解锁文化部人脉 1，发放启动物资 {spawned} 件。");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 「劳务派遣」流派 onStart 初始化异常: {ex}");
            }
        }

        /// <summary>
        /// 在 HandleNewGameStarted 完成存档重置后调用，锁定开局流派的解锁与防重发标记
        /// </summary>
        public static void FinalizeLaborDispatchScenarioStart()
        {
            var save = WildeSaveRepository.Current;
            save.IsSystemUnlocked = true;
            save.StarterPackGranted = true;
            WildeSaveRepository.MarkDirty();
            WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId, force: true);

            WildeItemRegistry.RebindAllLoadedColorSigns();
            WildeLifeSupportService.RefreshAllDispenserVisuals();

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(
                    WildeText.JoinPipeForLog(WildeText.Get("wilde_scenario_activated_log")),
                    "#204523"
                );
            }
        }
        public static float SentinelDailyIrreversibleDamage =>
            Mathf.Max(1f, WildeBalanceConfig.Current.SentinelSyndrome.DailyIrreversibleDamage);
        public static float SentinelLethalDamageThreshold =>
            Mathf.Max(10f, WildeBalanceConfig.Current.SentinelSyndrome.LethalDamageThreshold);

        private static Sprite _cachedSanyeSprite;
        private static bool _cachedSanyeHasRef;

        /// <summary>
        /// 将 Textures/wilde_sanye_portrait.png 按纹理分辨率设置采样（高清大图 >200px 用 Bilinear，经典像素用 Point），
        /// 并按原版 NPC 立绘的真实世界高度与锚点精确计算 PPU 注册进 SpriteDict.Instance.spriteDictionary，
        /// 保证三叶在柜台、伴随离场、集体归还、续约与员工管理手册 5 个场景尺寸 100% 统一。
        /// </summary>
        public static Sprite EnsureSanyePortraitRegistered()
        {
            try
            {
                var loadedMod = ModLoader.Mods.Find(m => m?.Manifest != null &&
                    string.Equals(m.Manifest.ID, ModEntry.ModId, StringComparison.OrdinalIgnoreCase));
                if (loadedMod == null || loadedMod.Textures == null) return _cachedSanyeSprite;

                if (!loadedMod.Textures.TryGetValue(SanyePortraitKey, out var tex) || tex == null)
                {
                    return _cachedSanyeSprite;
                }

                tex.filterMode = (tex.width > 200 || tex.height > 200) ? FilterMode.Bilinear : FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;

                Sprite refSprite = null;
                if (SpriteDict.Instance != null && SpriteDict.Instance.spriteDictionary != null)
                {
                    if (!SpriteDict.Instance.spriteDictionary.TryGetValue("femaleLower1", out refSprite) || refSprite == null)
                    {
                        foreach (var kv in SpriteDict.Instance.spriteDictionary)
                        {
                            if (kv.Value != null && kv.Key != null && kv.Key.StartsWith("femaleLower", StringComparison.OrdinalIgnoreCase))
                            {
                                refSprite = kv.Value;
                                break;
                            }
                        }
                    }
                }
                bool hasRef = refSprite != null && refSprite.bounds.size.y > 0.01f;

                if (_cachedSanyeSprite == null || _cachedSanyeSprite.texture != tex || (!_cachedSanyeHasRef && hasRef))
                {
                    float ppu = tex.height > 0 ? 100f * (tex.height / 211f) : 100f;
                    Vector2 pivot = new Vector2(0.5f, 0.5f);

                    if (hasRef)
                    {
                        ppu = tex.height / refSprite.bounds.size.y;
                        if (refSprite.rect.width > 0f && refSprite.rect.height > 0f)
                        {
                            pivot = new Vector2(
                                refSprite.pivot.x / refSprite.rect.width,
                                refSprite.pivot.y / refSprite.rect.height
                            );
                        }
                    }

                    _cachedSanyeSprite = Sprite.Create(
                        tex,
                        new Rect(0f, 0f, tex.width, tex.height),
                        pivot,
                        ppu,
                        0u,
                        SpriteMeshType.FullRect
                    );
                    _cachedSanyeSprite.name = SanyePortraitKey;
                    _cachedSanyeHasRef = hasRef;

                    if (WildeModSettings.DebugLogEnabled)
                    {
                        string refInfo = hasRef
                            ? $"ref={refSprite.name}({refSprite.rect.width:0}x{refSprite.rect.height:0}, refPPU={refSprite.pixelsPerUnit:0.##}, worldH={refSprite.bounds.size.y:0.##})"
                            : "ref=none";
                        Debug.Log($"[{ModEntry.ModDisplayName}] 已注册三叶专属立绘 '{SanyePortraitKey}' ({tex.width}x{tex.height}, PPU={ppu:0.##}, Pivot=({pivot.x:0.##},{pivot.y:0.##}), {refInfo})。");
                    }
                }

                if (_cachedSanyeSprite != null)
                {
                    if (SpriteDict.Instance != null && SpriteDict.Instance.spriteDictionary != null)
                    {
                        SpriteDict.Instance.spriteDictionary[SanyePortraitKey] = _cachedSanyeSprite;
                    }
                    if (loadedMod.PaperSprites != null)
                    {
                        loadedMod.PaperSprites[SanyePortraitKey] = _cachedSanyeSprite;
                    }
                }

                return _cachedSanyeSprite;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 注册三叶专属立绘警告: {ex.Message}");
                return _cachedSanyeSprite;
            }
        }

        /// <summary>
        /// 次日清晨检查：若已点亮「文化部人脉 1」且尚未发放启动物资包，自动发放全套启动物资
        /// </summary>
        public static void OnMorningCheckStarterPack()
        {
            if (!WildeTechTree.IsMinistry1Unlocked) return;

            var save = WildeSaveRepository.Current;
            if (!save.IsSystemUnlocked)
            {
                save.IsSystemUnlocked = true;
                WildeSaveRepository.MarkDirty();
            }

            if (!save.StarterPackGranted)
            {
                GrantStarterPack(showNotification: true);
            }
            else if (!save.CultivationGuideDelivered)
            {
                DeliverCultivationGuide(preferMainInventory: false);
            }
        }

        public static bool DeliverCultivationGuide(bool preferMainInventory = false)
        {
            var save = WildeSaveRepository.Current;
            if (save == null || save.CultivationGuideDelivered) return false;
            try
            {
                var emporium = EmporiumEntry.Instance;
                if (emporium == null) return false;

                var note = DirectoryMaster.Item("tutorial_page");
                if (note == null) return false;

                string title = WildeText.Get("wilde_cultivation_guide_title");
                string body = WildeText.JoinPipeForLabel(WildeText.Get("wilde_cultivation_guide_body"));
                string sig = WildeText.Get("wilde_cultivation_guide_sig");
                IntelHelper.InitTutorialPage(note, title, body, sig);
                note.name = title;
                ModHelper.SetItemOwnerShip(note, true);

                if (preferMainInventory)
                {
                    if (emporium.invElement != null) GraphUtils.EmporiumTryAdd(emporium.invElement, note);
                    if (note.parentInventory == null && emporium.backInvinvElement != null) GraphUtils.EmporiumTryAdd(emporium.backInvinvElement, note);
                    if (note.parentInventory == null) ModHelper.MoveItemToFrontCounter(note);
                }
                else
                {
                    if (emporium.backInvinvElement != null) GraphUtils.EmporiumTryAdd(emporium.backInvinvElement, note);
                    if (note.parentInventory == null && emporium.invElement != null) GraphUtils.EmporiumTryAdd(emporium.invElement, note);
                    if (note.parentInventory == null) ModHelper.MoveItemToFrontCounter(note);
                }

                if (note.parentInventory == null)
                {
                    note.Destroy();
                    return false;
                }

                save.CultivationGuideDelivered = true;
                WildeSaveRepository.MarkDirty();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 发放《员工培育手册》纸条异常: {ex.Message}");
                return false;
            }
        }

        private static int GetStarterNutritionPackCount()
        {
            var balance = WildeBalanceConfig.Current.LifeSupport;
            return (int)Math.Ceiling(Math.Max(0, balance.StarterPackTotalKcal) / (double)Math.Max(1, balance.HighEnergyPackKcal));
        }

        private static int SpawnStarterPackItems(bool preferMainInventory)
        {
            var ls = WildeBalanceConfig.Current.LifeSupport;
            int waterCount = Math.Max(0, ls.StarterWaterRationCount);
            int batteryKj = Math.Max(0, ls.StarterBatteryChargeKj);

            // 卫生与避孕耗材：原版避孕套×3、避孕药×3、牙膏×2、卫生纸×2
            var pack = new (string itemId, int count)[]
            {
                (WildeItemIds.NutrientDispenser, 1),
                (WildeItemIds.HighEnergyPack, GetStarterNutritionPackCount()),
                (WildeItemIds.VanillaWaterRation, waterCount),
                (WildeItemIds.EmployeeManual, 1),
                (WildeItemIds.ColorSign, 1),
                (WildeItemIds.VanillaPackCondom, 3),
                (WildeItemIds.VanillaBirthControlPill, 3),
                (WildeItemIds.VanillaToothpaste, 2),
                (WildeItemIds.VanillaToiletPaper, 2)
            };

            int spawned = 0;

            void PlaceStarterItem(GameItem item)
            {
                if (item == null) return;
                ModHelper.SetItemOwnerShip(item, true);
                if (preferMainInventory)
                {
                    if (EmporiumEntry.Instance != null && EmporiumEntry.Instance.invElement != null)
                    {
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, item);
                    }
                    if (item.parentInventory == null)
                    {
                        ModHelper.MoveItemToFrontCounter(item);
                    }
                }
                else
                {
                    ModHelper.MoveItemToFrontCounter(item);
                    if (item.parentInventory == null && EmporiumEntry.Instance != null && EmporiumEntry.Instance.invElement != null)
                    {
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, item);
                    }
                }
                spawned++;
            }

            foreach (var (itemId, count) in pack)
            {
                for (int i = 0; i < count; i++)
                {
                    try
                    {
                        var item = ModHelper.SpawnItem(itemId);
                        PlaceStarterItem(item);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[{ModEntry.ModDisplayName}] 发放启动物资 '{itemId}' 失败: {ex.Message}");
                    }
                }
            }

            // 额外附赠原版基础电池（默认 50 kJ），方便玩家首日直接驱动营养膏发放机
            if (batteryKj > 0)
            {
                try
                {
                    var battery = PreBuiltItemHelper.EnergyCredit(batteryKj);
                    PlaceStarterItem(battery);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[{ModEntry.ModDisplayName}] 发放启动电池失败: {ex.Message}");
                }
            }

            // 随启动物资同步发放通俗版《员工培育手册》引导纸条
            if (DeliverCultivationGuide(preferMainInventory))
            {
                spawned++;
            }

            return spawned;
        }

        /// <summary>
        /// 发放王尔德流派启动物资包（100% 对齐 DESIGN.md 第 2.2 节，附赠基础电池与原版水包）
        /// </summary>
        public static string GrantStarterPack(bool showNotification = true, bool force = false)
        {
            var save = WildeSaveRepository.Current;
            if (save.StarterPackGranted && !force)
            {
                return WildeText.JoinPipeForLog(WildeText.Get("wilde_starter_repeat_block"));
            }

            int spawned = SpawnStarterPackItems(preferMainInventory: false);
            var ls = WildeBalanceConfig.Current.LifeSupport;

            save.StarterPackGranted = true;
            save.IsSystemUnlocked = true;
            WildeSaveRepository.MarkDirty();
            WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId, force: true);

            string summary = WildeText.Get("wilde_starter_summary_log", spawned);
            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(summary, "#204523");
            }

            if (showNotification && CustomUIManager.Instance != null)
            {
                try
                {
                    var b = CustomUIManager.Window("wilde_starter_pack_notice", WildeText.Get("wilde_starter_window_title"), null)
                        .SetSize(540f, 280f)
                        .Center()
                        .SetDraggable(true)
                        .SetCloseOnEscape(true);

                    b.AddHeader(WildeText.Get("wilde_starter_window_header"));
                    b.AddLabel(WildeText.JoinPipeForLabel(WildeText.Get(
                        "wilde_starter_window_body",
                        ls.StarterBatteryChargeKj,
                        ls.StarterWaterRationCount,
                        GetStarterNutritionPackCount()
                    )));
                    if (StoreStation.GetDayCounter() <= 2 && !HasAdoptedSanye(WildeSaveRepository.Current))
                    {
                        b.AddSpace(8f);
                        b.AddLabel($"<color=#98FB98>{WildeText.JoinPipeForLabel(WildeText.Get("wilde_story_sanye_preview"))}</color>");
                    }
                    b.AddCloseButton(null, "btn_starter_ok");
                    b.Show();
                }
                catch { }
            }

            return summary;
        }

        /// <summary>
        /// 首次周二营业时，为已解锁人脉 1 的存档安排三叶来访。
        /// </summary>
        public static void OnGenerateCustomerVeryEarly(StoreClientManager manager)
        {
            if (manager == null) return;
            if (!WildeTechTree.IsMinistry1Unlocked) return;

            var save = WildeSaveRepository.Current;
            int day = StoreStation.GetDayCounter();
            if (!IsSanyeVisitDue(save, day) || save.SanyeQueuedDay == day) return;
            save.SanyeQueuedDay = day;

            // 预留外部角色包覆写钩子：若外部包接管了开局引导事件，则跳过默认三叶
            if (ModEntry.ExtensionRegistry != null && ModEntry.ExtensionRegistry.TryRunSanyeOpeningOverride())
            {
                save.SanyeSpawned = true;
                WildeSaveRepository.MarkDirty();
                return;
            }

            try
            {
                var client = CreateSanyeOpeningClient(save);
                manager.AddNextClient(client);
                if (!manager.clientStack.Contains(client))
                {
                    save.SanyeQueuedDay = 0;
                    return;
                }
                if (WildeModSettings.DebugLogEnabled)
                {
                    Debug.Log($"[{ModEntry.ModDisplayName}] 已将默认引导员工「三叶」注入今日队首强制来访队列。");
                }
            }
            catch (Exception ex)
            {
                save.SanyeQueuedDay = 0;
                Debug.LogError($"[{ModEntry.ModDisplayName}] 注入三叶开局顾客失败: {ex}");
            }
        }

        private static bool HasAdoptedSanye(WildeSaveState save) =>
            save.SanyeSpawned || save.Employees.ContainsKey(SanyeEmployeeId) ||
            save.SanyeRelicDropped || save.PendingSanyeRelicDelivery;

        private static bool IsSanyeVisitDue(WildeSaveState save, int day) =>
            save != null && save.SanyeNextVisitDay > 0 && day >= save.SanyeNextVisitDay && !HasAdoptedSanye(save);

        private static StoreClient CreateSanyeOpeningClient(WildeSaveState owner)
        {
            var customSprite = EnsureSanyePortraitRegistered();
            string sanyePortrait = customSprite != null ? SanyePortraitKey : string.Empty;
            if (string.IsNullOrEmpty(sanyePortrait))
            {
                try { sanyePortrait = SpriteDict.GetRandomLowerFemaleSpriteName(); } catch { }
            }

            var client = new StoreClient();
            client.identifier = SanyeClientId;
            client.AddTag(SanyeClientId);
            string sanyeName = WildeText.Get("wilde_sanye_name");
            client.displayName = sanyeName;
            client.realName = sanyeName;
            if (!string.IsNullOrEmpty(sanyePortrait))
            {
                client.spriteName = sanyePortrait;
                client.possibleSprites = new List<string> { sanyePortrait };
            }
            client.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            client.dismissable = false;
            client.nonShootable = true;
            client.isBargainAvailable = false;
            client.staysAfterFailedBargain = true;
            client.mainDialogue = BuildSanyeDialogue(owner, client, sanyePortrait);
            client.OnArrival = () =>
            {
                if (ReferenceEquals(owner, WildeSaveRepository.Current) && IsSanyeVisitDue(owner, StoreStation.GetDayCounter()))
                {
                    owner.SanyeHasMet = true;
                    WildeSaveRepository.MarkDirty();
                    return;
                }
                client.mainDialogue = null;
                DismissSanye(client);
            };
            client.CompleteClientCreation(true);
            return client;
        }

        private static Dialogue BuildSanyeDialogue(WildeSaveState owner, StoreClient client, string portrait)
        {
            int day = StoreStation.GetDayCounter();
            string speaker = WildeText.Get("wilde_sanye_name");
            // Old saves which deferred the visit already have a date beyond the first Tuesday.
            bool firstMeeting = !owner.SanyeHasMet && owner.SanyeNextVisitDay == 2;
            var opening = WildeText.BuildMultiSentenceDialogue(speaker, firstMeeting
                ? WildeText.Get("wilde_sanye_counter_dialogue") : WildeText.Get("wilde_sanye_return_greeting"));
            var last = WildeText.GetLastDialogueNode(opening);
            bool selected = false;
            bool IsCurrent() => ReferenceEquals(owner, WildeSaveRepository.Current) &&
                StoreStation.GetDayCounter() == day &&
                (client == null || PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint() == client);

            void AddResponse(string label, string reply, int nextDay)
            {
                bool chosen = false;
                var choice = new Dialogue().SetText("PLAYER", label);
                choice.NextDialogue().SetText(speaker, reply).SetEndAction(() =>
                {
                    if (!chosen || !IsCurrent()) return;
                    chosen = false;
                    DismissSanye(client);
                });
                last.AddChoice(DirectoryMaster.Item("$"), label, "", choice, () =>
                {
                    if (selected || !IsCurrent() || !IsSanyeVisitDue(owner, day)) return;
                    selected = chosen = true;
                    owner.SanyeHasMet = true;
                    if (nextDay < 0)
                    {
                        // Deliver at acceptance so saving or skipping the thank-you line cannot lose the file.
                        CompleteSanyeAdoption(null, portrait);
                    }
                    else
                    {
                        owner.SanyeNextVisitDay = nextDay;
                        WildeSaveRepository.MarkDirty();
                        WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId, force: true);
                    }
                });
            }

            AddResponse(WildeText.Get("wilde_story_sanye_accept"), WildeText.Get("wilde_sanye_reply_accept"), -1);
            AddResponse(WildeText.Get("wilde_sanye_later"), WildeText.Get("wilde_sanye_reply_later"), day + 7);
            AddResponse(WildeText.Get("wilde_sanye_decline"), WildeText.Get("wilde_sanye_reply_decline"), 0);
            return opening;
        }

        public static void ShowSanyeAdoptionDialog(StoreClient activeClient = null, string fixedPortraitKey = null)
        {
            var owner = WildeSaveRepository.Current;
            if (IsSanyeVisitDue(owner, StoreStation.GetDayCounter()) && DialogUIManager.Instance != null)
                DialogUIManager.Instance.StartDialogue(BuildSanyeDialogue(owner, activeClient, fixedPortraitKey));
        }

        private static void DismissSanye(StoreClient client)
        {
            if (client == null || !PlayerStore.HasInstance ||
                PlayerStore.Instance.currentClientInstance?.GetClientBlueprint() != client) return;
            client.tryInterceptDismiss = null;
            PlayerStore.Instance.DismissCurrentClient(true, true, true);
        }

        /// <summary>
        /// 完成三叶收留：生成绑定好的 2×3 “三叶”员工容器并送往前台
        /// </summary>
        public static GameItem CompleteSanyeAdoption(StoreClient activeClient = null, string portraitKey = null)
        {
            var save = WildeSaveRepository.Current;
            var bal = WildeBalanceConfig.Current;

            if (!IsSanyeVisitDue(save, StoreStation.GetDayCounter())) return null;
            var customSprite = EnsureSanyePortraitRegistered();
            string resolvedPortrait = customSprite != null ? SanyePortraitKey : (portraitKey ?? string.Empty);
            var sanye = new EmployeeContainerData
            {
                EmployeeId = SanyeEmployeeId,
                DisplayName = WildeText.Get("wilde_sanye_name"),
                PortraitKey = resolvedPortrait,
                CargoCategory = CargoCategory.Human,
                AppearanceBasePrice = bal.PricingAndEconomy.SanyeBaseDailyPrice,
                ContractDaysRemaining = -1, // 无限期
                IsNeverDefect = true,       // 0% 叛逃
                Satisfaction = bal.SatisfactionAndDefection.InitialSatisfactionSanye,
                HungerValue = 100,
                HydrationValue = 100,
                HasSentinelSyndrome = true,
                SentinelSafeDaysRemaining = Math.Max(1, bal.SentinelSyndrome.SafePeriodDays),
                SentinelIrreversibleDamage = 0f,
                Tags = new List<string> { "gentle", "tidy" }
            };

            var container = WildeEmployeeContainerService.SpawnEmployeeContainer(sanye, moveToFrontCounter: true);
            if (container == null)
            {
                save.Employees.Remove(SanyeEmployeeId);
                save.PriorityList.Remove(SanyeEmployeeId);
                save.SanyeQueuedDay = 0;
                DismissSanye(activeClient);
                return null;
            }
            // 三叶入职自带 1 支免疫宁（绿针），优先塞入其个人补给槽，满则兜底放到前台/仓库
            try
            {
                var greenNeedle = ModHelper.SpawnItem(WildeItemIds.VanillaImmunivaxInjector);
                if (greenNeedle != null)
                {
                    ModHelper.SetItemOwnerShip(greenNeedle, true);
                    if (!WildeEmployeeContainerService.TryPlaceItemInSupplySlot(container, greenNeedle))
                    {
                        ModHelper.MoveItemToFrontCounter(greenNeedle);
                        if (greenNeedle.parentInventory == null && EmporiumEntry.Instance?.invElement != null)
                        {
                            GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, greenNeedle);
                        }
                    }
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(container);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{ModEntry.ModDisplayName}] 发放三叶随身绿针警告: {ex.Message}");
            }
            save.SanyeSpawned = true;
            save.IsSystemUnlocked = true;
            WildeSaveRepository.MarkDirty();
            WildeSaveRepository.SaveToCurrentSave(ModEntry.ModId, force: true);

            DismissSanye(activeClient);

            if (PlayerStore.HasInstance)
            {
                PlayerStore.Instance.AddNightLog(WildeText.Get("wilde_sanye_accepted_log"), "#204523");
            }

            return container;
        }

        /// <summary>
        /// 每日结算：处理全员【哨兵崩溃综合征】（含容器内免疫宁自动打针兜底、不可逆损伤累计与病死掉落发夹）
        /// </summary>
        public static string ProcessDailySentinelSyndrome(bool forceOverdueForDebug = false)
        {
            var save = WildeSaveRepository.Current;
            var inStoreContainers = WildeLifeSupportService.ScanInStoreLivingEmployeeContainers();
            var logs = new List<string>();

            foreach (var kv in save.Employees)
            {
                var emp = kv.Value;
                if (emp == null || !emp.HasSentinelSyndrome || Api.EmployeeUnitAvailability.IsSuspended(emp)) continue;
                if (emp.VisualTier == EmployeeVisualTier.Grey_Dead) continue;
                // 外派中员工的哨兵综合征已在阶段一外派结算中处理，此处跳过避免双倍扣减安全期
                if (emp.IsDeployed && !forceOverdueForDebug) continue;

                if (forceOverdueForDebug)
                {
                    emp.SentinelSafeDaysRemaining = 0;
                }
                else
                {
                    emp.SentinelSafeDaysRemaining--;
                }

                inStoreContainers.TryGetValue(emp.EmployeeId, out var containerItem);

                if (emp.SentinelSafeDaysRemaining <= 0)
                {
                    // 自动打针兜底：无论是否解锁赤脚医生 1，只要容器槽位内放有免疫宁，超期当日自动自行注射并消耗
                    GameItem immunivax = FindImmunivaxInContainer(containerItem);
                    if (immunivax != null)
                    {
                        WildeEmployeeContainerService.RemoveConsumableAfterUse(immunivax);
                        emp.SentinelSafeDaysRemaining = Math.Max(1, WildeBalanceConfig.Current.SentinelSyndrome.SafePeriodDays);
                        emp.HealthConditions.Remove(HealthConditionType.SentinelSyndrome);
                        string msg = emp.SentinelIrreversibleDamage > 0.01f
                            ? WildeText.JoinPipeForLog(WildeText.Get("wilde_sanye_auto_inject_log", emp.SentinelIrreversibleDamage.ToString("0.#")))
                            : WildeText.Get("wilde_brief_sanye_inject");
                        logs.Add(msg);
                        if (!WildeHumanMod.Operations.WildeDailyBriefing.IsInNightlyPipeline && PlayerStore.HasInstance)
                            PlayerStore.Instance.AddNightLog($"{WildeText.Get("wilde_brief_prefix")} {msg}", "#204523");
                    }
                    else
                    {
                        if (!emp.HealthConditions.Contains(HealthConditionType.SentinelSyndrome))
                        {
                            emp.HealthConditions.Add(HealthConditionType.SentinelSyndrome);
                        }

                        emp.SentinelIrreversibleDamage = Mathf.Min(
                            SentinelLethalDamageThreshold,
                            emp.SentinelIrreversibleDamage + SentinelDailyIrreversibleDamage
                        );

                        if (emp.SentinelIrreversibleDamage >= SentinelLethalDamageThreshold)
                        {
                            emp.VisualTier = EmployeeVisualTier.Grey_Dead;
                            string deathMsg = WildeText.Get("wilde_brief_sentinel_dead", emp.DisplayName);
                            logs.Add(deathMsg);
                            if (!WildeHumanMod.Operations.WildeDailyBriefing.IsInNightlyPipeline && PlayerStore.HasInstance)
                                PlayerStore.Instance.AddNightLog($"{WildeText.Get("wilde_brief_prefix")} {deathMsg}", "#741E24");
                            DropSanyeRelicIfEligible(emp, containerItem);
                        }
                        else
                        {
                            string warnMsg = WildeText.Get(
                                "wilde_brief_sentinel_overdue",
                                emp.DisplayName,
                                emp.SentinelIrreversibleDamage.ToString("0.#"),
                                SentinelLethalDamageThreshold.ToString("0")
                            );
                            logs.Add(warnMsg);
                            if (!WildeHumanMod.Operations.WildeDailyBriefing.IsInNightlyPipeline && PlayerStore.HasInstance)
                                PlayerStore.Instance.AddNightLog($"{WildeText.Get("wilde_brief_prefix")} {warnMsg}", "#683813");
                        }
                    }
                }

                WildeEmployeeContainerService.RefreshVisualTier(emp);
                if (containerItem != null)
                {
                    WildeEmployeeContainerService.RefreshContainerLayoutAndVisuals(containerItem);
                }
            }

            WildeSaveRepository.MarkDirty();
            return logs.Count > 0 ? string.Join(" | ", logs) : WildeText.Get("wilde_sentinel_none");
        }

        private static GameItem FindImmunivaxInContainer(GameItem containerItem)
        {
            if (containerItem == null) return null;
            var inner = WildeEmployeeContainerService.GetAllInnerItems(containerItem);
            foreach (var it in inner)
            {
                if (it != null && it.identifier == WildeItemIds.VanillaImmunivaxInjector)
                {
                    return it;
                }
            }
            return null;
        }

        /// <summary>
        /// 三叶死亡或被玩家主动提前辞退时，掉落专属遗物【断了一叶的四叶草发夹】。
        /// - 若处于夜间结算管线内（其后原版 ClearFrontInv 会清空前台柜台），记账待次晨或读档投递；
        /// - 若处于日间主动辞退（ExecuteUnitExit 等），立即投递至主货架/后仓/前台。
        /// </summary>
        public static bool DropSanyeRelicIfEligible(EmployeeContainerData emp, GameItem containerOrBag = null)
        {
            if (emp == null || !string.Equals(emp.EmployeeId, SanyeEmployeeId, StringComparison.OrdinalIgnoreCase))
                return false;

            var save = WildeSaveRepository.Current;
            if (save.SanyeRelicDropped || save.PendingSanyeRelicDelivery) return false;

            save.PendingSanyeRelicDelivery = true;
            WildeSaveRepository.MarkDirty();

            if (WildeHumanMod.Operations.WildeDailyBriefing.IsInNightlyPipeline)
            {
                WildeHumanMod.Operations.WildeDailyBriefing.AddLine(WildeText.Get("wilde_brief_sanye_relic"));
                return true;
            }

            return DeliverSanyeRelicNow(save, showLog: true);
        }

        /// <summary>
        /// 次晨醒来或读档补发三叶遗物，并兼容修复「旧档三叶已死但夜间前台被原版 ClearFrontInv 清空」的缺件状态。
        /// </summary>
        public static void OnMorningCheckPendingSanyeRelic()
        {
            if (!WildeTechTree.IsMinistry1Unlocked) return;
            var save = WildeSaveRepository.Current;
            if (save == null) return;

            if (save.PendingSanyeRelicDelivery || (save.SanyeRelicDropped && !save.SanyeRelicDeliveryHealed))
            {
                if (IsPlayerHoldingSanyeRelic())
                {
                    CompleteSanyeRelicDelivery(save);
                    return;
                }
            }

            if (save.PendingSanyeRelicDelivery)
            {
                DeliverSanyeRelicNow(save, showLog: true);
                return;
            }

            if (save.SanyeRelicDropped && !save.SanyeRelicDeliveryHealed)
            {
                bool sanyeDead = save.Employees != null &&
                                 save.Employees.TryGetValue(SanyeEmployeeId, out var sanyeEmp) &&
                                 sanyeEmp != null &&
                                 sanyeEmp.VisualTier == EmployeeVisualTier.Grey_Dead;
                bool sanyeGone = save.SanyeSpawned &&
                                 (save.Employees == null || !save.Employees.ContainsKey(SanyeEmployeeId));
                if (sanyeDead || sanyeGone)
                {
                    save.PendingSanyeRelicDelivery = true;
                    WildeSaveRepository.MarkDirty();
                    DeliverSanyeRelicNow(save, showLog: true);
                }
            }
        }

        private static bool DeliverSanyeRelicNow(WildeSaveState save, bool showLog)
        {
            if (save == null) return false;
            GameItem relic = null;
            try
            {
                relic = ModHelper.SpawnItem(WildeItemIds.SanyeCloverHairpin);
                if (relic == null) return false;

                ModHelper.SetItemOwnerShip(relic, true);
                var store = EmporiumEntry.Instance;
                if (store == null ||
                    !(TryPlaceSanyeRelic(store.invElement, relic) ||
                      TryPlaceSanyeRelic(store.backInvinvElement, relic) ||
                      TryPlaceSanyeRelic(store.frontInvinvElement, relic)))
                {
                    return false;
                }

                CompleteSanyeRelicDelivery(save);

                if (showLog && PlayerStore.HasInstance)
                {
                    PlayerStore.Instance.AddNightLog(
                        WildeText.Get("wilde_brief_sanye_relic"),
                        "#204523"
                    );
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[{ModEntry.ModDisplayName}] 掉落三叶四叶草发夹失败: {ex.Message}");
                return false;
            }
            finally
            {
                if (relic != null && relic.parentInventory == null) relic.Destroy();
            }
        }

        private static bool TryPlaceSanyeRelic(GraphNodeStorage target, GameItem relic) =>
            target != null && GraphUtils.TryAcceptAll(target, relic) == 0 && relic.parentInventory != null;

        private static void CompleteSanyeRelicDelivery(WildeSaveState save)
        {
            save.SanyeRelicDropped = true;
            save.PendingSanyeRelicDelivery = false;
            save.SanyeRelicDeliveryHealed = true;
            WildeSaveRepository.MarkDirty();
        }

        /// <summary>
        /// 参照原版“幸运硬币”实现：扫描玩家全店/背包是否持有【断了一叶的四叶草发夹】
        /// </summary>
        public static bool IsPlayerHoldingSanyeRelic()
        {
            var found = WildeLifeSupportService.FindAllStoreItemsWithTag(WildeItemIds.TagSanyeRelic);
            return found != null && found.Count > 0;
        }

        /// <summary>
        /// 获取当前四叶草发夹提供的全局每日叛逃率减免（持有返回 0.01f，否则 0f）
        /// </summary>
        public static float GetGlobalRelicDefectionReduction()
        {
            return IsPlayerHoldingSanyeRelic()
                ? WildeBalanceConfig.Current.SatisfactionAndDefection.SanyeRelicDefectionReduction
                : 0f;
        }
    }
}
