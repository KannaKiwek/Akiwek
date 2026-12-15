# KannaKiwek v2.4.0

## What's New in 2.4.0

### Hybrid Rust Core v1.2.0 & Zero-Disk SharedMemory v3
- **512 KB Shared-Memory Config Bus (`Local\KannaKiwek.RustArmyBus.v3`)**: Expanded SHM config buffer from 64 KB to 512 KB (`MAX_MEMBER_JSON` 32 KB, `MAX_TARGET_CMD_JSON` 64 KB) so full 383-chapter "All Stories" queues and multi-script Daily Matrix playlists never overflow or serve stale SHM data.
- **Instant Telemetry & Runtime File Housekeeping**: Immediate Rust SHM telemetry removal on tab close + automatic startup cleanup of stale `army_live` `*.tmp` and dead-PID `pid_*.json` / `cmd_pid_*.json` artifacts.

### Headless Mode Live Dashboard & Remote Controls
- **1-Click Remote `Headless ON/OFF` & `Trim RAM` from Manager**: Toggle Headless Mode and trigger working-set RAM trimming across all live client tabs directly from Manager (`F2P Roadmap Planner` and `Army Ops`) without opening individual tabs.
- **Dedicated `LIVE AKTIVITAS / MAP` Column & Smart ETA in `F2P Roadmap Planner`**: Real-time 2.5s flicker-free in-place updates showing `[HEADLESS]` status badges, live monster/HP/carry actions, map/cell/class, live `TempInv` & `ItemBought` drops (`Exalted Node`, `Shard`, `Relic`, `Forgemetal`), multi-tier `Exalted Apotheosis` weapon tracking (`Alpha → Omega → Ultima → Penultima/Unity`), live farming speed/ETA (`+X/j • ETA`), and a live activity log feed with 1-click **Copy Log**.

### Ultra Boss Meta, Mandatory 9-Class Queue & Party Stability
- **Strict Best-For-Ultra Meta Mode & Mandatory 9-Class All-Account Roster**: Enforces #1 meta Ultra compositions with automatic missing-hero farm + Carry, plus a 1-click sequential 9-class F2P Ultra roster queue (`Wajib Semua Class Ultra (+Carry)`).
- **Sticky Party Leader & Anti-Disband Protection**: Separated in-game `LoggedIn` state from `Alive` so Leader combat deaths/respawns never trigger false "Offline" fallback disband-reinvite loops, backed by unified `ResolveEffectiveLeader(...)`, pre-command SHM heartbeats, and 2-check wrong-party hysteresis.
- **Respawn-Safe IPC Commands & Healer-Safe Script Watchdog**: `ApplyRole`, `JoinRoom`, `GatherToLeader`, `SmartEnhanceNow`, and `PreparePreQuestLoadoutAndRoom` wait up to 12s for respawn instead of dropping commands during death; `ScriptWatchdogService` now counts healer/buffer actions as progress and skips destructive `Map.Reload()` during active Ultra Boss combat.
- **Smart Process Watchdog & Full 13-Server Parity**: Distinguishes intentional user closes (`X` window, tab close, Launcher `Stop`, Manager `ExitAll`/`TrayExit`) from genuine crashes, eliminates `skua_global_playlist.json` multi-tab races via per-PID `RunScriptPlaylist` IPC, and aligns all 13 AQW servers (`Yokai (SEA)`, `Twig`, `Alteon`, `Sepulchure`, etc.) across Manager.

### Portable Requirements
- Extract `KannaKiwek-v2.4.0-win-x64-Portable.zip` anywhere and launch `KannaKiwek.Manager.exe` or `KannaKiwek.exe` (requires [.NET 9 Desktop Runtime (Windows x64)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)). Includes native `kannakiwek_rust.dll`, all 6 plugins, bundled Java 21 runtime, FFDec, and `QuestData.json`.

# KannaKiwek v2.3.0

## What's New in 2.3.0

### KannaKiwek Manager — Army Ops, Watchdog, F2P Roadmap & AFK Recap
- **1-Click Army Mission Launcher (`Army Ops`)**: Launch saved F2P missions (`Ultra Dailies 4-Man`, `Ultra Speaker`, `Champion Drakath`, `Story Party Bertahap`, `Custom Script + Auto Carry`) from Checked Accounts, All Accounts, or Groups with staggered Tabbed Host launches, automatic in-game login barrier, auto-party, `Ultrasv2/*.cfg` generation, and Hero-Gate Carry fallback.
- **Process Watchdog & Auto-Relaunch Supervisor (`Army Ops`)**: Monitors supervised tabs every 3 seconds; automatically relaunches unexpectedly exited/crashed client tabs (with hourly rate limit) and recycles tabs that exceed a configurable RAM budget (`MaxRamMb`), rejoining the same server and Tabbed Host.
- **F2P Account Roadmap & Prerequisite Planner (`Roadmap & Recap`)**: Evaluates all indexed accounts across 10 F2P goals (Ultra Core Readiness, AP, LoO, SC, VHL, LR, CAV, VDK, NSoD, Exalted Apotheosis), showing exact missing levels/reagents and offering 1-click **Farm Missing (+Carry)** and **Send to Queue**.
- **AFK Session Recap & Farming Rate Tracker (`Roadmap & Recap`)**: Tracks baseline-to-current Gold/hr, Level ups, new Class/Boost unlocks, and key reagent/Insignia hourly rates + ETAs across all accounts with 1-click **Copy Recap** and **Mulai Sesi Baru**.

# KannaKiwek v2.2.0

## What's New in 2.2.0

### Army Command Hub, Ultra F2P Tactician & Staged Party Mode
- **7-Pillar Army Progression Matrix**: Unified cross-account tracking for **Event Bulanan** (per-chapter parity matching Event Tracker), **Story (Party)** (19+ sagas with sequential **Run Bertahap (Party)** and automatic `[Mem]`/`[Upholder]` filtering for F2P squads), **Farming Class**, **Badges**, **Forge Enhancements**, **Boost Gear 51%/75%**, and **Ultra Bosses**.
- **Ultra F2P Tactician & Hero-Gate Auto-Farm**: Auto-detects owned classes across Inventory & Bank, syncs `Ultrasv2/*.cfg` options across all 12 Ultra presets with strict 4-player room capping (`ArmySize <= 4`), and farms missing heroes with team Carry Support before chaining into Ultra.
- **Auto Carry Support Focus Queue & Cell-Exact Assist**: Finished/idle teammates follow unfinished runners across maps/rooms/houses (`Enter`/`Spawn` join then target cell `Jump`), attacking exact cell monster IDs (`manualMapIDs`) while concentrating on 1 target until done (`Fokus 1 Target`) or splitting evenly.
- **Reliability & Diagnostics**: Serialized cross-process `ArmyCommandQueue` (`SemaphoreSlim`), idle-capable `StrongReferenceMessenger` Party Invite/Summon auto-accept, Auto Server Sync with Leader, auto-yielding Room Guard on `Goto` / multi-map scripts, and 1-click **Copy Log** / **Simpan Log** diagnostic export.

### Portable Requirements
- Extract `KannaKiwek-v2.2.0-win-x64-Portable.zip` anywhere and launch `KannaKiwek.Manager.exe` or `KannaKiwek.exe` (requires [.NET 9 Desktop Runtime (Windows x64)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)).

# KannaKiwek v2.1.6

## What's New in 2.1.6

### Army Command Hub, Event Tracker & KannaKiwek Identity
- **Army Command Hub (`Plugins -> Army Hub` & Tabbed Host Quick Army Bar)**: Live multi-tab squad telemetry (`Idle`/`Farming`/`Supporting`/`Stuck`), Anti-Desync Private Room Guard, Ready-Check barrier with Auto-Start, Comp Presets (Ultra Bosses/Farm/Story) & Pre-Flight Scroll/Elixir checks, Shared Goal **Stay Support Until All Done**, Coordinated Wipe Reset & Group Stall Watchdog, and a 6-Pillar Progression Matrix (Event Bulanan, Farming Class, Badges, Forge Enhancements, Boost Gear 51%/75%, Ultra Bosses).
- **Event Tracker Plugin (`Plugins -> Event Tracker`)**: Automatic monthly AQW seasonal event calendar (`EST` server time + live `game.aq.com` release banner + overlap/carry-over detection), real-time story quest progress tracking per chapter (`SELESAI` / `KURANG N QUEST` / `ADA UPDATE`) with 1-click per-chapter **Start**, **Baru Diupdate** filter, batch **Check Semua Live** map verification, missing quest clipboard copy, Explorer shortcut, and 1-click **Run Main** / **Run All Seasonal**.
- **Custom KannaKiwek Identity**: Standalone `KannaKiwek.sln` & `KannaKiwek.*` solution structure, `KannaKiwek.exe` and `KannaKiwek.Manager.exe` executables, and custom Royal Gold (Manager) and Platinum-Amethyst (Client) emblems.

### Ultra-Lean Performance & Multi-Tab Reliability
- **Deferred Background Throttling & Ghost Viewport**: Waits until login, world load, and relogin finish before applying 1-FPS background throttling and `WM_PAINT` suppression, eliminating multi-tab loading hangs.
- **Shared Roslyn Script Cache, Memory Guard & Staggered Relogin**: Faster script startups, automatic working-set trimming, and cross-process staggered relogin slots.
- **Daily Matrix & Empire Vault**: Cross-account inventory/bank/quest tracker with Task Scheduler queueing and live-tab playlist dispatch.
- **Ultra Boss Sync & Farming Goal Overlay**: Cross-process Ultra boss IPC coordinator and live item target progress bar.

### Quick Account Launch & OMNISCOPE
- **Quick Account Launch (`Ctrl+Shift+L`)**: Launch single accounts, selections, or groups into tabs or separate windows with duplicate-login protection.
- **Hotkey Editor**: Bindable actions with full action browser.
- **OMNISCOPE Plugin**: Live telemetry, game-data workspace, and SWF inspection with bundled portable Java 21 runtime.
- **Avalonia 12 & Server Latency Colors**: Modernized UI, colored server ping indicators, and enhanced Script Watchdog.

# KannaKiwek v2.1.5

## What's New in 2.1.5
- **Manager Task Scheduler**: Interval and daily scheduled automation queues with optional client restarts between scripts.
- **Autonomous Script Watchdog & Pause/Resume**: Detects stalls automatically and supports pause/resume without losing script state.
