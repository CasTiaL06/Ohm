# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Versioning: [SemVer](https://semver.org/).
The version number lives only in `Directory.Build.props`. A release tag `vX.Y.Z` must match it and have a section here.

## [0.3.1] - unreleased

### Added
- Spanish: the whole app is translated, and `README.es.md` is a short page in Spanish. A Windows set to any kind of Spanish opens Ohm in it; otherwise choose it in Settings > General > Language.
- Portuguese, French, Russian and Traditional Chinese are complete: every text that was still shown in English is translated, also the ones with a number or a name inside and the text of a device submission. The lines of the earlier translators (@TukaLeHibou, @wrldwideme, @mochi0820) are unchanged. The self-test now fails when one of these languages lacks a text. Long texts in the settings, the edge widget and the send-a-device window go to a second line instead of being cut.
- Five devices: the ASUS ROG Pelta headset, ASUS ROG mice on the ROG Omni Receiver, the Nintendo Switch Pro Controller, the GameSir Cyclone 2 and the GravaStar Mercury K98 Pro keyboard (on the "8K Wireless Receiver", which the AULA HERO 68 Air has too). What they send is known from Joule and its users, G-Helper, the Linux kernel, SDL and Wireless-Device-Battery-Monitor; the code is Ohm's own. Devices that have to be asked need your permission once, like all others. The Switch Pro Controller is only listened to.
- ROG Pelta: between two readings the percentage and the charging cable show up by themselves, as with the Arctis Nova 5.
- Switch Pro Controller: four steps instead of a percentage, and whether it is charging. While it charges it has the bolt and there is no low battery notice. It sends its battery only while another program such as Steam is open. Xbox controllers never say whether they are charging, so nothing changes for them.
- SteelSeries Arctis Nova Pro Omni (`1038:2290`) and M900 Pro 8K (receiver `1D57:FA65`), both known from later versions of Joule. The Omni is asked one battery question per reading and needs your permission once; it says whether it is charging. The M900 Pro 8K is only listened to, like the Attack Shark mice, and its charging state is not known.

### Fixed
Later versions of Joule corrected these readings; Ohm still had the old code. Compared on 2027-01-01.
- HyperX Cloud Alpha Wireless (`03F0:098D`): Ohm asked on the wrong channel and took any report as the answer, also those the receiver sends by itself. It now asks on `FF43/0202` of interface 3 and accepts only the reply that repeats the question.
- HyperX Cloud II Wireless (`03F0:018B`): this version has its battery channel on interface 3. Ohm looked only on interface 0 and said that it could not find the channel.
- Logitech G535 (`046D:0AC4`): Ohm looked at a channel that takes no questions. The battery channel is `FF43/0202`, as on the other Logitech headsets.
- SteelSeries Arctis 7 and Arctis Pro: with the headset off the receiver answers 0. That was shown as 0 %, with a low battery notice; now the headset counts as off.
- SteelSeries Aerox and Prime Wireless: when the receiver answers without a level, Ohm showed 0 %. Now it says that the mouse didn't report its level.
- SteelSeries, all models: a value above the highest possible level was shown as 100 %. Now it is "no data".
- DualShock 4: a full controller on the cable sends level 11, which Ohm threw away, so there was no reading. It is now 100 %, fully charged; level 10 is 100 % and still charging. Without the cable a full controller stops at level 8, which was shown as 85 %; now it is 100 %, and the levels below go in steps of an eighth.
- AULA F75 receiver (`3554:FA09`): the reader for Compx mice took it too, because both have the same vendor ID. It got a second row, "Mouse VGN/VXE", without a percentage. Now only the keyboard's own reader takes it. All other `3554` receivers, the VXE R1 PRO MAX among them, are read as before.

### Changed
- Edge widget: the card that opens under the mouse shows the batteries of the main panel, smaller, instead of rings: the same colors, the bolt while charging, three segments for Xbox controllers, and the time left. Closed, it still shows one ring per device.
- The window after an update says that the number of low battery warnings is the total so far. It read like a warning that is still open.
- XInput lists the GameSir Cyclone 2 too, but only ever as "wired". Ohm leaves that row out, so that the controller does not show up twice.

### Not verified
- The Spanish texts, and the Portuguese, French, Russian and Traditional Chinese ones added in this version, have not been read by a native speaker yet.
- None of the five devices has been tried with Ohm; the code was only checked against published captures and imitated devices. In Joule the Pelta, the Cyclone 2, the K98 Pro and the Switch Pro Controller (over Bluetooth) were read on real devices, the ROG Omni Receiver was not. See docs/supported-devices.md.
- The Arctis Nova Pro Omni, the M900 Pro 8K and the readings under "Fixed" have not been tried with Ohm on a real device either; the second row of the AULA F75 was seen with an imitated receiver. The self-test checks them against the captures and descriptions published with Joule. In Joule only the Cloud Alpha Wireless is listed as confirmed on a real headset.

## [0.3.0] - 2026-12-30

The fixes prepared as 0.2.7 are part of this version; 0.2.7 was not released.

### In short
- **New main panel:** every device is a battery that fills with its level.
- **Accent color:** choose the color of the batteries, buttons and switches in Settings > Appearance.
- **New app icon** in the look of the panel, and **new icons** for earbuds, speakers, phones, watches and pens.
- **Much less memory:** Ohm draws without the graphics card now and no longer grows each time the displays change.
- **Percentages stay current.** Devices that have to be asked are read again every 5 minutes, never during games or full screen. Change it or turn it off in Settings > Advanced.
- **Arctis Nova 5:** the percentage, the charging cable and switching the headset on or off show up by themselves.
- **Time left** on each row ("about 15 h left") once enough use is measured, and a **reminder to unplug** at a level you choose (Settings > Notifications, off at first). Both work on every device that gives a percentage, also over Bluetooth; the few exceptions are under "Added".
- **New settings menu** with short pages and a search, and a new right-click menu on the tray icon.
- **Taskbar indicator:** less flicker, back sooner after full screen, no longer shown over a full-screen video or game, and its memory use no longer grows the longer it runs.
- **Battery history** is on for new installations and stays on your computer. If you already use Ohm, your choice is kept.

Used on one Windows 11 PC with an Arctis Nova 5 and a VXE R1 PRO MAX from 2026-12-22 to 30. What is still open is under "Not verified".

### Added
- Accent color in Settings > Appearance: the default color, the one of the Windows theme, or one of seven others. It colors the batteries of the main panel, buttons, switches and the edge widget. Orange for low and green for charging stay as they are, and are not on offer. In the light theme a pale color is darkened where it is used as text or battery fill, so that it stays readable. A color set for a single device still wins.
- Icons for earbuds, speakers, phones, watches and pens. Over Bluetooth they are recognized from the device class and the name; before, all sound devices were headsets and the others had the general icon. Earbuds call themselves a headset, so without a clear name ("Buds", "AirPods", "WF-") they keep the headset icon. Any icon can be chosen by hand in "Customize devices".
- Arctis Nova 5 (USB dongle 1038:2232): the percentage follows the headset's own announcements (`B7 <percent>`). In the 2026-12-09 capture it sent 97, 98, 99 and 100 while charging, one about every 135 s. At 100 % on the cable the row says "fully charged". Nothing is sent to the headset. In real use it also announced the percentage while discharging: 21 times from 2026-12-22 to 24, 1 to 3 % apart.
- Arctis Nova 5: switching the headset off and on is noticed (`B9 02` / `B9 03`, 2 of 2 cycles in the capture) although the USB receiver stays plugged in. The row leaves the list and comes back with the announced percentage, with the usual connect/disconnect notices. A change counts only after 1.5 s, so a short radio dropout does nothing. Noticed in real use as well (2026-12-22).
- Automatic refresh: devices that must be asked (most mice, wireless headsets, controllers) are now read again every 5 minutes, so a percentage no longer stays the same until Refresh is pressed. Settings > Advanced offers every minute, 5, 15, 30 minutes or off. This replaces the old "never on a timer" rule on purpose, with limits: no device scan, only devices already on the list with a value, one normal battery reading each, less often (up to 15 minutes apart) while a device does not answer, nothing during games, full screen or "Listen only". In 8 hours of real use both devices were read throughout, and 57 readings found the mouse asleep, so the refresh does not keep it awake.
- "Tell me when it is charged enough" in Settings > Notifications: a reminder to unplug at a chosen level (50 to 95 %, 80 at first), once per charge. Off by default. It says nothing when the device was plugged in already above the level, and waits while a game, full screen or quiet hours hold notifications.
- Time left on each panel row ("about 15 h left", "full in about 40 min"), from the use measured in the last 7 days. It appears after at least 10 % of measured use (3 % while charging), and never for an old value. From 10 hours on it is rounded to 5 hours: devices report whole percents, and one percent used to move a headset from 43 to 39 hours. One old value counts: the last level of a connected Bluetooth device, because Windows gets a new one only when it changes. The hours connected since then are taken off.
- Devices that say whether they are charging are taken at their word for both: Logitech, Razer, HyperX, DualSense, DualShock 4, most SteelSeries, mice on the Compx protocol (ATK, VXE, VGN, Pulsar, Dareu and others), Corsair Void and Virtuoso XT / SE, and most of the smaller brands. The rest (Bluetooth, Corsair's Slipstream receiver, Arctis 1 and 7 and others) never say it, so their percentage decides: only a level that clearly climbs counts as charging, not a single jump, which can be a battery charged somewhere else.
- Exceptions: Xbox and other XInput controllers give no percentage, only a coarse level. Attack Shark R1 and its family, AULA F75 and HyperX Cloud Flight give no percentage on the cable, so there is a time left but no reminder. A Bluetooth headset that switches off while it charges cannot be seen meanwhile. Full list: docs/supported-devices.md, "Charging state".

### Changed
- App icon (program file, Start menu, installer): a white battery on a violet tile, like the batteries of the panel. The old thin yellow outline was hard to see, above all on white.
- Main panel: every device is drawn as a battery whose fill is its level, with a larger percentage. The size of the panel stays the same. Orange means low and green means charging or full; the normal fill uses the accent color, or the color chosen for the device. Xbox controllers show three segments, a cable without battery data has a dashed outline, and an old value is grey.
- Main panel: the second line says one thing (time left, charging, the age of an old value, or the connection). The connection, "updates by itself" and the reason for an old value are in the tooltip. The line under the title now appears only when a refresh failed.
- Battery history is on by default on new installations, because the time left needs it. An existing settings file keeps its choice. The file stays on the computer (`battery-history.json`).
- Battery history also counts the hours a connected Bluetooth device stays at the same level. Before, they looked the same as hours switched off.
- "Charging stopped" and "fully charged" notices now also come from Logitech, Razer, HyperX, DualSense, DualShock 4 and the smaller brands that say whether they are charging. Most of them only had "charging". A device that just says "not charging" at 100 % after a charge is reported as fully charged.
- The tray icon is a battery that fills with the lowest percentage. The bolt appears only while a device is charging; before, it was always there.
- Taskbar indicator: a charging device keeps its own icon and gets a small bolt next to it. Before, the bolt replaced the icon, so it did not say which device was charging. The strip widens to the left in the same step, so the percentage stays where it is.
- Taskbar indicator: with many windows open it jumped to the far left end of the taskbar (seen in a recording, 2026-12-26). When there is no room beside the tray it now goes directly left of the Start button, at full size, and comes back when there is room. On a taskbar aligned to the left there is no such place: it stays on the right and gets narrower, first with less space between the devices, then with fewer devices, the lowest battery staying longest. It hides only when not even one device fits.
- The right-click menu shows each device with its icon on a tile, a battery bar and a second line (time left, charging, live or the age of the value).
- Device names no longer end in "(receptor)".
- Wired devices known to have no battery (HyperX QuadCast and SoloCast, SteelSeries Apex 3 TKL, motherboard lighting) say so instead of "not supported yet", and the welcome window no longer counts them. Microphones have their own icon.
- The welcome window describes the automatic refresh, and its note about other devices is translated to Turkish.
- Settings open on a short menu (Devices, Notifications, Appearance, Battery indicators, General, Advanced, About) instead of one long page with a category list. Each topic is its own page, search covers all of them, and the page stays open when a theme change recreates the panel. No setting was removed. Rarely used tray options moved behind "More icon options"; options of the edge widget and battery history show only while those are on.
- The tray icon's right-click menu uses the panel's colors, lists up to four devices with their battery and has a Settings entry. "Start with Windows" and "Open data folder" left it; both are in Settings.
- "Reset category" is now "Reset this page", on the first four pages.
- More Turkish texts, including the summary after an update, the "read ... ago" line of the edge widget, reading errors, device submission and update messages. The text inside the submission file stays in English.
- The language choice "Windows" is now called "Windows language" and explains what it does.

### Fixed
- Taskbar indicator: Ohm and Windows Explorer used more and more memory for as long as it was on. Every look at the taskbar (one every 2 s) left about 20 to 29 KB behind in Explorer and 5 to 6 KB in Ohm; in 10 hours of real use Ohm went from 209 to 336 MB. Most of Explorer's part came back only when Ohm was closed. A look now leaves nothing behind in either (1,600 looks in a row, about an hour of use). 0.2.6 has this problem too, but only while the indicator is on, and it is off at first.
- Tooltips were the white boxes of Windows and covered the next device in the panel. They now have the colors of the app, and those of the devices open to the left of the panel, after 0.7 s instead of 0.5 s. They show the connection and the time of the last reading instead of the USB code.
- Taskbar indicator: when Windows Explorer restarted, the percentages stood alone on the wallpaper for about 2 s and, once back, covered the arrow of the hidden icons for about 1 s (screen recording, 2026-12-29). They now hide as soon as Explorer is gone, wait for the new taskbar, and look at it more often for the first 15 s. Checked with a real restart on 2026-12-30: hidden at once, back 2.1 s later. In that test it appeared on the left side for a moment first; that is fixed too, checked in the UI test only.
- Taskbar indicator and edge widget: when Windows or another program minimized all windows, they were minimized too and nothing brought them back; the percentages were gone for up to 10 minutes or more (log, 2026-12-30). They now come back at once, without taking the focus.
- The history window said "collecting more data" while the panel already showed a time left, because it only used the chosen period. Both now show the same. Its legend named colors that were wrong with another accent color; it now shows the colors themselves. Rows without a value are left out. The close cross of the dialogs was black on the dark theme.
- The history window of a device flashed "loading" and then grew, with the texts of panel and window on top of each other. It now opens at its final size and appears faster. All dialogs of the panel fade out together with the dimming when closed, instead of vanishing at once and leaving the panel dark for a moment.
- Memory: Ohm grew by about 0.14 MB with every change of the displays (239 to 332 MB in 2 h 40 min on 2026-12-26, while the main screen changed between 1920x1080 and 1366x768 every 14 s, most likely because the sleeping main monitor kept dropping out and Windows moved to the second one). Windows connects Ohm's windows to the graphics card again on every such change, and the AMD driver of that PC kept about 130 KB each time; a small program without Ohm showed the same. Ohm now draws without the graphics card. That also lowers its memory use in general: with the panel and edge widget open 28 to 53 MB instead of 109 to 183 MB in a test, at about the same processor use.
- Update check of the installed version: it skipped pre-releases, but every 0.x version is published as one, so it never found anything. A 0.x Ohm now looks at them too. Versions up to 0.2.6 still cannot see this one: install 0.3.0 by hand once.
- Setup deleted settings and battery history: program and data shared the folder `%LOCALAPPDATA%\Ohm`, and installing over it, "Repair" and uninstalling remove the whole program folder. The program now has its own folder, `%LOCALAPPDATA%\OhmApp`; the data stays where it was, also after uninstalling. If 0.2.x was installed with Setup, it stays in the list of installed apps, and uninstalling it still deletes the data folder: close Ohm and copy `settings.json`, `state.json` and `battery-history.json` out of `%LOCALAPPDATA%\Ohm` first, and put them back afterwards.
- Settings could be lost: if another program (a backup or virus scanner) had the file open while Ohm started, or one value in it was damaged, Ohm started with the defaults and later saved them over your settings. It now waits up to 2 s for the file, and keeps one it cannot read as `settings.unreadable-<date>.json` in the same folder.
- Edge widget: dragging it to another place also opened the panel.
- "Allow" pressed while a reading was running was saved, but the device was not read until the next refresh. One more reading now follows by itself.
- Taskbar strip: after quick Alt+Tab between a full-screen game and the desktop it could come back 2 to 3 s late (3.05 s in a recording, the limit is 1.5 s). A layout look interrupted by the Alt+Tab view counted as an Explorer error and blocked the next look for 4 s. It no longer does, and leaving full screen always looks again at once. Checked with the game on 2026-12-25 (screen recording and log): 31 returns from the game and from full-screen video, 0.11 s in the middle, 0.35 s at most, and never drawn over either.
- A wireless mouse in use could show "didn't answer" and an old percentage for 5 to 15 minutes. It switches its radio off after about 10 s of rest (measured on a VXE R1 PRO MAX: 5 ms to answer while awake, nothing after 12 s of rest), and a question at that moment was lost. Ohm now asks once more as soon as the pointer moves. Only a mouse that stayed silent, further apart after each failure (30 s to 15 minutes), never in games, full screen or "Listen only", and off with the automatic refresh. In 8 hours of real use the value was back within 5 minutes at least 30 times, where the timer alone would have waited 10.
- First open: "Cannot call DragMove or Activate before a Window is shown". The welcome window was activated before Windows had finished showing it. Reproduced in the UI smoke test, which now covers it.
- Arctis Nova 5: a reply meant for the SteelSeries GG software on the same channel could be read as a battery percentage. Only the battery reply (`B0`) is accepted now.
- An unplug was ignored when the previous announcement was also an unplug and a read in between had said "charging".
- Recovery mode after an in-app update, and possibly after a Windows shutdown: the "still running" marker is now also removed on those clean ends. A crash still opens recovery mode. Found by reading the code; the update case was not run.
- Values that arrived by themselves after the last full read are saved on exit.
- Taskbar indicator flicker, shorter: a small thread of its own now puts the strip back when Explorer raises the taskbar, on Explorer's own z-order event instead of only after a foreground change, and also while the window is busy drawing. The 120 ms spacing no longer applies to raises caused by a click. Not eliminated: Windows still puts the taskbar on top first. In real use (2026-12-22 to 24) all 165 raises were noticed through that event; putting the strip back took 2 ms in the middle and 11 ms at most (see docs/TASKBAR-ZORDER-TR.md).
- Taskbar indicator and fullscreen video: the percentages stayed over the video for up to 2 s after going fullscreen, and came back up to 2 s after leaving it (seen in a screen recording, 2026-12-22). A browser only resizes its window, which nothing reported, so the change was found by the 2 s look. Resizes of the window in front are now listened to. In real use on 2026-12-23 and 24 they were back within 0.25 s, 9 times out of 9.
- Taskbar indicator and edge widget: clicking a small window on top of a fullscreen video or game brought them back over it, because only the window in front was checked (reported 2026-12-24). They now stay hidden while the fullscreen window still covers the monitor and the taskbar. Checked with stand-in windows and, on 2026-12-25, with a small window over a full-screen game; on 2026-12-26 also over a real full-screen video.
- Taskbar indicator: it blinked on and off while a tray icon was dragged in the hidden-icons menu (reported 2026-12-25). Explorer raises the taskbar about 100 times a second during such a drag. The indicator now hides calmly after the third time and comes back about 0.4 s after the button is let go (measured in the UI test with a stand-in taskbar; also seen with a real icon on 2026-12-29).
- Taking a screenshot no longer hides the taskbar indicator: the overlay of Snipping Tool (and other known screenshot tools) covers the monitor and counted as a fullscreen program. Over a real fullscreen video the indicator stays hidden.
- Switches that were on could show their knob on the left, as if off, after opening a settings page.
- Average consumption counted a wavering percentage (60, 59, 60) as use, which made the estimate in the history window too short.
- The estimated time to full counted the hours a device stayed on the cable at 100 % as charging, which made it too long.
- `SECURITY.md` had no working contact (a broken placeholder). It now points to GitHub's private vulnerability report.
- Development only: the UI smoke test saved its settings over the real profile of the person running it, which removed device permissions and showed the welcome window again. It now uses its own temporary folder and stops if it does not.

### Not verified
- Updating an installed 0.3.0 to a later version from inside the app. There is no later version yet.
- Portuguese, French, Russian and Traditional Chinese are only partly translated; the rest is shown in English. English and Turkish are complete.
- The narrower taskbar indicator on a full taskbar aligned to the left. Checked in the UI test only.
- The icons for earbuds, speakers, phones, watches and pens with real devices. Checked with made-up device classes and names only.
- Automatic refresh, time left, the reminder and the charging notices with devices other than the two named above.
- Time left and the reminder on devices that do not say whether they are charging: tried only with simulated batteries (200 made-up weeks, levels in steps of 10 %). 9 of 10 times left were within 25 % of the truth. The reminder came in 614 of 617 charges, at most 10 points late.
- How much battery the automatic refresh costs a device.
- Memory use over a whole night in which the sleeping monitor keeps dropping out. The cause of the growth is known and avoided (see "Fixed"), but the new version has not been through such a night yet. In normal use it stayed between 94 and 109 MB for seven hours, and two real resolution changes (a game, 2026-12-26) added nothing measurable.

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
