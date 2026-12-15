<div align="center">

<img src="assets/banner.png" alt="Banner KannaKiwek" width="100%" />

<p align="center">
  <a href="https://github.com/KannaKiwek/Akiwek/releases"><img src="https://img.shields.io/badge/Rilis-v2.4.0-f59e0b?style=for-the-badge&logo=github" alt="Rilis v2.4.0" /></a>
  <img src="https://img.shields.io/badge/Rust-Hybrid%20Core-dea584?style=for-the-badge&logo=rust" alt="Rust Hybrid Core" />
  <img src="https://img.shields.io/badge/.NET-9.0-7c3aed?style=for-the-badge&logo=dotnet" alt=".NET 9.0" />
  <img src="https://img.shields.io/badge/Avalonia-12-8b5cf6?style=for-the-badge" alt="Avalonia 12" />
  <img src="https://img.shields.io/badge/Platform-Windows%20x64-0284c7?style=for-the-badge&logo=windows" alt="Windows x64" />
  <img src="https://img.shields.io/badge/Lisensi-MIT-15803d?style=for-the-badge" alt="Lisensi MIT" />
</p>

<p align="center">
  <strong>🌐 Bahasa:</strong>
  <a href="../README.md">English</a> ·
  <strong>Bahasa Indonesia</strong> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<p align="center">
  <a href="#-preview-antarmuka">Preview Antarmuka</a> •
  <a href="#-fitur-unggulan">Fitur Unggulan</a> •
  <a href="#-army-command-hub--7-pilar-matrix">Army Hub &amp; Matrix</a> •
  <a href="#-arsitektur-sistem">Arsitektur</a> •
  <a href="#-instalasi">Instalasi</a> •
  <a href="#-build-dari-source">Build dari Source</a>
</p>

</div>

---

**KannaKiwek (Akiwek)** adalah client desktop AQW multi-akun super-ringan dan suite otomasi party terkoordinasi (`KannaKiwek.exe` & `KannaKiwek.Manager.exe`) yang dibangun dengan **Avalonia 12** dan **.NET 9**. Dirancang untuk farming multi-tab hemat RAM/CPU, koordinasi boss Ultra khusus **F2P**, dan progres party yang kompak tanpa saling meninggalkan.

---

## 📸 Preview Antarmuka

### 1. Army Command Hub — Telemetri Live Squad, Carry Support & Diagnostik
Pantau status tiap tab secara real-time, kirim `Party All` dan `Goto Leader`, aktifkan Auto Server Sync, Anti-Desync Room Guard, antrean **Carry Support** terurut, serta ekspor log lengkap sekali klik (**Copy Log** / **Simpan Log**).

<p align="center">
  <img src="assets/preview-army-hub.png" alt="Preview Army Command Hub" width="96%" />
</p>

### 2. Ultra F2P Tactician & Hero-Gate Auto-Farm
Deteksi otomatis kepemilikan hero di Inventory & Bank, sinkronisasi opsi mekanik `Ultrasv2/*.cfg` untuk 12 preset Ultra (maksimal 4 pemain per room), dan farming otomatis hero yang belum dimiliki dengan bantuan Carry tim sebelum lanjut ke Ultra.

<p align="center">
  <img src="assets/preview-ultra-f2p.png" alt="Preview Ultra F2P Tactician" width="96%" />
</p>

### 3. 7-Pillar Progression Matrix & Story Party Bertahap
Lacak progres Story dan Event Bulanan chapter per chapter across seluruh akun dengan filter otomatis script Member (`[Mem]`/`[Upholder]`) bagi tim F2P, plus tombol **Run Bertahap (Party)** agar akun yang sudah selesai otomatis membantu rekan yang belum.

<p align="center">
  <img src="assets/preview-matrix.png" alt="Preview 7-Pillar Progression Matrix" width="96%" />
</p>

---

## ✨ Fitur Unggulan

### ⚡ Performa Multi-Client Ultra-Lean
- **Hybrid Rust Core (`kannakiwek_rust.dll`):** Bus IPC Zero-Disk Win32 SharedMemory v3 (`512 KB`) & scanner Rayon multi-core untuk telemetri lintas tab instan tanpa membebani SSD.
- **Shared Roslyn Script Cache:** Cache kompilasi lintas proses atomik untuk startup script multi-tab yang instan.
- **Memory Guard, Deferred Ghost Viewport & Remote Headless Mode:** Menangguhkan render Flash latar ke **1 FPS**, plus tombol 1-klik **Headless ON/OFF** & **Trim RAM** langsung dari Manager.
- **Staggered Multi-Tab Relogin & 13 Server AQW Lengkap:** Antrean relog bertahap antar-tab dengan dukungan penuh 13 server AQW (`Yokai (SEA)`, `Twig`, `Alteon`, `Sepulchure`, dll.).
- **Tabbed Client Host & Quick Launch:** Jalankan, susun grid (Grid View), ubah ukuran, sebar script, dan kontrol banyak akun dari satu jendela terpadu (`Ctrl+Shift+L`).

### 🤖 Manager & Ekosistem Plugin
- **Manager `Army Ops`, Hub `Seasons & Scripts` & Smart Process Watchdog:** Peluncur misi 1-klik, deteksi close manual (tidak membuka ulang tab yang ditutup user), peluncur langsung script seasonal/terbaru, mode **Strict Best-For-Ultra Meta**, serta antrean **Wajib Semua Class Ultra (+Carry)** (9 class F2P bertahap).
- **Dashboard Live Headless (`F2P Roadmap Planner` & `AFK Session Recap`):** Kolom khusus `LIVE AKTIVITAS / MAP` dengan badge `[HEADLESS]`, pelacakan `TempInv` & pembelian merge shop real-time, progress multi-tier `Exalted Apotheosis`, kecepatan farm & ETA (`+X/j • ETA`), serta tombol 1-klik **Copy Live Log**.
- **Army Command Hub & Quick Army Bar:** Pusat komando tim multi-akun dengan proteksi Sticky Party Leader anti-disband & eksekusi perintah tahan respawn.
- **Event Tracker Plugin:** Kalender event bulanan AQW otomatis (waktu server `EST` + deteksi rilis live + overlap bulan), tracking quest per-chapter, **Check Semua Live**, filter **Baru Diupdate**, serta peluncuran 1-klik.
- **Empire Vault:** Ringkasan terpadu Inventory, Bank, Gold, AC, Class, dan Quest seluruh akun.
- **Daily & Weekly Reset Matrix:** Cek misi harian/mingguan yang belum tuntas di semua akun dengan antrean Task Scheduler sekali klik.
- **OMNISCOPE Observatory:** Inspektor entity, aura, quest, shop, dan SWF bawaan lengkap dengan **FFDec** dan runtime **Temurin Java 21**.
- **Ultra Boss Sync & Target Overlay:** Sinkronisasi taunt lintas proses (`Combat -> Ultra Boss Sync`) dan progress bar target item/bank real-time.
- **ButlerV5, Cosmetics, Daily Tracker & Safe Patch Guard:** Pendamping party, manajemen kosmetik, checklist harian, dan updater source yang aman.

### 🌐 Remote Control Terintegrasi
Layanan HTTP remote-control bawaan pada port **8088** (dapat diatur di Options) untuk memantau dan mengendalikan akun dari jaringan lokal tepercaya.

---

## 🎯 Army Command Hub & 7-Pilar Matrix

### Cakupan 7 Kategori Progresi
| Pilar | Kemampuan & Otomasi |
| :--- | :--- |
| **1. Event Bulanan** | Daftar per-chapter identik dengan Event Tracker, pengurutan otomatis event aktif bulan EST berjalan, mendukung **Run Bertahap (Party)**. |
| **2. Story (Party)** | Eksekusi chapter demi chapter secara berurutan di 19+ saga dengan filter script non-member F2P & kunci sinkronisasi antar peserta. |
| **3. Farming Class** | Class endgame & F2P (`Void Highlord`, `Legion Revenant`, `Lord Of Order`, `ArchPaladin`, `StoneCrusher`, `Chaos Avenger`, `Verus DoomKnight`, `King's Echo`, `LightCaster`, `Arcana Invoker`, dll.) dengan Auto Carry. |
| **4. Badges** | Story ARC, Celestial Champion, VHL Badge, Sky Pirate Slayer, hingga badge seasonal. |
| **5. Forge Enhancements** | Deteksi quest slot langsung untuk seluruh Forge Weapon (`Lacerate`–`Ravenous`), Cape (`Vainglory`–`Lament`), dan Helm (`Vim`–`Pneuma`). |
| **6. Boost Gear 51% / 75%** | `Necrotic Sword of Doom`, `Exalted Apotheosis`, `Burning Blade of Abezeth`, `Polly Roger`, `Cape of Awe`, `Blinding Light of Destiny`, `Awescended`. |
| **7. Ultra Bosses (12 Preset F2P)** | Dukungan penuh `Ultrasv2`: TimeInn Trio (`Ezrajal`, `Warden`, `Engineer`), `Tyndarius`, `Dailies`, `Champion Drakath`, `Drago`, `Dage`, `Nulgath`, `Darkon`, `Speaker`, dan `Gramiel`. |

### Arsitektur Koordinasi & Anti-Macet
- **Antrean Perintah Berurutan (`ArmyCommandQueue`):** Ring-buffer perintah lintas proses dikawal `SemaphoreSlim`, memastikan `PartyInvite` → `ApplyRole` → `RunScript` berjalan terurut tanpa saling menimpa.
- **Auto-Accept Party saat Idle:** Terhubung langsung ke `StrongReferenceMessenger` (`ExtensionPacketMessage`) plus pengiriman `%xt%zm%cmd%1%partyon%` saat login agar akun yang diam tetap otomatis menerima undangan/summon party tim.
- **Carry Focus Queue & Serangan Presisi Cell:** Helper Carry berpindah map/house dengan aman (`Enter`/`Spawn` lalu `Jump` ke cell target) dan mengunci serangan ke `manualMapIDs` monster di cell yang sama.

---

## 🧭 Arsitektur Sistem

```mermaid
flowchart LR
    UI["Army Command Hub & Manager<br/>Avalonia 12 (.NET 9)"] --> CFG["Zero-Disk Rust SharedMemory v3 (512 KB)<br/>kannakiwek_rust.dll + fallback army_live"]
    CFG --> COORD["ArmyCoordinatorService Lintas-Proses<br/>Tick 1.5s + Semaphore Command Gate"]
    COORD --> PARTY["Messenger Party Listener<br/>Auto-Accept pi/ps + Barrier Bertahap"]
    COORD --> ULTRA["Ultrasv2/*.cfg & Role Equip<br/>Auto Load Bank + Boost Gear + Scroll"]
    COORD --> FLASH["AS3 Flash Bridge<br/>Ghost Viewport 1 FPS + Memory Guard"]
```

---

## 📦 Instalasi

Paket portabel Windows x64 siap pakai tersedia di halaman **[Releases KannaKiwek (Akiwek)](https://github.com/KannaKiwek/Akiwek/releases)**.

| Paket | Isi & Cara Pakai |
| :--- | :--- |
| **ZIP Portabel (`KannaKiwek-v2.4.0-win-x64-Portable.zip`)** | Ekstrak ke folder mana saja lalu jalankan `KannaKiwek.Manager.exe` atau `KannaKiwek.exe` (membutuhkan [.NET 9 Desktop Runtime Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)). Sudah termasuk native `kannakiwek_rust.dll`, 6 plugin, runtime Java 21, FFDec, dan `QuestData.json`. |

---

## 🛠️ Build dari Source

### Kebutuhan
- **Windows x64** (untuk client desktop & integrasi Flash/COM)
- **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**
- **Java 8 JDK** di `PATH` (untuk kompilasi SWF Apache Flex AS3 pertama kali)

### Perintah Build & Package
```powershell
dotnet restore KannaKiwek.sln
dotnet build KannaKiwek.sln -c Release --no-restore
powershell -ExecutionPolicy Bypass -File BuildTools\package-build.ps1
```
Hasil biner, plugin, dan `QuestData.json` akan dikumpulkan di folder `Build\`.

---

## 📁 Struktur Proyek

| Direktori | Fungsi |
| :--- | :--- |
| `KannaKiwek.App.Avalonia/` | Aplikasi utama client game (`KannaKiwek.exe`). |
| `KannaKiwek.Manager.Avalonia/` | Manager akun & penjadwalan otomasi (`KannaKiwek.Manager.exe`). |
| `KannaKiwek.Core*` | Layanan inti, koordinator army, API script, model, dan utilitas. |
| `KannaKiwek.Native.Rust/` | Core native Rust x86_64 (`kannakiwek_rust.dll`): Zero-Disk SharedMemory v3 & scanner Rayon. |
| `KannaKiwek.Shared.Avalonia/` | Komponen UI Avalonia bersama, tema gelap/terang, dan ikon aplikasi. |
| `KannaKiwek.Plugin.*` | Plugin bawaan (`ArmyHub`, `EventTracker`, `Omniscope`, `ButlerV5`, `Cosmetics`, `DailyTracker`). |
| `KannaKiwek.AS3/` | Source bridge ActionScript 3 Flash dan skrip kompilasi SWF. |
| `BuildTools/` | Skrip packaging rilis dan sinkronisasi runtime. |
| `FFDec/` | Tooling FFDec bawaan untuk OMNISCOPE. |

---

## 📜 Lisensi & Penafian

**Hanya untuk penggunaan pribadi dan edukasi.** Perangkat lunak ini disediakan apa adanya (*as-is*) di bawah Lisensi MIT. Seluruh aset dan data game tetap menjadi milik pemegang hak cipta masing-masing. Penggunaan alat otomasi dapat melanggar Ketentuan Layanan game terkait.
