namespace ShortCutTool;

/// <summary>
/// Root configuration object that contains the collection of all shortcut mappings.
/// </summary>
public class AppShortcutConfig
{
    /// <summary>
    /// Gets or sets an extra key that can be held instead of Meh/Hyper. Meh and Hyper always work.
    /// </summary>
    public HoldTrigger HoldTrigger { get; set; } = HoldTrigger.None;

    /// <summary>
    /// Gets or sets the list of shortcut mappings.
    /// </summary>
    public List<ShortcutMapping> Shortcuts { get; set; } = new();
}

/// <summary>
/// A key that acts as a modifier while held: hold it and press a shortcut key to go forward,
/// add Shift to go backward. Tapped on its own it still does its normal job.
/// </summary>
public enum HoldTrigger
{
    /// <summary>Only Meh / Hyper trigger shortcuts.</summary>
    None,

    /// <summary>Hold Escape. A tap still sends Escape, on release.</summary>
    Escape,

    /// <summary>Hold Caps Lock. A tap still toggles Caps Lock, on release.</summary>
    CapsLock
}

/// <summary>
/// Represents a single keyboard shortcut mapping to an application.
/// </summary>
public class ShortcutMapping
{
    /// <summary>
    /// Gets or sets the single alphanumeric key that triggers this shortcut (A-Z, 0-9).
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether this shortcut uses the Meh key combination (Ctrl+Alt+Shift).
    /// </summary>
    public bool UseMeh { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Hyper key combination (Ctrl+Alt+Shift+Win) cycles windows in reverse.
    /// </summary>
    public bool UseHyperForReverse { get; set; } = false;

    /// <summary>
    /// Gets or sets the full path to the application executable.
    /// </summary>
    public string ApplicationPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the optional working directory for the application when launched.
    /// </summary>
    public string? WorkingDirectory { get; set; }
}