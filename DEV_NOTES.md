# 《深空当铺》王尔德人力管理扩展 Mod — 开发排坑与底层规范备忘录

> 本文件持续记录本项目在实际开发与游戏实测中踩过的底层坑点、游戏引擎特性与最佳实践，供后续各阶段开发与维护直接查阅。
>
> **当前测试部署目标目录（独立副本，启动更快）**：`F:\Games\Probably Stolen\Mods\WildeHumanMod`（原 Steam 路径 `F:\SteamLibrary\steamapps\common\Probably Stolen` 仅保留作参考，默认不再日常部署）。

---

## 一、编译与打包规范

### 1. 纯离线编译 `netstandard2.1`（避免 NuGet 联网与代理超时）
* **问题**：使用 `.NET 10 SDK` 默认配置编译 `netstandard2.1` 时，若网络隔离或本地代理未开，NuGet 还原会报 `NU1301` / `NU1900`。
* **解法**：在 `WildeHumanMod.csproj` 中配置：
  * `<DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences>`
  * `<NuGetAudit>false</NuGetAudit>`
  * 直接引用游戏 `Probably Stolen_Data\Managed\` 下的 `netstandard.dll`、`mscorlib.dll`、`System.dll`、`System.Core.dll`、`Assembly-CSharp.dll`、`0Harmony.dll`、`UnityEngine.dll`、`UnityEngine.CoreModule.dll`、`Newtonsoft.Json.dll`。
* **关键防坑**：所有游戏目录引用的 DLL 必须显式设置 `<Private>false</Private>`！否则编译输出目录会拷贝一份游戏框架 DLL，一旦被打包进 `Mods\WildeHumanMod\` 会触发官方 `ModScanner` 的 `FLAG_BUNDLED_FRAMEWORK` 安全拦截并拒绝加载。

### 2. 零敏感权限（`<Capabilities />` 留空）文件读写规范
* **问题**：游戏 1.0.0.6+ 内置 `ModScanner` 静态扫描器。若代码中直接调用 `System.IO.File` 等磁盘 API，会被判定需要 `<Capability>files</Capability>` 并在玩家启用时弹出安全警告。
* **解法**：
  * **随游戏存档隔离的数据**：一律使用 `ModHelper.HasModData` / `GetModData` / `SetModData`，天然随存档保存与读档回滚，绝不串档。
  * **外置平衡配置（`config/wilde_balance.json`）**：一律使用官方沙箱接口 `ModHelper.ModFileExists` / `ReadModFileText`（读随包文件）以及 `ModHelper.ModDataFileExists` / `ReadModDataFileText` / `WriteModDataFileText`（读写 Mod 专属数据目录），可保持 `<Capabilities />` 完全留空。

---

## 二、官方 Mod API 实战排坑记录

### 坑点 1：`ModHelper.AddNetworkUpgrade` 在 `IMod.Init` / `OnEnable` 调用导致 `NullReferenceException`（已于 v0.3.1 修复）
* **现象**：
  1. 主菜单【模组】界面出现红色感叹号：`NullReferenceException: Object reference not set to an instance of an object (Harmony patching or Init)`；
  2. 进存档打开王尔德网络面板，只看到第 1 个科技节点，后续 7 个节点全部缺失，且 `OnEnable()` 未执行。
* **根因（通过 `Player.log` 调用栈定位）**：
  * `ModHelper.AddNetworkUpgrade` → `NetworkUpgrade.RegisterModUpgrade` 在将第 1 个节点写入静态列表后，会立即访问 `PlayerStore.Instance` 尝试同步到当前存档。
  * 在 `IMod.Init()` 主菜单阶段，玩家尚未读档，`PlayerStore` 实例尚未创建，强行访问 `PlayerStore.Instance` 会触发 `new PlayerStore()` 构造函数内空引用崩溃，直接中断了整个 `Init()` 流程。
* **标准解法**：
  * **严禁**在 `IMod.Init()` 中直接调用 `ModHelper.AddNetworkUpgrade`！
  * 将 `WildeTechTree.RegisterAll()` 延后至 `ModHook.OnGameLoadedInit`、`ModHook.OnGameLoadedNormal`、`ModHook.OnNewGameStarted` 中执行，并在方法入口增加 `if (!PlayerStore.HasInstance) return;` 保护（热启用时若 `PlayerStore.HasInstance == true` 亦可立即安全注册）。

### 坑点 2：王尔德网络科技树界面的横向分组规则
* **现象**：若每个节点传入不同的 `subtitle` 字符串，界面会为每个节点单独建一个只有 1 个图标的分组框。
* **规范**：王尔德网络界面以 `subtitle` 作为横向分组 Key、`subtitleLabel` 作为分组显示标题。同一条分支下的 2~3 个节点应共享完全相同的 `subtitle`（如 `wilde_hr_group_ministry`、`wilde_hr_group_dorm`、`wilde_hr_group_doctor`），即可在界面内整整齐齐排成三条独立横排分支。

### 坑点 3：`ModHook` 全部生命周期事件均为 `static` 静态字段
* **规范**：订阅/解绑事件时直接使用 `ModHook.OnGameLoadedNormal += ...`，不要通过 `ModHook.Instance` 访问（会触发 CS0176 编译错误）。且必须在 `IMod.OnDisable()` 中完整 `-=` 解绑。

### 坑点 4：`ModConfig` 无需也不允许手动调用 `Load()`
* **规范**：`ModConfig.Load()` 为 `internal` 成员，通过 `ModHelper.GetConfig(ModId)` 获取配置对象后直接调用 `Define` / `DefineEnum` 即可，引擎会自动完成加载与齿轮弹窗渲染。

### 坑点 5：原版物品与第三方成人用品 Mod 复用对齐
* **原版自带物品（直接复用 ID，勿重复造轮子）**：
  * 避孕药：`birth_control_pill`（`MedsItemDirectory`）
  * 避孕套：`pack_condom`（`AmenitiesItemDirectory`）
  * 牙膏：`toothpaste`（`AmenitiesItemDirectory`）
  * 卫生纸：`toilet_paper`（`AmenitiesItemDirectory`）
  * 免疫宁针剂：`large_purple_injector`（`MedsItemDirectory.ImmunivaxInjector`）
* **外部成人用品 Mod 兼容（`probably_adult_goods`）**：
  * 通过 `ModHelper.IsModRunning("probably_adult_goods")` 在 `OnEnable()` 阶段自动探测，已对接其标准 Tag：`ADULT_PRODUCT`, `ADULT_DILDO`, `ADULT_FANTASY_DRAGON`, `ADULT_PLUG`, `ADULT_SLEEVE`, `ADULT_BDSM`, `ADULT_ELECTRIC`, `dildo`, `dildo_fantasy_dragon`, `plug`, `artificial_vagina`, `bdsm_gear`, `electric_toy`。

### 坑点 6：自定义物品贴图路径、键名与像素网格尺寸
* **规范**：物品贴图放置于 `Mods\WildeHumanMod\Textures\Items\<key>.png`，会被 `ModLoader.LoadTextures` 自动载入。**注意：调用 `item.SetSpriteAndShapeFromMod(ModEntry.ModId, "<key>")` 时键名不带 `Items/` 前缀**（直接写文件名 `<key>`，否则找不到贴图会回退为 1×1 紫色问号）。
* **网格换算**：原版 `UISettings.gridSize = 16`（1 格 = 16×16 像素；2×2 = 32×32；2×3 = 32×48）。

### 坑点 9：可双击打开容器、`SetGameItemType` 合法类型与字符串 Tag 启用（已于 v0.4.1 修复）
* **双击开窗容器标准写法**：必须使用 `var (window, inv) = DirectoryUtils.CreateInventoryWindow(w, h, true); item.SetContentWindow(window); ContainerHelper.InitContainerItem(inv, item, null, null);`，只 `new GameGridInventory` 而不绑定 `PixelWindow` 会导致双击无法打开。读取内部网格需用 `GraphUtils.FindAllChildrenType<GameInventory>(containerItem, null, null)` 穿透 `PixelWindow`。
* **`SetGameItemType` 合法常量**：原版会自动查找 `type_<小写>` 翻译，必须传入合法原版常量：`STORAGE`、`MACHINE`、`DOCUMENT`、`PROCESSED_FOOD`、`FOOD`、`MEDICAL`、`HOUSEHOLD_GOOD`、`LUXURY_ITEM`、`JUNK`、`CONTRABAND` 等，切勿自造 `FURNITURE`/`CONTAINER`/`MISC`。
* **自定义字符串 Tag 写入**：严格参照原版 `ModHelper.SetSource`，调用 `item.ModifyTag(key, t => { t.SetEnabled(true); t.SetString(val); }, false)`（第 3 参数 `skipValidate` 必须为 `false`，以自动触发 `ValidateShapeState()` 提交状态）。
* **分栏窗口 UI 绑定缓存保护**：对已构建过 `MachineryPanel` 的容器物品必须缓存其 `MachineryText` / `MachineryButton` 引用，切勿二次重建时用空引用覆盖；跨存档读档恢复时可通过 `panelStatus.SetContent(newStatusText)` 重新挂载可刷新文本控件。

### 坑点 10：原版水培仪/投喂机同款分栏机器面板拼装范式（v0.4.2 实测可用）
* **核心组件家族**（参考 `MachineHydroponic`、`MachineFeedDispenser`、`GunModHelper`）：
  * 专属单格槽：`new GameSlotInventory()`，配合 `new MachineryIntake(slot, true, true)` 即可获得水培仪同款上下金属条纹单槽外观；
  * 垂直叠放组件：`MachineryStack.Vertical(intake, button)` 可在槽位正下方嵌入原版像素风 `new MachineryButton("使用", callback, width, height)`；
  * 实时文本栏：`new MachineryText(text, size, HorizontalAlignmentOptions.Left, false)`（需在 `.csproj` 引用 `Unity.TextMeshPro.dll` 且 `<Private>false</Private>`）；
  * 分栏与动态显隐：`new MachineryPanel("标题", content, role)` + `MachineHelper.CreateMachineryWindow(true, panels...)`；通过 `panel.SetHidden(bool)` + `row.Validate()` 可在科技升级瞬间动态展开新分栏而不丢失旧槽位物品；
  * 最后调用 `item.SetContentWindow(window); ContainerHelper.InitContainerItemTagOnly(item);` 即可作为可入箱物品双击展开分栏机器窗口。

### 坑点 11：从槽位真正消耗并销毁物品的标准写法（已于 v0.4.4 修复）
* **现象**：调用 `ModHelper.MoveItemToTrash(item)` 不会将物品从 `GameSlotInventory` 中弹出销毁，导致同一件消耗品可无限重复使用。
* **规范**：堆叠数（`item.unitCount`）大于 1 时调用 `item.SetAmount(item.unitCount - 1)`；为 1 时必须先 `item.parentInventory?.Expel(item)` 从槽位弹出，再调用 `item.Destroy()` 彻底销毁。

### 坑点 12：原版电源槽、WaterHelper 只抽水不毁桶与全店物品扫描（v0.5.1 修复）
* **原版标准电源槽**：使用 `MachineHelper.SetupBatterySlot(slotPower, machine)` + `MachineHelper.PowerPanel(slotPower)`，天然支持电池与电流转换器，耗电判定调用 `PowerHelper.CanDrawPowerSource` / `PowerHelper.DrawPowerSource`。
* **只抽水不毁桶（精确 mL）**：原版水桶/水瓶带有 `WaterHelper.LIQUID_CONTAINER_TAG`（或 `LiquidContainerHelper.LIQUID_CONTAINER_TAG`）。切勿直接 `Destroy()` 水桶！使用 `WaterHelper.GetCurrentCapacityML(item)` 读取精确毫升数，再用 `WaterHelper.RemoveMl(item, take)` 或 `WaterHelper.EmptyContainer(item)` 只抽空水量，空桶完好留存。
* **全店容器扫描域**：前台柜台、后台主仓（`PlayerStore.Instance.gridInv`）和 `saveBags` 不在 `GameMaster.current.shipManager.ship` 子树下！扫描全店物品必须合并 `PlayerStore.Instance.CheckInventoryWithTag(tag)`、`gridInv`、`saveBags.Values`、`shipManager.ship` 与 `raidManager.GetAllGameItem()` 并去重，否则放在前台的发放机/员工容器会漏扫导致不刷新或人数为 0。

### 坑点 13：原版平板 UI（`CustomUIBuilder`）与 NPC 头像词典（`SpriteDict`）（v0.5.2 实测）
* **原版平板窗口**：通过 `CustomUIManager.Instance.Window(id, title, null)` 返回 `CustomUIBuilder`，链式调用 `.SetSize(w, h).Center().SetDraggable(true).SetCloseOnEscape(true)`，支持 `AddHeader` / `AddLabel` / `AddWarning` / `BeginScroll` / `BeginPanel` / `BeginRow` / `BeginColumn` / `AddImage(Sprite, w, h)` / `AddButton` / `AddCloseButton`，100% 复用游戏原版平板样式与字库（`.csproj` 需引用 `UnityEngine.UI.dll` 且 `<Private>false</Private>`）。
* **原版 NPC 头像获取**：`SpriteDict.Instance.GetRandomLowerFemaleSpriteName()` 等随机池返回键名，再用 `SpriteDict.Instance.GetSprite(key)` 获取高清 NPC 立绘 `Sprite`；未来可优先通过 `CustomUIManager.Instance.GetModSprite(modId, key, true)` 无损接入自定义头像。

### 坑点 14：原版柜台交易平板与买卖底层全链路规范（v0.7.3 实测与架构审计沉淀）
* **ModScanner v4 零权限 `AccessTools.Method` 规则**：调用 `AccessTools.Method(typeof(ConcreteType), ...)` 时**必须直接传入静态字面量 `typeof(...)`**，不可封装成接收 `Type` 参数的辅助函数（否则扫描器会报 `AccessTools.Method on a computed type -> reflection-external` 并拒绝激活 Mod）。
* **Harmony 参数名陷阱**：Harmony 按名称绑定参数时必须与原方法形参名完全一致（如 `BuildInfoBlock(StoreClient storeClient)`）；使用位置索引形参 `__0`、`__1` 可彻底规避参数名不匹配导致的补丁静默失效。
* **原版收购拒收必须四点齐截**：仅设 `client.willAcceptItem` 无法阻止原版交易平板出售按钮；必须同时挂接 `StoreClient.IsClientRefusingItem`、`StoreClient.IsClientBuyingThisItem`、`PlayerStore.CanSellThisItem` 并在 `NegociationUIManager.GetNotBuyingReason` 返回明确拒绝原因。
* **顾客视角回调方向 & 多件出售兜底**：站在 `StoreClient` 视角，玩家卖给顾客触发 `onItemBought`，顾客卖给玩家触发 `onItemSold`；且批量出售走 `PlayerStore.OnItemsSold(List<GameItem>)`，必须挂接 `OnItemsSold` 逐件兜底并立即销毁已售旧容器防止产生重复实体。
* **原生摆货上柜台**：`ClientIntent.SELL` 顾客在 `OnArrival` 时调用 `PlayerStore.Instance.AddDirectSellingItemToTable(item, false, false, true, 0)` 即可将定制商品实打实摆上柜台供原版面板购买。
* **精准报价覆写**：原版会叠加零售加价（`acceptRetailMarkup`）与子物品价值；须设 `acceptRetailMarkup = false` 并挂接 `GameItem.GetCurrentValue` / `GetNegociatedValue` / `NegociationUIManager.GetFinalOfferValue` 覆写精确报价，同时禁止在悬浮窗渲染钩子中覆写 `item.unitValue`。
* **跨档会话缓存隔离**：静态 `Dictionary<GameItem, ...>` 缓存必须在 `OnGameLoadedNormal` 与 `OnNewGameStarted` 时全部清空，防止上一个存档的容器引用串档。

### 坑点 15：原版免疫宁 ID、屠夫/职业商 ID 与待润色项（v0.8.0）
* **原版【免疫宁注射器】精确 ID**：`MedsItemDirectory.ImmunivaxInjector()` 生成的物品 ID 确为 `large_purple_injector`（附带 `carmicheal` 标签，原版中文描述明确抑制哨兵崩溃综合征）；手动注射逻辑必须按 `Math.Min(14, Math.Max(0, before) + 7)` 累加延长，不可硬覆盖成 `= 7`。
* **原版屠夫与常规职业商人标识**：原版屠夫由 `StoreClientListWanted.CreateWanted2` / `CreateWanted2Return` 生成（`identifier` 为 `wanted2` / `wanted2_return`）；原版拾荒商/黑市商由 `StoreClientListSupplier` 生成（`scavGeneric*`、`thiefGeneric*`、`hypertech_smuggler`、`courrier*` 及 `FACTION_BLACK_MARKET`）；战利品池统一通过 `ModHook.OnLootTablesLoaded` + `LootRegistry` 零侵入挂载。
* **后续打磨待办（用户实测记录）**：
  1. 当柜台同时放置 1 位有效员工和 1 位无效员工并点击派遣（出售）后，原版逻辑会对台面剩余物品重新检测导致顾客重复说一次拒绝无效员工的台词；后续润色阶段可优化为仅在新物品放上台面时触发一次拒绝台词。




### 坑点 7：原版开发者调试面板开关
* **现象**：若游戏根目录没有 `dev.txt`，原版 `DevTools` 调试菜单默认关闭（`[DevTools] Developer tools disabled`），`ModHelper.AddDebugFunction` 注册的按钮不会显示。
* **应对**：已在 v0.4.0 中内置专属的「王尔德人力 Dev 调试后门菜单」（`WildeDevMenuDriver`，按 `F9` 开关，可在 Mod 设置面板控制启停），无需 `dev.txt` 即可在游戏内一键刷物品、刷测试员工、查周租、测试主动用药。

### 坑点 8：容器委托与房东周租合并规范
* **`GameItem` 与 `GameInventory` 直接继承 `GameItemFunc` / `GameInventoryFunc`**：委托属性直接挂在实例本身（如 `inv.mayInventoryAddItemFunc`、`item.mayItemTargetThisFunc`），其中 `mayInventoryAddItemFunc` 参数顺序为 `(GameItem candidate, GameInventory inventory)`；读取容器内子物品列表使用 `inv.childItems`。
* **集装箱宿舍周租合并**：通过 `[HarmonyPatch(typeof(PlayerStore), nameof(PlayerStore.GetRentValue))]` Postfix 直接将周租加成（`+15` / `+50`）并入原版房东每周租金账单，避免每日夜间单独扣费。

### 坑点 16：原版电子元件（`common_electronic`）升级自定义机器与 `Expel` 渲染空引用（v0.9.3）
* **原版电子元件零私有反射挂载范式**：原版 `MaterialDirectory.Electronic()` 生成的 `common_electronic` 在判定目标与执行升级时，分别无条件调用两个 `public static` 方法：`ModuleHelper.CanElectronicPartTarget(GameItem electronicPart, GameItem target)` 与 `ReactorHelper.Upgrade(GameItem reactor, GameItem electronic)`。通过静态 `typeof(...)` 字面量给这两个公开方法挂接 Harmony Postfix，即可 100% 遵循原版手势（选中电子元件→目标点击机器→播放棘轮音效→调用 `StartingPerkContent.ConsumeUpgradeMaterial` 遵循玩家节材天赋→提升机器估值），且零敏感权限通过 ModScanner v4。
* **隐藏/未渲染容器直接 `Expel` 报空引用**：当目标容器位于未渲染或已关闭窗口的仓位中时，直接调用 `container.parentInventory?.Expel(container)` 可能在 `TreeNodeRender.SetParent` 抛 `NullReferenceException`，从而中断后续删档或导致声望重复扣除。销毁自定义容器前必须先安全关闭 `container.contentWindow`，并将 `Expel` 与 `Destroy` 各自包裹在独立 `try/catch` 中。
* **归还客户防重入队**：自定义 `StoreClient` 务必赋予唯一 `client.identifier`（避免全默认 `"NO_ID"`），并维护当日已入队归还员工集合 `QueuedReturnEmployeeIds`（交接完成/离场/闭店/读档时清理），防止自然开店注入与 F9 调试召唤在同一天重复排入同一归还代表。



## 坑点 17：`PlayerStore.SellItem` 在 `OnItemBought` 后调用 `SoldItem.TrackItem`，切忌在 `OnItemBought` 中销毁物品却不拦截 `TrackItem`
- **现象**：一旦成交过员工外派（或收尸），之后卖任何普通物品时只要台面放入多件，点击出售只能一件一件卖，且收银机音效完全丢失，当晚 `SaveGame` 也会抛 `GameItemElement.ToggleBackground` 空引用。
- **根因**：`PlayerStore.SellItem()` 先调用 `storeClient.OnItemBought(item, num)`（我们在内部销毁了员工容器），随后调用 `SoldItem.TrackItem(item, ...)` → `MoveToSoldBag(item)` 将该已销毁的幽灵对象塞进了原版 `EmporiumEntry.Instance.soldElement`。之后每次向 `soldElement` 添加物品触发 `Validate()` 都会撞到这具幽灵对象抛 NRE，中断 `NegociationUIManager.SellMultiple` 循环并跳过尾部的 `audioSourceCashRegister.Play()`。
- **解法**：对 `SoldItem.TrackItem` 挂静态 Prefix 跳过 `TagEmployeeContainer`；所有员工容器销毁统一走 `WildeEmployeeContainerService.UnbindAndSafeDestroyContainer`（同步清理 `UiBindings` 防清晨 `SetHidden` NRE）；读档/存盘前执行 `PurgeCorruptedSoldElementEntries()` 自动救活历史存档。
