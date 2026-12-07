# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versioning: [SemVer](https://semver.org/).
The version number lives only in `Directory.Build.props`. A release tag `vX.Y.Z` must match it and have a section here.

## [0.2.6] - unreleased

Measurable fullscreen timing, no jump after fullscreen, safer settings navigation. Not yet verified on Windows.

### Fixed
- Strip coming back at the old place and then moving about 28 px after fullscreen (reported, cause not measured): the strip was shown at once from the layout taken before fullscreen. After a fullscreen hide it now waits for one fresh layout (a scan starts at once), for at most 1.5 s, then shows. This adds a short delay on return in exchange for no jump; a scan that fails does not keep it hidden longer than 1.5 s.
- Settings: switching category (for example from all settings to battery history or devices) could leave the page half hidden. A visibility change made while the filter was enumerating could trigger a nested filtering that threw. Nested requests are now queued, the saved list is enumerated from a copy, and any exception restores the whole page. Cause of the reported case is not proven; this closes the one race found in the code.

### Added (diagnostics, only with "log placement changes" on)
- Fullscreen timeline with milliseconds: `fullscreen=ON/OFF, noticed by <foreground | taskbar-event | frame | settle | scan-tick | ...>` with the foreground class and the window and monitor rectangles (no titles), the taskbar visibility events, hide and show with the cause. This answers, in the next Windows test, how long detection really takes and which trigger finds it.
- OhmHidWatch mark `6` (Refresh pressed in Ohm) and two capture scenarios in `KULLANIM-TR.txt`: percentage while charging and headset off/on.

### Looked at, nothing to change
- Tray icon: icons are cached and only reassigned when different; no redundant creation found. `ReleaseSettingsPage` already clears the saved filter list, so the filter does not keep old pages alive. v0.2.5 added hooks and one fake-able source class; none holds a reference that outlives the window (hooks, timers and the frame handler are released on close). A 21 MB difference is not explained by these and was not measured.

### Not done
- Percentage while charging and device off/on: need a capture (scenarios A and B) or an approved read; nothing was added.

## [0.2.5] - unreleased

Charge detection after a reconnect, event-driven fullscreen, safer duplicate rule. Not yet verified on Windows.

### Fixed
- Automatic charge detection could stop after the USB receiver was unplugged and plugged back: the passive listener lost its handle and was only re-opened by a full refresh, while a device coming back runs the arrival read, not a full refresh. The arrival read now makes sure the charge listeners are open (idempotent, same "listening" setting). The listener can now be tested with a fake source: ignores mouse/keyboard collections, opens once, notices a lost device, opens again.
- Fullscreen enter/exit waited for the 2 s look when no foreground window changed (YouTube/X fullscreen). The strip now listens to the taskbar window's own show/hide and cloak/uncloak events (limited to Explorer's taskbar thread, a few events per fullscreen change) and checks at once, with the frame checks and the 150/400/1000 ms follow-ups covering a window that is still leaving fullscreen. The 2 s look stays as a safety net. Not verified that Windows hides the taskbar through these events in every fullscreen case.
- Duplicate-row rule made stricter: a product string only counts when it equals the model name of a supported row, so a generic string shared by different models (such as "USB Receiver") can never hide another device.

### Looked at, nothing to change
- Tray icon: icons are cached and only reassigned when they differ; no redundant creation was found. The brief flicker near the tray is the taskbar being raised over the strip, not the icon.
- v0.2.3 pieces (cable side-effect rule, HidWatch 1.1) are present in v0.2.4.

### Not done (needs your approval or data)
- Percentage during charging and headset off/on: see the delivery note (passive options first; no new active read added).

## [0.2.4] - unreleased

Fullscreen visibility, duplicate rows, charge state vs. old percentage. Not yet verified on Windows.

### Fixed
- Strip over fullscreen video/games: when a fullscreen app hides the taskbar, the taskbar window is unavailable and `Place()` returned early ("shell temporarily unavailable") before it ever checked for fullscreen, so the strip stayed on top. The fullscreen check now comes first, and the fast z-order raise never runs over a fullscreen window (it used to raise first and hide a moment later, a flash on entering fullscreen). "Hide in fullscreen" is now on by default; a saved choice is kept (a profile that saved "off" must switch it on once). Detection is by geometry only (the foreground window covers its whole monitor, per monitor), never by program name. Enter/exit without a foreground change is noticed by the existing 2 s check.
- Duplicate row: an unsupported HID device whose every collection has the same vendor and the same device-reported product string as a supported device is another interface of that product (the extra device that appears with the cable) and is not listed again. Two physical devices of a supported model are both supported rows and are never merged. Its wrong mouse icon disappears with it; unsupported devices on their own are classified as before.
- The charging state of a device that announced it itself is no longer discarded because the percentage is older than 15 minutes, and the charging animation does not stop merely because 15 minutes passed: the percentage keeps its own age (shown as old), the announced charging state is trusted until the next announcement or read, at most 12 hours.

### Not done (needs your approval or data)
- The percentage still only updates on a read (start, login, Refresh, device arrival). Updating it while charging needs either a captured unsolicited report (capture 15 minutes while charging with OhmHidWatch `--seconds 900`) or an active read; the proposal is in the delivery note.
- Startup delay: no measurement exists yet; nothing was changed.

## [0.2.3] - unreleased

Wrong connect/disconnect notices after plugging the charging cable. Not yet verified on Windows.

### Fixed
- Plugging or unplugging the charging cable of the Arctis Nova 5 produced "Connected - no battery data" and "Disconnected". In the capture, Windows reported HID changes 0.5-1.2 s after the headset's own cable announcement, and Ohm read each HID arrival/removal as a device connecting or disconnecting. Such a change within 8 s after a device's own cable announcement, for the same USB vendor, is now treated as a side effect of the cable: no connect/reading/disconnect notice. The rule uses timing and vendor only (not a device list, not a product id), works for any provider that implements `IChargeEventSource`, and keeps real connections: other vendors, or anything more than 8 s after a cable event, still notify as before. Charging state and the connection state are independent.

### Changed
- OhmHidWatch 1.1.0: marks 4/5 for "headset off/on", and it records, with VID:PID and interface only, devices of the same vendor that show up while it runs (the helper device that appears when the cable is plugged) and listens to them too.

### Not done (needs data first)
- Turning the headset off and on does not update the battery by itself. The dongle stays plugged in, so Windows reports nothing, and no passive report for this has been captured yet. Capture it with OhmHidWatch 1.1.0 (keys 4/5) before any automatic read is added.

## [0.2.2] - unreleased

Cable plug/unplug of the SteelSeries Arctis Nova 5 is noticed on its own. Not yet verified on Windows with the finished app.

### Added
- The Arctis Nova 5 (USB dongle 1038:2232) announces cable plug and unplug by itself on its FF00/01 collection: `BB 01 03` (plugged) and `BB 03 03` (unplugged). This was captured with OhmHidWatch in 4 of 4 tries, each report arriving before the key mark, and is not in any manufacturer document. Ohm now listens passively for exactly those two reports (one read-only handle, nothing is sent to the device, no timer, no polling) and updates the charging state of the headset's fresh reading, even when the percentage did not change. Panel, tray icon (including the charging animation) and the taskbar strip update through the existing live-refresh path, with the panel closed too. Any other value in that report is ignored.
- `IChargeEventSource`, a general way for other devices to do the same once their own announcements are captured and verified. Nothing is applied to any other device.

### Limits (by design)
- The percentage still comes from the normal read (start, login, Refresh, device arrival). The announcement only corrects the charging state of a reading that is at most 15 minutes old; after that the reading is shown as stale until the next read, as before. A manual Refresh always wins over an announcement.
- The listener follows the "listening" setting and is closed with the other passive listeners.

## [0.2.1] - unreleased

Passive HID diagnostic tool. The Ohm app itself behaves like 0.1.8; no tag before this one carries the tool. (A v0.2.0 tag was created before its version and changelog entry existed and was never released.)

### Added
- `OhmHidWatch.exe`: a standalone, no-install tool that only listens to a device's HID input reports (nothing is written to the device), with millisecond timestamps, Windows device arrival/removal events (VID:PID and interface only) and key marks for "cable plugged/unplugged". No serial number, device path or computer name is recorded. It is built by the separate "Diagnostic tools" workflow as the artifact `Ohm-HidWatch-win-x64` and is not part of the Setup or Portable packages.

## [0.1.9] - unreleased

Branding cleanup in documents and GitHub templates. No app code changed.

### Changed
- Product name in `SECURITY.md`, `SECURITY.pt-BR.md`, `docs/` (supported devices, architecture, EN and PT) and the device issue template is now Ohm; the data folder is `%LOCALAPPDATA%\Ohm\`, the capture tool is OhmScan, issue links point to this repository.
- The issue chooser no longer lists the original author's personal e-mail; it points to `SECURITY.md`.
- Kept on purpose: the AGPL license, `THIRD-PARTY-NOTICES.md`, the credit to Joule in the READMEs, the statement about the original author's own November 2026 testing, the legacy translated READMEs (with their notice), and internal names that cannot change without side effects (the stored setting value "joule" for the widget handle colour, the `JouleChannel` build switch, old-profile migration, test strings).

## [0.1.8] - unreleased

Z-order contention guard no longer punishes fast tray clicks.

### Fixed
- Clicking the tray icon 7-10 times in a row made the strip disappear for 4 s. The guard counted every raise alike (10 per 10 s, then a 4 s pause), but each click legitimately causes several raises (foreground event, frame checks, panel show/hide). Raises are now counted in two groups: tied to an event (within 1.5 s of a foreground change or a panel show/hide; cap 60 per 10 s, then a 1 s pause) and unexplained (no such event, which is what a real fight over the top position looks like because the strip never changes the foreground; the strict 10 per 10 s and 4 s pause stay). A pause of one group never blocks the other.

## [0.1.7] - unreleased

Tray-icon flicker: shortest possible time under the taskbar. Not claimed as eliminated; see docs/TASKBAR-ZORDER-TR.md.

### Changed
- When Explorer activates the taskbar (tray icon click) it puts the taskbar above the strip; Windows gives no supported way to prevent that. The strip is now put back as the very first step of the foreground event, before any logging, layout or DPI work (z-order only, same safety rules and rate limit as before). Tray flicker can only get shorter, never longer; the effect is not measured yet.

## [0.1.6] - unreleased

Display-change recovery (fullscreen games), tray-icon z-order checks, opaque dialogs. Timing targets are not yet measured on Windows.

### Fixed
- Resolution changes (for example Alt+Tab from a fullscreen game): the strip stayed hidden for 5-10 s. In the log the first scan after the change returned a half-built layout, and the following scans failed and triggered the 4-8 s back-off. Now a display change (WM_DISPLAYCHANGE, or a changed taskbar geometry) resets the back-off, starts quick scans every ~150 ms (failures during recovery retry after 250 ms, no back-off, for up to 8 s) and the first placement waits for two identical looks, so a half-built layout can neither be used nor make the strip jump by a few tens of pixels.
- Settings sub-windows (taskbar indicator, device options, history, diagnostics): the dialog surface was 88-93% opaque in the glass themes, so the text behind it showed through. It is now fully opaque (same colours), the panel behind is dimmed, and the dialog fades/scales in. Close, Save and Cancel are unchanged. The UI smoke test now expects an opaque surface and the dimmed panel (it used to expect a translucent one).

### Changed
- The taskbar z-order is also checked when the panel is shown or hidden (the log showed Windows re-raising the taskbar around panel activation changes).

## [0.1.5] - unreleased

Tray-icon flicker, faster right/left switching. Both are performance targets, not yet measured on Windows.

### Changed
- Tray icon / taskbar click: Explorer raises the taskbar over the strip when it is activated, which cannot be prevented. After a foreground change the strip is now checked once per display frame for about 130 ms (instead of the first check at 40 ms), so the strip is put back sooner. The 150/400/1000 ms follow-up checks stay.
- Right/left switching was slow because layout scans ran only every 2 s and a move needed 2 (leave) or 3 (return) confirming scans: 4 to 6 s or more. A foreground change (app opened, closed, switched) now starts a short burst of scans (about 120 ms, then every 150 ms, 3 more), and while a side change is pending it is confirmed every 200 ms (at most 6 extra scans). No scan runs faster than that, none runs when nothing happens, and the 2 s timer stays as the safety net.
- Confirmation counts only settled looks: if the free space differs from the previous look (taskbar still animating) the count starts over, so quick looks cannot move the strip by mistake.

## [0.1.4] - unreleased

Diagnostics and root-cause work after the 0.1.2 Windows test. The taskbar flicker is NOT claimed as fixed; see docs/TASKBAR-ZORDER-TR.md for what Windows allows.

### Fixed
- The taskbar log export dropped every `Memory:` line (the filter looked for "Memory " with a space). It now keeps them, so the memory numbers in the log are visible.

### Changed
- Reverted the experimental `ConcurrentGarbageCollection=false` and `TieredPGO=false` (no measured benefit; RAM was higher in the next test).
- A foreground change now also checks the strip immediately, before the short follow-up checks.
- UI smoke test: the "Other devices expand" check now turns animations off and waits for a dispatcher idle pass before reading the panel height, and its failure message includes the measured heights. Cause of the CI failure: the panel's list area is capped at working-area height minus 160, so on a small runner screen the panel is already at its practical maximum (679 px) and expanding only adds scrolling; the check now verifies the rows are shown/hidden and that the content (ScrollViewer extent) grows, and compares window heights only when the list area had room to grow.
- UI smoke test: the settings scrollbar-style check no longer requires that scrollbar to be visible at that moment (it depends on screen size and window state).
- Release workflow: a release made by hand on the Releases page (published, no files) is taken over as a draft instead of failing; a published release that already has files is still never touched.
- `ForegroundStaging` (seen right before the Task View window in a real log) counts as a shell transition.

### Added
- Diagnostics: Ohm's own windows are named in the foreground log (strip, panel, ...; never titles); panel hide reason and whether the panel was still active; strip state at the start and end of a shell transition (cloak, taskbar above strip, foreground window above strip); memory lines at diagnostics on, strip created/closed and panel created/released, with what is alive.

## [0.1.3] - unreleased

Release system. App code, design and the taskbar fixes of 0.1.2 are unchanged. No earlier tag has Setup/Portable files attached.

### Changed
- A `vX.Y.Z` tag now builds, runs the self-test, packages and creates a **draft** GitHub Release with Setup, Portable (ZIP and EXE), `SHA256SUMS.txt` and the Velopack updater files attached. It is titled "[Beta] Ohm vX.Y.Z" and marked Pre-release for 0.x and `-suffix` versions; the notes come from this file. Nothing is published until you press "Publish release".
- If publishing fails midway, the incomplete draft is removed (the tag is kept).
- The tag/version mismatch error now says exactly what to edit.
- GitHub Actions moved to Node 24 versions (checkout v6, setup-dotnet v5, upload-artifact v6).
- The informational UI smoke test is its own job, so a failure shows as a red job instead of a hidden "exit code 1" annotation on a green build. It never blocks packages or releases.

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
