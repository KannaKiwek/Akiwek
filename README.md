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
- **Army Command Hub Plugin & Quick Army Bar:** Real-time multi-tab live telemetry, Anti-Desync Private Room Guard, Ready-Check barrier + auto-start, Role/Comp Presets & Pre-Flight Scroll/Elixir checks, Shared Goal Stay-Support mode, Group Wipe/Stall Watchdog, Tabbed Host Quick Army Bar (`Sync Room`, `Goto Leader`, `Party All`, `Pause/Resume`, `Relog Stuck`), and a 6-Pillar Army Progression Matrix (Monthly Events, Classes, Badges, Forge Enhancements, Boost Gear 51%/75%, Ultra Bosses).
- **OMNISCOPE Observatory:** Live entity, aura, quest, shop, and SWF intelligence workspace bundled with FFDec and a private Temurin Java 21 runtime.
- **Ultra Boss Sync (`Combat -> Ultra Boss Sync`):** Cross-process memory-mapped IPC coordination for synchronized Ultra boss taunts and rotations.
- **Goal-Driven Farming Target Overlay:** Real-time inventory/bank target progress bar inside Script Loader & Scheduler.
- **Manager Task Scheduler:** Interval and daily scheduled automation queues with optional client restarts.
- **ButlerV5, Cosmetics, Daily Tracker & Safe Patch Guard:** Multi-account follower coordination, cosmetics tools, daily quest checklist, and protected source-sync updater.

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
