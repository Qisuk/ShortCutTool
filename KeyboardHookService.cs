using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ShortCutTool;

public class KeyboardHookService : IDisposable
{
    /// <summary>
    /// Windows hook constants.
    /// </summary>
    private const int WH_KEYBOARD_LL = 13;           // Low-level keyboard hook.
    private const int WM_KEYDOWN = 0x0100;           // Key pressed.
    private const int WM_SYSKEYDOWN = 0x0104;        // System key (Alt) pressed.
    private const int WM_KEYUP = 0x0101;             // Key released.
    private const int WM_SYSKEYUP = 0x0105;          // System key (Alt) released.

    private const int LLKHF_EXTENDED = 0x01;

    private readonly LowLevelKeyboardProc _proc;
    private readonly IntPtr _hookId = IntPtr.Zero;
    private readonly Dictionary<string, int> _currentInstanceIndex = new();
    private readonly object _cycleLock = new();
    private readonly ShortcutKeyProcessor _processor;

    // The popup must live on the UI thread. The hook callback already runs there (low-level hooks
    // are called on the installing thread); cycle tasks marshal to it through this hidden control.
    private readonly Control _uiThread;
    private readonly CyclePopupController _popups = new((titles, index) => new CyclePopup(titles, index));
    private long _shortcutSequence; // UI thread only

    /// <summary>
    /// Initializes a new instance of the KeyboardHookService class.
    /// Sets up the low-level keyboard hook for global hotkey capture.
    /// Must be created on the UI thread that runs the message loop.
    /// </summary>
    /// <param name="holdTrigger">Optional key that works like Meh/Hyper while held</param>
    public KeyboardHookService(HoldTrigger holdTrigger = HoldTrigger.None)
    {
        _uiThread = new Control();
        _ = _uiThread.Handle; // create the window now, on this thread

        _processor = new ShortcutKeyProcessor(holdTrigger);
        _proc = HookCallback;
        _hookId = SetHook(_proc);
    }

    /// <summary>
    /// Registers a new keyboard shortcut that will be monitored by the hook.
    /// </summary>
    /// <param name="mapping">The shortcut mapping configuration to register</param>
    public void RegisterShortcut(ShortcutMapping mapping) => _processor.Register(mapping);

    /// <summary>
    /// Disposes the keyboard hook and releases resources.
    /// Should be called when the service is no longer needed to uninstall the global hook.
    /// </summary>
    public void Dispose()
    {
        UnhookWindowsHookEx(_hookId);
        _uiThread.Dispose();
    }

    private IntPtr SetHook(LowLevelKeyboardProc proc)
    {
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        return SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(curModule?.ModuleName), 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var isKeyDown = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
        var isKeyUp = wParam == WM_KEYUP || wParam == WM_SYSKEYUP;
        if (nCode < 0 || !(isKeyDown || isKeyUp))
            return CallNextHookEx(_hookId, nCode, wParam, lParam);

        var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

        // Our own replayed keys go straight to the app.
        if (info.dwExtraInfo == KeyInjector.Marker)
            return CallNextHookEx(_hookId, nCode, wParam, lParam);

        var decision = _processor.Process((Keys)info.vkCode, isKeyDown, (info.flags & LLKHF_EXTENDED) != 0);

        if (decision.Shortcut is { } mapping)
        {
            var reverse = decision.Reverse;
            var sequence = ++_shortcutSequence;
            Task.Run(() => HandleShortcut(mapping, mapping.Key.ToUpperInvariant(), reverse, sequence));
        }

        if (decision.Inject is { Count: > 0 } inject)
            KeyInjector.SendAsync(inject);

        if (decision.DismissPopup)
        {
            try
            {
                _popups.Dismiss(_shortcutSequence);
            }
            catch (Exception ex)
            {
                Log.Warn("Failed to dismiss cycle popup", ex);
            }
        }

        return decision.Suppress ? (IntPtr)1 : CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>
    /// Handles the execution of a registered shortcut by launching or cycling windows.
    /// Attempts to find running instances of the application, or launches it if not running.
    /// For multiple instances, displays an async popup and cycles through them.
    /// </summary>
    /// <param name="mapping">The shortcut mapping configuration</param>
    /// <param name="key">The key that was pressed (for tracking current instance)</param>
    /// <param name="reverse">Whether to cycle backward through instances</param>
    /// <param name="sequence">Order of this press, so a late popup request can be ignored</param>
    private void HandleShortcut(ShortcutMapping mapping, string key, bool reverse, long sequence)
    {
        // One cycle step at a time: auto-repeat can queue several, and they share the index.
        lock (_cycleLock)
        {
            HandleShortcutCore(mapping, key, reverse, sequence);
        }
    }

    private void HandleShortcutCore(ShortcutMapping mapping, string key, bool reverse, long sequence)
    {
        try
        {
            var appPath = mapping.ApplicationPath;
            var processName = Path.GetFileNameWithoutExtension(appPath);

            // Use enhanced window enumeration to find ALL windows
            var windows = WindowEnumerator.GetProcessWindows(processName);

            if (windows.Count == 0)
            {
                // No instances running, launch the application
                var startInfo = new ProcessStartInfo
                {
                    FileName = appPath,
                    UseShellExecute = true
                };

                if (!string.IsNullOrEmpty(mapping.WorkingDirectory))
                {
                    startInfo.WorkingDirectory = mapping.WorkingDirectory;
                }

                Process.Start(startInfo);
                _currentInstanceIndex[key] = 0;
            }
            else if (windows.Count == 1)
            {
                // Only one instance, just bring it to front
                BringWindowToFront(windows[0].WindowHandle);
                _currentInstanceIndex[key] = 0;
            }
            else
            {
                // Multiple instances, cycle through them
                if (!_currentInstanceIndex.TryGetValue(key, out var currentIndex))
                {
                    currentIndex = -1;
                }

                // Cycle forward or backward
                if (reverse)
                {
                    currentIndex--;
                    if (currentIndex < 0)
                    {
                        currentIndex = windows.Count - 1;
                    }
                }
                else
                {
                    currentIndex++;
                    if (currentIndex >= windows.Count)
                    {
                        currentIndex = 0;
                    }
                }

                _currentInstanceIndex[key] = currentIndex;

                var targetWindow = windows[currentIndex];
                BringWindowToFront(targetWindow.WindowHandle);

                // Show or update the window list on the UI thread (non-blocking)
                var windowTitles = windows.Select(w => w.Title).ToList();
                var selected = currentIndex;
                _uiThread.BeginInvoke(() =>
                {
                    try
                    {
                        _popups.Show(sequence, windowTitles, selected);
                    }
                    catch (Exception popupEx)
                    {
                        // Popup is non-critical feedback; cycling has already happened.
                        Log.Warn("Failed to display cycle popup", popupEx);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            // Log and display errors in shortcut handling
            Log.Error($"Error handling shortcut '{key}'", ex);
            MessageBox.Show($"Error handling shortcut: {ex.Message}\n\nDetails were written to the log:\n{AppPaths.LogDirectory}", "ShortCutTool Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Brings the specified window to the foreground and restores it if minimized.
    /// Uses multiple methods for reliability across different window states.
    /// Handles thread attachment for cross-thread window operations.
    /// </summary>
    /// <param name="windowHandle">The handle of the window to bring to front</param>
    private void BringWindowToFront(IntPtr windowHandle)
    {
        // Restore if minimized
        if (IsIconic(windowHandle))
        {
            ShowWindow(windowHandle, SW_RESTORE);
        }

        // Get current foreground window
        IntPtr currentForeground = GetForegroundWindow();

        // Get the thread IDs
        uint currentThreadId = GetCurrentThreadId();
        uint foregroundThreadId = GetWindowThreadProcessId(currentForeground, IntPtr.Zero);
        uint targetThreadId = GetWindowThreadProcessId(windowHandle, IntPtr.Zero);

        // Attach to the foreground thread to allow setting foreground window
        if (foregroundThreadId != currentThreadId)
        {
            AttachThreadInput(currentThreadId, foregroundThreadId, true);
            AttachThreadInput(currentThreadId, targetThreadId, true);
        }

        // Bring window to front using multiple methods for reliability
        BringWindowToTop(windowHandle);
        ShowWindow(windowHandle, SW_SHOW);
        SetForegroundWindow(windowHandle);
        SetFocus(windowHandle);

        // Flash the window to get user attention if needed
        var flashInfo = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = windowHandle,
            dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
            uCount = 3,
            dwTimeout = 0
        };
        FlashWindowEx(ref flashInfo);

        // Detach thread input
        if (foregroundThreadId != currentThreadId)
        {
            AttachThreadInput(currentThreadId, foregroundThreadId, false);
            AttachThreadInput(currentThreadId, targetThreadId, false);
        }
    }

    /// <summary>
    /// Callback delegate for low-level keyboard events.
    /// </summary>
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Installs a hook procedure into a hook chain.
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    /// <summary>
    /// Removes a hook procedure from the hook chain.
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// Retrieves a module handle for the specified module.
    /// </summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>
    /// Sets the foreground window (the window receives keyboard input).
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>
    /// Brings the specified window to the top of the Z-order.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    /// <summary>
    /// Sets the specified window's show state.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>
    /// Determines whether the specified window is minimized (iconic).
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    /// <summary>
    /// Retrieves a handle to the foreground window (the window which the user is currently working with).
    /// </summary>
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>
    /// Retrieves the identifier of the thread that created the specified window.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr ProcessId);

    /// <summary>
    /// Retrieves the current thread identifier.
    /// </summary>
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>
    /// Attaches or detaches the input processing mechanism of one thread to that of another thread.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    /// <summary>
    /// Sets the keyboard focus to the specified window.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO pfwi);

    /// <summary>
    /// Contains the flash status for a window and the area of the window to be flashed.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        /// <summary>The size of the structure, in bytes.</summary>
        public uint cbSize;

        /// <summary>A handle to the window to be flashed.</summary>
        public IntPtr hwnd;

        /// <summary>The flash status.</summary>
        public uint dwFlags;

        /// <summary>The number of times to flash the window.</summary>
        public uint uCount;

        /// <summary>The rate at which the window is to be flashed, in milliseconds.</summary>
        public uint dwTimeout;
    }

    /// <summary>
    /// Window show command constants.
    /// </summary>
    private const int SW_RESTORE = 9;  // Activates and displays a window. If the window is minimized or maximized, the system restores it to its original size and position.
    private const int SW_SHOW = 5;     // Activates the window and displays it in its current size and position.

    /// <summary>
    /// Flash window flags.
    /// </summary>
    private const uint FLASHW_TRAY = 0x00000002;        // Flash the window's title bar.
    private const uint FLASHW_TIMERNOFG = 0x0000000C;   // Flash continuously until the window comes to the foreground.
}
