<div align="center">

<img src="docs/assets/banner.png" alt="KannaKiwek Banner" width="100%" />

<p align="center">
  <a href="https://github.com/KannaKiwek/Akiwek/releases"><img src="https://img.shields.io/badge/Release-v2.2.0-f59e0b?style=for-the-badge&logo=github" alt="Release v2.2.0" /></a>
  <img src="https://img.shields.io/badge/.NET-9.0-7c3aed?style=for-the-badge&logo=dotnet" alt=".NET 9.0" />
  <img src="https://img.shields.io/badge/Avalonia-12-8b5cf6?style=for-the-badge" alt="Avalonia 12" />
  <img src="https://img.shields.io/badge/Platform-Windows%20x64-0284c7?style=for-the-badge&logo=windows" alt="Windows x64" />
  <img src="https://img.shields.io/badge/License-MIT-15803d?style=for-the-badge" alt="MIT License" />
</p>

<p align="center">
  <strong>🌐 Language:</strong>
  <strong>English</strong> ·
  <a href="docs/README.id.md">Bahasa Indonesia</a> ·
  <a href="docs/README.pt-BR.md">Português (BR)</a> ·
  <a href="docs/README.es.md">Español</a> ·
  <a href="docs/README.ja.md">日本語</a>
</p>

<p align="center">
  <a href="#-visual-previews">Visual Previews</a> •
  <a href="#-key-highlights">Key Highlights</a> •
  <a href="#-army-command-hub--7-pillar-matrix">Army Hub &amp; Matrix</a> •
  <a href="#-architecture">Architecture</a> •
  <a href="#-installation">Installation</a> •
  <a href="#-building-from-source">Build from Source</a>
</p>

</div>

---

**KannaKiwek (Akiwek)** is an ultra-lean multi-account AQW desktop client and synchronized army automation suite (`KannaKiwek.exe` & `KannaKiwek.Manager.exe`) built on **Avalonia 12** and **.NET 9**. Designed for low-overhead multi-tab farming, F2P Ultra boss coordination, and seamless party progression without leaving slower accounts behind.

---

## 📸 Visual Previews

### 1. Army Command Hub — Live Squad Telemetry, Carry Support & Diagnostics
Real-time multi-tab status tracking, `Party All`, `Goto Leader`, Auto Server Sync, Anti-Desync Room Guard, serialized Carry Support queue, and 1-click diagnostic log export (**Copy Log** / **Simpan Log**).

<p align="center">
  <img src="docs/assets/preview-army-hub.png" alt="Army Command Hub Preview" width="96%" />
</p>

### 2. Ultra F2P Tactician & Hero-Gate Auto-Farm
Automatic F2P role mapping across Inventory & Bank, synchronized `Ultrasv2/*.cfg` mechanics for all 12 Ultra presets (strictly capped at 4 players per room), and automatic farming of missing heroes with Carry Support before chaining into the Ultra fight.

<p align="center">
  <img src="docs/assets/preview-ultra-f2p.png" alt="Ultra F2P Tactician Preview" width="96%" />
</p>

### 3. 7-Pillar Progression Matrix & Staged Story Party
Track account progress chapter-by-chapter across sagas and seasonal events with F2P script filtering (`[Mem]`/`[Upholder]` excluded automatically when F2P tabs are present) and **Run Bertahap (Party)** so finished accounts automatically help unfinished teammates.

<p align="center">
  <img src="docs/assets/preview-matrix.png" alt="7-Pillar Progression Matrix Preview" width="96%" />
</p>

---

## ✨ Key Highlights

### ⚡ Ultra-Lean Multi-Client Performance
- **Shared Roslyn Script Cache:** Atomic cross-process compilation cache (`SaveGeneratedCode = false`, MVID invalidation) for near-instant multi-tab script startup.
- **Auto Working-Set Memory Guard & Deferred Ghost Viewport:** Suspends background Flash `WM_PAINT`/`WM_ERASEBKGND` cycles and drops idle background tabs to **1 FPS** after login and world load complete, minimizing RAM & CPU usage without breaking login.
- **Staggered Multi-Tab Relogin & Fleet Server Failover:** Cross-process staggered login slots and shared latency/health tracking prevent simultaneous login storms.
- **Tabbed Client Host & Quick Launch:** Launch, tile (Grid View), resize, broadcast scripts, and control tabs from one unified window (`Ctrl+Shift+L`).

### 🤖 Manager & Plugin Ecosystem
- **Army Command Hub & Quick Army Bar:** Full multi-account command center detailed below.
- **Event Tracker Plugin:** Automatic monthly AQW seasonal calendar (`EST` server time + live release detection + carry-over awareness), chapter quest progress, batch **Check Semua Live**, **Baru Diupdate** filter, and 1-click seasonal launchers.
- **Empire Vault:** Unified cross-account overview for inventories, banks, Gold, AdventureCoins, classes, and quests.
- **Daily & Weekly Reset Matrix:** Cross-account daily/weekly completion matrix with 1-click Task Scheduler queueing and live playlist dispatch.
- **OMNISCOPE Observatory:** Live entity, aura, quest, shop, and SWF inspector bundled with **FFDec** and a private **Temurin Java 21** runtime.
- **Ultra Boss Sync & Goal Overlay:** Cross-process memory-mapped IPC taunt coordination (`Combat -> Ultra Boss Sync`) and live inventory/bank farming target progress bars.
- **ButlerV5, Cosmetics, Daily Tracker & Safe Patch Guard:** Companion follower automation, cosmetics tools, daily checklist, and protected source-sync updater.

### 🌐 Embedded Remote Control
Built-in HTTP remote-control service on port **8088** (configurable in Options) for monitoring and dispatching commands on trusted local networks.

---

## 🎯 Army Command Hub & 7-Pillar Matrix

### 7 Progression Categories Covered
| Pillar | Capabilities & Automation |
| :--- | :--- |
| **1. Event Bulanan** | Per-chapter seasonal parity matching Event Tracker, EST active-month sorting, `Run Bertahap (Party)` support. |
| **2. Story (Party)** | Sequential chapter-by-chapter party execution across 19+ sagas with F2P auto-filtering and participant lockstep barriers. |
| **3. Farming Class** | Endgame & F2P classes (`Void Highlord`, `Legion Revenant`, `Lord Of Order`, `ArchPaladin`, `StoneCrusher`, `Chaos Avenger`, `Verus DoomKnight`, `King's Echo`, `LightCaster`, `Arcana Invoker`, etc.) with Auto Carry. |
| **4. Badges** | Story ARC, Celestial Champion, VHL Badge, Sky Pirate Slayer, and seasonal badges. |
| **5. Forge Enhancements** | Quest-slot verification across all Forge Weapon (`Lacerate`–`Ravenous`), Cape (`Vainglory`–`Lament`), and Helm (`Vim`–`Pneuma`) unlocks. |
| **6. Boost Gear 51% / 75%** | `Necrotic Sword of Doom`, `Exalted Apotheosis`, `Burning Blade of Abezeth`, `Polly Roger`, `Cape of Awe`, `Blinding Light of Destiny`, `Awescended`. |
| **7. Ultra Bosses (12 F2P Presets)** | Full `Ultrasv2` support: TimeInn Trio (`Ezrajal`, `Warden`, `Engineer`), `Tyndarius`, `Dailies`, `Champion Drakath`, `Drago`, `Dage`, `Nulgath`, `Darkon`, `Speaker`, and `Gramiel`. |

### Reliability & Sync Architecture Highlights
- **Serialized Command Queue (`ArmyCommandQueue`):** Ring-buffer file IPC with a per-client `SemaphoreSlim` gate guarantees sequential execution (`PartyInvite` → `ApplyRole` → `RunScript`) with zero overwritten commands or Flash contention.
- **Idle-Capable Party Auto-Accept:** Subscribes directly to `StrongReferenceMessenger` (`ExtensionPacketMessage`) and enables `%xt%zm%cmd%1%partyon%` so idle tabs reliably accept party invites and summons from known squad teammates.
- **Auto Carry Focus Queue & Cell-Exact Assist:** Finished/idle accounts cross maps, rooms, and houses safely (`Enter`/`Spawn` join then target cell `Jump`) and pass target-cell monster `manualMapIDs` to `StartAutoAttack(...)`.

---

## 🧭 Architecture

```mermaid
flowchart LR
    UI["Army Command Hub & Manager<br/>Avalonia 12 (.NET 9)"] --> CFG["Shared Live State<br/>army_live/army_config.json + cmd queues"]
    CFG --> COORD["Cross-Process ArmyCoordinatorService<br/>Per-Tab 1.5s Tick + Semaphore Gate"]
    COORD --> PARTY["Messenger Party Listener<br/>pi / ps Auto-Accept + Staged Barriers"]
    COORD --> ULTRA["Ultrasv2/*.cfg & Role Equip<br/>Bank Load + Boost Gear + Scrolls"]
    COORD --> FLASH["AS3 Flash Bridge<br/>Ghost Viewport 1 FPS + Memory Guard"]
```

---

## 📦 Installation

Pre-built Windows x64 portable packages are available on the **[KannaKiwek (Akiwek) Releases](https://github.com/KannaKiwek/Akiwek/releases)** page.

| Package | Contents & Usage |
| :--- | :--- |
| **Portable ZIP (`KannaKiwek-v2.2.0-win-x64-Portable.zip`)** | Extract anywhere and launch `KannaKiwek.Manager.exe` or `KannaKiwek.exe` (requires [.NET 9 Desktop Runtime (Windows x64)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)). Includes all plugins, bundled Java 21 runtime, FFDec, and `QuestData.json`. |

---

## 🛠️ Building from Source

### Requirements
- **Windows x64** (required for desktop client & Flash/COM integration)
- **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**
- **Java 8 JDK** on `PATH` (for first-time Apache Flex AS3 SWF compilation)

### Build & Package Commands
```powershell
dotnet restore KannaKiwek.sln
dotnet build KannaKiwek.sln -c Release --no-restore
powershell -ExecutionPolicy Bypass -File BuildTools\package-build.ps1
```
Packaged binaries, plugins, and `QuestData.json` are output to `Build\`.

---

## 📁 Project Layout

| Directory | Purpose |
| :--- | :--- |
| `KannaKiwek.App.Avalonia/` | Main desktop client (`KannaKiwek.exe`). |
| `KannaKiwek.Manager.Avalonia/` | Account & automation Manager (`KannaKiwek.Manager.exe`). |
| `KannaKiwek.Core*` | Core runtime services, coordinator IPC, APIs, models, and utilities. |
| `KannaKiwek.Shared.Avalonia/` | Shared Avalonia UI components, dark/light themes, and icons. |
| `KannaKiwek.Plugin.*` | Bundled plugins (`ArmyHub`, `EventTracker`, `Omniscope`, `ButlerV5`, `Cosmetics`, `DailyTracker`). |
| `KannaKiwek.AS3/` | ActionScript 3 Flash bridge sources and SWF build setup. |
| `BuildTools/` | Release packaging and runtime-staging scripts. |
| `FFDec/` | Bundled FFDec tooling used by OMNISCOPE. |

---

## 📜 License and Disclaimer

**Educational and personal use only.** This software is provided "as-is" under the MIT License. Original game assets and data remain the property of their respective owners. Use of automation tools may violate the associated game's Terms of Service.
