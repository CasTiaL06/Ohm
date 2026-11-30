# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versioning: [SemVer](https://semver.org/).
The version number lives only in `Directory.Build.props`. A release tag `vX.Y.Z` must match it and have a section here.

## [0.1.2] - unreleased

Stability fixes from the first real Windows test. Tags v0.1.0 and v0.1.1 were never released (v0.1.1 was tagged before its version and changelog entry existed).

### Fixed (stability, from real Windows logs)
- Taskbar indicator flicker: Explorer puts the taskbar back above the strip when the foreground window changes (browser click, tray click, panel, end of Win+Tab). The strip was only put back by a 2 s timer limited to once per 4 s, so it stayed hidden for seconds. A foreground change now schedules a few short checks (40, 150, 400, 1000 ms); the strip is raised only when a check proves the taskbar is above it, with a z-order-only call (no move or resize) and a loop guard.
- The "recovered" line was written to the log on every raise even with diagnostics off; it is now diagnostics-only.

### Added
- Diagnostics (when "log placement changes" is on): reason and kind of each window call, milliseconds since the last foreground change, shell-transition start/end, foreground window class changes (class names only, never titles), and a `Memory:` line every 5 minutes (working set, private bytes, managed heap, GC counts, handles, threads, same-name processes).

### Changed
- Release builds use non-concurrent GC and no tiered PGO. RAM effect not measured yet; compare the `Memory:` lines between builds.

## [0.1.0] - unreleased

First Ohm build prepared for GitHub distribution. Not yet verified on real Windows machines.

### Fixed
- Taskbar indicator: it is no longer shown before a taskbar layout has been verified, and the "above the clock" fallback was removed. The indicator is only ever placed inside the taskbar, on the right (next to the hidden-icons button) or on the left (next to the weather widget). With no room on either side it stays hidden and the reason is logged.
- Taskbar indicator: failed or skipped UI Automation scans no longer reset the pending right/left decision, and they are never counted as verification. Moving needs repeated confirmation in both directions.
- The Setup no longer turns on "Start with Windows" at install; it stays off until you enable it.

### Added
- Windows x64 Setup (Velopack) and Portable (ZIP and single EXE) packages built by GitHub Actions (`tools/package.ps1`).
- Portable build: settings and logs in a `Data` folder next to `Ohm.exe`, no updater, its own autostart entry, a clear message if the folder is not writable.
- Taskbar placement diagnostics: first layout, free space per side, side-change reasons, hide/show reasons, scan failures and scan timing (see `docs/TANILAMA-TR.md`).
- Update checks read GitHub Releases only for the repository the release build was made for.

### Changed
- Single version source (`Directory.Build.props`).
