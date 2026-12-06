# 劳务派遣 / PROBABLY HIRED

A general-purpose **labour-dispatch and employee-management framework** for
《深空当铺 / Probably Stolen》, built on the game's official mod API plus Harmony.

This is the **L1 base layer** of a three-layer mod stack: it is the generic
HR / asset / logistics substrate that vertical mods plug into. It contains no
adult or restricted gameplay — the content layers live in separate, dependent
mods that consume the public API published here.

```
L1  wilde_human_mod   ← this repo    generic dispatch & employee framework
L2  probably_pimp                    vertical content layer, depends on L1
L3  (planned)                        synthetic-unit layer, depends on L1/L2
```

## Why it is interesting as code

- **~18,000 lines of C#** across 55 files, targeting `netstandard2.1`
  (Unity 2020-era runtime, no BCL surprises).
- **Zero-capability manifest.** `<Capabilities />` is empty, so the mod passes the
  game's `ModScanner v4` static scanner without requesting file, network, or
  reflection permissions. All persistence goes through the game's sandboxed
  `ModHelper` data API instead of `System.IO` — which also means mod data rolls
  back with the save file and never leaks across saves.
- **Data-driven balance.** Every price, threshold and multiplier lives in
  `config/*.json`. Business code contains no hardcoded constants; the JSON is
  versioned and validated on load.
- **A real extension API**, so a dependent mod can register units, item slots,
  tags, dialogue overrides, vendors and cross-day hooks without taking a
  compile-time dependency on this assembly.
- **Bilingual localisation as a first-class artifact**: key-aligned `zh.csv` /
  `en.csv` with 258 dialogue keys, page breaks and indexed placeholders, linted
  by `collab/tools/text_audit.py`.

## What it adds to the game

| System | Summary |
| --- | --- |
| Employee containers | 2×3 grid of dispatchable employees, with per-employee state that survives save/load |
| Unified dispatch economy | One base daily price for every human employee (65/day), signing fee charged once at recruit/renew instead of a daily wage loop |
| Life-support network | Centralised upkeep with a three-tier nutrient-dispenser upgrade path |
| Wilde Network tech tree | Three two-to-three-node branches rendered in the vanilla upgrade panel |
| Employee handbook | Multi-tab item UI built on the vanilla `paper` + `BeginTabs()` primitives, with tab pages contributed by sub-mods |
| Cross-day pipeline | A deterministic five-step end-of-day sequence with per-step isolation and logging |
| Batch return | Group return of deployed staff with companion animations and per-item keep/discard decisions |
| Vanilla bridges | Zero-reflection adapters onto `StoreReputation`, `PlayerStore.secData.CommitCrime`, `ContrabandHelper`, `StolenHelper.SetHeat`, `StoreStation.GetDayCounter` |

## Layout

```
src/Api/          public extension contracts (ILaborDispatchApi, IWildeExtensionService)
src/Config/       typed loaders + validation for config/*.json
src/Data/         runtime state, registries, persistence via ModHelper
src/Employees/    employee model, containers, profiles
src/Items/        item/tag wiring, slot whitelists
src/LifeSupport/  upkeep network and dispenser upgrades
src/Operations/   the five-step cross-day pipeline, dispatch and return flows
src/Story/        default employee 三叶 and her opening events
src/Tech/         Wilde Network tech-tree registration
src/Text/         localisation loading and dialogue resolution
src/UI/           handbook tabs, panels, tooltips
src/DebugTools/   in-game diagnostics
config/           wilde_balance / dimensions / equipment / occupations / tags
Localization/     zh.csv, en.csv (key-aligned)
collab/           design docs, decision log, harmony registry, text audit tooling
```

## Building

The project references the game's own assemblies rather than NuGet packages, so it
builds offline and cannot accidentally ship framework DLLs inside the mod package.

```bash
# point the build at your install (defaults to the Steam path in the .csproj)
dotnet build WildeHumanMod.csproj -c Release -p:GameDir="C:/Program Files (x86)/Steam/steamapps/common/Probably Stolen"
```

Output is `bin/WildeHumanMod.dll`. Every game reference is `Private=false`, which
keeps the framework DLLs out of `bin/` — bundling them is what triggers the
scanner's `FLAG_BUNDLED_FRAMEWORK` rejection.

## Installing

Copy `manifest.xml`, `WildeHumanMod.dll`, `config/`, `Localization/` and `Textures/`
into `<game>/Mods/WildeHumanMod/`, then enable it from the in-game mod list.

## Extension API

Dependent mods get a typed handle without reflection:

- `ILaborDispatchApi` (`labor_dispatch_api`)
  - `IUnitRegistry` — unit types, with orphan downgrade on hot-unplug
  - `IUnitModSlotProvider` — item-slot whitelists and nightly wear hooks
  - `ITradeAndTagBridge` — tag registration, counter preconditions, price multipliers, fixed surcharges
  - `ILifeCycleHook` — five-step pipeline hooks plus `ShouldKeepItemOnExit`
  - Four content pools (tags, `ResolveLine` dialogue overrides, vendor shelves, handbook tabs)
    and `RegisterSpecialVendorBinding`, all cleaned up per `ownerModId` on hot-unload
- `IWildeExtensionService` (`wilde_extension_api`) — character-pack templates and opening-event overrides

## Notes from the game API (why some of this looks paranoid)

`DEV_NOTES.md` documents the traps that shaped the design. The short version:

- `ModHelper.AddNetworkUpgrade` throws inside `IMod.Init` because `PlayerStore.Instance`
  does not exist until a save is loaded — tree registration is deferred to `ModHook`
  load events with a `PlayerStore.HasInstance` guard.
- `ModHook` events are static fields; subscribing via `ModHook.Instance` is a compile
  error, and every handler must be unbound in `OnDisable`.
- `ModConfig.Load()` is internal — you get the config object from `ModHelper.GetConfig`
  and call `Define`/`DefineEnum`; the engine handles loading and the settings dialog.
- The Wilde Network groups nodes by `subtitle`, so nodes on one branch must share it.

## Status

`v1.0.3` is the current release line; the mod is played and reported on by the
game's Chinese modding community. `main` tracks development.

## License

MIT — see [LICENSE](LICENSE).

---

## 中文说明

《深空当铺》劳务派遣（L1）底座框架：通用人力与资产管理、统一派遣经济、集中维生网络、
王尔德网络科技树、多页签员工管理手册、确定性跨日管线与批量归还，以及一套供子 Mod
接入的强类型扩展 API。

- 约 1.8 万行 C# / 55 个源文件，`netstandard2.1`，离线编译
- `<Capabilities />` 全空，通过官方 `ModScanner v4`，不申请文件/网络/反射权限
- 所有平衡数值外置于 `config/*.json`，业务代码零硬编码
- 中英双语本地化按 key 严格对齐（258 条台词语料 + 物品 + 提示模板）
- 本仓库**不含成人或违禁内容**；垂类内容由依赖本 API 的独立子 Mod 提供

编译：`dotnet build WildeHumanMod.csproj -c Release -p:GameDir="<游戏安装目录>"`。
