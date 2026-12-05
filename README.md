<div align="center">

# SCRCPY GUI // GitHub Edition

**Modern standalone Windows desktop GUI for [Genymobile/scrcpy](https://github.com/Genymobile/scrcpy) with built-in GitHub release auto-updater, SHA-256 verification, Android APK/repo browser, and spinning neon UI.**

![Windows 10/11](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-8b5cf6?style=flat-square)
![Standalone EXE](https://img.shields.io/badge/Build-Single%20Standalone%20EXE-10b981?style=flat-square)
![scrcpy v5.0.1](https://img.shields.io/badge/scrcpy-v5.0.1%20Verified-3b82f6?style=flat-square)
![License MIT](https://img.shields.io/badge/License-MIT-slate?style=flat-square)

<br />

<img src="docs/screenshot.png" alt="SCRCPY GUI Dashboard Screenshot" width="100%" />

</div>

---

## Windows Installation (EXE Only — No Python, Node.js, or Runtime Setup)

### Option 1: One-Line Windows PowerShell Installer (Recommended)
Run this in **PowerShell** to download the latest compiled release ZIP from `moon-light-code/scrcpy-gui-github`, verify its SHA-256 hash, extract `ScrcpyGui.exe` into `%LOCALAPPDATA%\moon-light-code\ScrcpyGui`, create Start Menu & Desktop shortcuts, and launch it:

```powershell
irm https://raw.githubusercontent.com/moon-light-code/scrcpy-gui-github/main/install.ps1 | iex
```

### Option 2: Portable Release ZIP Download
1. Open the [**GitHub Releases Page**](https://github.com/moon-light-code/scrcpy-gui-github/releases/latest).
2. Download `ScrcpyGui-win64-v4.3.0.zip` (contains **only** the standalone signed `ScrcpyGui.exe` binary).
3. Extract `ScrcpyGui.exe` anywhere and double-click to launch.
4. Inside the app, click **GITHUB HUB** -> **INSTALL / UPDATE LATEST** to download and SHA-256 verify the latest `Genymobile/scrcpy` + `adb` engine automatically.

> **Note on Windows SmartScreen:** `ScrcpyGui.exe` includes full Windows PE metadata (`Company: moon-light-code`), a DPI-aware UAC `asInvoker` manifest, and an Authenticode signature issued to `CN=moon-light-code`. Because this is a self-signed open-source certificate (not a paid commercial CA), downloading the `.zip` via a web browser may still trigger a SmartScreen "Unknown/Unrecognized app" prompt on external machines unless you install via **Option 1 (`install.ps1`)** or trust the public `moon-light-code.cer` certificate from CI artifacts.

### Option 3: Build Single EXE + ZIP from Source (Windows)
Requires only Windows 10/11 (`.NET Framework 4.x` `csc.exe` is built into Windows; Microsoft Edge WebView2 NuGet libraries are fetched automatically by `build.ps1`):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Outputs signed `dist\ScrcpyGui.exe`, `dist\moon-light-code.cer`, and `dist\ScrcpyGui-win64-v4.3.0.zip` (containing only `ScrcpyGui.exe`).

---

## Features

- **Single-File Portable Desktop App (`ScrcpyGui.exe`):** Compiles C# backend, WebView2 managed/native DLLs, and UI into one standalone `.exe` with native Windows dark title bar (`dwmapi.dll`).
- **Device Hub (USB & Wireless ADB):**
  - Auto-polls `adb devices -l` every 3.5 seconds (pauses cleanly when `KILL ADB` is clicked).
  - Resolves manufacturer & model names (`ro.product.manufacturer` / `ro.product.model`) and tags `USB` vs `WIFI`.
  - One-click `KILL ADB`, `REFRESH`, `SWITCH TO TCP/IP (5555)`, Wireless `adb connect`, and Android 11+ Wireless Debugging `adb pair`.
- **Flash / Push Files:**
  - Click or drag-and-drop files onto the dropzone: `.apk` files run `adb install -r`, while any other file pushes to `/sdcard/Download/`.
- **Capture Sources (`SCREEN`, `CAMERA`, `DESKTOP`):**
  - **Screen:** Standard low-latency display mirroring (`--video-source=display`).
  - **Camera (Android 12+):** Camera facing (`front`/`back`/`external`), custom size, FPS, `--camera-torch`, and live `--list-cameras`.
  - **Virtual Desktop:** Creates an independent Android virtual display (`--new-display`), supports resizable `--flex-display`, `--start-app`, `--no-vd-destroy-content`, and `--list-apps`.
- **Engine Configuration (Verified against `scrcpy v5.0.1`):**
  - **Input Enhancements:** `HID Keyboard` (`--keyboard=uhid`), `HID Mouse` (`--mouse=uhid`), and `Pure OTG` (`--otg`, no ADB required).
  - **Video & Renderer:** Max resolution (`--max-size`), Video Codec (`H.264`, `H.265`, `AV1`, `VP8`, `VP9`), Max FPS, Orientation (`0°–270°`), Graphics Renderer (`Auto`, `D3D11VA`, `Direct3D`, `OpenGL`, `Software`), `VSYNC Anti-Tearing` (`SDL_RENDER_VSYNC=1`), `Ignore Encoder Constraints` (`--ignore-video-encoder-constraints`), Bitrate slider (`2M–100M`), and live CLI preview.
- **Session Behavior & Shortcuts:**
  - `Stay Awake`, `Keep Active`, `Screen Off`, `Forward Audio` + Audio Codec (`OPUS`, `AAC`, `FLAC`, `RAW`) & Source (`output`, `playback+dup`, `mic`), `Always On Top`, `Fullscreen`, `Borderless`, `Remember Window Position` (`--window-x/y/width/height`), and MP4 `Record Feed` to `Record Path`.
  - Clickable `SHORTCUTS (ALT +)` pad (`F`, `H`, `B`, `S`, `P`, `R`, `V`, `O`) plus live **System Console** with diagnostic `REPORT` export.
- **Built-in GitHub Hub:**
  - **Scrcpy Releases Manager:** Queries `Genymobile/scrcpy` releases, highlights updates, renders release notes, verifies Win64 SHA-256 checksums, and installs or switches versions in-place.
  - **GitHub Repo & APK Browser:** Searches GitHub repositories and curated Android/scrcpy tools, inspects release assets, and downloads `.zip` tools or installs `.apk` releases straight to the connected phone.
- **Themes & Languages:** 5 accent palettes (`Purple`, `Blue`, `Slate`, `Emerald`, `Crimson`), `Light` / `Dark` / `OLED` modes, spinning neon border animations, and `English`, `Español`, `Français`, `Deutsch` UI localization.

<div align="center">
  <img src="docs/github-hub.png" alt="Built-in GitHub Hub Modal" width="90%" />
</div>

---

## How the Functions Work (Architecture)

| Module | File | Responsibility |
| :--- | :--- | :--- |
| **Single-EXE Bootstrapper** | `src/Program.cs` | Registers `AssemblyResolve` before WPF initializes so `Microsoft.Web.WebView2.Core.dll` and `Microsoft.Web.WebView2.Wpf.dll` load directly from embedded EXE resources, and extracts `WebView2Loader.dll` into `%LOCALAPPDATA%\ScrcpyGui\native\` loaded via Win32 `LoadLibrary`. |
| **Desktop Host & RPC Bridge** | `src/MainWindow.cs` | Hosts the WPF window with dark DWM title bar, extracts embedded `ui/index.html` to `%LOCALAPPDATA%\ScrcpyGui\ui\`, maps `https://app.scrcpygui.local/`, dispatches async JSON-RPC messages between JS and C#, polls ADB devices, handles chunked drag-and-drop uploads, and persists settings to `%APPDATA%\ScrcpyGui\config.json`. |
| **Scrcpy & ADB Engine Manager** | `src/EngineManager.cs` | Resolves `scrcpy.exe` & `adb.exe` across portable (`.\engine\`, `..\engine\`) or `%LOCALAPPDATA%\ScrcpyGui\engine\`, parses `adb devices -l` + `getprop` device names, builds exact `scrcpy v5.0.1` flags in `BuildScrcpyArguments()`, streams stdout/stderr live, tracks window geometry via Win32 `GetWindowRect`, and executes shortcuts via `SendKeys` / `adb shell input keyevent`. |
| **GitHub API & Updater** | `src/GitHubService.cs` | Connects to GitHub REST API (`TLS 1.2`, optional Bearer token), parses `Genymobile/scrcpy` release metadata and asset SHA-256 digests, stops locked `scrcpy`/`adb` processes before replacing binaries, verifies SHA-256 before extraction, searches GitHub repositories, and downloads/flashes `.apk` release assets. |
| **Data & JSON Serialization** | `src/Models.cs` | Defines typed contracts (`AppConfig`, `LaunchOptions`, `DeviceInfo`, `SessionInfo`, `GitHubReleaseInfo`, `GitHubAssetInfo`, `GitHubRepoInfo`) serialized via `.NET` `JavaScriptSerializer`. |
| **Neon WebView2 Frontend** | `ui/index.html` | Self-contained HTML/CSS/JS UI using CSS `@property --neon-angle` conic-gradient animations, flex-centered `.select-shell` dropdowns, real-time log streaming, and the interactive GitHub Hub modal. |

---

## License

Released under the [MIT License](LICENSE). `scrcpy` and `adb` binaries downloaded via the built-in GitHub Hub belong to their respective upstream maintainers ([Genymobile/scrcpy](https://github.com/Genymobile/scrcpy)).
