# 工程事实库（KNOWLEDGE_BASE）

> 与 `../DEV_NOTES.md` 互补不重复：那边收开发实测坑点（1~16），本文件收审查侧沉淀的**官方机制、验证工具、环境事实**。追加条目请带日期与来源。

## A. 官方加载器与信任机制（2026-11-25 审查侧验证）

1. **扫描器离线探针**：`E:\AI\Antigravitymod\It might be labor dispatch\tools\scanprobe\bin\Release\net10.0\ScanProbe.exe`
   - 用法：`ScanProbe.exe <游戏Managed目录> <MOD目录> [前置程序集名,逗号分隔]`
   - 原理：net10.0 宿主反射加载游戏 `Assembly-CSharp.dll` 直调官方 `ModScanner.Scan`，并按 `ModLoader.Awake` 同款逻辑预填 `gameAssemblyNames`。
   - **两个已知假阳性**：① 前置 mod 的程序集不在 `ModLoader.Mods` 静态列表（探针环境无游戏运行）→ 报 unlisted-reference，用第三参手动补前置程序集名；② 探针必须运行在 net10（.NET Framework 4.x 缺 `string.Split(char, StringSplitOptions)` 会让 Cecil 判"不可读"）。**裁决以 hardFlags/error 行为准。**
   - 任何代码改动后建议：`dotnet build -c Release` → 探针复扫 → 维持 `REFUSED=False`。
2. **信任存储**：`modTrust`（JSON）+ `modTrustMac`（HMAC-SHA256，密钥=SHA256("dse-mod-trust-1|"+deviceUniqueIdentifier+"|"+persistentDataPath+"|"+productName)）存于 `SaveFile.es3`。**离线伪造会导致"信任存储与签名不符→全部审批作废"**，绝对禁止手改；首次激活只能玩家点 Activate。
3. **启用列表**：`SaveFile.es3` 的 `modOrder`（字符串数组）。移除/添加条目需游戏完全关闭时改（运行中改会被回写覆盖）。
4. **GameVersions 前缀匹配**：manifest 填 `0.46D` / `1.0.0`（覆盖 1.0.0.x）；版本不匹配仅警告不拒载。

## B. 审查侧 API 事实（与 DEV_NOTES 互补）

5. **CustomUIBuilder 容器栈语义**（易错点，DEV_NOTES 未记）：`BeginTabs()` 入栈 1 次；**每个 `BeginTab(name)` 入栈 1 次、必须配对一个 `End()`**；`EndTabs()` 内部只弹 1 次（弹 BeginTabs 的容器）。栈不平衡 → 后续元素挂错父级。子 Mod `buildTab` 回调需 try/catch + catch 内补 `End()`。
6. **StolenHelper 赃物双标签**：原版用 `STOLEN_TAG` + `STOLEN_VALUE_INT`（热度 0-100，`StolenHelper.SetHeat` 写入；夜间 `UpdateStolenItem` 自动衰减-18/日）。**不要自造 `STOLEN`/`HEAT` 标签名**（现行 `VanillaSecurityBridge.MarkAsHotStolenItem` 即此错，见 FIX_TASKS T0-3）。
7. **`AddNetworkUpgrade` 严禁在 `IMod.Init/OnEnable` 调**（DEV_NOTES 坑点1 已记，此处补原理）：`NetworkUpgrade.RegisterModUpgrade` 写入静态列表后立即访问 `PlayerStore.Instance` 同步存档；主菜单阶段实例未建 → `new PlayerStore()` 内空引用。安全调用点：`OnGameLoadedInit/Normal`、`OnNewGameStarted`，且入口加 `HasInstance` 保护。
8. **探针实测的游戏侧数据**：罪罚款线 <300 / 逮捕线 <1500（`StoreClientListSecurity.FINE_MAX_CRIME/ARREST_MAX_CRIME`）——L3 谋杀芯片 +500 犯罪额度的设计张力核算是：一次谋杀越罚款线直逼逮捕线，两次基本必捕。罚款额 `Clamp(100+day*2+SecRep*-2, 40, 400)`。
9. **走私柜**（L3 伪人藏匿方案的原生支点）：`smuggler_bay / smuggler_bay_mod / smuggler_bay_mini` 三件被 `ContrabandHelper.IsBlockSearchContainer` 无条件跳过搜查；违禁分级用 `InitContrabandItem(item, LOW/MID/HIGH/CRITICAL)`，CRITICAL 在店内被查出直接走逮捕分支。
10. **原版模块三色语义**（L3 芯片设计可直乘）：性能(红)/效率(功率,绿)/质量(黄)对应 `MachineryHelper` 的 `TOTAL_PERCENTAGE_PERFORMANCE/POWER/QUALITY_BONUS_INT` 标签族与 `ModuleHelper.GetAjustedQuality`——"伪人堆满 200 性能 / 性偶堆 300 提价"直接读原版模块累计即可，无需自造芯片体系。

## C. 环境事实

11. 游戏安装：`F:\Games\Probably Stolen`（0.46D，Unity 2021.3.45f2）；日志 `%USERPROFILE%\AppData\LocalLow\Questing Goose Studio\Probably Stolen\Player.log` 与滚动 `GameLog_*.txt`、审查审计 `mod-audit.log`。
12. 反编译原版镜像（947 文件）供 API 核对：`E:\AI\Antigravitymod\It might be labor dispatch\ref\game\`。审查侧重建反编译用：`C:\Users\derry\.dotnet\tools\ilspycmd.cmd`。
13. 工坊环境：玩家启用约 50 个工坊 MOD（QoL 居多），与本工程共存正常；本工程美术为原版占位 + 自制像素件（manifest 描述所述 5 件核心像素原件 + 三叶立绘）。

14. **信任哈希的 FolderHash 细节**（2026-11-26 实证 `ModTrust.cs:263` + 开发侧勘误）：`ModFingerprint.Compute` 除 manifest+DLL 的 `Combined` 外还对**全目录**算 `FolderHash`，两者任一变动都会使 `CompareFiles` 返回 `Updated`。语义：普通模式下次启动**自动复扫一次（通过即载）**，不是 `Changed` 拒载、不需要玩家重新点审批；开发者模式则直接放行。所以"改 CSV 零重编译"红利成立，但"完全不触发任何校验"的说法不准确（此前 DECISIONS #10 表述过度，已在 #12 勘误）。
15. **中文 locale 恒为 `zh`**（2026-11-26 实证 `LocHelper.cs:22/268/341-343/377`）：官方 8 语种 `en/ja/de/ru/zh/fr/es/pl`，Steam 简繁中文（`schinese/tchinese`）与 `zh-Hans` 全部映射为 `zh`——**文件名锁定 `Localization/zh.csv`**，无需 zh-Hans 副本；封装层留 3 行 `zh-Hans→zh` 防御性兜底即可。
