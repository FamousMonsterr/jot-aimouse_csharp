# Third-party notices

This project is a Windows rewrite of open-source work by others. Their licences apply to the parts described below.

## Jot — Copyright 2026 Google LLC

* Repository: https://github.com/google-gemini/jot-gemini-transcribe-macOS
* Licence: Apache License 2.0
* Used: the whole design of the app — the dictation state machine and coordinator, the pill HUD and its motion, the formatting prompt and validation gate, the dictionary, the AI-mouse protocol and button table, the Deepgram and Gemini clients, history/retry/recovery behaviour — ported to C# from the Swift sources.
* Fork this port was made from: https://github.com/FamousMonsterr/jot-aimouse-deepgram (Apache License 2.0), whose AiMouse HID/BLE driver and five-button matrix are the basis of `src/AiMouseDictation.Core/Mouse`.

## Hardcodet.NotifyIcon.Wpf — Copyright (c) Philipp Sumi

* https://github.com/hardcodet/wpf-notifyicon
* Licence: MIT
* Used: the notification-area icon (`src/AiMouseDictation.App/Tray`).

## NAudio (NAudio.Core, NAudio.Wasapi) — Copyright (c) Mark Heath & contributors

* https://github.com/naudio/NAudio
* Licence: MIT
* Used: computer-microphone capture over WASAPI (`src/AiMouseDictation.Core/Audio/SystemMicrophoneCapture.cs`).

## Interface Sounds — Kenney (www.kenney.nl)

* https://kenney.nl/assets/interface-sounds
* Licence: Creative Commons Zero (CC0 1.0 Universal), public domain dedication
* Used: six interface earcons in `sounds/` (`start`, `lock`, `stop`, `cancel`, `success`, `error`), converted from OGG to WAV. The original licence text is in `sounds/LICENSE-Kenney.txt`.

## VB-CABLE — Copyright V.Burel / VB-Audio Software

* https://www.vb-cable.com
* Licence: donationware — https://vb-audio.com/Services/licensing.htm. The author allows distributing the
  VB-CABLE package AS IS together with an application, embedded in its installer and installed silently, when
  the donationware model stays applicable and the origin is named (as done here, in the installer and in the
  program). In professional use licences are bought from VB-Audio.
* Used: the virtual microphone of the «mouse as a microphone for other programs» mode. The original package
  `third_party/VBCABLE/VBCABLE_Driver_Pack46.zip` ships inside the exe unmodified (see the README next to it for
  the hash and the signatures) and is installed only on the user's request.

The origin of VB-CABLE: www.vb-cable.com.
VB-CABLE is a donationware, all participations are welcome.

## TinyASR — dkaraush and Telegram

* Library: https://github.com/dkaraush/tinyasr, commit `82df8aaa266baacd80f54f80459028dd24e55b31`, unchanged
* Model: https://huggingface.co/TelegramMessenger/TinyASR (`en-ru-uk.tzf`, `tinylid.bin`, `silero_vad.onnx`)
* Licence: Apache License 2.0 — the text is in `third_party/tinyasr/LICENSE`. The authors say the models were trained primarily on YODAS v3 (ESPnet, CC BY 3.0).
* Used: recognition on this computer, the default engine. `tinyasr.dll` is built from the source by `tools/build-tinyasr.ps1` and ships inside the exe; the model is downloaded by the program.

## Silero VAD — Copyright (c) Silero Team

* https://github.com/snakers4/silero-vad
* Licence: MIT
* Used: finding speech in a recording; part of TinyASR and of its model.

## Parakeet TDT 0.6B v3 — NVIDIA

* https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3, as the files of https://huggingface.co/csukuangfj made for sherpa-onnx
* Licence: Creative Commons Attribution 4.0 (CC BY 4.0)
* Used: recognition on this computer, when it is chosen. The files are not in the exe: they are downloaded at the user's request.

## sherpa-onnx — Copyright (c) Xiaomi Corporation and the k2-fsa authors; ONNX Runtime — Copyright (c) Microsoft Corporation

* https://github.com/k2-fsa/sherpa-onnx — Apache License 2.0; https://github.com/microsoft/onnxruntime — MIT
* Used: they run Parakeet (`org.k2fsa.sherpa.onnx`).

## FLEURS — Google

* https://huggingface.co/datasets/google/fleurs
* Licence: Creative Commons Attribution 4.0 (CC BY 4.0)
* Used: two recordings in `checks/AiMouseDictation.Checks/samples`, for the check of TinyASR; not part of the program.

## MicLink cloud

Recognition through the MicLink cloud is an unofficial use of a vendor service; this project is not affiliated with MicLink, VenFish or the mouse vendor.
