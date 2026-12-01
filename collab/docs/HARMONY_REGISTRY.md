# Harmony 补丁台账

注册源为 src/Operations/WildeNativeTradePatches.cs。表中 Normal 指 Harmony 默认优先级或显式 Normal。U1 为本层 ModEntry.OnDisable → WildeNativeTradePatches.Uninstall → UnpatchAll(HarmonyId)。原版目标缺失时注册跳过。

| Owner | Target | 补丁 | Priority | 理由 | 卸载 |
|---|---|---|---|---|---|
| wilde_human_mod.native_trade_patches | NegociationUIManager.BuildInfoBlock(StoreClient) | Postfix BuildInfoBlock_Postfix | Normal | 构建 L1 交易要求与报价明细 | U1 |
| wilde_human_mod.native_trade_patches | NegociationUIManager.GetNotBuyingReason(GameItem) | Postfix GetNotBuyingReason_Postfix | Normal | 显示 L1 实际拒收原因 | U1 |
| wilde_human_mod.native_trade_patches | NegociationUIManager.GetFinalOfferValue(GameItem) | Postfix GetFinalOfferValue_Postfix | Normal | 接入外派最终报价 | U1 |
| wilde_human_mod.native_trade_patches | StoreClient.IsClientRefusingItem(GameItem, bool) | Postfix IsClientRefusingItem_Postfix | Normal | 使用员工箱交易的拒收规则 | U1 |
| wilde_human_mod.native_trade_patches | StoreClient.IsClientBuyingThisItem(GameItem) | Postfix IsClientBuyingThisItem_Postfix | Normal | 使用员工箱交易的接收规则 | U1 |
| wilde_human_mod.native_trade_patches | StoreClient.IsClientBuyingThisItem(GameItem, bool) | Postfix IsClientBuyingThisItem_Postfix | Normal | 使用员工箱交易的接收规则 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.CanSellThisItem(GameItem, bool) | Postfix CanSellThisItem_Postfix | Normal | 应用员工箱的出售资格 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.TryReinspectBeforeSale(GameItem) | Prefix TryReinspectBeforeSale_Prefix | Normal | 隔离复检时的随身物 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.PerformOnSoldCheck(GameItem, StoreClient) | Prefix PerformOnSoldCheck_Prefix | Normal | 保持违禁计罪与隔离一致 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.AddedItemToClientArea(GameItem) | Postfix AddedItemToClientArea_Postfix | Normal | 登记台面顺位 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.RemovedItemToClientArea(GameItem) | Postfix RemovedItemToClientArea_Postfix | Normal | 清除台面顺位和报价 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.OnItemsSold(List<GameItem>) | Postfix OnItemsSold_Postfix | Normal | 多件交易交付兜底 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.RefreshCounterItem() | Postfix RefreshCounterItem_Postfix | Normal | 原版议价变更后刷新台面报价 | U1 |
| wilde_human_mod.native_trade_patches | StoreBell.RingBell() | Prefix StoreBell_RingBell_Prefix, Postfix StoreBell_RingBell_Postfix | Normal | 清理空闲呼客锁并同步离场 | U1 |
| wilde_human_mod.native_trade_patches | StoreDismissButton.OnClick() | Prefix StoreDismissButton_OnClick_Prefix | Normal | 兼容调试客户遣散 | U1 |
| wilde_human_mod.native_trade_patches | StoreDismissButton.ShouldRequireHold() | Prefix StoreDismissButton_ShouldRequireHold_Prefix | Normal | 兼容调试客户的长按门控 | U1 |
| wilde_human_mod.native_trade_patches | GameItem.GetCurrentValue(bool, bool, bool, bool, long) | Postfix GetCurrentValue_Postfix | Normal | 覆盖员工相关物品的当前报价 | U1 |
| wilde_human_mod.native_trade_patches | GameItem.GetNegociatedValue() | Postfix GetNegociatedValue_Postfix | Normal | 覆盖员工相关物品的协商价 | U1 |
| wilde_human_mod.native_trade_patches | StoreClientListSupplier.AddScavFoodStock() | Postfix AddRegularFoodStock_Postfix | Normal | 接入常规食品供货 | U1 |
| wilde_human_mod.native_trade_patches | StoreClientListSupplier.AddScavHouseholdStock() | Postfix AddRegularHouseholdStock_Postfix | Normal | 接入常规日用品供货 | U1 |
| wilde_human_mod.native_trade_patches | StoreClientListSupplier.AddThiefHouseholdStock() | Postfix AddRegularHouseholdStock_Postfix | Normal | 接入小偷日用品供货 | U1 |
| wilde_human_mod.native_trade_patches | StoreClientListSupplier.AddScavMedStock() | Postfix AddRegularMedStock_Postfix | Normal | 接入常规医药供货 | U1 |
| wilde_human_mod.native_trade_patches | StoreClientListSupplier.AddThiefMedStock() | Postfix AddThiefMedStock_Postfix | Normal | 接入小偷医药供货 | U1 |
| wilde_human_mod.native_trade_patches | StoreUIManager.QueueClientLeaveAnimation(bool) | Prefix QueueClientLeaveAnimation_Prefix | Normal | 同步伴随角色退场 | U1 |
| wilde_human_mod.native_trade_patches | StoreUIManager.ClearArrestState() | Postfix ClearArrestState_Postfix | Normal | 清理伴随动画状态 | U1 |
| wilde_human_mod.native_trade_patches | ModuleHelper.CanElectronicPartTarget(GameItem, GameItem) | Postfix CanElectronicPartTarget_Postfix | Normal | 允许电子元件选中发放机 | U1 |
| wilde_human_mod.native_trade_patches | ReactorHelper.Upgrade(GameItem, GameItem) | Postfix ReactorUpgrade_Postfix | Normal | 接入发放机扩容效果 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.SaveGame() | Prefix SaveGame_Prefix | Normal | 原版保存前写入 ModData | U1 |
| wilde_human_mod.native_trade_patches | SoldItem.TrackItem(GameItem, StoreClient, int) | Prefix SoldItem_TrackItem_Prefix | Normal | 防止员工容器进入原版已售区 | U1 |
| wilde_human_mod.native_trade_patches | BarterOfferList.CreateBarterFoodMultiOffer() | Postfix CreateBarterFoodMultiOffer_Postfix | Normal | 接入以物换契选项 | U1 |
| wilde_human_mod.native_trade_patches | PlayerStore.AcceptBarter() | Prefix AcceptBarter_Prefix, Postfix AcceptBarter_Postfix | Normal | 接受换契后的登记与收尾 | U1 |
| wilde_human_mod.native_trade_patches | TypeHelper.GetTypeDisplayName(string) | Postfix GetTypeDisplayName_Postfix | Normal | 显示档案箱单位类型 | U1 |
| wilde_human_mod.native_trade_patches | ChemicalProductHelper.GradeProduct(GameItem) | Postfix GradeProduct_Postfix | Normal | 按原版配方结果选择产品档位 | U1 |
| wilde_human_mod.native_trade_patches | ItemTooltipHandler.OnEventUpdate() | Prefix ItemTooltipHandler_OnEventUpdate_Prefix | Normal | 提示显示期抑制覆盖 | U1 |
| wilde_human_mod.native_trade_patches | ItemTooltipHandler.OnEventReset() | Prefix ItemTooltipHandler_OnEventReset_Prefix | Normal | 提示显示期抑制清空 | U1 |

BuildInfoBlock 的 Normal 位于 L2 的 High 限制行和 Low 风险行之间。WildeTechTree.cs 另声明 PlayerStore.GetRentValue 的 HarmonyPatch 特性，默认 Normal，理由是合并宿舍周租。工程内未发现该特性的主动安装或专属卸载路径，故未将它归入 U1 运行时注册清单。
