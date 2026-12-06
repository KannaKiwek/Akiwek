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
