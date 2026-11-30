# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versioning: [SemVer](https://semver.org/).
The version number lives only in `Directory.Build.props`. A release tag `vX.Y.Z` must match it and have a section here.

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
