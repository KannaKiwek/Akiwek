# KannaKiwek (Akiwek)

**KannaKiwek** is a modern, Ultra-Lean multi-account AQW desktop client and automation suite (`KannaKiwek.exe` & `KannaKiwek.Manager.exe`) built on Avalonia 12 and .NET 9.

---

## Highlights

### Ultra-Lean Multi-Client Performance

- **Shared Roslyn Script Cache:** Atomic cross-process compilation cache (`SaveGeneratedCode = false`, MVID invalidation) for near-instant multi-tab script startup.
- **Auto Working-Set Memory Guard & Deferred Ghost Viewport:** Suspends background Flash `WM_PAINT`/`WM_ERASEBKGND` cycles and drops background tabs to 1 FPS safely **after** login and world load finish, trimming memory automatically without disrupting multi-tab login.
- **Staggered Multi-Tab Relogin & Fleet Server Failover:** Cross-process staggered login slots and shared latency/health cache to prevent login bursts.
- **Tabbed Client Host & Quick Launch:** Run, resize, tile (Grid View), broadcast scripts, and manage multiple game accounts from a single unified workspace (`Ctrl+Shift+L`).

### KannaKiwek Manager & Plugins

- **Empire Vault:** Unified cross-account inventory, bank, gold, AC, class, and quest overview.
- **Daily & Weekly Reset Matrix:** Track missing dailies/weeklies across all managed accounts with 1-click Task Scheduler queueing and live-tab playlist dispatch.
- **Event Tracker Plugin:** Automatic monthly AQW seasonal event calendar (`EST` server time + live game release banner + overlap/carry-over detection), real-time story quest progress tracking per chapter with 1-click per-chapter **Start**, batch **Check Semua Live** map verification, **Baru Diupdate** filter, and 1-click **Run All Seasonal** / **Run Main**.
- **Army Command Hub Plugin & Quick Army Bar:** Real-time multi-tab live telemetry, Auto Server Sync with Leader, Anti-Desync Private Room Guard, Ready-Check barrier + auto-start, F2P Ultra Tactician + Hero-Gate auto-farm, Auto Carry Support queue, Staged Story/Event Party mode, Group Wipe/Stall Watchdog, Tabbed Host Quick Army Bar (`Sync Room`, `Goto Leader`, `Party All`, `Pause/Resume`, `Relog Stuck`), and a 7-Pillar Army Progression Matrix.
- **OMNISCOPE Observatory:** Live entity, aura, quest, shop, and SWF intelligence workspace bundled with FFDec and a private Temurin Java 21 runtime.
- **Ultra Boss Sync (`Combat -> Ultra Boss Sync`):** Cross-process memory-mapped IPC coordination for synchronized Ultra boss taunts and rotations.
- **Goal-Driven Farming Target Overlay:** Real-time inventory/bank target progress bar inside Script Loader & Scheduler.
- **Manager Task Scheduler:** Interval and daily scheduled automation queues with optional client restarts.
- **ButlerV5, Cosmetics, Daily Tracker & Safe Patch Guard:** Multi-account follower coordination, cosmetics tools, daily quest checklist, and protected source-sync updater.

### Army Command Hub & F2P Multi-Account Automation

- **7-Pillar Army Progression Matrix:** Track cross-account completion and launch scripts directly across **Monthly Events** (per-chapter parity matching Event Tracker), **Story (Party)**, **Farming Classes**, **Badges**, **Forge Enhancements**, **Boost Gear 51%/75%**, and **Ultra Bosses**.
- **Staged Story & Event Party Mode (`Run Bertahap (Party)`):** Runs story sagas and seasonal events sequentially chapter-by-chapter with participant tracking so no teammate is left behind, auto-filtering member-only (`[Mem]`/`[Member]`/`[Upholder]`) scripts for F2P squads while finished accounts automatically transition into Carry Support.
- **Auto Carry Support & Focus-First Queue:** Finished or idle tabs automatically follow unfinished teammates across maps, instances, and houses and attack monsters in the target's exact cell (`manualMapIDs`), concentrating helpers on 1 teammate until done before rotating (`Fokus 1 Target` or `Split`).
- **Ultra F2P Tactician & Hero-Gate Auto-Farm:** Automatically assigns optimal F2P roles per account, loads Bank items and equips classes, boost weapons, scrolls/potions, and skill presets, generates `Ultrasv2` `.cfg` mechanic options across all 12 Ultra presets with strict 4-player room capping (`ArmySize <= 4`), and farms missing heroes with team Carry Support before chaining into Ultra.
- **Live Squad Sync, Watchdog & Diagnostics:** Features Auto Server Sync with Leader, Anti-Desync Private Room Guard (auto-yields on `Goto` / multi-map scripts), Ready-Check barrier + auto-start, Shared Goal Stay-Support, Group Wipe Reset & Stall Auto-Relog, idle-capable Party Invite/Summon auto-accept, serialized cross-process command queue (`PartyInvite` → `ApplyRole` → `RunScript`), live progress banner, and 1-click **Copy Log** / **Simpan Log** diagnostic export.

### Remote Control

KannaKiwek includes an embedded HTTP remote-control service on port **8088** (configurable in Options) for monitoring and controlling active accounts on trusted local networks.

---

## Installation

Pre-built Windows portable packages are published on the [KannaKiwek (Akiwek) Releases page](https://github.com/KannaKiwek/Akiwek/releases).

| Package | Description |
| --- | --- |
| **Portable ZIP (`KannaKiwek-*-win-x64.zip`)** | Extract and run `KannaKiwek.Manager.exe` or `KannaKiwek.exe` directly with all plugins, bundled Java 21 runtime, FFDec, and `QuestData.json`. |

---

## Building from Source

### Requirements

- Windows x64 for the desktop client and Flash/COM integration.
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).
- A Java 8 JDK on PATH for first-time ActionScript (Apache Flex) compiler setup.

### Build & Package

```cmd
dotnet restore KannaKiwek.sln
dotnet build KannaKiwek.sln -c Release --no-restore
powershell -ExecutionPolicy Bypass -File BuildTools\package-build.ps1
```

Packaged binaries, plugins, and `QuestData.json` are output to `Build\`.

---

## Project Layout

| Directory | Purpose |
| --- | --- |
| `KannaKiwek.App.Avalonia/` | Main KannaKiwek desktop client (`KannaKiwek.exe`). |
| `KannaKiwek.Manager.Avalonia/` | Account and automation Manager (`KannaKiwek.Manager.exe`). |
| `KannaKiwek.Core*` | Core runtime services, APIs, models, and utilities. |
| `KannaKiwek.Shared.Avalonia/` | Shared Avalonia UI components, themes, and custom KannaKiwek icons. |
| `KannaKiwek.Plugin.*` | Bundled client plugins (Army Hub, Event Tracker, OMNISCOPE, ButlerV5, Cosmetics, Daily Tracker). |
| `KannaKiwek.AS3/` | ActionScript 3 bridge sources and compiler setup. |
| `BuildTools/` | Packaging and runtime-staging scripts. |
| `FFDec/` | Bundled FFDec tooling used by OMNISCOPE. |

---

## License and Disclaimer

**Educational and personal use only.** This software is provided "as-is" under the MIT License. Original game assets and data remain the property of their respective owners. Use of automation tools may violate the associated game's Terms of Service.
