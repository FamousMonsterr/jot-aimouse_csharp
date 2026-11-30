# Changelog

All notable changes to **Jot AI Mouse** are documented here.
Versions follow [Semantic Versioning](https://semver.org/) and are automatically read from [`VERSION`](VERSION) by [`scripts/build-spm.sh`](scripts/build-spm.sh).

---

## [1.2.1] — 2026-11-30

### Fixed
- **Bluetooth Mouse Mic ACK echo loop (`0x62` / `0x63`):** `AiMouse M108L` echoes `0x62` (OpenMic ACK) and `0x63` (CloseMic ACK) back on HID Report `0xA6`; these are now ignored as hardware ACKs instead of falsely triggering Key 1 dictation sessions during microphone checks.
- **Bluetooth Mouse Mic DC offset (`0xA5` predictor):** Fixed big-endian `Int16` decoding of `bytes[5..6]` (e.g. `FE D2` → `-302`), eliminating the `-128` DC bias between packets for cleaner 16 kHz speech recognition.
- **Mic Check wizard clarity:** Added live numeric signal bar (`Level %`, `Peak %`, sample rate, packet count), prevented button presses from hijacking the mic check screen, and added a **Play back test audio** button so you can verify your voice directly from the mouse mic before continuing.

### Added
- **Persistent local code signing & `/Applications` install:** [`scripts/build-spm.sh`](scripts/build-spm.sh) now auto-detects a persistent local signing certificate (`Jot AI Mouse Local Signer` or `SIGN_IDENTITY`) so macOS Input Monitoring / Accessibility permissions stay intact across updates, and supports `--install` to update `/Applications/Jot AI Mouse.app`.
- **Single-source versioning:** Added [`VERSION`](VERSION) + automatic git build counter (`CFBundleVersion`) + `CHANGELOG.md`.

---

## [1.2.0] — 2026-11-30

### Added
- **Full 5-button × 4-gesture `AiMouse M108L` matrix:** Hardware-debounced Short Click, Double Click, Hold Start, and Hold Release across Voice (Key 1), Translate/Search (Key 2), AI Button (Key 3), and Side Buttons (Key 4 / 5).
- **1-click Hands-Free + Push-to-Talk simultaneously** on Voice Button (Key 1), plus Double Click → Send (`⏎`), dedicated RU/EN language overrides, Paste Last, Copy (`⌘C`), and recording LED sync.
- **Verified `AiMouse M108L` Bluetooth Mic protocol:** Exact 33-byte `0xA6` OpenMic/CloseMic reports (`A6 03 4D 62 4C ...`) with 50 ms pacing and `0xA5` high-nibble-first IMA ADPCM decoding with automatic 8 kHz / 16 kHz detection.
- **Mouse-first Setup Wizard & Settings:** Hardware identity card (name, VID/PID, firmware, live BLE battery `%`), Input Monitoring auto-recovery, interactive live button tester, optional keyboard hotkey (OFF by default), and Deepgram Nova-3 toggles (`filler_words=false`, `paragraphs=true`, `dictation=true`).

### Fixed
- Eliminated blank grey `"Jot AI Mouse Settings"` window on launch by migrating entry point from SwiftUI `Settings { EmptyView() }` to pure AppKit `@main`.
- Filtered internal macOS `CADefaultDeviceAggregate*` devices from the Mac microphone picker.

---

## [1.1.0] — 2026-11-30

### Added
- Initial public fork of [Jot](https://github.com/google-gemini/jot-gemini-transcribe-macOS) tailored for Chinese Bluetooth AI mice (`AiMouse M108L`, MicLink, VenFish, Telink).
- Deepgram Nova-3 WebSocket live streaming (`multi` + 40+ languages including Russian) with automatic REST FLAC fallback.
- Pure SwiftPM macOS `.app` builder (`scripts/build-spm.sh`) working without full Xcode.
