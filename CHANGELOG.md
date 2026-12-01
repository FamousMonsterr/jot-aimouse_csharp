# Changelog

## win-v0.1.0 — 2026-12-01

First public build of the Windows port.

* Windows rewrite of Jot AI Mouse in C# / .NET 10 (WPF): tray app, Jot-style pill HUD, hold-to-talk and hands-free dictation from the AiMouse M108L buttons.
* Recognition: MicLink cloud as model 61 (Russian and English, no key), Deepgram Nova-3 (batch and live), Google Gemini (transcription, live, text cleanup with validation).
* Dictionary with «hears it as» rules, computer microphone capture, optional keyboard hotkey, Bluetooth-HID transport.
* History with audio playback and retention, offline retry queue, crash recovery, setup wizard with button check.
* Interface sounds from Kenney «Interface Sounds» (CC0).
* Verified live with AiMouse M108L over the USB dongle. Not yet verified: Bluetooth, Deepgram/Gemini (keys required), the keyboard hotkey with real key presses.
