<div align="center">

<img src="assets/banner.png" alt="Banner KannaKiwek" width="100%" />

<p align="center">
  <a href="https://github.com/KannaKiwek/Akiwek/releases"><img src="https://img.shields.io/badge/Vers%C3%A3o-v2.4.0-f59e0b?style=for-the-badge&logo=github" alt="Versão v2.4.0" /></a>
  <img src="https://img.shields.io/badge/Rust-Hybrid%20Core-dea584?style=for-the-badge&logo=rust" alt="Rust Hybrid Core" />
  <img src="https://img.shields.io/badge/.NET-9.0-7c3aed?style=for-the-badge&logo=dotnet" alt=".NET 9.0" />
  <img src="https://img.shields.io/badge/Avalonia-12-8b5cf6?style=for-the-badge" alt="Avalonia 12" />
  <img src="https://img.shields.io/badge/Plataforma-Windows%20x64-0284c7?style=for-the-badge&logo=windows" alt="Windows x64" />
  <img src="https://img.shields.io/badge/Licen%C3%A7a-MIT-15803d?style=for-the-badge" alt="Licença MIT" />
</p>

<p align="center">
  <strong>🌐 Idioma:</strong>
  <a href="../README.md">English</a> ·
  <a href="README.id.md">Bahasa Indonesia</a> ·
  <strong>Português (BR)</strong> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<p align="center">
  <a href="#-pr%C3%A9via-visual">Prévia Visual</a> •
  <a href="#-principais-recursos">Principais Recursos</a> •
  <a href="#-army-command-hub-e-matriz-de-7-pilares">Army Hub &amp; Matriz</a> •
  <a href="#-arquitetura">Arquitetura</a> •
  <a href="#-instala%C3%A7%C3%A3o">Instalação</a> •
  <a href="#-compilar-do-c%C3%B3digo-fonte">Compilar do Fonte</a>
</p>

</div>

---

**KannaKiwek (Akiwek)** é um cliente desktop multi-conta ultra-leve para AQW e suíte de automação sincronizada de grupo (`KannaKiwek.exe` e `KannaKiwek.Manager.exe`), desenvolvido em **Avalonia 12** e **.NET 9**. Projetado para baixo consumo em várias abas, táticas F2P para chefes Ultra e progressão em grupo sem deixar contas para trás.

---

## 📸 Prévia Visual

### 1. Army Command Hub — Telemetria ao Vivo, Suporte Carry e Diagnósticos
Acompanhamento em tempo real de todas as abas, `Party All`, `Goto Leader`, sincronização automática de servidor, Room Guard anti-dessincronização, fila ordenada de Carry Support e exportação de logs com 1 clique (**Copy Log** / **Simpan Log**).

<p align="center">
  <img src="assets/preview-army-hub.png" alt="Prévia do Army Command Hub" width="96%" />
</p>

### 2. Estrategista Ultra F2P e Farm Automático de Heróis
Mapeamento automático de classes F2P no Inventário e Banco, geração precisa de `.cfg` em `Ultrasv2` para todos os 12 presets Ultra (limitado a 4 jogadores por sala) e farm automático de heróis ausentes com ajuda do time antes de iniciar o Ultra.

<p align="center">
  <img src="assets/preview-ultra-f2p.png" alt="Prévia do Estrategista Ultra F2P" width="96%" />
</p>

### 3. Matriz de Progressão de 7 Pilares e Modo História em Grupo
Acompanhe capítulos de histórias e eventos sazonais em todas as contas com filtro automático para contas F2P (ignorando scripts `[Mem]`/`[Upholder]`) e **Run Bertahap (Party)** para que contas que já concluíram ajudem o restante do grupo.

<p align="center">
  <img src="assets/preview-matrix.png" alt="Prévia da Matriz de 7 Pilares" width="96%" />
</p>

---

## ✨ Principais Recursos

### ⚡ Desempenho Ultra-Leve Multi-Cliente
- **Hybrid Rust Core (`kannakiwek_rust.dll`):** Barramento IPC Zero-Disk SharedMemory v3 (`512 KB`) e scanner paralelo Rayon para telemetria instantânea entre abas.
- **Cache Roslyn Compartilhado:** Compilação compartilhada atômica entre processos para inicialização quase instantânea de scripts.
- **Guarda de Memória, Ghost Viewport e Controle Remoto Headless:** Suspende ciclos Flash para **1 FPS** e oferece botões de 1 clique **Headless ON/OFF** e **Trim RAM** direto no Manager.
- **Relogin Escalonado e 13 Servidores AQW:** Controle escalonado entre abas com suporte completo aos 13 servidores AQW (`Yokai (SEA)`, `Twig`, `Alteon`, `Sepulchure`, etc.).
- **Host em Abas e Lançamento Rápido:** Gerencie, organize em grade, redimensione e envie comandos a todas as contas em uma única janela (`Ctrl+Shift+L`).

### 🤖 Ecossistema de Manager e Plugins
- **Manager `Army Ops`, `Seasons & Scripts` e Watchdog Inteligente:** Lançador de missões com 1 clique, detecção de fechamento manual pelo usuário, modo Strict Ultra Meta e fila obrigatória das 9 classes Ultra F2P com Auto Carry.
- **Painel ao Vivo Headless (`F2P Roadmap Planner` e `AFK Session Recap`):** Coluna dedicada `LIVE AKTIVITAS / MAP` com badges `[HEADLESS]`, rastreamento em tempo real de `TempInv`/compras, taxa de farm + ETA (`+X/h • ETA`) e botão **Copy Live Log**.
- **Army Command Hub & Barra Rápida de Army:** Central completa com líder fixo anti-disband e comandos resilientes a respawn.
- **Event Tracker Plugin:** Calendário sazonal mensal automático (horário do servidor `EST` + detecção ao vivo), progresso por capítulo e botões em lote.
- **Empire Vault:** Visão unificada de inventário, banco, Ouro, ACs, classes e missões de todas as contas.
- **Matriz Diária e Semanal:** Controle de tarefas diárias/semanais pendentes com envio direto para o agendador.
- **OMNISCOPE Observatory:** Inspetor em tempo real de entidades, auras, missões, lojas e SWF com **FFDec** e **Temurin Java 21** integrados.
- **Ultra Boss Sync e Barra de Meta:** Sincronização de taunt por memória compartilhada e barra de progresso de farm em tempo real.
- **ButlerV5, Cosmetics, Daily Tracker & Safe Patch Guard:** Ferramentas auxiliares de grupo, cosméticos, checklists e atualizador seguro.

### 🌐 Controle Remoto HTTP
Serviço HTTP integrado na porta **8088** (configurável nas opções) para monitoramento e controle em redes locais confiáveis.

---

## 🎯 Army Command Hub e Matriz de 7 Pilares

| Pilar | Cobertura e Automação |
| :--- | :--- |
| **1. Eventos Mensais** | Lista por capítulo compatível com o Event Tracker, priorização de eventos ativos no mês EST e execução sequencial em grupo. |
| **2. História (Party)** | Execução passo a passo em mais de 19 sagas com filtro F2P e barreira de conclusão coletiva por capítulo. |
| **3. Farm de Classes** | Classes endgame e F2P (`Void Highlord`, `Legion Revenant`, `Lord Of Order`, `ArchPaladin`, `StoneCrusher`, `Chaos Avenger`, `Verus DoomKnight`, `King's Echo`, `LightCaster`, `Arcana Invoker`, etc.) com Auto Carry. |
| **4. Badges** | Story ARC, Celestial Champion, VHL Badge, Sky Pirate Slayer e emblemas sazonais. |
| **5. Encantamentos Forge** | Verificação de progresso via slots de quest para Forge de Arma, Capa e Elmo. |
| **6. Equipamentos Boost 51% / 75%** | `Necrotic Sword of Doom`, `Exalted Apotheosis`, `Burning Blade of Abezeth`, `Polly Roger`, `Cape of Awe`, `Blinding Light of Destiny`, `Awescended`. |
| **7. Ultra Bosses (12 Presets F2P)** | Suporte completo ao `Ultrasv2`: Trio TimeInn, `Tyndarius`, `Dailies`, `Champion Drakath`, `Drago`, `Dage`, `Nulgath`, `Darkon`, `Speaker` e `Gramiel`. |

---

## 🧭 Arquitetura

```mermaid
flowchart LR
    UI["Army Command Hub & Manager<br/>Avalonia 12 (.NET 9)"] --> CFG["Zero-Disk Rust SharedMemory v3 (512 KB)<br/>kannakiwek_rust.dll + fallback army_live"]
    CFG --> COORD["ArmyCoordinatorService Entre Processos<br/>Tick 1.5s + Gate SemaphoreSlim"]
    COORD --> PARTY["Ouvinte Messenger de Party<br/>Auto-Aceite pi/ps + Barreiras"]
    COORD --> ULTRA["Ultrasv2/*.cfg & Roles<br/>Banco + Gear Boost + Scrolls"]
    COORD --> FLASH["Ponte AS3 Flash<br/>Ghost Viewport 1 FPS + Memory Guard"]
```

---

## 📦 Instalação

Pacotes portáteis para Windows x64 estão disponíveis em **[Releases do KannaKiwek (Akiwek)](https://github.com/KannaKiwek/Akiwek/releases)**.

| Pacote | Conteúdo e Uso |
| :--- | :--- |
| **ZIP Portátil (`KannaKiwek-v2.4.0-win-x64-Portable.zip`)** | Extraia em qualquer pasta e execute `KannaKiwek.Manager.exe` ou `KannaKiwek.exe` (requer [.NET 9 Desktop Runtime Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)). Já inclui `kannakiwek_rust.dll`, todos os 6 plugins, Java 21, FFDec e `QuestData.json`. |

---

## 🛠️ Compilar do Código-Fonte

### Requisitos
- **Windows x64**
- **[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)**
- **Java 8 JDK** no `PATH` (para compilação inicial do SWF Apache Flex AS3)

```powershell
dotnet restore KannaKiwek.sln
dotnet build KannaKiwek.sln -c Release --no-restore
powershell -ExecutionPolicy Bypass -File BuildTools\package-build.ps1
```
Os binários e plugins empacotados são gerados em `Build\`.

---

## 📁 Estrutura do Projeto

| Diretório | Finalidade |
| :--- | :--- |
| `KannaKiwek.App.Avalonia/` | Cliente desktop principal (`KannaKiwek.exe`). |
| `KannaKiwek.Manager.Avalonia/` | Gerenciador de contas e automação (`KannaKiwek.Manager.exe`). |
| `KannaKiwek.Core*` | Serviços centrais, coordenador IPC, APIs de script e modelos. |
| `KannaKiwek.Native.Rust/` | Núcleo nativo Rust x86_64 (`kannakiwek_rust.dll`): SharedMemory v3 Zero-Disk e scanner Rayon. |
| `KannaKiwek.Shared.Avalonia/` | Componentes visuais Avalonia compartilhados, temas e ícones. |
| `KannaKiwek.Plugin.*` | Plugins integrados (`ArmyHub`, `EventTracker`, `Omniscope`, `ButlerV5`, `Cosmetics`, `DailyTracker`). |
| `KannaKiwek.AS3/` | Fontes da ponte ActionScript 3 Flash. |
| `BuildTools/` | Scripts de empacotamento e build. |
| `FFDec/` | Ferramentas FFDec usadas pelo OMNISCOPE. |

---

## 📜 Licença e Aviso Legal

**Apenas para uso pessoal e educacional.** Fornecido "no estado em que se encontra" sob a Licença MIT. Todos os ativos do jogo pertencem aos seus respectivos proprietários. O uso de ferramentas de automação pode violar os Termos de Serviço do jogo.
