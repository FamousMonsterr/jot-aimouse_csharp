# TinyASR — the library of the default engine

`tinyasr.dll` is the recognizer of the engine «On this computer (TinyASR)». It is **not kept here**: `tools/build-tinyasr.ps1`
builds it from the source pinned below and puts it into this folder (git ignores it), and the project takes it from here
into the single exe. `tools/build.ps1` and the CI run the script by themselves.

* Source: https://github.com/dkaraush/tinyasr, commit `82df8aaa266baacd80f54f80459028dd24e55b31`, unchanged
* Licence: Apache License 2.0 — `LICENSE` in this folder. The speech detector inside is Silero VAD (MIT, https://github.com/snakers4/silero-vad)
* Built with: stable Rust (edition 2024) for `x86_64-pc-windows-msvc`, feature `c-api`, the C runtime linked in, so the exe needs no
  Visual C++ redistributable. The library has no dependencies and chooses the instructions of the processor while it runs

To build and try it on Linux (the checks): `cargo rustc --release --features c-api --crate-type cdylib` in a checkout of
that commit, then copy `target/release/libtinyasr.so` into this folder.

## The model

The model itself is not in the exe either. The program downloads it from https://huggingface.co/TelegramMessenger/TinyASR
(Apache License 2.0), revision `688bb321efd4609a4ff1378647faba0a6ce4e48e`, and checks every file by its SHA-256:

| File | Packed | On the disk |
|---|---|---|
| `en-ru-uk.tzf` — Russian, English, Ukrainian | 33 400 935 bytes | 38 257 705 |
| `tinylid.bin` — tells the language | 3 877 996 | 4 443 098 |
| `silero_vad.onnx` — finds speech | 1 936 861 | 2 204 103 |

The pins are in `LocalModelInfo.TinyAsr` (`src/AiMouseDictation.Core/Engines/Local/LocalModel.cs`). A new version of the
library is taken by changing the commit in the script and here, then running `Checks tinyasr`.
