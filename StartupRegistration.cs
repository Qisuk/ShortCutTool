using Microsoft.Win32;

namespace ShortCutTool;

/// <summary>
/// Manages the per-user "start with Windows" entry under
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Run. The installer writes and removes
/// the same value, so the tray option and the installer checkbox stay in sync.
/// </summary>
public static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ShortCutTool";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        key.SetValue(ValueName, Command);
    }

    public static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// If the entry points at an executable that no longer exists (the app was moved or
    /// reinstalled to a new folder), repoint it at the running executable. An entry that
    /// points at another copy that still exists is left alone, so running a portable or
    /// development build doesn't take over the installed app's startup entry.
    /// </summary>
    public static void RefreshPathIfEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key?.GetValue(ValueName) is string current && ShouldRepoint(current, Command, File.Exists))
        {
            key.SetValue(ValueName, Command);
            Log.Info($"Updated startup entry from {current} to {Command} (the old target no longer exists)");
        }
    }

    /// <summary>
    /// Decides whether a Run entry should be repointed at <paramref name="currentCommand"/>.
    /// </summary>
    internal static bool ShouldRepoint(string registeredCommand, string currentCommand, Func<string, bool> fileExists)
    {
        if (string.Equals(registeredCommand, currentCommand, StringComparison.OrdinalIgnoreCase))
            return false;

        var registeredExe = registeredCommand.Trim().Trim('"');
        return registeredExe.Length == 0 || !fileExists(registeredExe);
    }

    private static string Command => $"\"{Environment.ProcessPath}\"";
}
