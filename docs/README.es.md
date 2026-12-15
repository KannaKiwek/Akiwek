<div align="center">

<img src="assets/banner.png" alt="Banner de KannaKiwek" width="100%" />

<p align="center">
  <a href="https://github.com/KannaKiwek/Akiwek/releases"><img src="https://img.shields.io/badge/Versi%C3%B3n-v2.4.0-f59e0b?style=for-the-badge&logo=github" alt="Versión v2.4.0" /></a>
  <img src="https://img.shields.io/badge/Rust-Hybrid%20Core-dea584?style=for-the-badge&logo=rust" alt="Rust Hybrid Core" />
  <img src="https://img.shields.io/badge/.NET-9.0-7c3aed?style=for-the-badge&logo=dotnet" alt=".NET 9.0" />
  <img src="https://img.shields.io/badge/Avalonia-12-8b5cf6?style=for-the-badge" alt="Avalonia 12" />
  <img src="https://img.shields.io/badge/Plataforma-Windows%20x64-0284c7?style=for-the-badge&logo=windows" alt="Windows x64" />
  <img src="https://img.shields.io/badge/Licencia-MIT-15803d?style=for-the-badge" alt="Licencia MIT" />
</p>

<p align="center">
  <strong>🌐 Idioma:</strong>
  <a href="../README.md">English</a> ·
  <a href="README.id.md">Bahasa Indonesia</a> ·
  <a href="README.pt-BR.md">Português (BR)</a> ·
  <strong>Español</strong> ·
  <a href="README.ja.md">日本語</a>
</p>

<p align="center">
  <a href="#-vistas-previas">Vistas Previas</a> •
  <a href="#-caracter%C3%ADsticas-principales">Características</a> •
  <a href="#-army-command-hub-y-matriz-de-7-pilares">Army Hub y Matriz</a> •
  <a href="#-arquitectura">Arquitectura</a> •
  <a href="#-instalaci%C3%B3n">Instalación</a> •
  <a href="#-compilar-desde-el-c%C3%B3digo-fuente">Compilar</a>
</p>

</div>

---

**KannaKiwek (Akiwek)** es un cliente de escritorio multicuenta ultraligero para AQW y suite de automatización coordinada en grupo (`KannaKiwek.exe` y `KannaKiwek.Manager.exe`), construido con **Avalonia 12** y **.NET 9**. Diseñado para consumir mínimos recursos con múltiples pestañas, optimizar jefes Ultra en cuentas **F2P** y avanzar en equipo sin dejar atrás a ningún integrante.

---

## 📸 Vistas Previas

### 1. Army Command Hub — Telemetría en Vivo, Carry Support y Diagnóstico
Seguimiento en tiempo real de cada pestaña, `Party All`, `Goto Leader`, sincronización automática de servidor, Room Guard anti-desincronización, cola secuencial de Carry Support y exportación de registros en 1 clic (**Copy Log** / **Simpan Log**).

<p align="center">
  <img src="assets/preview-army-hub.png" alt="Vista previa de Army Command Hub" width="96%" />
</p>

### 2. Estratega Ultra F2P y Auto-Farm de Héroes Faltantes
Detección automática de clases en Inventario y Banco, configuración precisa de `Ultrasv2/*.cfg` para los 12 presets Ultra (máximo 4 jugadores por sala) y farm automático de héroes faltantes con apoyo del equipo antes de iniciar el combate Ultra.

<p align="center">
  <img src="assets/preview-ultra-f2p.png" alt="Vista previa de Ultra F2P Tactician" width="96%" />
</p>

### 3. Matriz de Progresión de 7 Pilares e Historia en Grupo por Fases
Supervisa el avance capítulo a capítulo en sagas y eventos mensuales con filtrado automático de scripts exclusivos de membresía (`[Mem]`/`[Upholder]`) para equipos F2P y ejecución coordinada **Run Bertahap (Party)**.

<p align="center">
  <img src="assets/preview-matrix.png" alt="Vista previa de la Matriz de 7 Pilares" width="96%" />
</p>

---

## ✨ Características Principales

### ⚡ Rendimiento Multicliente Ultraligero
- **Hybrid Rust Core (`kannakiwek_rust.dll`):** Bus IPC Zero-Disk SharedMemory v3 (`512 KB`) y escáner paralelo Rayon para telemetría instantánea entre pestañas.
- **Caché Roslyn Compartida:** Compilación compartida atómica entre procesos para iniciar scripts en segundos.
- **Control de Memoria, Ghost Viewport y Headless Remoto:** Reduce pestañas inactivas a **1 FPS** y añade controles de 1 clic **Headless ON/OFF** y **Trim RAM** desde el Manager.
- **Reingreso Escalonado y 13 Servidores AQW:** Soporte completo para los 13 servidores AQW (`Yokai (SEA)`, `Twig`, `Alteon`, `Sepulchure`, etc.).
- **Host en Pestañas y Vista en Cuadrícula:** Administra, organiza y controla múltiples clientes desde una sola ventana unificada (`Ctrl+Shift+L`).

### 🤖 Administrador y Ecosistema de Plugins
- **Manager `Army Ops`, `Seasons & Scripts` y Watchdog Inteligente:** Lanzador de misiones en 1 clic, detección de cierre manual por el usuario, modo Strict Ultra Meta y cola obligatoria de las 9 clases Ultra F2P con Auto Carry.
- **Panel en Vivo Headless (`F2P Roadmap Planner` y `AFK Session Recap`):** Columna dedicada `LIVE AKTIVITAS / MAP` con badges `[HEADLESS]`, seguimiento en vivo de `TempInv`/compras, velocidad + ETA (`+X/h • ETA`) y botón **Copy Live Log**.
- **Army Command Hub y Barra Rápida:** Centro integral con líder fijo anti-disband y comandos tolerantes a respawn.
- **Event Tracker Plugin:** Calendario estacional mensual automático (hora `EST` del servidor + detección en vivo), progreso por capítulo y ejecución por lotes.
- **Empire Vault:** Inventario, banco, Oro, ACs, clases y misiones consolidadas de todas tus cuentas.
- **Matriz Diaria y Semanal:** Verifica misiones pendientes en todo el equipo con envío directo al programador de tareas.
- **OMNISCOPE Observatory:** Inspector en tiempo real de entidades, auras, misiones, tiendas y SWF con **FFDec** y **Temurin Java 21**.
- **Ultra Boss Sync y Overlay de Metas:** Coordinación de taunts entre procesos y barra de progreso en tiempo real hacia objetivos de farm.
- **ButlerV5, Cosmetics, Daily Tracker & Safe Patch Guard:** Acompañamiento de grupo, cosméticos, checklists y actualizador seguro.

### 🌐 Control Remoto HTTP
Servicio HTTP integrado en el puerto **8088** (configurable en Opciones) para supervisar y controlar tus cuentas en redes locales de confianza.

---

## 🎯 Army Command Hub y Matriz de 7 Pilares

| Pilar | Alcance y Automatización |
| :--- | :--- |
| **1. Eventos Mensuales** | Descubrimiento por capítulos alineado con Event Tracker, ordenamiento por mes EST activo y modo grupal por fases. |
| **2. Historia (Party)** | Ejecución capítulo a capítulo en más de 19 sagas con filtro F2P y barrera de finalización conjunta. |
| **3. Farm de Clases** | Clases endgame y F2P (`Void Highlord`, `Legion Revenant`, `Lord Of Order`, `ArchPaladin`, `StoneCrusher`, `Chaos Avenger`, `Verus DoomKnight`, `King's Echo`, `LightCaster`, `Arcana Invoker`, etc.) con Auto Carry. |
| **4. Insignias (Badges)** | Story ARC, Celestial Champion, VHL Badge, Sky Pirate Slayer y eventos de temporada. |
| **5. Mejoras Forge** | Verificación directa mediante quest slots para Forge de Arma, Capa y Yelmo. |
| **6. Equipo Boost 51% / 75%** | `Necrotic Sword of Doom`, `Exalted Apotheosis`, `Burning Blade of Abezeth`, `Polly Roger`, `Cape of Awe`, `Blinding Light of Destiny`, `Awescended`. |
| **7. Jefes Ultra (12 Presets F2P)** | Soporte completo `Ultrasv2`: Trío TimeInn, `Tyndarius`, `Dailies`, `Champion Drakath`, `Drago`, `Dage`, `Nulgath`, `Darkon`, `Speaker` y `Gramiel`. |

---

## 🧭 Arquitectura

```mermaid
flowchart LR
    UI["Army Command Hub & Manager<br/>Avalonia 12 (.NET 9)"] --> CFG["Zero-Disk Rust SharedMemory v3 (512 KB)<br/>kannakiwek_rust.dll + fallback army_live"]
    CFG --> COORD["ArmyCoordinatorService Entre Procesos<br/>Tick 1.5s + Gate SemaphoreSlim"]
    COORD --> PARTY["Suscriptor Messenger Party<br/>Auto-Aceptar pi/ps + Barreras"]
    COORD --> ULTRA["Ultrasv2/*.cfg & Roles<br/>Banco + Boost Gear + Scrolls"]
    COORD --> FLASH["Puente AS3 Flash<br/>Ghost Viewport 1 FPS + Control RAM"]
```

---

## 📦 Instalación

Las compilaciones portables para Windows x64 están publicadas en **[Releases de KannaKiwek (Akiwek)](https://github.com/KannaKiwek/Akiwek/releases)**.

| Paquete | Contenido y Uso |
| :--- | :--- |
| **ZIP Portable (`KannaKiwek-v2.4.0-win-x64-Portable.zip`)** | Descomprime en cualquier carpeta y abre `KannaKiwek.Manager.exe` o `KannaKiwek.exe` (requiere [.NET 9 Desktop Runtime Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)). Incluye `kannakiwek_rust.dll`, los 6 plugins, Java 21, FFDec y `QuestData.json`. |

---

## 🛠️ Compilar desde el Código Fuente

### Requisitos
- **Windows x64**
- **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**
- **Java 8 JDK** en `PATH` (para compilar el SWF Apache Flex AS3 por primera vez)

```powershell
dotnet restore KannaKiwek.sln
dotnet build KannaKiwek.sln -c Release --no-restore
powershell -ExecutionPolicy Bypass -File BuildTools\package-build.ps1
```
Los binarios y plugins empaquetados se generan en `Build\`.

---

## 📁 Estructura del Proyecto

| Carpeta | Propósito |
| :--- | :--- |
| `KannaKiwek.App.Avalonia/` | Cliente de escritorio principal (`KannaKiwek.exe`). |
| `KannaKiwek.Manager.Avalonia/` | Administrador de cuentas y automatización (`KannaKiwek.Manager.exe`). |
| `KannaKiwek.Core*` | Servicios centrales, coordinador IPC, APIs de script y modelos. |
| `KannaKiwek.Native.Rust/` | Núcleo nativo Rust x86_64 (`kannakiwek_rust.dll`): SharedMemory v3 Zero-Disk y escáner Rayon. |
| `KannaKiwek.Shared.Avalonia/` | Componentes compartidos de Avalonia, temas e iconos. |
| `KannaKiwek.Plugin.*` | Plugins integrados (`ArmyHub`, `EventTracker`, `Omniscope`, `ButlerV5`, `Cosmetics`, `DailyTracker`). |
| `KannaKiwek.AS3/` | Código fuente del puente ActionScript 3 Flash. |
| `BuildTools/` | Scripts de empaquetado de versiones. |
| `FFDec/` | Herramientas FFDec integradas para OMNISCOPE. |

---

## 📜 Licencia y Aviso

**Solo para uso personal y educativo.** Este software se proporciona "tal cual" bajo la Licencia MIT. Todos los recursos y datos del juego pertenecen a sus respectivos propietarios. El uso de herramientas de automatización puede infringir los Términos de Servicio del juego.
