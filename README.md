<p align="center">
  <img src="wwwroot/icon.png" alt="StickLock Icon" width="128" height="128" />
</p>

# StickLock

> **Platform status:** Linux is the supported platform and the only one released after v1.3.0. The Windows build is **frozen at [v1.3.0](https://github.com/zombiehausAI/StickLock/releases/tag/v1.3.0)**: it is no longer built, tested or released, and Windows copies will not be offered newer versions. The Windows host code stays in the repository, but is unmaintained.

[![Release Build](https://img.shields.io/github/actions/workflow/status/zombiehausAI/StickLock/release.yml?branch=main&label=Release%20Build&logo=github)](https://github.com/zombiehausAI/StickLock/releases/latest)
[![Download Latest](https://img.shields.io/github/v/release/zombiehausAI/StickLock?color=00E5FF&label=Download%20Latest&logo=github)](https://github.com/zombiehausAI/StickLock/releases/latest)
[![Windows](https://img.shields.io/badge/Windows-frozen%20at%20v1.3.0-lightgrey?logo=windows)](https://github.com/zombiehausAI/StickLock/releases/tag/v1.3.0)
[![Linux](https://img.shields.io/badge/Platform-Linux%20(native%20%2B%20Wine%2FProton)-yellow?logo=linux&logoColor=white)](#linux-native--wine-games)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-purple?logo=dotnet)](https://dotnet.microsoft.com)
[![License](https://img.shields.io/badge/License-MIT-green)](LICENSE)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support-FF5E5B?logo=ko-fi&logoColor=white)](https://ko-fi.com/zombiehaus)

**Universal Flight Controller Slot Synchronizer & Anti-Inversion Daemon for Space & Flight Sims**

StickLock is a zero-XAML, high-performance desktop utility built with **.NET 10** and **MudBlazor**. On **Windows** it hosts the UI in **WinForms Blazor Hybrid** (WebView2); on **Linux** it runs natively as a Blazor Server app in a tray-resident host, managing both Wine/Proton and native games.

Space and flight simulators (including **Star Citizen**, **Elite Dangerous**, and other simulators) rely on the operating system's joystick enumeration order (`js1`, `js2`, device GUIDs, or instance IDs, as seen through DirectInput on Windows or through Wine/Proton on Linux) to map physical flight sticks, throttles, and pedals. When controllers are disconnected, USB hubs power-cycle, or the machine reboots, enumeration frequently shifts or inverts, scrambling your in-game flight controls.

StickLock runs quietly in the system tray, monitors USB hardware changes in real time, compares current device indices against user-locked canonical slots, and automatically keeps your controller bindings aligned across your favorite games via an extensible plugin architecture. It also includes a graphical button mapper for viewing and rebinding every input on your sticks.

---

> [!NOTE]
> **Project Context & Disclaimer**:
> - **Solo Developer Side Project**: StickLock is an independent side project created and maintained by a single developer. Due to full-time work and outside commitments, I'm unable to dedicate full-time hours to it—updates, bug fixes, and maintenance happen as personal time permits. Your patience and understanding are greatly appreciated!
> - **Proof of Concept**: This application, setup scripts, utilities, and technical documentation represent an early **proof of concept** created to overcome Windows DirectInput enumeration order quirks and flight controller device mapping hurdles. While these setups have been tested across local Windows environments (Windows 10/11) and dual-stick / HOSAS / HOTAS hardware configurations, USB topologies, controller firmware, and driver versions can differ significantly. Community feedback, issue reports, and real-world testing are warmly welcomed!
> - **Linux Support Status**: The native Linux build (device enumeration, Wine/Proton prefix detection, tray, hotplug, and the mapping UI) was verified on openSUSE Tumbleweed (KDE Plasma / Wayland) with VKB Gladiator sticks. In-game slot ordering under Wine/Proton, other distributions, and other desktop environments still need community validation; please report what you find.
> - **AI-Assisted Development**: This application and documentation were created with AI assistance. In the spirit of complete transparency: if you prefer not to use AI-assisted code, please feel free to pass on this project.

---

## Key Features

### 🔌 Multi-Game Plugin Architecture (JSON, JavaScript & C#)
- **Game-Agnostic Core**: Joystick discovery (DirectInput on Windows, evdev/udev on Linux), canonical slot locking, USB hotplug monitoring, and configuration storage operate independently of any specific game title.
- **Three Plugin Authoring Formats**:
  - **Declarative JSON (`game.json`)**: Zero-code integration. Drop a single `game.json` file into `~/.sticklock/plugins/<Game>/` (`%USERPROFILE%\.sticklock\plugins\<Game>\` on Windows) defining paths, process names, and file patterns.
  - **Scriptable JavaScript (`plugin.js`)**: Lightweight, dynamic scripting powered by the embedded Jint ECMAScript engine. Write custom parsing and sync logic without any compilation or .NET SDK.
  - **Compiled C# SDK (`StickLock.SDK`)**: High-performance .NET assemblies for deep system integrations and complex game logic.
- **Game-Partitioned Mappings Library**: Automatically keeps profiles and bindings organized per game under `~/.sticklock/mappings/<game-id>/` with seamless legacy migration.
- **In-App Plugin Management**: Switch active games dynamically, reload plugins without restarting the application, and browse the plugins directory with a single click.
- **Extensive Plugin Guide**: Full architectural specifications, templates, and game case studies are available in [docs/PLUGIN_AUTHORING_GUIDE.md](docs/PLUGIN_AUTHORING_GUIDE.md).

### 🎮 Native Game Integrations
- **Star Citizen**:
  - Automatically detects root install folders (including inside Wine/Proton prefixes on Linux) and multiple channel environments (`LIVE`, `PTU`, `EPTU`, `TECH-PREVIEW`).
  - Reads and synchronizes `actionmaps.xml` across single or all detected environments simultaneously.
  - Automatically identifies Right Stick (Flight Stick) vs Left Stick (Strafe Stick) and configures primary flight axis profiles (**Space Sim** vs **Atmospheric**).
  - Explicit **Right Stick & Left Stick Targets**: User-selectable dropdowns with smart non-flight filtering (automatically excluding Hall-Effect keyboards like Keychron, mice, and virtual devices).
  - **Button & Axis Mapping Suite (Table & Visual Schematics)**:
    - Real-time breakdown of all active controller inputs (Buttons, Hats, Axes), mapped game actions, categories, and inversion modifiers grouped and searchable per stick.
    - **Visual Controller Schematic Canvas**: Interactive schematics of your physical controllers. Pins are color-coded by action family (Flight, Weapons, Targeting, Power & Defense, Cockpit & Systems, Mining & Utility, On Foot & Vehicles), can show either the button number or a short action name, and carry a `+N` marker when one input has several bindings. A clickable legend isolates one family, "Hide unmapped" declutters the picture, and a compact list under the diagram lights up the matching pin as you hover it.
    - **Modular Hardware Detection**: Auto-detects composite setups like **VKB Gladiator EVO R** with attached **GNX-SEM** (Side Extension Module) and **GNX-FSM-GA** (Front Side Module), as well as **Omni Throttle** left-hand sticks.
    - **Live Input Detection**: Press a button or move a hat on your stick and its pin lights up in the schematic (DirectInput on Windows, joydev on Linux).
    - **In-App Rebinding**: Rebind or clear any game action directly to your hardware with auto-backup protection. See [docs/BUTTON_MAPPING.md](docs/BUTTON_MAPPING.md) for full details.
  - Dynamically calculates in-game console resort commands (e.g. `pp_resortdevices joystick 1 4`) with 1-click clipboard copy for live in-game resorting.
  - Auto-deploys synchronized profiles into `USER/Client/0/Controls/Mappings/layout_StickLock_Active.xml` for zero-restart reloading via in-game Control Profiles.
- **Elite Dangerous**:
  - Auto-detects bindings directories at `%LOCALAPPDATA%\Frontier Developments\Elite Dangerous\Options\Bindings\` on Windows, or the same path inside the detected Wine/Proton prefix (including Steam `compatdata`) on Linux.
  - Scans active `.binds` files (e.g. `Custom.4.2.binds`), analyzes bound DirectInput device names and GUIDs, and aligns controller indices to eliminate device order swapping.

### 🕹️ Universal Slot Locking & USB Monitoring
- **Canonical Hardware Slot Locks**: Lock each physical stick to a fixed slot (`Slot 1 = Right VKB Gladiator`, `Slot 2 = Left VKB Gladiator`, etc.).
- **Real-Time USB Monitoring**: Listens for `Win32_DeviceChangeEvent` (WMI) on Windows and watches `/dev/input` (inotify) on Linux, with a 1.5-second debounce window to absorb USB hub power-cycles and re-enumeration bursts.
- **Automatic Misalignment Detection**: Compares the current joystick enumeration against canonical slots and displays prominent avionics alert banners and tray notifications when swaps are detected.
- **Idempotent Multi-Pass Alignment**: Swaps and realigns controller references using intermediary placeholders to prevent keybind collision and corruption.

### 🔄 Built-In Auto-Updater & Channel Track Selector
- **Three-Tier Release Tracks**: Select your preferred update channel directly in the app:
  - **Release (Stable)**: Production-ready releases built from `main`.
  - **Beta**: Pre-releases built from a `dev` branch, when one is in use.
  - **Alpha**: Early-access pre-releases built from `feature/*` branches, when one is in use.
- **Windows**: frozen at v1.3.0; no further Windows releases are published, so there is nothing to update to.
- **Linux**: finds the matching `linux-x64.tar.gz` release and, on **Update**, downloads it with a progress bar, verifies its SHA-256, installs it per-user (no root) and relaunches.

### 🛡️ Immune Storage & Process Protection
- **Immune User Storage**: All configurations, custom profiles, and backups reside in `~/.sticklock/` (`%USERPROFILE%\.sticklock\` on Windows), completely outside game folders to ensure immunity from game updates or folder wipes.
- **Process Guard**: Detects active game processes and safely defers background disk writes by default to prevent clobbering, with an optional "Force Sync" setting for advanced users.
- **Automated Rolling Backups**: Timestamped backups with configurable retention pruning and one-click restoration.

---

## Linux (native + Wine games)

StickLock runs **natively on Linux** and manages games running under **Wine / Proton** (Lutris, Heroic, Bottles, Steam, the LUG helper, plain `~/.wine`, ...) as well as native titles.

**How it works on Linux**
- **Device enumeration** reads sysfs and the udev database (`/sys/class/input`, `/run/udev/data`): no device nodes are opened, so you do **not** need to be in the `input` group. Slots follow the kernel joydev order (`js0`, `js1`, ... shown as `js1`, `js2`, ...). Product GUIDs use the same VID/PID layout Windows and Wine use (`{PPPPVVVV-0000-0000-0000-504944564944}`), so they match what Star Citizen stores in `actionmaps.xml`.
- **Hotplug** is detected by watching `/dev/input` (inotify), with the same 1.5 s debounce as on Windows.
- **Wine prefixes are discovered automatically**: `$WINEPREFIX`, `~/.wine`, anything under `~/Games` (Lutris, LUG, Heroic, ...), Steam `compatdata/*/pfx` (native and Flatpak), and Bottles. Star Citizen is found at `.../drive_c/Program Files/Roberts Space Industries/StarCitizen` (or on another drive mapped in `dosdevices`), Elite Dangerous at `.../drive_c/users/<user>/AppData/Local/Frontier Developments/...`. To pin a specific prefix, set `"WinePrefixPath"` in `~/.sticklock/config.json`.
- **Game detection** scans `/proc`, so `StarCitizen.exe` running under Wine counts as "game running".
- **Plugins**: `%LOCALAPPDATA%`, `%APPDATA%`, `%USERPROFILE%`, `%PROGRAMFILES%` and `C:\...` paths in `game.json` / `plugin.js` resolve inside your Wine prefix; native paths (`/...`, `~/...`) work as-is.
- **UI**: a local Blazor Server app on `http://127.0.0.1:47821` (override with `STICKLOCK_PORT`), opened in a chromeless Chromium/Chrome/Brave/Edge app window with its own private profile (falls back to your default browser). A **system tray icon** (StatusNotifier/AppIndicator: KDE Plasma, GNOME with the AppIndicator extension, XFCE, ...) keeps StickLock running in the background; closing the window leaves it in the tray. Launching it again just reopens the window.

**Run from source**

```bash
dotnet run --project StickLock.csproj             # Linux builds the native host automatically
dotnet run --project StickLock.csproj -- --minimized --no-window   # tray only
dotnet test                                        # runs the full suite on Linux
```

**Install from a release** (self-contained, no .NET runtime needed, **no root/sudo at any point**). Linux releases ship as a single tarball, `StickLock-v<version>-linux-x64.tar.gz`. StickLock installs into your home folder: app in `~/.local/opt/StickLock`, menu entry in `~/.local/share/applications`, settings in `~/.sticklock`.

```bash
# 1. Install: download the tarball from the Releases page, then
tar xf StickLock-v<version>-linux-x64.tar.gz
./StickLock/install.sh

# 2. Status: installed version, paths, running state, and whether a newer release exists
~/.local/opt/StickLock/install.sh status            # add --offline to skip the GitHub check

# 3. Update: downloads the newest release, verifies its SHA-256, and swaps it in (settings are untouched)
~/.local/opt/StickLock/install.sh update            # add --pre to include pre-releases, --yes to skip the prompt

# 4. Uninstall: removes the app, menu entry and autostart entry; keeps ~/.sticklock
~/.local/opt/StickLock/install.sh uninstall         # add --purge to also delete your settings
```

StickLock also checks GitHub for newer tarball releases on its own and shows the update dialog; **Download & Install** there shows download progress, verifies the SHA-256, installs it and relaunches the app (a desktop notification confirms the new version). You can still update manually by extracting a newer tarball and running its `./StickLock/install.sh`. Verify downloads against `checksums.sha256`. The Linux build runs with invariant globalization, so it needs no ICU package.

**Build the tarball yourself**

```bash
scripts/build-linux.sh              # -> artifacts/StickLock-v<version>-linux-x64.tar.gz
tar xf artifacts/StickLock-v*-linux-x64.tar.gz && ./StickLock/install.sh
```

**Optional desktop helpers** (everything degrades gracefully without them): `zenity` or `kdialog` (file/folder pickers), `notify-send` (notifications), `wl-copy` / `xclip` / `xsel` (clipboard; the browser clipboard is the fallback), `libayatana-appindicator3` (tray icon; without it StickLock exits when its window closes), and a Chromium-based browser (app-style window).

**Command-line flags**: `--minimized` / `-m` (start in the tray), `--no-window`, `--no-tray`. "Launch at login" writes `~/.config/autostart/sticklock.desktop`. Self-update on Linux runs the installed `install.sh update` (falling back to the GitHub release page if StickLock was not installed with `install.sh`, e.g. run from source).

> The Windows build keeps its WinForms + WebView2 host. The project builds that host on Windows; everywhere else it builds the Linux host. Force either with `-p:IsWindowsBuild=true|false` (cross-compiling the Windows host from Linux also needs `-p:EnableWindowsTargeting=true`).

---

## Build, Test & Package Pipeline

StickLock includes an automated pipeline script for development, continuous integration, and packaging:

```powershell
# Windows only, unmaintained since v1.3.0.
# Full release cycle: Clean -> Unit Tests -> Self-Contained Publish -> ZIP, Windows Setup Installer (EXE), & SHA256 Checksums
.\Build-And-Package.ps1

# Build, package, and immediately install locally for testing
.\Build-And-Package.ps1 -Install

# Build, package, and install to a specific custom folder or drive
.\Build-And-Package.ps1 -Install -InstallPath "D:\StickLock"

# Skip automated tests during rapid iteration
.\Build-And-Package.ps1 -SkipTests
```

### Branching & Release Pipeline

`main` is the single long-lived branch and the source of every stable release. Work happens in short-lived branches that are merged into `main` and then deleted:

```
[ feature/* ] ──► [ main ]
   (Alpha)         (Release)
v1.1.0-alpha.X     v1.1.0
```

- **`main` (Release)**: Validated software. Every push builds the Linux tarball and publishes an official GitHub Release.
- **`feature/*` (Alpha)** and optionally **`dev` (Beta)**: Opt-in branches. Pushing one builds the same packages as a GitHub *pre-release* (`-alpha.N` / `-beta.N`), which testers can pick from the in-app update track. Merge into `main` when done and delete the branch.
- **Version tracking**: `version.json` holds the version; `.githooks/pre-commit` and `scripts/increment-dev-version.ps1` bump the build number on non-`main` branches (`git config core.hooksPath .githooks`).
- **GitHub Actions CI/CD**:
  - `.github/workflows/release.yml` (push to `main`): tests and builds the Linux tarball, then publishes a release with it plus `checksums.sha256`.
  - `.github/workflows/dev-build.yml` (push to `dev` or `feature/*`): the same pipeline, published as a pre-release.
  - `.github/workflows/linux-package.yml`: reusable job that runs the test suite on Linux and builds the tarball (`scripts/build-linux.sh`).

### Build Artifacts Output
Artifacts are generated in the `artifacts/` folder:
- `StickLock-v<version>-linux-x64.tar.gz` — Linux self-contained tarball with a per-user `install.sh`.
- `checksums.sha256` — SHA256 integrity manifest.

---

## Installer Usage (`installer\Install-StickLock.ps1`)

The installer script can be executed standalone from the repository or from inside an extracted distribution package:

```powershell
# Interactive installation (auto-detects existing installs or prompts for target directory)
.\installer\Install-StickLock.ps1

# Non-interactive / unattended update or install
.\installer\Install-StickLock.ps1 -Unattended

# Install to a custom directory or drive
.\installer\Install-StickLock.ps1 -InstallPath "E:\Games\StickLock"
```

---

## Development Transparency

This project and its accompanying utilities were developed with AI assistance (*Assisted by AI*). We believe in open transparency: if you prefer not to use or engage with AI-assisted software, please be aware before installing, evaluating, or running this application.

## Support & Contributions

If you find StickLock helpful for your flight controller setup, consider supporting ongoing development:

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/zombiehaus)

## License

This project is licensed under the [MIT License](LICENSE).
