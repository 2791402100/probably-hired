# WildeHumanMod（L1 融合框架）修复任务书

> 依据：v0.9.4 全量代码审查（官方 ModScanner 裁决 REFUSED=False，916 方法零拒绝；5 路代理对照反编译原版逐行审读，高危项已人工复核取证）。
> 通用约定：**所有新增数值一律进 `config/wilde_balance.json`，禁止硬编码**；改动后 `dotnet build -c Release` 零错误零新警告；行为语义不明的项按"设计文档现行文本"执行，文档与代码冲突时先改文档再改码（见 T2-1）。
> 完成判定见文末「验收流程」。

---

## P0 · 必修（L2 开工前必须完成）

### T0-1 夜间路径消耗品可无限复用（高危·已取证）
- **位置**：`src/Employees/WildeEmployeeContainerService.cs:981-995`（`RemoveConsumableAfterUse`）
- **问题**：`Expel` 与 `Destroy` 共用一个 try/catch，且 `Expel` 前未关闭 `contentWindow`。夜间自动吞粮、哨兵自动打针（`WildeLifeSupportService.cs:582、893`）经此路径时容器窗口未渲染，`Expel` 可在 `TreeNodeRender.SetParent` 抛 NRE（DEV_NOTES 坑点16 已记录此失效模式），异常后 `Destroy` 被跳过——食物/免疫宁留在槽内可再次消耗。
- **修法**：参照同文件已有的安全销毁范式（`SafeDestroyEmployeeContainer`）——先 `consumable.contentWindow?.Hide()`（若有），`Expel` 与 `Destroy` 各自独立 try/catch；任一失败仅 Debug.LogWarning，不吞整段。
- **验收**：构造夜间自动消耗场景（窗口关闭状态下吞粮/打针各一次）：物品从槽位消失且不可再次使用；Player.log 无 NRE。

### T0-2 伪造品售假处罚链缺失（设计阶段一步5 + §5.2 失约）
- **位置**：`src/Operations/WildePricingAndDeploymentService.cs:372-394`（`SettleDeployedConsumablesAndForgery`）
- **问题**：仅清除 4 种原版耗材快照；一次性伪造品 Tag 归来不清除；`wilde_balance.json` 的 `forgery_exposure_chance` / `forgery_exposure_reputation_penalty` 两个键从未被读取——纸条、声望、犯罪额度处罚整体不存在。
- **修法**：按 DESIGN.md 阶段一步5 补全：归还结算时清除全部伪造 Tag（无论是否被拆穿）；按 `forgery_exposure_chance` 掷"被拆穿"判定，命中则走原版售假流程（纸条 + `VanillaSecurityBridge.ModFactionReputation` 负值 + 受害金额达阈值时 `CommitCrime("FRAUD", amount)`），两个配置键全部接入。
- **验收**：带伪造品外派归来：Tag 清除；命中拆穿时收到纸条、声望下降、高额时犯罪额度增加；两个配置键改值后行为随之变化。

### T0-3 赃物标记打错标签（L2 谋杀芯片的地雷）
- **位置**：`src/Api/VanillaSecurityBridge.cs:90-99`（`MarkAsHotStolenItem`）
- **问题**：打的标签是 `"STOLEN"` / `"HEAT"`，原版是 `STOLEN_TAG` / `STOLEN_VALUE_INT`（`StolenHelper.SetHeat`）。当前无人调用（潜伏），但 L2 盗窃/谋杀芯片的"100% 热度赃物"全依赖它——照现状调用后原版搜查认不出、夜间热度不衰减。
- **修法**：改直调 `StolenHelper.SetHeat(item, 100)`；保留方法外壳（L2 API 面不变）。
- **验收**：对任意物品调用后：`IsTag(StolenHelper.STOLEN_TAG)` 为真、热度 100、次夜 `UpdateStolenItem` 正常衰减、治安官搜查可识别。

---

## P1 · 应修（不阻塞，尽快排期）

### T1-1 归还/续约注入顺序与设计颠倒
- **位置**：`src/Operations/WildeClientOperationsService.cs:245（归还）、:271/:277（雇主/签约）、:296（续约）`
- **问题**：全部用 `AddNextClient`（队首插入）。同日三类齐全时接待顺序实为 续约→雇主→归还，与设计"早上队首归还→末尾队尾续约"完全相反；归还多批次时后批先接待（批序倒置）。
- **修法**：归还保持队首（多批次按批序依次入队首，即倒序插入或先入尾再整体前插）；雇主/签约客按常规队列追加；续约改 `AddClient`（队尾）。以设计文本为准绳。
- **验收**：同日构造 归还2批+雇主1+续约1，观察接待顺序 = 归还批1→归还批2→雇主→续约。

### T1-2 读档后"使用"按钮失效
- **位置**：`src/Employees/WildeEmployeeContainerService.cs:227-257`（`BindExistingRow`）
- **问题**：读档重挂面板时不重挂 `BtnUse1/BtnUse2/Briefcase` 缓存（保持 null）——"使用当前药物/用品"按钮失效且文案不再刷新；坑点9 的按钮半边缺失（发放机侧 `SetContent` 重建是正确对照）。
- **修法**：按发放机同款范式在重挂时重建按钮控件并更新缓存与文案（含赤脚医生1未解锁时的置灰逻辑）。
- **验收**：存档→读档→打开容器窗口：使用按钮可见、可点、生效、有次数上限反馈。

### T1-3 F9 后门默认开启（发布风险）
- **位置**：`src/Config/WildeModSettings.cs:10` 附近（dev menu 默认值 `?? true`）
- **问题**：发布版玩家默认拥有刷信用点/刷员工后门。
- **修法**：默认改 false；或仅在存在官方 `dev.txt`/开发者模式时默认 true。Mod 设置面板开关保留。
- **验收**：全新环境（无 dev.txt、无既有配置）启动：F9 无后门；面板开启后可用。

### T1-4 存档时机稀疏，日内手动存档固化陈旧数据
- **位置**：`src/ModEntry.cs:192/199/269/274`（仅日循环节点写档）
- **问题**：日内外派成交/用药后玩家手动存档（如 F5ForceSave 类 MOD 触发 `PlayerStore.SaveGame`），modData 保持陈旧；重读后与原版世界物品态脱节（仅外派孤儿可自愈）。
- **修法**：Harmony postfix `PlayerStore.SaveGame`（全静态 `typeof(PlayerStore)` 字面量，符合 ModScanner v4 规则）追加 `WildeSaveRepository.SaveToCurrentSave`；保留原日循环节点写档。
- **验收**：日内完成一次外派成交→立即手动存档→重读：外派记录、员工状态与存档时刻一致。

### T1-5 L2 种子 API 漂移 + VendorBinding 失约
- **位置**：`src/Api/WildeExtensionApi.cs:22-27`（v2.0.0 已删 `RegisterIllicitVendor/GetActiveIllicitVendorId`）；`submods/WildePimpR0/src/ModEntry.cs:21`（仍调用旧 API）；DESIGN.md §1（VendorBinding 承诺"默认绑屠夫、子 Mod 可切换"）
- **问题**：R0 壳按现行 L1 编译/运行必挂；且暗街商人替换绑定只在种子里，现行 L1 未留钩子。
- **修法**：① 在现行 L1 落地 VendorBinding：`RegisterIllicitVendor(ownerModId, vendorId)` / `GetActiveIllicitVendorId()`，默认 `wanted2`（屠夫），绑定后非法池（假血/义乳等 L2 内容）与死亡容器收购权限随绑定切换；② 以现行 API 重写 R0 壳（Prerequisites 已正确），作为 L2 依赖链冒烟测试。
- **验收**：R0 壳能编译、激活、运行（LookUp 到 `wilde_extension_api` + `labor_dispatch_api`）；手动注册一个假 vendorId 后屠夫/新商人的池行为切换。

---

## P2 · 卫生项与杂项（随手清，可并入上述工单）

1. **T2-1 文档更新**：DESIGN.md「阶段四」归还段改写为现行规则：**超过 1 人即集中归还、每批最多 3 人（5 人 = 3+2 批）、1 人单独归还**；同步修正「每批最多合并 5 个容器 / batch_return_trigger_count」旧文本。人脉2 节点描述统一为"玩具槽"。
2. **T2-2 死键清理**：`batch_return_trigger_count`（config + `WildeBalanceConfig.cs:351`）无阈值语义，删除；`WildeNativeTradePatches.cs:19/:148` 注释与日志仍称"屠夫暗街货架"（已剥离至 L2），修正；`WildeItemRegistry.cs:285` 注释"12 种"与实际件数修正。
3. **T2-3 批上限双保险二选一**：`Math.Min(3, bal.BatchReturnMaxContainers)`（:239 与 :1243 两处）——推荐改纯配置驱动 `Math.Max(1, bal.BatchReturnMaxContainers)`（配置现值 3 即设计值），删除代码常数 3；若坚持铁律则删配置键。两处保持一致。
4. **T2-4 硬编码残留入 config**：`WildePricingAndDeploymentService.cs:134/139/143`（-0.15f×2、0.25f 下限）、`:724`（辞退 Lerp 除数 14f）、`WildeStarterAndSanyeService.cs:22-23 及 :318/:392/:458`（哨兵日损伤 15/阈值 100/安全期 7）、`WildeItemRegistry.cs:69`（perPack 1000 与 ÷3）、物品单价 80/120/10/45/260、":115" 的 "Lv.3" 文案——全部移入 `wilde_balance.json` 新增分组（建议 `hardcode_migration` 节，键名语义化）。
5. **T2-5 无发放机仍供能**：`WildeLifeSupportService.cs:842-845` 无发放机时 `return true` 继续投喂，与"需通电才可投放"注释矛盾——改为无机器即不投喂（挨饿走既有逻辑）；同文件 `:366-370` `HasValidPowerSource` 异常时 `return true` 改 fail-closed，与 `TryConsumePower` 对齐。
6. **T2-6 发放机未走原版机器注册**：`WildeLifeSupportService.cs:157` 缺 `MachineryHelper.InitMachinery`（`MACHINERY_DRAWN_POWER_BASE` / `is_machinery_powered` / `SetType("machinery")` / `IMPORTANT_TAG`），原版充电路径可能漏识别——补齐（耗电值从 config 读）。
7. **T2-7 F9 刷物清单不全**：`WildeItemIds.cs:42` `AllModItemIds` 漏 `EmployeeContainer` 与 `PlasticBag`——补齐并核对实际注册件数。
8. **T2-8 在库叛逃绕过安全销毁**：`WildePricingAndDeploymentService.cs:679-683` 直接 `Expel+Destroy`，改走 `SafeDestroyEmployeeContainer`（防坑点16 同款 NRE）。
9. **T2-9 白天退场简报丢失**：`:535` `ExecuteUnitExit` 白天调用 `Briefing.AddLine`，条目被次夜 `BeginNightlyReport` 清空——白天条目改为即时 `PlayerStore.AddNightLog` 直写，或入独立日间队列在当夜聚合前先冲刷。
10. **T2-10 双份夜日志去重**：维生/哨兵汇总既进简报又直连 `AddNightLog`——统一只走简报通道。
11. **T2-11 static 缓存清理补漏**：`WildeClientOperationsService.cs:104` `TagDisplayNames` 未随 `ClearSessionCaches` 清空——补清（坑点14 字面合规）。
12. **T2-12 损坏 JSON 抢救**：`WildeSaveRepository.cs:67` 解析失败回退空白态后，`ModEntry.cs:239` 会立即用空白覆写旧档——先在 ModData 目录留 `wilde_state.corrupt.bak` 备份再落空白。
13. **T2-13 手册子页签异常栈平衡**：`WildeEmployeeManualUI.cs:121-124` 子 Mod `buildTab` 中途异常时 `BeginTab` 无 `End` 配对——catch 内补 `End()` 或改"先离屏构建、成功再挂载"。
14. **T2-14 UiRouteMode 接线或推迟**：`LaborDispatchInterfaces.cs:15-20` 枚举零接线——本任务书范围内至少接"手册单位详情 → 人类面板/原版机器窗口"跳转；若排期不下，明确标注"推迟至 L2"并在枚举注释声明。

---

## 验收流程（每完成一批跑一次）

1. `dotnet build -c Release`：零错误、零新增警告；
2. 官方扫描器复扫（游戏内 F8 输入 `mod-scan wilde_human_mod`，或用离线探针）——维持 REFUSED=False、hardFlags=0；
3. 场景手测清单：
   - 夜间自动吞粮/打针各一次（T0-1）；
   - 带伪造品外派一单至归还（T0-2）；
   - `MarkAsHotStolenItem` 造一件赃物过一夜（T0-3）；
   - 同日 归还2批+雇主+续约 的接待顺序（T1-1）；
   - 存档→读档→使用按钮（T1-2）；
   - 日内成交→手动存档→重读（T1-4）；
   - R0 壳激活运行（T1-5）。
4. 回归确认：三叶开局事件、哨兵注射 `Min(14,before+7)`、批量归还 5=3+2、孤儿外派自愈、热拔插降级——行为不劣化。

> 优先级：T0-1/2/3 → T1-1/2/3/4/5 → T2 任意顺序。T1-3 与 T2-4 建议同一批做（都在配置层）。
