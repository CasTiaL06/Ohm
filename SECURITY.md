# Safety and privacy

[Português](SECURITY.pt-BR.md)

Ohm talks to hardware you depend on. During development, an aggressive HID
read loop knocked a mouse and a headset off USB for hours. The rules below
exist because of that, and the code enforces them.

## Rules the code enforces

| Rule | Where |
|---|---|
| Full reads on demand only: app start, Windows login, the Refresh button and Windows announcing that a device connected (one read of that device only, at most once every 10 s). A full read never runs on a timer | `Core/ReadingService.cs` |
| The timed read (every 5 minutes; 1, 15, 30 or off in Settings) does no scan. It only reads devices already on the list with a value, with the normal battery question. A device that does not answer is asked less often, up to 15 minutes apart. A mouse that did not answer is asked once more when the pointer moves, at least 30 s apart and doubling after each failure. It pauses in games and full screen and is off with **Listen only** | `Core/ReadingService.cs` (`ReadKnown`) |
| One handle opened once, continuous read, a **single** `CancelIoEx` at the end | `Interop/HidPassiveReader.cs` |
| Never open the system mouse (`0x01`/`0x02`) or system keyboard (`0x01`/`0x06`) collections | `HidInventory.IsSystemReserved` |
| Never a blocking read on a collection with no input reports | `HidPassiveReader.Open` |
| Device gone in the middle of an operation: stop touching it | `HidPassiveReader` loop |
| Writing through one door for battery queries and version and layout checks needed for the reading, one at a time, waiting for the answer, at most 48 per reading for all devices together | `Interop/HidRequest.cs` (the only `WriteFile` in the project) |
| Each device needs its own approval before Ohm sends a battery query. Approval is tied to its Windows HID identity. Older brand-wide approvals are ignored | `HidRequest` |
| **Listen only** in Settings turns every question off, even for approved devices | `HidRequest` |
| A model reported as misbehaving goes on a block list and never gets a question, even when allowed | `HidRequest.Blocked` |
| No network code in the app or in OhmScan other than the updater, which only accepts this repository | checked by `tools/diag --selftest` |
| The HID scan asks the device for strings, so it never runs on a timer | `Interop/HidInventory.cs` |
| Never invent a number. No data is "no data", never "0%" | every provider |

Besides the timed read, what stays live is only what does not touch the device: a
passive listener that is already open, and the Bluetooth percentage Windows
itself stored. Hovering the widget never triggers a reading.

## What Ohm sends to a device

- **Listen only**: Attack Shark, M900 Pro 8K, Rapoo, Incott, DualSense, Switch Pro
  Controller, XInput controllers and Bluetooth (for Bluetooth it reads the value
  Windows stored; nothing goes over the radio).
- **Asks for the battery**: Logitech, Razer, SteelSeries, HyperX, Corsair, the
  Compx protocol (ATK, VXE, VGN, Pulsar, Dareu), ASUS ROG, GameSir and part of
  the other brands. Only the read question, never a command that changes a
  setting.
- Protocols that require repeating the question until two answers match are
  left out on purpose.

The ATK 1K DONGLE-PAW mouse uses one battery feature query, with an interrupt
reply, per reading. The Mercury I / M1 uses three sequential
queries per reading, with one send and one reply per query.
The provider verifies receiver `0005`, headset `0007` and the power structure
pointer before reading four capacity bytes. Addresses are fixed in the provider.
The ATK formats were obtained from local captures and firmware analysis,
with validation on real devices. Commands and addresses are documented in
[supported devices](docs/supported-devices.md#reading-the-checked-atk-devices).

Keyboards on the 8K Wireless Receiver (`372E:106C`) need more than one packet
for the battery question: five for the question, then one confirmation for each
packet of the answer. That makes 10 writes per reading, 5 more when the keyboard
reports something by itself in between, and never more than 16. Each packet
waits for the keyboard, none is sent twice, and a sleeping keyboard gets one.

## Privacy

- No telemetry, no account, no server. The only network access is the updater
  checking GitHub Releases.
- Ohm writes only to `%LOCALAPPDATA%\Ohm\`: `settings.json` (one that cannot
  be read is kept as `settings.unreadable-<date>.json`), `state.json`
  (last value of each device), `ohm.log` and, while battery history is on (the
  default on new installations), `battery-history.json` with the date,
  percentage and charging state of each device.
- **Send my device** saves a `.txt` in `%LOCALAPPDATA%\Ohm\envios\` after
  removing serial numbers, Bluetooth addresses, the PC name, the user name and
  Bluetooth devices that are not peripherals (phone, speaker, car). You see
  the file before sending it, and you are the one who sends it. A GitHub issue
  is public.

## If a device misbehaves

If a device froze, dropped off USB or acted strangely after you opened Ohm:

1. Close Ohm (tray icon > Exit) and replug the dongle.
2. Tell us: open an [issue](https://github.com/CasTiaL06/Ohm/issues) with the
   device model, which manufacturer software was open and the end of `ohm.log`
   (Settings > Advanced > Open data folder). The log can contain folder paths
   with your Windows user name; remove them first.

If a provider that asks questions is the cause, that device is switched off in
a new release first and investigated after.

## Reporting a vulnerability

Do not post the details in a public issue. Open the
[Advisories page](https://github.com/CasTiaL06/Ohm/security/advisories) and choose
**Report a vulnerability**; only the maintainer sees it. If that button is
missing, open an issue that only asks for a private contact, without details.
