# Recordings for the check of the real TinyASR model

Two recordings of the test part of **FLEURS** (Google, https://huggingface.co/datasets/google/fleurs), licence
**CC BY 4.0** (https://creativecommons.org/licenses/by/4.0/), rewritten as 16-bit WAV, otherwise unchanged:

| File | In FLEURS | What is said |
|---|---|---|
| `ru.wav` | `ru_ru`, `456666790675504310.wav` | Парижане слывут эгоцентричными, грубыми и надменными. |
| `en.wav` | `en_us`, `14337122471415370884.wav` | Television reports show white smoke coming from the plant. |

`dotnet run --project checks/AiMouseDictation.Checks -- tinyasr` downloads the model and recognizes them.
