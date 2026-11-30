# Jot AI Mouse — Deepgram Nova-3 Edition for macOS

**Native macOS voice dictation for Chinese Bluetooth AI mice (`AiMouse M108L`, MicLink, VenFish, Telink) — unlocked for Russian and 40+ languages via Deepgram Nova-3.**

> **Fork of [Jot](https://github.com/google-gemini/jot-gemini-transcribe-macOS)** (by [Ammaar Reshi](https://x.com/ammaar), Apache License 2.0). Built 100% around your Bluetooth AI Mouse buttons — with native SwiftUI HUD, live button verification wizard, Deepgram Nova-3 WebSocket streaming, Bluetooth mouse microphone ADPCM decoding, personal dictionary, history, and offline retry queue.

---

## Why This Fork Exists / Зачем нужен этот форк

Affordable Chinese Bluetooth AI voice mice (such as **MicLink / VenFish `AiMouse M108L`**) have great ergonomics and dedicated physical Voice / Translate / AI buttons — **but their official macOS app (`MicLink Pro`) locks Chinese-region SKUs to Baidu/iFlytek ASR (Chinese + English only)** and hijacks clicks into Baidu search.

**Jot AI Mouse** unlocks every button and microphone on your mouse natively on macOS:

- **Mouse-First Setup & Live Button Checker**: Automatically identifies your connected mouse (`AiMouse M108L`, manufacturer, `VID:PID`, firmware, live BLE battery `%`), guides Input Monitoring setup, and lets you test **Short Click**, **Double Click**, and **Hold** live during onboarding and in **Settings → AI Mouse**. Keyboard hotkeys (`fn`) are optional and OFF by default.
- **Full 5-Button × 4-Gesture Matrix**: Supports hardware-debounced **Short Click**, **Double Click**, **Hold Start**, and **Hold Release** on all physical AI Mouse buttons — including **1-click Hands-Free Toggle** (click once to talk, click again to stop), **Hold-to-Talk**, **Send / Press Enter (`⏎`)**, **Dedicated Russian / English buttons**, **Paste Last Transcript**, **Copy (`⌘C`)**, and **LED sync**.
- **Deepgram Nova-3 (Russian & 40+ languages)**: Real-time WebSocket live streaming (`wss://api.deepgram.com/v1/listen`) with `multi` auto-detection, smart formatting & punctuation, filler-word removal (`filler_words=false`), optional paragraph formatting (`paragraphs=true`), spoken dictation commands (`dictation=true`), and automatic FLAC upload fallback if offline.
- **Two Microphone Modes**:
  1. **Mac Microphone (Best quality)** — Use your mouse buttons to trigger dictation through your Mac's microphone with sub-second insertion at the cursor.
  2. **AI Mouse Built-in Mic (Bluetooth ADPCM)** — Sends exact 33-byte HOGP `0xA6` OpenMic reports (`A6 03 4D 62 4C ...`) and decodes Report `0xA5` high-nibble-first IMA ADPCM frames with per-packet predictor/stepIndex headers and automatic 8 kHz / 16 kHz sample-rate detection — ideal for Mac mini / desktop Macs without a microphone.
- **Optional Google Gemini engine**: Switch between Deepgram Nova-3 and Google Gemini anytime in **Settings → Dictation**.

---

## Verified Mouse Button & Gesture Matrix (`AiMouse M108L`)

Every physical button on `AiMouse M108L` emits four hardware-debounced codes in HID Report `0xA6` (`bytes[3]`):

| Physical Button | Short Click | Double Click | Hold Start → Release | Default Action in Jot AI Mouse |
| :--- | :--- | :--- | :--- | :--- |
| **Voice Button (Key 1)** | `0x33` / `0xB0` | `0x40` | `0x37` → `0x38` | **Click**: Hands-Free Start/Stop · **Hold**: Push-to-Talk · **2× Click**: Send (`⏎`) |
| **Translate / Search (Key 2)** | `0x35` / `0xB8` | `0x41` | `0x31` → `0x32` | **Click/Hold**: Dictate English (`en`) · **2× Click**: Paste Last |
| **AI Button (Key 3)** | `0x42` / `0xB4` | `0x43` | `0x44` → `0x45` | **Click**: Send / Press Enter (`⏎`) · **2× Click**: Paste Last · **Hold**: Dictate Russian (`ru`) |
| **Side Button 1 (Key 4)** | `0x46` | `0x47` | `0x48` → `0x49` | **Click**: Paste Last · **2× Click**: Send (`⏎`) |
| **Side Button 2 (Key 5)** | `0x50` | `0x51` | `0x52` → `0x53` | **Click**: Paste Last · **2× Click**: Send (`⏎`) |

All buttons and double-click actions are customizable in **Settings → AI Mouse**.

---

## Supported Hardware / Поддерживаемые мыши

| Device | Transport | VID : PID / GATT Service | Status |
| :--- | :--- | :--- | :--- |
| **AiMouse M108L** (MicLink / VenFish) | Bluetooth LE HID (`0xA6`/`0xA5`) + BLE Battery/Info (`180F`/`180A`) | `0x248A:0x71AC` | Verified live |
| MicLink / VenFish BT 5.2 AI Mice | Bluetooth LE HID + BLE GATT | `0x248A:*` / `A8253F01`, `A1520001` | Supported |
| MicLink / VenFish 2.4 GHz USB Dongle Mice | USB HID (`0x0C`/`0x1C`/`0x0D`) | `0x248A`, `0x3554`, `0x1D57`, `0x25A7` | Supported |
| Other Telink / MicLink OEM AI Mice | HID / BLE + **Learn Custom Button** | Auto-detected by name or learn mode | Supported |

### Hardware Notes for `AiMouse M108L` on macOS
- **Compound HID Descriptor**: `AiMouse M108L` exposes `PrimaryUsagePage = 1` / `PrimaryUsage = 2` (Mouse) while nesting its vendor reports (`0xA6` control, `0xA5` audio) inside `0xFF81`. Tools filtering `IOHIDManager` on `UsagePage == 0xFF81` miss the mouse entirely; Jot AI Mouse matches by VID/PID/product name with a 64 KB input buffer and explicit run-loop scheduling.
- **Built-in Bluetooth Mic Protocol**: Outbound mic/LED commands use 33-byte Output Report `0xA6` (`A6 03 4D 62 4C` open mic, `A6 03 4D 63 4C` close mic, `A6 03 4D 64 4C` LED on, `A6 03 4D 65 4C` LED off) spaced by 50 ms. Inbound audio frames arrive on Report `0xA5` with a 7-byte header (`bytes[3] >> 7` = 16 kHz vs 8 kHz flag, `bytes[4]` = ADPCM `stepIndex`, `bytes[5..6]` = ADPCM `predictor`) followed by high-nibble-first IMA ADPCM payload (57 B or 114 B).

---

## Quick Start (macOS 14+) / Быстрый старт

### 1. Build, Sign & Install without Xcode (Command Line Tools only)
```bash
git clone https://github.com/FamousMonsterr/jot-aimouse-deepgram.git
cd jot-aimouse-deepgram

# Optional (recommended once): create a persistent local code-signing cert so
# macOS Input Monitoring & Accessibility permissions survive future updates:
./scripts/setup-local-signing.sh

# Build, sign, and install into /Applications/Jot AI Mouse.app:
./scripts/build-spm.sh --install
open "/Applications/Jot AI Mouse.app"
```

See [VERSION](VERSION) and [CHANGELOG.md](CHANGELOG.md) for release history.

### 2. Get a Free Deepgram API Key (BYOK)
1. Create a free account at [console.deepgram.com](https://console.deepgram.com) (Deepgram includes free starter credits — \$200 for new accounts).
2. Paste your API key during the **AI Mouse Setup Wizard** (or in **Settings → API Keys & Advanced**).
3. Your key stays strictly in your **macOS Keychain** and is sent only to `api.deepgram.com`.

### 3. Permissions & First-Run Checklist
1. **Quit `MicLink Pro`** so the vendor app doesn't intercept buttons or open Baidu.
2. Follow the **AI Mouse Setup Wizard** (also re-openable anytime from the menu bar → **AI Mouse Setup Wizard…**):
   - **Input Monitoring** — lets macOS deliver `0xA6` button & `0xA5` microphone packets from your mouse.
   - **Microphone** — test either your **Mac Microphone** or **AI Mouse Built-in Mic (Bluetooth)** live with the waveform meter.
   - **Accessibility** — lets Jot insert text and send Enter (`⏎`) at your cursor.
3. Click once on your mouse Voice button to start hands-free dictation, click again to finish — or hold and release for Push-to-Talk!

---

## Development & Tests

```bash
# Run all JotCore unit tests (IMA ADPCM, 5-button × 4-gesture HID/BLE protocol, Deepgram client, and upstream Jot tests)
swift test --package-path JotCore

# Build & ad-hoc sign release .app bundle via SwiftPM
./scripts/build-spm.sh
```

> **Diagnostics:** Live hardware packet logs (including TX `IOHIDDeviceSetReport` status and RX `0xA5` audio headers) are written to `~/Library/Application Support/Jot/aimouse.log` (click **Open Log…** in **Settings → AI Mouse**).

---

## Privacy

- **Zero vendor/middleman servers**: Audio goes directly from your Mac to **Deepgram** (or **Google Gemini** if selected) using your own API key.
- **No Chinese cloud endpoints**: `MicLink Pro`, Baidu, and iFlytek servers are never contacted.
- **Local-only storage**: Recordings, history SQLite database, and personal dictionary stay strictly on your Mac.

---

## Credits & License

- Upstream project: **[Jot](https://github.com/google-gemini/jot-gemini-transcribe-macOS)** by [Ammaar Reshi](https://x.com/ammaar) (Copyright 2026 Google LLC).
- Licensed under the **Apache License 2.0** — see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- This fork is an independent community project and is not affiliated with Google, Deepgram, MicLink, or VenFish.
