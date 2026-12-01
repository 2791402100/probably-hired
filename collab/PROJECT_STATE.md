# 工程现状快照（PROJECT_STATE）

> 维护约定：重大状态变化时整文件更新，并在 BOARD.md 留一条变更记录。
> 最后更新：2026-11-26（由开发 Agent 同步更新至 v0.9.8）

## 2026-12-01 H1–H7 · 静态验证完成，待实机复测

Git 前置基线标签为 pre-h1-h7，实施分支为 hygiene-h1-h7。最终待部署包位于 E:\AI\Antigravitymod\hygiene-wave-B，源码与包的对应关系以下列构建提交为准，后续文档提交不作为二进制来源。

- L1 v0.9.39，构建提交 304cb32e896b0007ff8a9943a4ceb5884d08e07e，DLL SHA-256 8434285F1BD820F1319DD2AEFEDD0ECE921829CAF1BB1AAE62A6C9D50ADACB78。ScanProbe 1854 方法，2 条既有 Toast 提示，文本 905 键。
- L2 v0.8.4，构建提交 b7bdbeea5c497a5a4639d523336d8e8e9a2889a0，DLL SHA-256 B10ECFB34DA4E086B043CC3F7FA696F016B849E53AEE4667B771D7A5DCAE6937。ScanProbe 1300 方法，0 提示，文本 478 键。

两仓在提交后按 L1 → L2 清洁重建（0 警告、0 错误），v4 文本审计双 PASS，ScanProbe 双端 hardFlags=0、findings=0、REFUSED=False。版本、平衡配置和存档键值保持原样。游戏目录部署与招募 → 外派 → 归还 → 夜结算的实机冒烟待完成。

## 2026-12-01 DECISIONS #27 修复批 · 本批待部署

待部署包位于 `E:\AI\Antigravitymod\decisions27-v0.9.39-v0.8.4`，DLL 与本地 Release 逐字节一致。本会话写入 F 盘测试目录被拒绝。F 盘仍为 L1 `v0.9.38` / L2 `v0.8.3`，当前两份扫描结果仅对应待部署包。部署后需按下列哈希复核实装并进入实机复测。

- **L1 `v0.9.39`**（源码 `cae1956`）：Release Rebuild 0 警告 0 错误，905 键文本审计通过。待部署包 ScanProbe `methodsScanned=1829, pendingCount=2, hardFlags=0, findings=0, REFUSED=False`，两条提示均为基线 Toast。DLL SHA-256 `983ADD2904CCB97BB7FC099EF58BF49ED950A34E3021568D96FC6EFCA6812E9C`。

## 1. 工程定位与层级

- **本工程（`E:\AI\Antigravitymod\wildehumanmod`）= 系列 L1「新原版构架」**：WildeHumanMod《劳务派遣 / Human Resources》，ID `wilde_human_mod`。已融合原审查侧 L1 架构（四组挂载接口 + 内容池 + 通用特殊商人绑定接口），L1 核心玩法与完整游戏流程闭环已就绪。
- 下游规划：**L2《可能是皮条客》**（暗街业务基础层，含性癖档案池/假血义乳售假链/性别区分/街声/夜班/老主顾…）→ **L3《可能是伪人和性偶》**（双轨改造体/性偶）。当前 L2 仅有 R0 依赖验证壳（`submods/WildePimpR0`，ID `wilde_pimp_r0_probe`，Prerequisites 指向本工程，已与现行 API 对齐并零警告编译通过）。
- 系列命名约定：工坊显示名可走《可能是X》梗；**mod id 保持 ASCII 稳定**（现有：`wilde_human_mod` / `wilde_pimp_r0_probe`；建议 L2 正式版 `probably_pimp`、L3 自定）。

## 2. 版本与验证状态（v0.9.8 · `wilde_balance.json v1.2.6` · `wilde_tags.json v1.0.0`）

- **官方 ModScanner 离线探针复扫（2026-11-26 实测）**：`id=wilde_human_mod v0.9.8`，`methodsScanned=1169`，`error=-`，`capabilities=[]`，`pendingCount=0`，`hardFlags=0`，`findings=0`，**`REFUSED=False`**。
- **v0.9.8（Step 1：B0 本地化基建 + 系列级核心议价 Tag 池 + 双语基线）**：
  1. 新增 `src/Text/WildeText.cs` + `Localization/zh.csv`（106 键）+ `Localization/en.csv`（106 键），支持 `zh-Hans->zh` 兜底、`Pick` 随机变体、`ResolveEntry` 跨 Mod `OwnerModId` 键隔离解析、`BuildMultiSentenceDialogue` 任意多句 `|` 对话；
  2. 新增系列级核心议价 Tag 池 `config/wilde_tags.json`（v1.0.0，10 合规中性 + 3 纯负面 `talkative/clumsy/sluggish` + `hardworking->enduring` 别名），`DispatchTagDefinition` 必选落位 `LikedPriceBonus / DislikedPricePenalty / LegalRiskClass`，同步交付 `collab/plans/L2_TAG_MAPPING.md`；
  3. 核心议价算式、交易平板百分比、瑕疵签约折让（`flaw_tag_recruit_cost_multiplier=0.85`）、读档孤儿 Tag 清扫与雇主多句阵营风委托/反应台词全链打通。
- **v0.9.5（审查修复收口）**：按用户确认完成 `FIX_TASKS.md` 中 L1 全部适用项（T0-1、T0-3、T1-1、T1-2、T1-4、T1-5、T2-1~6、T2-8~13）；T0-2 经用户拍板归属 L2、T1-3 后门暂留待正式发布前关闭、T2-14 排至档案 UI 区块槽同批。详见 `tasks/PROGRESS.md`。
- **v0.9.6（完整流程前置玩法补充）**：
  1. 原生注册「劳务派遣」独立开局流派（`wilde_labor_dispatch`，`skipIntro=true`，不改资金/周租，开局解锁人脉 1 并直发含 50kJ 电池与 2 包 `water_ration` 的全套启动包，首日触发三叶上门）；
  2. 同行商人升级为每周一（`day % 7 == 1`）自然来访的 `SELLNBUY` 双栖商（摆货高能营养包 2~3 + `water_ration` 2~3，预留配置表与 `"peer_merchant"` 扩展口，同时收购灰字死亡容器；并校准 `water_ration=750mL / water_ration_small=375mL`）；
  3. 实装 `2×3`（`32×48`）双态霓虹灯牌（粉红招揽 ⇄ 蓝灯招募，轮廓零位移，严格遵循原版展示橱窗 `showcaseElement` 生效规则；测试期固定双态各 100% 来 1 人，空库挂招揽亦照常生成雇主）。
- **v0.9.7（全流程实测关键修复 + 贫穷者以物换契）**：
  1. 根治员工容器进入原版 `SoldItem.soldElement` 变幽灵对象引发的“多件出售只能逐件卖 + 丢收银音效 + 晚间 SaveGame NRE”（新增 `SoldItem.TrackItem` Prefix + 读档/存盘自愈 `PurgeCorruptedSoldElementEntries()` + 全销毁路径统一走 `UnbindAndSafeDestroyContainer`，同步修复清晨 `SetHidden` NRE，已记 `DEV_NOTES.md` 坑点 17）；
  2. 修复 `NotifyItemRemovedFromBuyerTable` 误抹求职候选容器 `signCost` 导致的 0 元签约问题；
  3. 实装贫穷拾荒者（`CreateBarterFoodMultiOffer`）以物换物原生翻页「签下卖身契」选项（L1 不限性别，沿用当前顾客原版立绘，默认 7 天契约 / 初始满意度 45 / 饱食 55% / 水分 55%，全参数外置 `wilde_balance.json`）。

## 3. 部署与环境

- 当前唯一测试部署目标：`F:\Games\Probably Stolen\Mods\WildeHumanMod`（v0.9.7 已同步 DLL / manifest / config / 双态灯牌贴图；严禁在用户发版指令前触碰 Steam 目录）。游戏版本 0.46D。
- **共存提醒**：`F:\Games\Probably Stolen\Mods\LaborDispatchMod`（审查侧早期独立实现的 L1，ID `labor_dispatch`）仍在盘上——**不要与 wilde_human_mod 同时启用**。
- 官方信任机制：首次激活必须玩家在游戏内点 Activate（信任存储 HMAC 签名，不可离线伪造）。

## 4. 当前待办指针

| 事项 | 位置 | 状态 |
|---|---|---|
| 修复任务（P0×3 / P1×5 / P2×14） | `collab/tasks/PROGRESS.md` | L1 适用项已全部落地并过 ScanProbe，待审查侧复核；T0-2 归 L2、T1-3 待发版前关闭 |
| v0.9.7 完整游戏流程实测 | `F:\Games\Probably Stolen\Mods\WildeHumanMod` | 待用户实测验证 |
| R4 中英文文案润色 & 同台重复拒收台词优化 | `Localization/` & 物品描述 | 待完整流程测试通过后执行 |
| 员工档案 UI 区块槽 + `UiRouteMode` 接线（T2-14） | `DECISIONS.md` #4 | 待与 L2 开工衔接 |
| L2《可能是皮条客》正式版（含 T0-2 售假链、性别区分、成人玩具、怀孕等） | `submods/WildePimp/` | 待 R4 收口后开工 |

## 5. 关键路径速查

- 源码：`src/`（入口 `ModEntry.cs`；契约 `src/Api/LaborDispatchInterfaces.cs`）
- 权威设计案与美术规范：`DESIGN.md`（v2.0 已同步至 v0.9.7）、`ART_ASSET_SPEC.md`
- 排坑记录：`DEV_NOTES.md`（坑点 1~17，开发侧实测沉淀）
- 审查侧工作区：`E:\AI\Antigravitymod\It might be labor dispatch\`（含反编译原版镜像 `ref/game/`、官方扫描器离线探针 `tools/scanprobe/`）
- 官方 MOD 文档：https://github.com/dragonpan2/probably-stolen-modding
