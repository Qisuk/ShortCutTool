# How ShortCutTool Works

A short tour of the moving parts, for contributors. User-facing docs are in the [README](../README.md).

## Startup (`ShortCutTool/Program.cs`)

1. Takes the `ShortCutTool.SingleInstance` mutex. A second copy waits up to 5 seconds (so **Save & Restart** can hand over), then exits with a reminder.
2. Loads `%APPDATA%\ShortCutTool\shortcuts.json` through `ConfigStore`, creating an empty file or migrating one found next to the exe (`AppPaths.LegacyConfigFile`).
3. Validates it with `ConfigValidator` and registers each shortcut with `KeyboardHookService`. The hook gets copies with environment variables expanded; the tray keeps the originals, so saving preserves `%USERNAME%`-style paths.
4. Runs `TrayApplicationContext` until **Exit**, sign-out or an installer closes it (`SystemEvents.SessionEnded`).

## Catching the shortcut (`KeyboardHookService`, `ShortcutKeyProcessor`, `KeyInjector`)

- A **low-level keyboard hook** (`SetWindowsHookEx(WH_KEYBOARD_LL)`) sees every key press system-wide. It hands each physical event to `ShortcutKeyProcessor`, which returns a `KeyDecision` (pass through or swallow; which shortcut to fire; keys to replay; whether to close the popup). The processor makes no Windows calls, so `ShortcutKeyProcessorTests` cover the behaviour key by key.
- `ModifierKeyState` tracks Ctrl, Alt, Shift and both Windows keys. **Meh** is Ctrl+Alt+Shift without Win; **Hyper** adds Win. A registered letter or digit with Meh fires forward (`useMeh`), with Hyper fires reverse (`useHyperForReverse`), and is swallowed so the focused app never sees it.
- The optional **hold trigger** (`holdTrigger`: `Escape` or `CapsLock`) is a small state machine:

  | State | Meaning | Trigger released |
  |---|---|---|
  | Idle | trigger up | - |
  | Held | trigger down, its press held back, nothing else pressed yet | replay a tap (down + up) |
  | Used | trigger fired a shortcut (key = forward, Shift + key = reverse) | swallow; close the popup |
  | PassThrough | another key (or Ctrl/Alt/Win + key) arrived first, so the trigger press was replayed just before it | pass the real release through |

  Trigger auto-repeat is swallowed while Held/Used. Modifiers always pass through so Shift (reverse) and other apps' combos work.
- **Replays** are sent by `KeyInjector` with `SendInput`, queued in order off the hook thread (sending from inside the callback would re-enter the hook). Each injected event carries a marker in `dwExtraInfo`; the hook passes marked events straight through without processing them.
- Windows does not deliver input from elevated windows to a non-elevated hook (UIPI), so shortcuts don't fire while an admin window has focus unless ShortCutTool also runs elevated. If the trigger is released while such a window has focus, the hook misses the release; the next press and release of the trigger resets it.

## Launch or cycle (`KeyboardHookService.HandleShortcut`, `WindowEnumerator`)

Windows are matched by **process name** (the exe file name without `.exe`):

| Matching windows | Action |
|---|---|
| 0 | Launch `applicationPath` (shell execute, optional working directory) |
| 1 | Restore it if minimised and bring it to the front |
| 2+ | Move the per-key index forward (Meh) or backward (Hyper), wrapping around, activate that window, and show `CyclePopup` with the window list |

`WindowEnumerator` walks all top-level windows with `EnumWindows` and keeps the visible, titled ones whose owning process has that name. `Process.MainWindowHandle` is not enough: it reports at most one window per process, and multi-process apps such as VS Code, Chrome and Edge spread their windows across many processes.

Bringing a window forward uses `AttachThreadInput` plus `ShowWindow`/`SetForegroundWindow`, because Windows' foreground-lock rules otherwise make a background process's `SetForegroundWindow` call flash the taskbar instead of switching.

`CyclePopup` appears near the system tray and stays until the modifier keys are released. It is a WinForms window, so it lives on the UI thread: the cycle step runs on a background task (serialised by a lock, since auto-repeat can queue several) and marshals the popup request to the UI thread through a hidden control owned by `KeyboardHookService`. `CyclePopupController` owns the single popup there:

- each fired shortcut gets an increasing sequence number, and releasing the keys dismisses everything up to the latest one, so a request that arrives after the release is ignored instead of leaving a popup on screen;
- a popup that is fading out or already closed is replaced, never reused;
- if the number of windows changes mid-cycle, the list is rebuilt.

## Configuration safety (`ConfigValidator`)

`shortcuts.json` is user-editable, so every shortcut is checked before use: single A-Z/0-9 key, no duplicate keys, at most 100 shortcuts, absolute (or `%VAR%`-based) paths up to 500 characters, and no `..`, UNC paths, control or reserved characters, or device names. The rules are covered by `tests/ShortCutTool.Tests/ConfigValidatorTests.cs`. `holdTrigger` is stored by name; an unknown name or a number is rejected as invalid JSON (`ConfigStoreTests`).

## Files on disk

| Path | Written by |
|---|---|
| `%LOCALAPPDATA%\Programs\ShortCutTool\` | Installer (app files) |
| `%APPDATA%\ShortCutTool\shortcuts.json` | App (`ConfigStore`) |
| `%LOCALAPPDATA%\ShortCutTool\logs\shortcuttool.log` (+ `.1.log`) | App (`Log`), rolls at 1 MB |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `ShortCutTool` | Tray toggle and installer task; removed on uninstall. At startup it is repointed at the running exe only if its target no longer exists, so a portable or dev copy doesn't take it over |
