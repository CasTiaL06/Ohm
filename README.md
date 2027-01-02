<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>Battery levels of your wireless mouse, headset, controller and keyboard, in the Windows tray.</strong></p>

<p align="center">
  <a href="../../actions/workflows/build.yml"><img src="../../actions/workflows/build.yml/badge.svg" alt="Build status"></a>
  <img src="https://img.shields.io/badge/status-pre--release-FFC21F?labelColor=1D1B18" alt="Status: pre-release">
  <img src="https://img.shields.io/badge/platform-Windows%20x64-FFC21F?labelColor=1D1B18" alt="Windows x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-AGPL--3.0-FFC21F?labelColor=1D1B18" alt="License: AGPL-3.0"></a>
</p>

<p align="center"><strong>English</strong> · <a href="README.tr.md">Türkçe</a> · <a href="README.pt-BR.md">Português</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.ru.md">Русский</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><img src="docs/images/ohm-panel.png" alt="The Ohm panel in the dark and light theme, and the Appearance page (sample devices)" width="100%"></p>

Ohm is a small Windows app that sits in the tray and shows how much battery your wireless devices have left.
It is a derivative of [Joule](https://github.com/DillanCidral/Joule) by DillanCidral and is licensed under the same
[AGPL-3.0](LICENSE).

> **Status: pre-release (beta).** Tried on one Windows 11 PC with a SteelSeries Arctis Nova 5 and a VXE R1 PRO MAX; most other
> devices have not been tried on Ohm builds yet. The newest code is also built as **GitHub Actions artifacts**
> (Actions → *Build* → latest run → *Artifacts*).
## Features

- **Panel**: click the tray icon to see every connected device as a battery that fills with its level, weakest first.
- **Your colors**: accent color, light or dark theme, compact panel.
- **Edge widget**: battery rings on the screen edge that open to the batteries of the panel; it hides for full-screen apps.
- **Tray icon**: a battery that fills with the lowest percentage, charging animation, per-device battery on hover and on right-click.
- **Automatic refresh**: devices that have to be asked are read again every 5 minutes (1, 15, 30 or off), never during games or full screen.
- **Time left** ("about 15 h left") and a **reminder to unplug** at a level you choose, also for Bluetooth devices
  ([how, and the exceptions](docs/supported-devices.md#charging-state)).
- **Battery history** per device, kept only on your computer.
- **Taskbar indicator** (optional, **off by default**): device icons and percentages inside the taskbar, left of the
  hidden-icons button, or directly left of the Start button when there is no room.
- **Connect notice** and **low-battery alert** with a limit you choose.
- **Languages**: English, Português, Français, Español, Русский, Türkçe, 繁體中文. All are complete from version 0.3.1 on; the newer Portuguese, French, Russian, Spanish and Chinese texts have not been read by a native speaker yet.
- Reads batteries over USB dongles/cables, Bluetooth and game-controller APIs. It never shows a number it did not read.

## Supported devices

Mice, keyboards, headsets and controllers over 2.4 GHz dongle, cable or Bluetooth. The list is inherited from Joule;
apart from the two devices named above, its statuses reflect upstream testing and have **not** been re-verified on Ohm builds. See
[docs/supported-devices.md](docs/supported-devices.md). To add one: [docs/adding-a-device.md](docs/adding-a-device.md).

## System requirements

Windows x64, build 19041 (Windows 10 2004) or later. The packages are self-contained: no separate .NET install.

## Download and run

Published versions are on the [Releases](../../releases) page, marked *Pre-release* while Ohm is 0.x. If there is none yet, use the build artifacts.

| | Setup | Portable |
|---|---|---|
| Files | `Ohm-Setup-vX.Y.Z-win-x64.exe` | `Ohm-Portable-vX.Y.Z-win-x64.zip` (or the single `.exe`) |
| Install | Per-user, no administrator rights, in *Installed apps* | None: extract and run `Ohm.exe` |
| Data | `%LOCALAPPDATA%\Ohm` (the program is in `%LOCALAPPDATA%\OhmApp`) | `Data` folder next to `Ohm.exe` |
| Updates | Checks GitHub Releases (pre-releases too while Ohm is 0.x), downloads in the background and applies only when you click | None: download a newer Portable package |
| Start with Windows | Off until you enable it in Settings | Off until you enable it in Settings |

Both packages are built from the same source. The taskbar indicator is off on first run in both.
Check the downloads against `SHA256SUMS.txt` (this verifies integrity, it is **not** a code signature).

**SmartScreen:** the packages are not code-signed, so Windows SmartScreen may warn. Click *More info* → *Run anyway*.

Ohm Portable and an installed Ohm use separate data and separate "Start with Windows" entries; both share the single-instance lock, so run one at a time.

## Build from source

You need Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
dotnet build src/BatteryTray -c Release
dotnet run --project tools/diag -c Release -- --selftest      # automated checks
dotnet run --project src/BatteryTray -- --demo                # sample devices, no hardware
powershell -ExecutionPolicy Bypass -File tools\package.ps1    # Setup + Portable in out\packages
```

GitHub Actions does the same on every push: `.github/workflows/build.yml` (artifacts) and `release.yml` (draft release on a `vX.Y.Z` tag).
The version lives only in `Directory.Build.props`. See [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/architecture.md](docs/architecture.md).

## Known limitations

- Not code-signed (SmartScreen warning).
- The Velopack Setup has no wizard: no install-location page, no optional desktop shortcut, no license page, no language choice.
  It installs per user and adds a Start menu shortcut.
- The taskbar indicator is under validation on real Windows: right/left placement, Win+Tab, flicker and disappearing are being
  checked from placement diagnostics ([docs/TANILAMA-TR.md](docs/TANILAMA-TR.md)). It is off by default.
- The taskbar indicator is not visible while the Start menu or quick settings are open: Windows then lifts the taskbar above
  every normal window. It comes back when the menu closes.
- The UI smoke test in CI is informational; it needs an interactive desktop.

## Report a problem, contribute

Open an issue in this repository (use the templates). For taskbar problems attach the taskbar log
([docs/TANILAMA-TR.md](docs/TANILAMA-TR.md)). See [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md).
Windows manual test list: [docs/WINDOWS-TEST-CHECKLIST-TR.md](docs/WINDOWS-TEST-CHECKLIST-TR.md).

## License and credits

Ohm is based on [Joule](https://github.com/DillanCidral/Joule) by DillanCidral, licensed under [AGPL-3.0](LICENSE); that license, the
original copyright notices and attributions are kept. Third-party licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
Thanks also to the people who gave code and translations to Joule: [@Ali-Fani](https://github.com/Ali-Fani), [@BatuhanUyurca](https://github.com/BatuhanUyurca), [@DiogoLss](https://github.com/DiogoLss), [@mochi0820](https://github.com/mochi0820), [@TukaLeHibou](https://github.com/TukaLeHibou), [@wrldwideme](https://github.com/wrldwideme), and to Daniel Palma and Yim for ideas.

Ohm is not affiliated with Logitech, Razer, SteelSeries, HyperX, Corsair, Sony, Microsoft, 8BitDo or any other brand mentioned.
Their names and trademarks belong to their owners.
