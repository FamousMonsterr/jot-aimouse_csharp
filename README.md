# Jot AI Mouse — Deepgram Nova-3 Edition for macOS

**Native macOS voice dictation for Chinese Bluetooth AI mice (`AiMouse M108L`, MicLink, VenFish, Telink) — unlocked for Russian and 40+ languages via Deepgram Nova-3.**

> **Fork of [Jot](https://github.com/google-gemini/jot-gemini-transcribe-macOS)** (by [Ammaar Reshi](https://x.com/ammaar), Apache License 2.0). Keeps Jot's native SwiftUI floating HUD pill, crash-safe CAF recording, personal dictionary, history, offline retry queue, and instant cursor text insertion — while replacing the vendor-locked Chinese-only `MicLink Pro` app with a direct macOS Bluetooth HID/BLE driver and **Deepgram Nova-3**.

---

## Why This Fork Exists / Зачем нужен этот форк

Many affordable Chinese Bluetooth AI voice mice (such as **MicLink / VenFish `AiMouse M108L`**) have great ergonomics and dedicated physical Voice / Translate / AI buttons — **but their official macOS app (`MicLink Pro`) locks Chinese-region SKUs to Baidu/iFlytek ASR (Chinese + English only)** and forces voice searches into Baidu.

**Jot AI Mouse** frees your mouse on macOS:

- **Direct Bluetooth HID + BLE GATT hardware listener**: Captures your mouse's physical Voice, Translate/Search, and AI buttons directly on macOS — no `MicLink Pro`, no Baidu, no Chinese cloud servers.
- **Russian & 40+ languages with Deepgram Nova-3**: Real-time WebSocket live streaming (`wss://api.deepgram.com/v1/listen`) with automatic `multi` language detection (Russian, English, Ukrainian, German, French, Spanish, Polish, Turkish, Japanese, Korean, and more) + instant fallback to FLAC upload if the network drops.
- **Two microphone modes**:
  1. **Mac Microphone (Recommended)** — Hold the mouse Voice button to record through your Mac's crisp built-in/external microphone and insert polished text right at your cursor (inside Antigravity, Cursor, VS Code, Telegram, Slack, browsers, etc.).
  2. **AI Mouse Built-in Mic (Bluetooth ADPCM)** — Decodes the mouse's built-in IMA ADPCM microphone stream over Bluetooth HID (`0xA5`) / BLE GATT (`A8253F03` / `A1520003`) — ideal for Mac mini / desktop Macs with no microphone.
- **Live Hardware Monitor & Custom Button Learner**: Open **Settings → AI Mouse** to watch raw HID/BLE button packets in real time or bind any non-standard firmware button code with one click.
- **Optional Google Gemini engine**: You can still switch back to Google Gemini anytime in **Settings → Dictation**.

---

## Supported Hardware / Поддерживаемые мыши

| Device | Transport | VID : PID / GATT Service | Status |
| :--- | :--- | :--- | :--- |
| **AiMouse M108L** (MicLink / VenFish) | Bluetooth LE HID (`0xA6`/`0xA5`) + BLE GATT | `0x248A:0x71AC` / `A8253F01-...` | Verified |
| MicLink / VenFish BT 5.2 AI Mice | Bluetooth LE HID + BLE GATT | `0x248A:*` / `A1520001-...` | Supported |
| MicLink / VenFish 2.4 GHz USB Dongle Mice | USB HID (`0x0C`/`0x1C`/`0x0D`) | `0x248A`, `0x3554`, `0x1D57`, `0x25A7` | Supported |
| Other Telink / MicLink OEM AI Mice | HID / BLE + **Learn Custom Button** | Auto-detected by name or learn mode | Supported |

### Why Standard HID Tools Miss `AiMouse M108L` on macOS
On macOS, `AiMouse M108L` exposes a single compound `IOHIDDevice` with `PrimaryUsagePage = 1` (Generic Desktop) and `PrimaryUsage = 2` (Mouse), while nesting its vendor control/audio reports (`0xA6` and `0xA5`) inside a Vendor Collection (`0xFF81`). Tools that filter `IOHIDManager` for `UsagePage == 0xFF81` fail to receive reports. **Jot AI Mouse** opens the device via native `IOHIDManager` matched by VID/PID/product name AND listens concurrently on the mouse's BLE GATT notification characteristic (`A8253F03` / `A1520003`) with 80 ms event deduplication and standard low-nibble-first IMA ADPCM decoding.

---

## Quick Start (macOS 14+) / Быстрый старт

### 1. Build without Xcode (Command Line Tools only)
```bash
git clone https://github.com/FamousMonsterr/jot-aimouse-deepgram.git
cd jot-aimouse-deepgram
./scripts/build-spm.sh
open "build/Jot AI Mouse.app"
```

*(Optionally move `build/Jot AI Mouse.app` into `/Applications/`.)*

### 2. Get a Free Deepgram API Key (BYOK)
1. Create a free account at [console.deepgram.com](https://console.deepgram.com) (Deepgram includes generous free starter credits — $200 for new accounts).
2. Create an API key and paste it during onboarding (or in **Settings → API Keys & Advanced**).
3. Your key is stored only in your **macOS Keychain** and sent directly to `api.deepgram.com`.

### 3. Permissions & Important First-Run Step
1. **Quit `MicLink Pro`** (so the vendor app doesn't hijack mouse buttons or open Baidu).
2. Grant macOS permissions when prompted (or in **System Settings → Privacy & Security**):
   - **Accessibility** — required to paste transcribed text at your cursor and support the keyboard hotkey (`fn`).
   - **Input Monitoring** — required for `IOHIDManager` to receive vendor button reports (`0xA6`) from your Bluetooth AI Mouse.
   - **Bluetooth** — required for CoreBluetooth GATT button/microphone communication.
   - **Microphone** — required when using your Mac's microphone.
3. Open **Settings → AI Mouse** to verify that your mouse shows as **Connected** and watch button presses appear in the **Live Hardware Monitor**.

### 4. Dictate!
- **Hold the Voice button on your mouse** (or `fn` on your keyboard) → speak in Russian, English, or any of 40+ languages → **release** → clean punctuated text is typed straight at your cursor.
- **Secondary Voice / Translate button** (default: Toggle Hands-Free) and **AI button** (default: Paste Last Transcript) are customizable in **Settings → AI Mouse**.

---

## Development & Tests

```bash
# Run all JotCore unit tests (including IMA ADPCM, HID/BLE protocol, Deepgram client, and upstream Jot tests)
swift test --package-path JotCore

# Build & ad-hoc sign release .app bundle via SwiftPM
./scripts/build-spm.sh
```

> **Tip for developers:** You can bootstrap a Deepgram API key without UI by placing it in `~/.config/jot/deepgram.dev`. On launch, `KeychainStore` imports it into macOS Keychain and immediately deletes the plaintext file. Never commit API keys to git.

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
