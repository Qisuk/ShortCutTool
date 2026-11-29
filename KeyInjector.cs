using System.Runtime.InteropServices;

namespace ShortCutTool;

/// <summary>
/// Sends key events with SendInput. Every event is tagged with <see cref="Marker"/> so the
/// keyboard hook can recognise and ignore its own replays.
/// </summary>
internal static class KeyInjector
{
    /// <summary>
    /// Value placed in dwExtraInfo of every injected event ("SCUT").
    /// </summary>
    public static readonly IntPtr Marker = new(0x53435554);

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint MAPVK_VK_TO_VSC = 0;

    private static readonly object Sync = new();
    private static Task _tail = Task.CompletedTask;

    /// <summary>
    /// Queues the keys to be sent in order, off the hook thread. Sending from inside a
    /// low-level hook callback would re-enter the hook before it has returned.
    /// </summary>
    public static void SendAsync(IReadOnlyList<SyntheticKey> keys)
    {
        lock (Sync)
        {
            _tail = _tail.ContinueWith(_ => Send(keys), TaskScheduler.Default);
        }
    }

    private static void Send(IReadOnlyList<SyntheticKey> keys)
    {
        var inputs = new INPUT[keys.Count];
        for (var i = 0; i < keys.Count; i++)
        {
            var vk = (ushort)keys[i].Key;
            var flags = keys[i].KeyUp ? KEYEVENTF_KEYUP : 0;
            if (keys[i].Extended)
                flags |= KEYEVENTF_EXTENDEDKEY;

            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
                        dwFlags = flags,
                        dwExtraInfo = Marker
                    }
                }
            };
        }

        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            Log.Warn($"SendInput sent {sent} of {inputs.Length} key events (error {Marshal.GetLastWin32Error()})");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    // Sized by its largest member (MOUSEINPUT) so cbSize matches what Windows expects.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);
}
