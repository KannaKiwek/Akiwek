<div align="center">

<img src="assets/banner.png" alt="KannaKiwek バナー" width="100%" />

<p align="center">
  <a href="https://github.com/KannaKiwek/Akiwek/releases"><img src="https://img.shields.io/badge/リリース-v2.4.0-f59e0b?style=for-the-badge&logo=github" alt="リリース v2.4.0" /></a>
  <img src="https://img.shields.io/badge/Rust-Hybrid%20Core-dea584?style=for-the-badge&logo=rust" alt="Rust Hybrid Core" />
  <img src="https://img.shields.io/badge/.NET-9.0-7c3aed?style=for-the-badge&logo=dotnet" alt=".NET 9.0" />
  <img src="https://img.shields.io/badge/Avalonia-12-8b5cf6?style=for-the-badge" alt="Avalonia 12" />
  <img src="https://img.shields.io/badge/対応OS-Windows%20x64-0284c7?style=for-the-badge&logo=windows" alt="Windows x64" />
  <img src="https://img.shields.io/badge/ライセンス-MIT-15803d?style=for-the-badge" alt="MIT ライセンス" />
</p>

<p align="center">
  <strong>🌐 言語:</strong>
  <a href="../README.md">English</a> ·
  <a href="README.id.md">Bahasa Indonesia</a> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <a href="README.es.md">Español</a> ·
  <strong>日本語</strong>
</p>

<p align="center">
  <a href="#-ビジュアルプレビュー">プレビュー</a> •
  <a href="#-主な特徴">主な特徴</a> •
  <a href="#-army-command-hub--7ピラーマトリクス">Army Hub &amp; マトリクス</a> •
  <a href="#-アーキテクチャ">アーキテクチャ</a> •
  <a href="#-インストール">インストール</a> •
  <a href="#-ソースからのビルド">ビルド方法</a>
</p>

</div>

---

**KannaKiwek (Akiwek)** は、**Avalonia 12** と **.NET 9** で構築された超軽量マルチアカウント対応 AQW デスクトップクライアント＆連携自動化スイート（`KannaKiwek.exe` / `KannaKiwek.Manager.exe`）です。低負荷での多窓周回、F2P 向け Ultra ボス連携、そしてパーティ全体で足並みを揃えた進行に特化しています。

---

## 📸 ビジュアルプレビュー

### 1. Army Command Hub — ライブ状態監視・キャリー支援・診断ログ
複数タブの状態をリアルタイムで把握し、`Party All`、`Goto Leader`、自動サーバー同期、Room Guard、順番待ちの Carry Support、ワンクリックのログ出力（**Copy Log** / **Simpan Log**）を利用できます。

<p align="center">
  <img src="assets/preview-army-hub.png" alt="Army Command Hub プレビュー" width="96%" />
</p>

### 2. Ultra F2P タクティシャン & 不足ヒーロー自動周回
インベントリとバンクから所持クラスを自動検出し、全 12 種類の Ultra ボス用 `Ultrasv2/*.cfg`（ルーム最大 4 人制限）を自動設定。不足クラスがある場合はパーティのキャリー支援で先に取得してから Ultra へ進みます。

<p align="center">
  <img src="assets/preview-ultra-f2p.png" alt="Ultra F2P Tactician プレビュー" width="96%" />
</p>

### 3. 7 ピラー進行マトリクス & 段階的ストーリーパーティ
サーガや月例イベントをチャプター単位で全アカウント同時管理。F2P 部隊向けに会員限定スクリプト（`[Mem]`/`[Upholder]`）を自動除外し、完了済みアカウントが未完了メンバーを自動支援する **Run Bertahap (Party)** に対応しています。

<p align="center">
  <img src="assets/preview-matrix.png" alt="7ピラー進行マトリクス プレビュー" width="96%" />
</p>

---

## ✨ 主な特徴

### ⚡ 超軽量マルチクライアント性能
- **Hybrid Rust Core (`kannakiwek_rust.dll`):** ゼロディスク Win32 共有メモリ v3 IPC（`512 KB`）＆ Rayon 並列スキャナーで多窓テレメトリを高速化。
- **共有 Roslyn スクリプトキャッシュ:** プロセス間でコンパイル済みキャッシュを安全に共有し、多窓スクリプト起動を高速化。
- **メモリ自動保護・Ghost Viewport・リモート Headless 制御:** バックグラウンドタブを **1 FPS** へ抑止し、Manager からワンクリックで **Headless ON/OFF** と **Trim RAM** を実行可能。
- **段階的リログイン & 全 13 AQW サーバー対応:** `Yokai (SEA)`、`Twig`、`Alteon`、`Sepulchure` を含む全 13 サーバーに対応。
- **統合タブホスト & クイックランチャー:** 1 つのウィンドウからタブの起動・グリッド配置・一括スクリプト実行を操作できます（`Ctrl+Shift+L`）。

### 🤖 マネージャー & プラグイン群
- **Manager `Army Ops`・`Seasons & Scripts`・スマート Watchdog:** ワンクリックミッション起動、手動終了検知（意図的に閉じたタブを再起動しない）、Strict Ultra Meta モード＆全アカウント 9 クラス取得キュー（Auto Carry 付き）。
- **Headless ライブダッシュボード（`F2P Roadmap Planner` / `AFK Session Recap`）:** 専用の `LIVE AKTIVITAS / MAP` 列、`[HEADLESS]` 表示、`TempInv`・ショップ購入のリアルタイム反映、時速・ETA 表示、ワンクリック **Copy Live Log**。
- **Army Command Hub & クイック Army バー:** リーダー固定の解散防止ロジック＆リスポーン待機対応コマンドを搭載。
- **Event Tracker Plugin:** サーバー時間（`EST`）基準の月例イベントカレンダー、チャプター別進捗表示、一括起動を搭載。
- **Empire Vault:** 全アカウントのインベントリ、バンク、Gold、AC、クラス、クエスト状況を横断表示。
- **Daily & Weekly Reset Matrix:** 日課・週課の未完了アカウントを一覧化し、ワンクリックでスケジュール登録。
- **OMNISCOPE Observatory:** **FFDec** と専用 **Temurin Java 21** を同梱したリアルタイム SWF・エンティティ・クエスト解析ツール。
- **Ultra Boss Sync & 目標オーバーレイ:** プロセス間共有メモリによるタウント同期と目標アイテム進捗バー。
- **ButlerV5 / Cosmetics / Daily Tracker / Safe Patch Guard:** 追従支援、外見管理、日課チェックリスト、安全なアップデート機能。

### 🌐 リモートコントロール HTTP API
信頼できるローカルネットワーク向けにポート **8088**（オプションで変更可能）で監視・操作用 HTTP サービスを内蔵しています。

---

## 🎯 Army Command Hub & 7 ピラーマトリクス

| ピラー | カバー範囲と自動化 |
| :--- | :--- |
| **1. 月例イベント** | Event Tracker と同じチャプター別進捗解析、EST 開催月順ソート、段階的パーティ実行に対応。 |
| **2. ストーリー (Party)** | 19 以上の主要サーガをチャプターごとに同期進行。F2P フィルタと全員完了バリアを内蔵。 |
| **3. クラス周回** | `Void Highlord`、`Legion Revenant`、`Lord Of Order`、`ArchPaladin`、`StoneCrusher`、`Chaos Avenger`、`Verus DoomKnight`、`King's Echo`、`LightCaster`、`Arcana Invoker` 等に対応（Auto Carry 付き）。 |
| **4. バッジ** | Story ARC、Celestial Champion、VHL Badge、Sky Pirate Slayer、季節イベントバッジ。 |
| **5. Forge 強化** | Weapon / Cape / Helm 各 Forge 解放状況をクエストスロットで直接判定。 |
| **6. ブースト装備 (51% / 75%)** | `Necrotic Sword of Doom`、`Exalted Apotheosis`、`Burning Blade of Abezeth`、`Polly Roger`、`Cape of Awe`、`Blinding Light of Destiny`、`Awescended`。 |
| **7. Ultra ボス (12 F2P プリセット)** | `Ultrasv2` 完全対応：TimeInn トリオ、`Tyndarius`、`Dailies`、`Champion Drakath`、`Drago`、`Dage`、`Nulgath`、`Darkon`、`Speaker`、`Gramiel`。 |

---

## 🧭 アーキテクチャ

```mermaid
flowchart LR
    UI["Army Command Hub & Manager<br/>Avalonia 12 (.NET 9)"] --> CFG["Zero-Disk Rust SharedMemory v3 (512 KB)<br/>kannakiwek_rust.dll + army_live フォールバック"]
    CFG --> COORD["プロセス間 ArmyCoordinatorService<br/>1.5秒 Tick + SemaphoreSlim 制御"]
    COORD --> PARTY["Messenger パーティ受信<br/>pi / ps 自動承認 + 段階的バリア"]
    COORD --> ULTRA["Ultrasv2/*.cfg & ロール装備<br/>自動バンク読込 + ブースト装備 + スクロール"]
    COORD --> FLASH["AS3 Flash ブリッジ<br/>Ghost Viewport 1 FPS + メモリ保護"]
```

---

## 📦 インストール

Windows x64 向けポータブル版は **[KannaKiwek (Akiwek) Releases](https://github.com/KannaKiwek/Akiwek/releases)** から入手できます。

| パッケージ | 内容・使い方 |
| :--- | :--- |
| **ポータブル ZIP (`KannaKiwek-v2.4.0-win-x64-Portable.zip`)** | 任意のフォルダに展開し、`KannaKiwek.Manager.exe` または `KannaKiwek.exe` を起動してください（[.NET 9 Desktop Runtime Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/9.0) が必要）。`kannakiwek_rust.dll`、全 6 プラグイン、Java 21、FFDec、`QuestData.json` が同梱されています。 |

---

## 🛠️ ソースからのビルド

### 必要環境
- **Windows x64**
- **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**
- **Java 8 JDK**（`PATH` 設定済み、初回 Apache Flex AS3 SWF コンパイル用）

```powershell
dotnet restore KannaKiwek.sln
dotnet build KannaKiwek.sln -c Release --no-restore
powershell -ExecutionPolicy Bypass -File BuildTools\package-build.ps1
```
パッケージ済みバイナリおよびプラグインは `Build\` へ出力されます。

---

## 📁 プロジェクト構成

| ディレクトリ | 役割 |
| :--- | :--- |
| `KannaKiwek.App.Avalonia/` | メインデスクトップクライアント（`KannaKiwek.exe`）。 |
| `KannaKiwek.Manager.Avalonia/` | アカウント・自動実行マネージャー（`KannaKiwek.Manager.exe`）。 |
| `KannaKiwek.Core*` | コアサービス、Army コーディネーター、スクリプト API、モデル群。 |
| `KannaKiwek.Native.Rust/` | ネイティブ Rust x86_64 コア（`kannakiwek_rust.dll`）：SharedMemory v3・Rayon スキャナー。 |
| `KannaKiwek.Shared.Avalonia/` | 共有 Avalonia UI コンポーネント、テーマ、アイコン。 |
| `KannaKiwek.Plugin.*` | 同梱プラグイン（`ArmyHub`、`EventTracker`、`Omniscope`、`ButlerV5`、`Cosmetics`、`DailyTracker`）。 |
| `KannaKiwek.AS3/` | ActionScript 3 Flash ブリッジソース。 |
| `BuildTools/` | リリース用パッケージスクリプト。 |
| `FFDec/` | OMNISCOPE 用の同梱 FFDec ツール群。 |

---

## 📜 ライセンスと免責事項

**教育および個人利用目的のみ。** 本ソフトウェアは MIT ライセンスのもと現状有姿（"as-is"）で提供されます。ゲーム内の資産およびデータの権利は各権利所有者に帰属します。自動化ツールの使用は対象ゲームの利用規約に違反する可能性があります。
