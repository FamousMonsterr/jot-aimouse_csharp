# Changelog

## win-v0.1.12 — 2026-12-03

* **Fixed: after many hours the program stopped drawing — the pill lost its animation, windows would not open, it hung.** While listening and processing the tray icon was animated by building a new native icon for every frame; each cost four GDI objects and an icon handle, given back only when the garbage collector got to them. After a day of dictations the program held all 10 000 GDI objects Windows allows one process, and from then on every frame failed with «out of memory». The frames are made once, as ready icons, and only handed to the tray: during a dictation the count of graphics objects does not grow any more (it grew by about 19 a second before). The log now carries the counts of GDI and USER objects every 10 minutes, and long before the end the garbage collector is asked to run.
* **Fixed: in a Chromium-based app (the desktop chat one) the text was not inserted after a pause, and the Enter button did nothing.** Chromium builds the tree of a page only when somebody asks for it — and not at the first ask: the first search found no field (measured on a test page: the first ask, nothing; the next one a moment later, the field), and the program gave up after one. Such a window is now asked again for up to 2,4 seconds; it is asked as soon as a dictation starts, while the user is still speaking, and once every 3,5 minutes so that the tree is not taken down between dictations. The log says what every search saw. (Not verified by me in the chat app itself: its window is the user's — the user's own dictations will tell.)
* A window that answers «element not available» no longer breaks the search of a field; how many elements could not be read is in the log instead of being passed over in silence.
* Checks: `focus-restore <AiMouseDictation.exe>` as before — 10 checks, green twice on the built file; new passive probe for a check: `--shots --probe-search <file> --probe-window <handle>` looks for the field of the given window and focuses nothing, so a test window can stay behind everything.

## win-v0.1.11 — 2026-12-02

* **Fixed: after a dictation the pill asked to press Ctrl+V while the chat was open in front.** The program only put the focus back into the field you had clicked or typed in; for a user who dictates without ever touching the keyboard (no click into the field, no typing) there was no such field, so the text was only copied. Now, when nothing is remembered for the window in front, the program finds the input field itself — the lowest visible text field on the screen, where chat apps keep theirs (through UI Automation, or among the child windows of an ordinary program) — puts the focus there and pastes. Dictate, and the text is in the chat's input box: no click, no Ctrl+V.
* **Fixed: the «Enter» action of a button did nothing** in such a window (the keystroke went to the page, not to the input box). Enter goes the same way now: the field first, then Enter.
* **Fixed: two quick clicks of a button could vanish** when nothing is assigned to its double click: the first click waited for a possible second one, and the pair was taken as a double click without an action. A click of such a button works at once, and two quick clicks are two clicks.
* The log names the performed action of every click and hold, and the field the focus went into and how it was found.
* Checks: `focus-restore <AiMouseDictation.exe>` now covers the real app in three rounds — the field loses the focus → the app puts it back and pastes; a window whose field was never focused → the field is found and the paste goes into it; a page in an Edge window (the same Chromium as in Electron chats) → the field is found without any click, the paste lands in it, Enter arrives; the user's clipboard is back after every round.

## win-v0.1.10 — 2026-12-02

* **New: the interface in English.** English and Russian; by default it follows the Windows language. Settings → «General» → «Interface language» (applies at once), or `AiMouseDictation.exe --lang en` / `--lang ru`. Wherever the original Jot has a counterpart, its wording is used («Dictate», «Still working…», «Paste Last Transcript»…). The README is in English now, with README.ru.md in Russian, and every screenshot is redrawn with the English interface.
* **New: 32 languages for the MicLink cloud (model 61)** instead of two: Bulgarian, Catalan, Chinese (Traditional), Croatian, Czech, Danish, Dutch, English, Filipino, Finnish, French, German, Greek, Hebrew, Hungarian, Italian, Japanese, Korean, Lithuanian, Malay, Polish, Portuguese, Romanian, Russian, Serbian, Slovak, Spanish, Swedish, Tamil, Thai, Turkish, Ukrainian. The cloud was asked code by code: it closes the connection for every other code (PT_BR, ZH_CN, EN_GB, AR_SA, HI_IN…) and returns nothing for Indonesian, which is why they are not offered. A spoken sentence was tried in 30 of the 32. The language is chosen in the tray menu (the three most used first, then by name) and in Settings → «Dictation»; a new installation starts with the Windows language when the cloud has it, English otherwise. The cloud still cannot detect the language itself.
* **Fixed: dictations vanished in a desktop chat app while they pasted fine in a browser.** Such an app takes the keyboard focus out of its input box once a message is sent (a pane has it then), so Ctrl+V went nowhere and the program reported the text as inserted. The program now remembers, per window, the input field the user last worked in. Before a paste it looks through UI Automation at what has the focus; when it is not a text field, the focus is put back into that field and the paste goes ahead. When there is no such field, nothing is sent: the text is copied and the pill says «Copied — click into the text field and press Ctrl+V». When it cannot tell, the paste is sent as it always was. A window with the focus on itself (no control of it) counts as «not a text field».
* **The paste is more careful.** The keystrokes carry scan codes (editors that read them ignored keys without one). The text is promised to the clipboard instead of being put on it, so the moment the program in front takes it is seen; when nobody does, the pill says the text is copied. Before Ctrl+V the program waits until the clipboard is free (a clipboard manager still reading it made the paste fail silently). The user's clipboard is put back a second later as before — now also when another program merely read the clipboard in between (a read alone changed the clipboard's change counter, which used to stop the restore).
* **Fixed: the user's clipboard could be wiped** when it could not be read at the moment of the paste (another program was reading it): nothing is restored in that case now.
* **Fixed: the names of the mouse actions in the button assignments** («Voice Button — Short Click» showed `ToggleHandsFree`): the descriptions are read from their attributes now.
* The installer is called `AiMouseDictation-Setup-x64.exe` from now on — a fixed name, so the link in the README never changes; the version is inside the file and in the release tag. Earlier versions find it for the in-app update as before.
* The log of every insertion names the window in front, its focused control and whether the text was taken.
* Checks: `strings` (every Russian text has its English, nothing is left outside the dictionary), `paste`, `paste-live` (real Ctrl+V into a test window of the program: with no text field focused only copied, with one focused pasted three times out of three, the user's clipboard back), `focus-restore <AiMouseDictation.exe>` (the real app: the field loses the focus, the app puts it back and pastes into it; a window whose field was never typed in gets nothing pasted), `miclink-langs` (the language codes of the cloud). 98 unit checks.
* Tools: `tools/screenshots.ps1` redraws the screenshots of the README — the program draws them itself, no window has to be visible on screen.

## win-v0.1.9 — 2026-12-01

* **New: the installer**, `AiMouseDictation-Setup-<version>.exe`, next to the portable `AiMouseDictation.exe`, which stays as it is. It installs into Program Files (or «only for me», without administrator rights - the choice is offered), creates the «Диктовка AiMouse» folder in Start with shortcuts, an optional desktop shortcut and an optional Start-with-Windows entry, and registers a normal uninstall entry (Settings → Apps) that can also remove the settings and the history on request. Before replacing files it asks a running copy to exit (the new `--quit` command, understood from 0.1.9 on); an older copy is asked to be closed by hand.
* A copy installed for everyone lives in Program Files, where only an elevated installer may write: for it «Скачать и обновить» downloads the setup and runs it silently - Windows asks for permission once - and the program restarts updated. Portable and «only for me» copies keep replacing their own exe. The About page now says how the copy was put on the computer: «портативная версия», «установлена» or «установлена для всех пользователей».
* `AiMouseDictation.exe --quit` closes the running copy the normal way (for installers and scripts).
## win-v0.1.8 — 2026-12-01

* **Fixed: dragging the pill sent it to the left edge of the screen and it stayed there.** While the left button was held, the pointer position was read through a wrongly declared structure (floating point instead of two integers), so the coordinates were garbage and the pill was pushed against the edge. Dragging now moves the pill exactly as far as the pointer travels, in every direction (verified with real mouse input both ways).

## win-v0.1.7 — 2026-12-01

* **Fixed: after the main window had been closed once, nothing could open it again.** The tray items («История…», «Настройки…», «Мышь и кнопки…», «О программе», «Обновить…»), the update balloon and starting the program a second time all did nothing, because the window disposed the application's «open a page» handler when it closed (the setup wizard takes another route and kept working). Verified through the real tray menu: open, close, open again.
* **New: the pill can be dragged with the left mouse button.** Hold the left button on the resting indicator or on the hands-free pill and move it; the new place is remembered separately for the indicator and for the recording pill. «Общие» → «Вернуть на место» puts both back. A press without movement is still a click (start hands-free, Stop). The recording pill takes clicks only where it has controls, so dragging works on the indicator and in hands-free mode.
* Test copies keep their «тестовая копия» label in the tray (the status refresh used to overwrite it, leaving two identical icons side by side).
* Every «open page» request is written to the log.

## win-v0.1.6 — 2026-12-01

* **Fixed: the single-instance guard was inverted.** Since the first build, starting the program while it was already running let the second copy start as well: a second tray icon, both copies reacting to the mouse buttons (texts inserted twice). The check now really refuses a second copy — it opens the window of the running one instead (0.1.5 behaviour) — and takes over when a crashed copy left the lock behind. Covered by a unit check.

## win-v0.1.5 — 2026-12-01

* **Fixed: the app crashed (heap corruption, `0xc0000374`) when a dictation was inserted or a phrase was chosen from the quick menu.** Reports from the mouse were read with an overlapped `ReadFile` into a buffer that was pinned only for the duration of the call: while a report was awaited, the garbage collector could move the buffer, and the driver then wrote the report into whatever object occupied the old address. That moment is exactly the end of a dictation (acknowledgements arrive while the text is being inserted and memory is being allocated). The buffers are now pinned for the lifetime of the connection and the `OVERLAPPED` structures live outside the managed heap; a cancelled read is waited for before its buffer is reused. A check reproduces the old behaviour on a pipe and guards the new one in every build.
* **Fixed: the resting pill did not expand on hover** — only the «Диктовать» label appeared next to the dot, because the animation clock was stopped while the pill was idle. The dot now blooms into the capsule as in Jot: the microphone and the label fade in inside the growing frame and are clipped to it, so nothing sticks out; it shrinks back when the pointer leaves.
* **One copy in the tray.** Starting the program again while it is already running now opens the window of the running copy (History) instead of showing a message. A test copy (`--demo-*`, `--gallery`, `--settings`) gets an orange dot on its tray icon and «тестовая копия» in its tooltip, so it is never mistaken for the real one. After an update the old process always ends (a watchdog takes its tray icon along), leaving exactly one icon for the new version.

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
