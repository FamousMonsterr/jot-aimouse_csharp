# Jot for Windows — AiMouse AI mice edition

**Windows voice dictation for Chinese AI mice (`AiMouse M108L`, MicLink, VenFish, Telink): hold the mouse button, speak, it types. 32 languages out of the box — no API key needed.**

[![Build](https://github.com/FamousMonsterr/jot-aimouse_csharp/actions/workflows/build.yml/badge.svg)](https://github.com/FamousMonsterr/jot-aimouse_csharp/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/FamousMonsterr/jot-aimouse_csharp?label=download)](https://github.com/FamousMonsterr/jot-aimouse_csharp/releases/latest)

> A Windows rewrite of [Jot](https://github.com/google-gemini/jot-gemini-transcribe-macOS) (by [Ammaar Reshi](https://x.com/ammaar), Apache License 2.0), ported from the macOS fork [FamousMonsterr/jot-aimouse-deepgram](https://github.com/FamousMonsterr/jot-aimouse-deepgram) and rewritten in **C# / .NET 10 (WPF)**. The commit history of this repository starts in the original Jot and continues through that fork.

**This page is in English. По-русски: [README.ru.md](README.ru.md).** The program itself speaks English and Russian.

[Download](#download) · [Languages](#languages) · [Supported mice](#supported-mice) · [Quick start](#quick-start) · [What was ported from Jot](#what-was-ported-from-jot) · [What is verified](#what-is-verified-and-what-is-not) · [Privacy](#privacy) · [Build from the sources](#build-from-the-sources)

![The pill in its states](docs/screenshots/pill-states.png)

## Download

Both files are built on GitHub automatically and attached to every release. The links below always point at the latest release; its number is on the badge above and on the [releases page](https://github.com/FamousMonsterr/jot-aimouse_csharp/releases/latest).

| File | What it is |
|---|---|
| **[AiMouseDictation-Setup-x64.exe](https://github.com/FamousMonsterr/jot-aimouse_csharp/releases/latest/download/AiMouseDictation-Setup-x64.exe)** — installer | Installs into «C:\Program Files» (or «only for me», without administrator rights — your choice), a Start-menu folder, a desktop shortcut and an autostart entry (both optional), and a proper uninstall entry. |
| **[AiMouseDictation.exe](https://github.com/FamousMonsterr/jot-aimouse_csharp/releases/latest/download/AiMouseDictation.exe)** — portable | One file, about 67 MB: download, run, nothing is installed. Windows 10/11 x64, .NET is inside. |

Plug in the mouse's USB receiver, start the program and walk through the setup: it finds the mouse, asks you to press its buttons and checks the microphone.

**Updates come from inside the program.** It checks the releases at start and every 6 hours. When a new version is out, the tray shows a notification and «About» gets a card with the notes and a «Download and update» button: the file is downloaded from GitHub, checked, and replaces the running program («Restart and update»). A new version is not downloaded without your click; the speech model of TinyASR (37 MB, see below) is, on a new installation or when Parakeet was the engine. For a copy installed in Program Files the update is done by the installer — Windows asks for permission once.

## Languages

**The interface** is in English and Russian. By default it follows the Windows display language; change it in Settings → «General» → «Interface language» (applies at once) or start with `AiMouseDictation.exe --lang en` / `--lang ru`. Wherever the original Jot has a counterpart, its wording is used — «Dictate», «Still working…», «Paste Last Transcript» and so on.

**Dictation languages** depend on the recognition engine:

| Engine | What you need | Languages |
|---|---|---|
| **On this computer — TinyASR** (Telegram) — the default of new installations since 0.1.30 | nothing: the model (37 MB from the Hugging Face hub) is downloaded by the program itself. Until it is there and works, the previous engine dictates — the MicLink cloud on a new installation — also when the download fails or there is no network; it is tried again every 10 minutes | **Russian, English, Ukrainian**, with commas, full stops and capital letters. The language is that of Settings → «Dictation»; a switch between it and English is usually noticed from the sound. The sound never leaves the computer. |
| **MicLink cloud (model 61)** — the default for the other languages and before 0.1.30 | nothing: the key is built in | **32 languages**, listed below. You choose the language yourself: the cloud cannot detect it, and with the wrong one you get nothing or nonsense. Tray icon → «Language», or Settings → «Dictation». |
| **Deepgram Nova-3** | your own key | The language presets of the original Jot: multi (automatic), Russian, English, Ukrainian, German, French, Spanish, Italian, Portuguese, Polish, Turkish, Japanese, Korean, Chinese, Arabic, Hindi. |
| **Google Gemini** | your own key | The model detects the language itself. |
| **On this computer — NVIDIA Parakeet v3** | nothing to sign up for: the model (691 MB of files from the Hugging Face hub) is installed once by the button «Install the model» on the page «Dictation» | **25 European languages**: Bulgarian, Croatian, Czech, Danish, Dutch, English, Estonian, Finnish, French, German, Greek, Hungarian, Italian, Latvian, Lithuanian, Maltese, Polish, Portuguese, Romanian, Slovak, Slovenian, Spanish, Swedish, Russian, Ukrainian. The model detects the language itself and puts commas, full stops and capital letters. The sound never leaves the computer; the recognition takes about a tenth of the sound's length on a six-core processor. |

**TinyASR or Parakeet v3?** On our runs over public recordings (2027-01-01) TinyASR made fewer errors in read Russian and as many in live Russian speech, answers several times faster and takes less than a tenth of the memory. Parakeet v3 is clearly better at short commands with names and titles, a little better in English, and knows 22 languages more. An update moves those who dictated in Russian, English or Ukrainian with Parakeet to TinyASR once; Parakeet can be chosen again on the page «Dictation», and its files stay where they are. Who dictates with the cloud stays on it — the two were not compared — and can choose TinyASR on the same page.

The 32 languages of the MicLink cloud: Bulgarian, Catalan, Chinese (Traditional), Croatian, Czech, Danish, Dutch, English, Filipino, Finnish, French, German, Greek, Hebrew, Hungarian, Italian, Japanese, Korean, Lithuanian, Malay, Polish, Portuguese, Romanian, Russian, Serbian, Slovak, Spanish, Swedish, Tamil, Thai, Turkish, Ukrainian.

The list was made by asking the cloud code by code. Every other code — Portuguese of Brazil (`PT_BR`), Chinese Simplified (`ZH_CN`), British English (`EN_GB`), Arabic (`AR_SA`), Hindi (`HI_IN`), Norwegian, Persian, Urdu, Bengali, Swahili, Estonian, Afrikaans… — has the connection closed at once; Indonesian is accepted but returned nothing for three test phrases, so it is not offered. A spoken sentence was tried in 30 of the 32 (all came back as text); Serbian and Thai are taken by the cloud but had no sample to try.

A new installation starts with the language of Windows when the cloud has it (Russian on Russian Windows, German on German Windows…), English otherwise. Keys for Deepgram and Gemini are entered on the «API keys & Advanced» page and are kept in the Windows Credential Manager.

| Dictation | History |
|---|---|
| ![Dictation settings](docs/screenshots/settings-dictation.png) | ![History](docs/screenshots/settings-history.png) |

## Supported mice

The mouse must be an **AI mouse on a Telink chip with a microphone and voice buttons** (`AiMouse`, `MicLink`, `VenFish`), like the one of the original Jot AI Mouse.

| Mouse / connection | Status in this version |
|---|---|
| **AiMouse M108L, USB receiver** (VID `248A`, PID `70AC`) | ✅ verified: holding the button, hands-free mode, the LED, 30 languages with a spoken sentence |
| AiMouse M108L, Bluetooth (PID `71AC`) | ⚠️ the same protocol as in the macOS driver; not tried on Windows yet |
| Other AiMouse / MicLink / VenFish / Telink mice (M108, M208, M500, M600…) | ⚠️ not tried. In the MicLink cloud Russian is allowed only for models 61, 79, 168, 173, 174, 233 of the MicLink catalogue; the M108L is model 61 |

An ordinary mouse without a voice button will not do — but with one you can still dictate through the computer's microphone and a key of the keyboard (Settings → «Mouse & buttons»: any key, Print Screen included).

## Quick start

| What you do | What happens |
|---|---|
| **Hold** the voice button, speak, let go | the text is pasted where the cursor was |
| **Click** the voice button | hands-free mode: speak without holding; a second click pastes the text |
| **Double-click** the voice button | Enter (configurable) |
| **Hold** the «Search» button | the menu of quick commands: cells — «Mouse — mic», «Hands-free dictation», «Paste phrase», «History», «Language», «Sound from», «Settings» and your own command — and under them the header «Latest phrases» with the number of the latest dictations (and the text on the clipboard) — a click on the header unfolds them. A click on a cell runs the command; a right click on a cell changes it — what it does, wider or narrower, taller or shorter, remove — and «＋» adds a cell; a click or a number inserts the phrase into the window you worked in; the «×» in the corner, a new hold of «Search», Esc or a click outside closes it |
| **Hold** a key of the keyboard — after it is made a button (Settings → «Mouse & buttons» → «Add a keyboard button»; any key, Print Screen included) | the same as holding the voice button: the text is pasted where the cursor was. While a key is a button the program in front does not get it — Print Screen takes no picture |

A pill appears at the bottom of the screen: the recording indicator, the sound wave, the text as you speak, a timer; in hands-free mode also a «Stop» button.

At rest a small indicator is shown: hover it and it blooms into a microphone button «Dictate»; a click starts hands-free dictation. By default it sits at the top centre (chat apps keep their input box at the bottom); in Settings → «General» it can be put back at the bottom, as in Jot, or hidden. While a full-screen program is the window in front — a game, a film, a video in the browser — the indicator steps aside (the box «Hide the indicator in full-screen apps» in «General»); when the voice button is pressed, the pill of the dictation appears and leaves again when the dictation is over.

The tray icon (Windows 11 hides it next to the clock — drag it out): **mouse — microphone for apps** (on/off), hands-free dictation, paste the last phrase, History, the menu of quick commands, **Language**, the microphone, the mouse and its buttons, settings, start with Windows.

| Settings | Mouse and buttons |
|---|---|
| ![Settings](docs/screenshots/settings-general.png) | ![Mouse and buttons](docs/screenshots/settings-mouse.png) |

| The menu as it opens | The phrases unfolded | The cells as widgets — bigger, smaller, and the list of a right click |
|---|---|---|
| ![Menu of quick commands](docs/screenshots/quick-menu.png) | ![The latest phrases unfolded](docs/screenshots/quick-menu-phrases.png) | ![Cells made bigger and smaller, and the list a right click opens](docs/screenshots/quick-menu-changed.png) |

## What was ported from Jot

* **The pill** as in Jot: the resting dot → «Dictate», the wave of five bars, the end of a phrase on one line, the lock and «Stop», «Still working…», the «N words» tick, hints, the error with a shake. Every change of the state comes and goes as Jot's: what was there fades out where it stood while the next one fades in at its full size; the circle with the small mark also grows from 0,6 of its size.
* **Dictation**: holding the button, hands-free mode, the 10-minute limit, cancelling, losing the receiver in the middle of a recording (what was recognized already is inserted).
* **Text insertion**: clipboard + Ctrl+V (your clipboard comes back a second later) or typing character by character; if you switched windows during the dictation, the text is only copied. When the caret stands after other words, a space is put in front of the text, so that the new words do not stick to the old ones (switched off in «General»). Into a program on Chromium whose page shows nothing to UI Automation the text is pasted without a check once dictations were inserted into that program before, and it stays on the clipboard (since 0.1.26).
* **Engines**: TinyASR on the processor of the PC itself (the default of new installations since 0.1.30), the MicLink cloud, Deepgram Nova-3 (batch and live, with a fallback to batch), Google Gemini (recognition, live mode), and NVIDIA Parakeet v3, also without a cloud (since 0.1.24).
* **Text cleanup** (Gemini): removes filler words and self-corrections, adds punctuation, adapts to the app; the result is checked so that the model invents nothing.
* **Dictionary**: terms and «hears as», hints for the engines, correction rules, import and export of CSV.
* **The computer's microphone**: the device is chosen from the tray, the recording goes on when the device changes.
* **Buttons of the keyboard** (since 0.1.27): any key — Print Screen included — or a key with Ctrl (Shift may be added), as many as you like, each with its own work; hold, double-press → hands-free, Space while holding, Esc cancels (see below). The on-screen keyboard of Windows works too (since 0.1.28): a key taken on it makes a button that is tapped — one tap begins hands-free dictation, the next tap ends it and inserts the text.
* **Bluetooth**: the same mouse over Bluetooth-HID with automatic reconnection.
* **History**: search, insert again, play the recording, retention, a retry queue when the network fails, recovery after a crash.
* **The menu of quick commands** on a long press of «Search»: cells of commands (mouse — microphone for apps, hands-free dictation, paste phrase, History, language, where the sound comes from, settings and the commands of your own list) as widgets on a grid — a right click on a cell changes it, «＋» adds one (since 0.1.27) — and the latest phrases folded under the header «Latest phrases» (a click on the header unfolds them): a click on a cell runs the command, a click or a number inserts the phrase; the «×», a new hold of «Search» or a click outside closes the menu; the same menu opens from the tray.
* **Mouse — microphone for apps** (experimental, off): the microphone of the mouse sounds in a virtual microphone of Windows — see below.
* **The setup wizard** with a check of the mouse buttons.

| Setup: talk to your mouse | Setup: connect your mouse |
|---|---|
| ![Setup, step 1](docs/screenshots/setup-intro.png) | ![Setup, step 2](docs/screenshots/setup-mouse.png) |

### Any button of the keyboard, your own commands, the cells of the menu (since 0.1.27)

Everything is on the page «Mouse & buttons» (Settings → «Mouse & buttons»), the buttons of the mouse and those of the keyboard in one list — and any button can be changed, the built-in ones too.

* **A button of the keyboard is any key** — Print Screen included — or a key with Ctrl (Shift may be added); there can be as many as you like. A key with Alt or Win is not taken: the program swallows the key of the button alone, and for the system Alt or Win is then let go without another key — a classic program would put the focus into its menu, Windows would open «Start»; the page says so and waits for another key. «Add a keyboard button», press the key — and it is in the list with its work: dictation while it is held, hands-free dictation, the last phrase, the menu of the quick commands, a command of your own list. **The on-screen keyboard of Windows works too** (since 0.1.28): «Add a keyboard button», tap the key on it — and the page says what became of it («Done: Print Screen — Hands-free dictation (start/stop)»). Such a key is tapped, not held, so its button is hands-free dictation from the start: one tap begins it, the next tap ends it and inserts the text. Until 0.1.28 the program let every keystroke of another program pass — those of the on-screen keyboard among them — and the Print Screen of the user on it took its picture. While a key is a button, the program in front does not get it: Print Screen takes no picture, it does what is chosen. «Dictation (hold)»: hold the key, speak, let go — the text is inserted; double-press → hands-free; Esc cancels. The cross next to the key removes the button.
* **Your own commands** are a list on the same page: insert text, press keys (a combination like `ctrl+shift+m`), open a link or a program, or a **macro** — one step a line: keys (`ctrl+shift+m`, `enter`), `sleep 500` (a pause in milliseconds), `text Hello` (to type), `open notepad` (a program or an address). A new command becomes a cell of the quick menu at once, and any button of the mouse or of the keyboard can be given it («Your command» in the list of what a button does).
* **The cells of the quick menu are widgets on a grid**: a right click on a cell — *What it does…, Wider, Narrower, Taller, Shorter, Remove*; «＋» at the end of the grid adds a cell — a standard one or a command of the list. A cell is from 1×1 to 8×3 squares (the standard ones are 2×1); «Bring back the standard cells» puts the menu as it was.
* **The card «Interactive Button Checker» at the end of the page shows the keys in the same form as the mouse buttons** (since 0.1.28): the last key that went down and what it is — «Print Screen · button: Hands-free dictation (start/stop)» or «F8 · not a button — it goes on to the program» — and three marks: *Button*, *Not a button*, *On-screen keyboard* (the key was sent by a program). With the box «Test buttons here» on, a key of a button is shown and swallowed, and nothing is done.
* **A screenshot from any button or cell** (since 0.1.29): «Take a screenshot (Print Screen)» is in the list of what a button does, and «Screenshot» is among the cells «＋» adds — the screen goes onto the clipboard, as if Print Screen was pressed. The keys of a command are pressed, not typed: «Press keys…» in the row of a command takes the next keys pressed — Print Screen from the on-screen keyboard included (it is written into the command and takes no picture).

The cards of the page, lower than the window shows them at first (with sample content):

<img src="docs/screenshots/settings-buttons.png" width="640" alt="The cards «Buttons», «Your own commands» and «Quick menu» of the page «Mouse & buttons»">

The card «Interactive Button Checker» with a key seen:

<img src="docs/screenshots/settings-check.png" width="640" alt="The card «Interactive Button Checker» of the page «Mouse & buttons» — a key seen">

### How the text gets into your programs

By default the text is pasted: it goes onto the clipboard and the program presses Ctrl+V; a second later your clipboard is put back, unless you copied something else in the meantime. Before the paste the program looks (through UI Automation) at what has the keyboard focus in the window in front. A text field — the paste goes ahead. Not a text field — chat apps take the focus out of their input box once a message is sent — the focus is put into the input field of this window and the paste goes there: the one you last typed in or, when you never click into it at all, the one the program finds itself (the lowest text field on the screen, where chat apps keep theirs). No keyboard is needed: dictate, and the text is in the chat's input box; the «Enter» action of a button goes the same way — the field first, then Enter. Chromium-based apps (Electron chats, Edge, Chrome) build the tree of their page only when somebody asks for it, and not at the first ask after a pause: the program starts asking as soon as you begin to speak and keeps asking for a few seconds, so the text still lands in the field. There is also the case of a Chromium program whose page shows nothing at all to UI Automation — a desktop chat can be like that for the whole life of one of its launches. The program asks such a page for one round of 2,4 seconds and does not ask again for a minute; it does not cover the window any more (until 0.1.25 it laid a black window of its own over the whole window for two seconds and asked a second time — 26 times in ten days, and it helped never). When the page still shows nothing and dictations were inserted into this program before, the text is pasted without a check: it stays on the clipboard and Ctrl+V goes to the window — whatever has the focus in that page gets it; the pill says «Pasted without a check — no text? It is on the clipboard» and History keeps the record as «Pasted without a check». Into a program nothing is known about, nothing is sent: the text is copied and the pill says «Copied — click into the text field and press Ctrl+V». When the window has no text field but its page shows elements, nothing is sent either: the text is copied. When the program cannot tell, the paste is sent as it always was.

### Mouse — microphone for apps (experimental)

Other programs — a browser with a «Speak» button, a chat, voice typing of Windows — cannot listen to the microphone of the mouse directly: they need a microphone in Windows. The «Mouse — microphone for apps» mode (the «Microphone for apps» page, the cell of the menu or the tray item) opens the microphone of the mouse and plays its sound into a virtual audio cable: what is played into it comes out of it as from an ordinary microphone. While the voice button is held everything is as before: the text is transcribed and inserted, and the other programs get silence. The sound does not leave the computer.

The cable is the VB-CABLE driver (VB-Audio Software, donationware). Its original package is already inside the program: on the «Microphone for apps» page one button «Install VB-CABLE…» and one question from Windows, nothing to download. When the Steam cable («Steam Streaming Microphone») is already on the computer, the program uses it until VB-CABLE is installed.

**For now it is an experiment, and it is off by default.** Measured on the M108L: after the command to open the microphone the mouse sends sound for one to three seconds in silence and falls silent, and while the program keeps the microphone open the voice button does not start it by itself — a dictation with the button held may go unheard. The program opens the microphone again as soon as the sound stops, but this has not been verified live to the end. If dictation stops hearing with the mode on — switch it off with the same cell.

![Microphone for apps](docs/screenshots/settings-mic4apps.png)

## What is verified and what is not

Verified on the built file with a real M108L (USB receiver) and the real cloud: holding the button, hands-free mode, long phrases with pauses (the whole text from the first to the last sentence), saving to History, the setup wizard step by step, every settings page, the computer's microphone, 30 languages with a spoken sentence. Verified with real keystrokes in test windows of the program itself: Ctrl+V with a text field focused pastes (three times out of three) and the user's clipboard comes back; with no text field focused only the copy is made. The look at the focus was tried against real windows: a desktop chat app (Electron) whose input box is not focused gives «not a text field», a text box gives «a text field». The focus put back and followed by a paste was run with the real program on a test window. The space in front of the text was checked with the real program on an edit box of an ordinary program and on a page of Edge: none at the start of the field, one after other words; the hiding of the indicator was checked on a copy of the program with a real frameless window over the whole screen (the indicator goes and comes back, the pill of a dictation is shown all the same). The menu of quick commands is drawn in both languages and is checked through the very route the buttons take (hold, release, hold again — from another thread) and click by click (a cell, the «×», the header of the phrases, a phrase, a click elsewhere, the timeout) on a copy of the program, with the real pointer too; the path of the sound into the virtual microphone is checked with a tone through the real cable. The preparation of the VB-CABLE package is checked on every build: the hash written in the program against the package of the repository, and the real unpacking of it with the author's signature. 306 automatic checks run on every build; among them a key is written to the Credential Manager, read back and deleted under a name of the check's own. The end of a dictation is checked against the real cloud by replaying recordings at the speed the sound comes from the mouse (`Checks wav-parts`, `Checks wav-cloud`): when the cloud has sent every word as a finished part, the program gives it 0,6 s instead of waiting the whole 6 for a final message that at times never comes (until 0.1.22 it did). A picture on the clipboard — what a screenshot leaves — is read and put back by `Checks clipboard-bitmap`: until 0.1.18 the program crashed on the first dictation after a screenshot. The pop of the check mark is checked on the real program under late frames (`Checks pill-pop`): until 0.1.19 two such frames in a row could end with the dialog «Width and Height must be non-negative». Since 0.1.20 the same check also sees that the tick comes as Jot's does — from 0,6 of its size and fully transparent — and that a frame that cannot be drawn is caught; `Checks pill-window` runs the real window of the pill through the tick, placed beyond every screen, and sees that the screen really gives its frames, that they are switched off again and that the pill keeps its place from the tick to the resting dot; `Checks pill-frames` draws the sheets of the changes for eyes. Since 0.1.21 every change of the state goes the same way, and both checks see it for recording, processing, an error, the dot, hiding and coming back. Since 0.1.23 the start of a dictation is checked too: with a local server in place of the cloud the sound that comes before the connection is kept, reaches the server in order, and the dictation loop never waits for the cloud; `Checks pill-pop` sees that the seconds are on the pill from the first second and that the words of waiting stand in their place until the microphone hears (`Checks wav-parts <wav> [tail] late` hands a recording over to the real cloud before there is any connection). Since 0.1.24 the local engine is checked too, without the model: reading WAV, the pause in front of the sound, the cut of a long recording, the buffer of a dictation, and the store of the model with a local server in place of the hub (a short answer, a broken link, other bytes, a source that refuses, a stop and a resume); `Checks local <data dir> <int8 dir> <fp32 dir> <batch|live> <wav>…` runs the real model on recordings — batch, and live at the speed the sound comes from the mouse. The local engine itself is verified with the real mouse and voice (2026-12-09, 22:26, on 0.1.24: two dictations of 9,8 s and 15,3 s of sound recognized by the model in 0,88 s and 1,45 s, with commas). Since 0.1.25 the page «Dictation» is checked in a copy of the program whose window is never shown, with the files of the model coming from a server on this computer (`Checks local-flow`): the engine chosen without its model begins nothing, the button «Install the model» begins the installation and the page says how it goes, «Stop» leaves what is on the disk and the installation goes on from the same byte, and when the model is in place the engine is turned on by a second press — not by itself. `Checks pill-hint` runs a dictation through the real controller and the real window of the pill (beyond every screen) and sees the words of the model being loaded from the first sound on, the notice of the retry queue with the words of the engine, and the badge LOCAL; `Checks pill-pop` measures every notice and every error of the pill and sees that each fits its capsule (until 0.1.24 the notice of a missing microphone ran 28 px past its capsule). Since 0.1.26 `Checks blind-paste` asks a copy of the program whether a paste without a check is allowed, through windows of its own that are never shown: a program nothing is known about — no; one a dictation went into in this run, or History holds an inserted record of — yes; one dictations were only copied into — no; a window that is not Chromium — no; and a page built like one of Chromium that shows nothing is asked for one round of 2,4 seconds and is not asked again for a minute, with no window of the program laid over anything. `Checks pill-blind` runs a dictation that ends with a paste without a check through the real controller and the real window of the pill (beyond every screen) and sees the notice, the outcome and the record of History. `Checks paste-live` presses the real Ctrl+V for a paste without a check too: with the edit box focused the text lands there and stays on the clipboard; with the rule forbidding, no keystroke is sent; and the user's clipboard is back a second later after an ordinary paste (23 of 23 on 2026-12-18). Since 0.1.26 every check that starts a copy of the program watches, by its id, whether any window of the copy stands on the screen while it lives, and fails when one does: until 0.1.25 the probes of the local engine started the working pill of the copy, and its resting indicator stood at the top of the screen for as long as the copy lived.

Since 0.1.27: the buttons of the keyboard are checked from the hook of the keyboard to the dictation through the very route a key takes — a key comes to the router, the button swallows it and the dictation begins; Print Screen, a key with Ctrl and Shift, the right Ctrl alone, Alt and Win refused by the page, several buttons, one key = one button, the capture of a key by the page, and the keys the page caught are swallowed till they are released; the quick menu with its cells as widgets (29 steps: wider, taller, removed, added, a standard one and a command); the page «Mouse & buttons» driven through its own controls on a copy that shows nothing (19 steps). The pictures of the page are drawn without a window and were looked at in both languages.

Since 0.1.28: a key sent by a program — the way the on-screen keyboard of Windows sends its keys — is checked through the real hook of the keyboard, in a copy that never does a key: F24 sent that way comes to the program as a button and is swallowed (Windows does not count it as held), a keystroke of the program's own never comes, a key of dictation sent by a program is swallowed and begins nothing — after a change of the settings too —, and a key that is no button passes on (Windows sees it go down and up) (`Checks keyboard`, 4 steps). The page takes a key sent by a program, makes it a button of hands-free dictation and says it is done (`Checks buttons-page`, 23 steps). The pictures of the changed page and of the new card were drawn without a window and looked at in both languages.

Since 0.1.29: the page «Mouse & buttons» is laid out as the settings of Jot are — rows of a label and a list as wide as its longest line (nothing is cut), buttons of their natural width, the long explanations in the hints of the controls and one sentence under the card; the navigation is as wide as its longest line (no horizontal scroll bar); a key of the keyboard is one row. A press on Stop of the pill stays a click while the pointer keeps within 6 DIPs — until now the drag distance of the system (in DIPs) was compared with pixels, and at 300 % three of four presses of the user were taken for a drag. The right end of the pill, its whole height, takes the press on Stop — the circle alone was once missed by 11 DIPs. `Checks buttons-page` — 26 steps (+3: the keys of a command are taken by a press, Print Screen from the on-screen keyboard included).

Not verified live yet: a paste without a check into the real blind page of a desktop chat program (the real Ctrl+V of it is verified on a test window of the check; whether that page keeps the focus in its input box is not); the installation of the real 691 MB of the model by the button on the user's computer (the files were put in place by hand; the buttons were driven in a copy with small files from a server on this computer); the menu of the latest phrases with the real button (choosing a line and inserting are checked automatically); the Bluetooth connection of the mouse; Deepgram and Gemini (they need keys); the buttons of the keyboard with real presses — Print Screen first of all: the hook sees the key and the dictation starts from it in the checks, but a program cannot press a key physically (the hook of the system ignores the keys a program sends), so only the user's own press shows it live; a right click on a cell of the menu with the real pointer (the list is opened the way the click opens it); how the menu with big and small cells looks on the user's screen; Serbian and Thai with speech; the «mouse — microphone for apps» mode with the real mouse and voice (the sound from the mouse to the virtual microphone is measured, the behaviour of the mouse with the microphone open all the time is not); the installation of VB-CABLE with the button in the program on other computers (done once, on Windows 11 build 26300: the vendor's setup ended with code 0 in 12 seconds and the microphone appeared a second later, without a restart; the default speakers and microphone were put back). The battery level in the «Mouse & buttons» window comes from a service frame of the mouse; its accuracy is not confirmed.

## Privacy

* **The MicLink cloud is used unofficially**, with a request «as model 61», the profile for which Russian is allowed there. It can stop working at any moment.
* **The MicLink cloud is not encrypted**: the sound goes as it is, over an open channel, to the vendor's servers — the Hong Kong node (`att.miclink.net`) first, the Shenzhen one (`live.miclink.net`) when the first is unavailable.
* **With Deepgram or Gemini** the sound goes only to that service, with your key.
* **With «On this computer»** the sound does not leave the computer at all: the recognition runs in the program itself. Since 0.1.30 the model of TinyASR (37 MB) is downloaded once by the program itself, without a question, on a new installation and for those who dictated with Parakeet (for others, when they choose TinyASR), and the engine comes on when it works; the button «Stop» of its card, or another engine in the list, ends that. The files of Parakeet v3 (691 MB) are downloaded once from the Hugging Face hub (`huggingface.co`, or its mirror `hf-mirror.com` when the first is not reached): the download begins only by the button «Install the model» on the page «Dictation» (since 0.1.25) and goes on from where it stopped when the button is pressed again; once the model is in place the engine is turned on by a second press, «Turn on the engine “On this computer”» — not by itself.
* The program has no servers of its own. It reads the releases of this repository on GitHub to look for updates; but for the model of TinyASR nothing is downloaded without your click.
* Dictations are kept on your computer, in `%LOCALAPPDATA%\AiMouseDictation`, together with the recordings; the retention is set on the «Privacy» page, and History can be cleared with one button.

## Build from the sources

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and PowerShell 7, and [Rust](https://rustup.rs) with the MSVC build tools for the library of TinyASR (`tools/build-tinyasr.ps1`, run by the build):

```
pwsh -NoProfile -File tools/build.ps1
```

The result is `AiMouseDictation.exe` in the root of the repository — one self-contained file. The installer around it (`AiMouseDictation-Setup-x64.exe`) is built by `tools/build-installer.ps1` (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)).

Checks and tools:

```
dotnet run --project checks/AiMouseDictation.Checks -- unit
dotnet run --project checks/AiMouseDictation.Checks -- strings
dotnet run --project checks/AiMouseDictation.Checks -- tinyasr
dotnet run --project checks/AiMouseDictation.Checks -- paste-live
dotnet run --project checks/AiMouseDictation.Checks -- wav recording.wav --coordinator
dotnet run --project checks/AiMouseDictation.Checks -- miclink-langs recording.wav DE_DE FR_FR
pwsh -NoProfile -File tools/screenshots.ps1
```

| Path | What is there |
|---|---|
| `src/AiMouseDictation.Core` | the core without an interface: HID and the mouse protocol, audio, the recognition engines, text cleanup, the dictation coordinator, insertion, history, the dictionary |
| `src/AiMouseDictation.App` | the WPF application: the pill, the tray, the windows, the wizard, sounds |
| `checks/AiMouseDictation.Checks` | the console checks |
| `tools/` | `build.ps1` (the single exe), `build-tinyasr.ps1` (the library of TinyASR), `build-installer.ps1`, `check-first-start.ps1` (the engine the built exe comes to by itself, new and updated), `screenshots.ps1` (the pictures of this page, drawn by the app itself), `release-notes.ps1` |
| `sounds/` | the interface sounds (Kenney, CC0) |
| `third_party/tinyasr/` | where the library of TinyASR comes from, its licence; the built `tinyasr.dll` lands here |
| `third_party/VBCABLE/` | the original VB-CABLE package — the virtual microphone of the «mouse — microphone for apps» mode |

## License and thanks

[Apache License 2.0](LICENSE). This project is a derivative work of the original **Jot** (Copyright 2026 Google LLC, [google-gemini/jot-gemini-transcribe-macOS](https://github.com/google-gemini/jot-gemini-transcribe-macOS)) and of the fork [jot-aimouse-deepgram](https://github.com/FamousMonsterr/jot-aimouse-deepgram): the design, the state logic, the mouse protocol, the prompts and the interface were ported from there. Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). The virtual microphone is VB-CABLE (VB-Audio Software, donationware, www.vb-cable.com): the original package inside the program, installed only on request.
