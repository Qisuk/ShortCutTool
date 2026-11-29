namespace ShortCutTool;

/// <summary>
/// A key event the hook should send on the user's behalf (via SendInput).
/// </summary>
internal readonly record struct SyntheticKey(Keys Key, bool KeyUp, bool Extended = false);

/// <summary>
/// What the keyboard hook should do with one key event.
/// </summary>
internal readonly record struct KeyDecision(
    bool Suppress,
    ShortcutMapping? Shortcut = null,
    bool Reverse = false,
    IReadOnlyList<SyntheticKey>? Inject = null,
    bool DismissPopup = false)
{
    public static readonly KeyDecision PassThrough = new(false);
    public static readonly KeyDecision Swallow = new(true);
}

/// <summary>
/// Decides what to do with each key event: pass it on, swallow it, fire a shortcut, or replay
/// a held trigger key. Pure logic with no Windows calls, so it can be unit tested;
/// <see cref="KeyboardHookService"/> carries out the decisions.
/// </summary>
/// <remarks>
/// Meh (Ctrl+Alt+Shift) and Hyper (Ctrl+Alt+Shift+Win) always work. An optional
/// <see cref="HoldTrigger"/> key (Escape or Caps Lock) works like a modifier while held:
/// trigger+key goes forward, trigger+Shift+key goes backward. Because the trigger key's own
/// press is held back until we know whether it was used for a shortcut:
/// <list type="bullet">
/// <item>tapped alone, it is replayed (press and release) when released;</item>
/// <item>held with a key that isn't a shortcut, its press is replayed just before that key,
///   so trigger combinations in other apps still work;</item>
/// <item>used for a shortcut, it is swallowed entirely.</item>
/// </list>
/// </remarks>
internal sealed class ShortcutKeyProcessor
{
    private enum TriggerState
    {
        /// <summary>Trigger key is up.</summary>
        Idle,

        /// <summary>Trigger is down and its press has been held back; nothing else pressed yet.</summary>
        Held,

        /// <summary>Trigger is down and has fired at least one shortcut; it will be swallowed.</summary>
        Used,

        /// <summary>Trigger is down but was replayed to the app; its events now pass through.</summary>
        PassThrough
    }

    private readonly Dictionary<string, ShortcutMapping> _shortcuts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ModifierKeyState _modifiers = new();
    private readonly Keys _triggerKey;
    private TriggerState _state = TriggerState.Idle;

    public ShortcutKeyProcessor(HoldTrigger holdTrigger)
    {
        _triggerKey = holdTrigger switch
        {
            HoldTrigger.Escape => Keys.Escape,
            HoldTrigger.CapsLock => Keys.CapsLock,
            _ => Keys.None
        };
    }

    /// <summary>
    /// Gets a value indicating whether the hold trigger is currently down.
    /// </summary>
    public bool TriggerHeld => _state != TriggerState.Idle;

    public void Register(ShortcutMapping mapping) => _shortcuts[mapping.Key.ToUpperInvariant()] = mapping;

    /// <summary>
    /// Processes one physical key event. Events this app injected itself must not be passed in.
    /// </summary>
    public KeyDecision Process(Keys key, bool isKeyDown, bool isExtended = false) =>
        isKeyDown ? OnKeyDown(key, isExtended) : OnKeyUp(key);

    private KeyDecision OnKeyDown(Keys key, bool isExtended)
    {
        var name = key.ToString().ToUpperInvariant();
        _modifiers.HandleKeyDown(name);

        if (_triggerKey != Keys.None && key == _triggerKey)
        {
            switch (_state)
            {
                case TriggerState.Idle:
                    _state = TriggerState.Held;
                    return KeyDecision.Swallow;
                case TriggerState.Held or TriggerState.Used:
                    return KeyDecision.Swallow; // auto-repeat while held
                default:
                    return KeyDecision.PassThrough;
            }
        }

        var mapping = FindShortcut(key);

        // Meh / Hyper
        if (mapping != null)
        {
            if (mapping.UseMeh && _modifiers.IsMehPressed)
                return Fire(mapping, reverse: false);
            if (mapping.UseHyperForReverse && _modifiers.IsHyperPressed)
                return Fire(mapping, reverse: true);
        }

        if (_state is TriggerState.Held or TriggerState.Used)
        {
            // Let modifiers through so trigger+Shift (reverse) and trigger+Ctrl combos work.
            if (IsModifier(name))
                return KeyDecision.PassThrough;

            // Only Shift may be combined with the trigger; Ctrl/Alt/Win mean another app's combo.
            if (mapping != null && !_modifiers.CtrlPressed && !_modifiers.AltPressed && !_modifiers.WinPressed)
            {
                var reverse = _modifiers.ShiftPressed;
                if (reverse ? mapping.UseHyperForReverse : mapping.UseMeh)
                {
                    _state = TriggerState.Used;
                    return Fire(mapping, reverse);
                }
            }

            if (_state == TriggerState.Held)
            {
                // Not a shortcut: give the app the trigger press it missed, then this key, in order.
                _state = TriggerState.PassThrough;
                return new KeyDecision(true, Inject: new[]
                {
                    new SyntheticKey(_triggerKey, KeyUp: false),
                    new SyntheticKey(key, KeyUp: false, isExtended)
                });
            }
        }

        return KeyDecision.PassThrough;
    }

    private KeyDecision OnKeyUp(Keys key)
    {
        _modifiers.HandleKeyUp(key.ToString().ToUpperInvariant());

        if (_triggerKey != Keys.None && key == _triggerKey)
        {
            var previous = _state;
            _state = TriggerState.Idle;
            return previous switch
            {
                // Tapped alone: do what the key normally does.
                TriggerState.Held => new KeyDecision(true, DismissPopup: true, Inject: new[]
                {
                    new SyntheticKey(_triggerKey, KeyUp: false),
                    new SyntheticKey(_triggerKey, KeyUp: true)
                }),
                TriggerState.Used => new KeyDecision(true, DismissPopup: true),
                TriggerState.PassThrough => new KeyDecision(false, DismissPopup: true),
                _ => KeyDecision.PassThrough
            };
        }

        // The cycling popup closes once Meh/Hyper (and any hold trigger) are fully released.
        return new KeyDecision(false, DismissPopup: !_modifiers.AnyModifierPressed && _state == TriggerState.Idle);
    }

    private KeyDecision Fire(ShortcutMapping mapping, bool reverse) => new(true, mapping, reverse);

    private ShortcutMapping? FindShortcut(Keys key)
    {
        var shortcutKey = ToShortcutKey(key);
        return shortcutKey != null && _shortcuts.TryGetValue(shortcutKey, out var mapping) ? mapping : null;
    }

    /// <summary>
    /// Maps a virtual key to the shortcut key name used in the config ("A"-"Z", "0"-"9").
    /// </summary>
    internal static string? ToShortcutKey(Keys key) => key switch
    {
        >= Keys.A and <= Keys.Z => ((char)key).ToString(),
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => ((char)('0' + (key - Keys.NumPad0))).ToString(),
        _ => null
    };

    private static bool IsModifier(string name) => name is
        "LCONTROLKEY" or "RCONTROLKEY" or "CONTROLKEY" or
        "LMENU" or "RMENU" or "MENU" or
        "LSHIFTKEY" or "RSHIFTKEY" or "SHIFTKEY" or
        "LWIN" or "RWIN";
}
