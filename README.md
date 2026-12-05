# SCRCPY GUI // GitHub Edition

A standalone Windows desktop GUI for [Genymobile/scrcpy](https://github.com/Genymobile/scrcpy) with a built-in **GitHub Hub** for downloading, verifying (SHA-256), updating `scrcpy` releases, and browsing/installing Android APK releases straight from GitHub.

Built as a single self-contained Windows `.exe` using C# (.NET Framework 4.8 WPF) + Microsoft Edge WebView2 — **zero Python, Node.js, or external runtime installation required** on Windows 10/11.

## Features

- **Device Hub (USB & Wireless ADB):**
  - Auto-discovers connected Android devices (`adb devices -l` + device manufacturer/model detection)
  - One-click `KILL ADB`, `REFRESH`, `SWITCH TO TCP/IP (5555)`, Wireless `adb connect`, and Android 11+ `adb pair`
- **Flash / Push Files:**
  - Drag & drop or browse `.apk` files (`adb install -r`) or any files (`adb push /sdcard/Download/`)
- **Capture Sources:**
  - **Screen** mirroring
  - **Camera** mirroring (`--video-source=camera`, facing, resolution, FPS, torch, `--list-cameras`)
  - **Virtual Desktop** (`--new-display`, `--flex-display`, `--start-app`, `--no-vd-destroy-content`, `--list-apps`)
- **Engine Configuration (verified against scrcpy v5.0.1):**
  - Input Enhancements: `HID Keyboard` (`--keyboard=uhid`), `HID Mouse` (`--mouse=uhid`), `Pure OTG` (`--otg`)
  - Resolution (`--max-size`), Video Codec (`H.264`, `H.265`, `AV1`, `VP8`, `VP9`), Max FPS, Rotation, Graphics Renderer (`--hwdec` / `--render-driver`), `VSYNC Anti-Tearing` (`SDL_RENDER_VSYNC=1`), `Ignore Encoder Constraints` (`--ignore-video-encoder-constraints`), Bitrate slider (`2M–100M`), and live CLI preview
- **Session Behavior & Shortcuts:**
  - Stay Awake, Keep Active (`--keep-active`), Screen Off, Audio Forwarding + Audio Codec (`OPUS`, `AAC`, `FLAC`, `RAW`) & Audio Source (`output`, `playback+dup`, `mic`), Always On Top, Fullscreen, Borderless, Remember Window Position, and MP4 Feed Recording
  - Quick Shortcuts (`Alt+F/H/B/S/P/R/V/O`) and live **System Console** with diagnostic report export
- **Built-in GitHub Hub:**
  - **Scrcpy Releases Manager (`Genymobile/scrcpy`):** Fetch releases, read changelogs, verify Win64 SHA-256 hashes, and 1-click download/install/update or switch scrcpy versions
  - **GitHub Repo & APK Browser:** Browse curated Android/scrcpy repositories or search GitHub directly, inspect release assets, and download `.zip` tools or `.apk` releases straight to your connected phone

## Build from Source (Windows)

No Visual Studio, Python, or Node.js required — uses the built-in .NET Framework 4.x `csc.exe` compiler and automatically fetches `Microsoft.Web.WebView2` from NuGet:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This outputs a single standalone executable at `dist\ScrcpyGui.exe`.

## Usage

1. Run `dist\ScrcpyGui.exe`.
2. If `scrcpy.exe` isn't already present in `.\engine\`, click **GITHUB HUB** -> **INSTALL / UPDATE LATEST** to automatically download, SHA-256 verify, and extract the latest `Genymobile/scrcpy` Windows release.
3. Connect an Android device (USB Debugging enabled) or pair via **Wireless**, configure your session, and click **START MISSION**.
