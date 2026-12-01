# Changelog

All notable changes to ShortCutTool will be documented in this file.

## [Unreleased]

## [1.2.0] - 2026-12-01

### Added
- **Hold Escape or Caps Lock as the modifier** for keyboards without a Meh key. Choose it under **Also trigger with** in the Shortcut Manager (`holdTrigger` in `shortcuts.json`). Hold the key and press a shortcut key to launch or cycle forward; add Shift to cycle backward. Tapped on its own the key still works (sent on release). Meh and Hyper keep working.

### Fixed
- **Shortcut Manager buttons cut off on high-DPI displays.** The window and the Add/Edit dialog now scale with the display, the buttons size to their text, and Save & Restart and Close sit next to Add / Edit / Remove.
- **Number keys (0-9) never triggered shortcuts**, although the configuration accepted them. Top-row and numpad digits now work.
- **Cycle popup errors ("Cannot access a disposed object") and popups that could stay on screen.** The popup was created on a background thread and shared between threads without locking; it is now created, updated and closed only on the UI thread, a closed popup is never reused, a request that arrives after the keys are released is ignored, and the list is rebuilt if a window opens or closes mid-cycle. Cycle steps from key auto-repeat no longer race each other.
- **Running another copy took over the "Start with Windows" entry.** The entry is now only repointed when the program it points to no longer exists.

### Changed
- The Shortcut Manager's "Meh" and "Hyper Reverse" columns are now "Forward" and "Reverse", since they also apply to the held key.
- About dialog shows the copyright holder from the app's metadata.
- Repository cleanup: removed the superseded WinGet guides, build/auto-start scripts and development reports; added `Documents/HOW-IT-WORKS.md`; documented the `workflow` token scope WinGet submissions need.

## [1.1.0] - 2026-10-08

### Changed
- **Configuration moved to `%APPDATA%\ShortCutTool\shortcuts.json`** so it survives upgrades and no longer depends on the folder the app was started from. An existing `shortcuts.json` next to the executable is migrated automatically on first start.
- **First run opens the Shortcut Manager** with an empty list instead of exiting with an error; an empty configuration is now valid.
- Saving from the Shortcut Manager keeps environment variables such as `%USERNAME%` in paths instead of writing expanded paths.
- The repository's sample configuration is now `shortcuts.example.json` and is no longer copied into the build output.
- Releases are built only from version tags (`vX.Y.Z`) that match the project version; pushes to `master` no longer create timestamped releases. The release ZIP is now named `ShortCutTool-<version>-win-x64.zip`.

### Added
- **Installer** (`ShortCutTool-<version>-win-x64-setup.exe`, Inno Setup): per-user install with no admin rights, Start Menu entry, optional start-with-Windows, closes and restarts the running app during upgrades, and removes the startup entry on uninstall.
- The app exits cleanly when Windows signs out or an installer asks it to close.
- **Single instance** - starting a second copy shows a reminder instead of installing a second keyboard hook.
- **Start with Windows** tray option (per-user `HKCU\...\Run` entry).
- **Log file** at `%LOCALAPPDATA%\ShortCutTool\logs\shortcuttool.log`, plus "Open Config Folder" and "Open Log Folder" tray items.

## [1.0.0] - 2026

### Added
- **Meh key support** (Ctrl+Alt+Shift) for launching and activating applications
- **Hyper key support** (Ctrl+Alt+Shift+Win) for reverse cycling through windows
- **Multi-window cycling** - cycle through multiple instances of the same application
- **Visual popup UI** - shows list of windows and current selection while cycling
- **System tray integration** - runs in background with tray icon
- **JSON configuration** - easy-to-edit shortcuts.json file
- **Environment variable support** - use %USERNAME% and other variables in paths
- **Auto-start support** - via Windows Startup folder or Task Scheduler
- **Window enumeration** - finds all visible windows for an application
- **Focus activation** - brings windows to foreground reliably
- **Popup positioning** - appears near system tray/taskbar
- **Persistent display** - popup remains visible until modifier keys are released

### Features
- Launch applications if not running
- Bring single-window apps to foreground
- Cycle forward through multiple windows
- Cycle backward with Hyper key
- Update popup in real-time while cycling
- Non-intrusive, click-through popup
- Auto-dismiss when keys released
- Working directory support for launched apps

### Default Shortcuts
- Meh+N: Notepad
- Meh+X: Excel
- Meh+C: VS Code
- Meh+V: Visual Studio
- Meh+G: Chrome
- Meh+E: Edge
- Meh+Q: SQL Server Management Studio
- Meh+O: Outlook
- Meh+T: Teams

### Technical
- Built with .NET 10
- Windows Forms for UI
- Low-level keyboard hooks
- P/Invoke for Windows API integration
- Multi-threaded popup rendering
- Thread-safe window activation

### Documentation
- Comprehensive README
- Installation instructions
- Configuration examples
- Troubleshooting guide
- Contributing guidelines
- MIT License
