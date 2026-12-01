# Changelog

## win-v0.1.4 — 2026-12-01

* **In-app updates.** «О программе» shows the version and checks GitHub releases (automatically 20 s after launch and every 6 hours, or on request). When a newer version exists: a tray balloon, a tray menu item and a card with the release notes and «Скачать и обновить». The exe is downloaded from the release, its size and SHA-256 are verified, and «Перезапустить и обновить» hands over to the new file, which waits for the old process to exit, replaces it and starts the new version. Nothing is downloaded without a click.
* Builds are stamped with the version from the `win-v*` tag (a build ahead of the tag shows `-dev.N`).
* Checks: `update-check`, `update-download`.

## win-v0.1.3 — 2026-12-01

* **Fixed: the resting indicator never expanded on hover with a real pointer** (the pill's drawing was invisible to hit-testing; found by moving the real pointer onto it). It now blooms into the «Диктовать» capsule with the microphone icon and starts dictation on click.
* **New setting «Индикатор покоя»**: top centre (new default on Windows), bottom centre as in Jot, or hidden. Bottom centre is where chat apps keep their input box, and the expanded button covered it.
* The processing waveform now runs the smooth four-colour travelling gradient (blue, red, yellow, green) as in Jot.
* Demo/test instances no longer react to the mouse buttons (they share the device with the real app).

## win-v0.1.2 — 2026-12-01

* **Fixed: long dictations came back late or not at all on a slow route to the cloud.** The MicLink cloud has two nodes; from this network the Shenzhen one accepted audio slower than real time (a 25-second backlog after half a minute), while the Hong Kong one took the same stream without a single slow send. The app now connects to Hong Kong first and falls back to Shenzhen.
* Audio is now sent to the cloud from its own task, so a slow network can never delay button handling; if the cloud has not taken all the audio by the time the user stops, the recording is kept for the retry queue instead of inserting a truncated text.

## win-v0.1.1 — 2026-12-01

* **Fixed:** a finished dictation was not saved into History (the record stayed «recorded» without text, so History stayed empty and the next launch re-transcribed old recordings).
* **Fixed:** starting a dictation while the History window was open crashed the dictation loop (the page was refreshed from a worker thread); notifications are now marshalled and the loop restarts if it ever dies.
* **New:** quick menu of the latest phrases on a long press of the Search button — up to five recent dictations as one-line entries plus the clipboard text; choose with a number, a click or the pointer to insert into the window you were working in; Esc or a click elsewhere closes it. Also in the tray menu («Последние фразы…»). The Search button gets this action once automatically if it was set to «nothing».
* Demo/test instances (`--demo-*`, `--gallery`, `--settings`) can run next to the real app.

## win-v0.1.0 — 2026-12-01

First public build of the Windows port.

* Windows rewrite of Jot AI Mouse in C# / .NET 10 (WPF): tray app, Jot-style pill HUD, hold-to-talk and hands-free dictation from the AiMouse M108L buttons.
* Recognition: MicLink cloud as model 61 (Russian and English, no key), Deepgram Nova-3 (batch and live), Google Gemini (transcription, live, text cleanup with validation).
* Dictionary with «hears it as» rules, computer microphone capture, optional keyboard hotkey, Bluetooth-HID transport.
* History with audio playback and retention, offline retry queue, crash recovery, setup wizard with button check.
* Interface sounds from Kenney «Interface Sounds» (CC0).
* Verified live with AiMouse M108L over the USB dongle. Not yet verified: Bluetooth, Deepgram/Gemini (keys required), the keyboard hotkey with real key presses.
