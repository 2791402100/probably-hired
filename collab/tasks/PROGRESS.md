# 修复进度登记（PROGRESS）

> 开发 Agent 专用：每完成一项追加一行；复核结论由审查 Agent 回写 BOARD.md。
> 同步基线：`v0.9.7`（`config/wilde_balance.json v1.2.5`），`ScanProbe` 离线扫描：`methodsScanned=1046, capabilities=[], hardFlags=0, findings=0, REFUSED=False`。

| 任务ID | 状态 | 完成日期 | 备注（分支/验证方式/遗留） |
|---|---|---|---|
| T0-1 | done | 2026-11-25 | v0.9.5：`RemoveConsumableAfterUse` 关窗 + `Expel`/`Destroy` 独立 `try/catch` 隔离；v0.9.7 追加 `UnbindAndSafeDestroyContainer` 统一管理容器销毁与 `UiBindings` 清理 |
| T0-2 | deferred (by user) | 2026-11-25 | 用户拍板：假血/义乳及伪造售假拆穿处罚链整体归属 L2《皮条客》（L1 纯净通用底座不承载该业务，仅保留 `TagForgeryItem` 扩展识别位与 `ILaborDispatchApi` 价格/生命周期钩子） |
| T0-3 | done | 2026-11-25 | v0.9.5：`VanillaSecurityBridge.MarkAsHotStolenItem` 已改直调官方 `StolenHelper.SetHeat(item, 100)` |
| T1-1 | done | 2026-11-25 | v0.9.5：归还分批倒序 `AddNextClient` 保批 1→批 2 正序，常规业务与队尾续约改用 `AddClient`，确保「早归还 → 中段业务 → 队尾续约」 |
| T1-2 | done | 2026-11-25 | v0.9.5：`WildeEmployeeContainerService.BindExistingRow` 读档完整重建 `BtnUse1` / `BtnUse2` / `BtnUseBriefcase`；v0.9.7 实测日志验证使用按钮已生效 |
| T1-3 | deferred (by user) | 2026-11-25 | 用户明确指示：F9 后门开关（`WildeModSettings.DevMenuEnabled`）当前流程测试期间暂保持默认 `true`，待全部流程完工正式发布前由用户指令统一关闭 |
| T1-4 | done | 2026-11-25 | v0.9.5：新增静态 `typeof(PlayerStore)` `SaveGame` Prefix 实时落盘 `ModDataStore`；v0.9.7 同步前置 `PurgeCorruptedSoldElementEntries()` |
| T1-5 | done | 2026-11-25 | v0.9.5：`ILaborDispatchApi` 新增通用 `RegisterSpecialVendorBinding / GetSpecialVendorBinding`，`WildeSupplyAndVendorService` 接入 `"corpse_vendor"`，`submods/WildePimpR0` 已同步升级并通过 Release 0 警告编译 |
| T2-1 | done | 2026-11-25 | v0.9.5 重写 `DESIGN.md` 为 v2.0 现行定稿，v0.9.6/v0.9.7 持续同步（归还规则、开局流派、周一同行商、双态灯牌、贫穷者以物换契均已对齐） |
| T2-2 | done | 2026-11-25 | v0.9.5：已删除死键 `batch_return_trigger_count` 及过期注释 |
| T2-3 | done | 2026-11-25 | v0.9.5：统一改为纯配置驱动 `Math.Max(1, bal.BatchReturnMaxContainers)` |
| T2-4 | done | 2026-11-25 | v0.9.5：全部残余硬编码常数（压价、保底倍率、辞退天数除数、哨兵参数、物品单价等）迁入 `config/wilde_balance.json`；v0.9.6/v0.9.7 新增流派、灯牌、同行商与以物换契数值亦全量外置 |
| T2-5 | done | 2026-11-25 | v0.9.5：无发放机时夜间停止投喂，且 `HasValidPowerSource` 异常改 fail-closed |
| T2-6 | done | 2026-11-25 | v0.9.5：营养膏发放机已补齐 `MachineryHelper.InitMachinery(item, DailyPowerCost, false)` |
| T2-7 | skipped (by design) | 2026-11-25 | `PlasticBag` 已按用户要求取消设计、`EmployeeContainer` 为动态绑定实体容器，故 `AllModItemIds` 保持纯静态物品清单（避免刷出无绑定空壳容器） |
| T2-8 | done | 2026-11-25 | v0.9.5：在库叛逃改走 `SafeDestroyEmployeeContainer`；v0.9.7 全路径统一收口至 `WildeEmployeeContainerService.UnbindAndSafeDestroyContainer` |
| T2-9 | done | 2026-11-25 | v0.9.5：`WildeDailyBriefing.IsInNightlyPipeline` 区分日/夜通道，白天退场直写即时日志不丢 |
| T2-10 | done | 2026-11-25 | v0.9.5：夜间管线内维生/哨兵摘要仅走简报通道，消除双份刷屏 |
| T2-11 | done | 2026-11-25 | v0.9.5：`ClearSessionCaches` 重置 `TagDisplayNames` 至 L1 内置基础池；v0.9.7 同步清理以物换契会话表 |
| T2-12 | done | 2026-11-25 | v0.9.5：坏档解析失败前先备份 `wilde_state.corrupt.bak` |
| T2-13 | done | 2026-11-25 | v0.9.5：`WildeEmployeeManualUI` 子 Mod 页签构建加 `try/finally` 保证 `BeginTab` / `End` 栈严格闭合 |
| T2-14 | deferred (to UI/L2) | 2026-11-25 | `UiRouteMode` 已在枚举与设计文档标注排期：随 `DECISIONS.md` #4 员工档案 UI 区块槽与 L2/L3 改造体面板同批接线 |
| B0 + Tag池 | done | 2026-11-26 | v0.9.8：`WildeText.cs` + `wilde_tags.json v1.0.0`（13 Tag 含 3 纯负面 + 三必选议价/合法性字段）+ `zh.csv/en.csv`（106 键全绿）+ 雇主多句阵营台词挂钩 + 孤儿 Tag 清扫 + `L2_TAG_MAPPING.md`；`ScanProbe` 1169 方法 `REFUSED=False` |
| B1 物品对齐 + 对话库/Persona/革命军 | done | 2026-11-26 | v0.9.9：直导 `DIALOGUE_CORPUS_zh.csv`（258 键）+ `ITEM_CORPUS_zh.md` v3 冻结五件 + 补齐其余四件与 Tooltip 模板共 328 键双语 CSV；实装革命军阵营（`wilde_tags.json v1.1.0`）与六档 Persona 槽位拼凑引擎；全 9 种 Mod 物品弹窗对齐原版 6 段结构/色板/进度条并支持读档自动洗牌旧物品文本；`ScanProbe` 1165 方法 `REFUSED=False` |
| B2 职业雇佣者 + 平板绿红迁移 + 对症拒收 | done | 2026-11-26 | v0.9.11：`wilde_occupations.json`（23 职业表现层 + Tag 倾向偏置，不新增价格轴）+ 原版 `GunRequirementRow` 实时逐行绿红迁移（置顶种族行 + 五条独立拒绝行 + 喜好/厌恶/状态富文本上色）+ `wilde_reject_*` 按红行择句；388 键全绿、`ScanProbe` 1210 方法 `REFUSED=False` |
| B2.5 平板显色统一 + 职业服装纠偏 + VENDOR_CHANNELS 渠道落地 | done | 2026-11-26 | v0.9.13：平板正/负 Tag 统一“未触发黑字/偏好绿字/厌恶红字”；`wilde_occupations.json v1.1.0` 迁水培农场主/星际客厨师回下层并全职业挂接原版专属服装池；落地 `VENDOR_CHANNELS` 疲惫清 8000 咖啡因双轨合成 + 新物品「疲惫轻」（降饱和贴图+白名单禁派遣+化学扫描兼容）+ 同行商固定 3 瓶/小偷夹带彩蛋 + Dr. Jackson 官方钩子铺货营养机；394 键全绿、`ScanProbe` 1222 方法 `REFUSED=False` |
| L1-2B 订单条件模板（L1 `v0.9.37`） | 待实测 | 2026-11-30 | 原生劳务单 1 维度 + N-1 互斥去重特质；多条件只硬查维度，特质未命中中性；厌恶照旧，L2 共享入口保持旧语义。Release 0 警告 0 错误；904 键 `AUDIT PASS`；已部署，SHA256 `53668B679EB8AF77ECC6F78FABF22DA114B65FC9C3739F72D1BEBC07715079F3`；ScanProbe `methodsScanned=1821, capabilities=[], hardFlags=0, findings=0, REFUSED=False`，另有 2 条与基线相同的 Toast 提示。 |

## 2026-12-01 DECISIONS #27 三叶遗物投递复核修复

- 代码完成。按主货架、后仓、前台查找空位，确认实际放入后才清空待投递标记；三处都无位时销毁未落位的临时物品，保留次晨或读档重试，并兼容旧档补发。
- **L1 `v0.9.39`**（源码 `cae1956`）：Release Rebuild 0 警告 0 错误，905 键文本审计通过。待部署包 ScanProbe `methodsScanned=1829, pendingCount=2, hardFlags=0, findings=0, REFUSED=False`，两条提示均为基线 Toast。DLL SHA-256 `983ADD2904CCB97BB7FC099EF58BF49ED950A34E3021568D96FC6EFCA6812E9C`。
- 待部署包位于 `E:\AI\Antigravitymod\decisions27-v0.9.39-v0.8.4`，DLL 与本地 Release 逐字节一致。本会话写入 F 盘测试目录被拒绝。F 盘仍为 L1 `v0.9.38` / L2 `v0.8.3`，当前两份扫描结果仅对应待部署包。部署后需按下列哈希复核实装并进入实机复测。

## 2026-12-01 H1–H7 工程整理

- Wave A 完成集合与配置工具、存档键、状态台账、审计 v4、Harmony 台账及已确认的无调用项清理。
- Wave B 完成四个 L1 类型的职责拆分及两个入口的内部拆解。
- L1 v0.9.39，构建提交 304cb32e896b0007ff8a9943a4ceb5884d08e07e，DLL SHA-256 8434285F1BD820F1319DD2AEFEDD0ECE921829CAF1BB1AAE62A6C9D50ADACB78。ScanProbe 1854 方法，2 条既有 Toast 提示，文本 905 键。
- L2 v0.8.4，构建提交 b7bdbeea5c497a5a4639d523336d8e8e9a2889a0，DLL SHA-256 B10ECFB34DA4E086B043CC3F7FA696F016B849E53AEE4667B771D7A5DCAE6937。ScanProbe 1300 方法，0 提示，文本 478 键。
- 双波回执见 BOARD.md。最终待部署包 E:\AI\Antigravitymod\hygiene-wave-B，双构建、文本和扫描通过，待游戏内复测。
