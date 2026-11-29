using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShortCutTool;

/// <summary>
/// Loads and saves the user's configuration at <see cref="AppPaths.ConfigFile"/>.
/// </summary>
public static class ConfigStore
{
    // Enums are stored by name ("HoldTrigger": "Escape") so the file stays hand-editable.
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static AppShortcutConfig? Deserialize(string json) => JsonSerializer.Deserialize<AppShortcutConfig>(json, ReadOptions);

    internal static string Serialize(AppShortcutConfig config) => JsonSerializer.Serialize(config, WriteOptions);

    /// <summary>
    /// Ensures a configuration file exists, migrating one from next to the executable
    /// (where older versions kept it) or creating an empty one.
    /// </summary>
    /// <returns>True when a brand new, empty configuration was created.</returns>
    public static bool EnsureExists()
    {
        if (File.Exists(AppPaths.ConfigFile))
        {
            return false;
        }

        Directory.CreateDirectory(AppPaths.ConfigDirectory);

        if (File.Exists(AppPaths.LegacyConfigFile))
        {
            File.Copy(AppPaths.LegacyConfigFile, AppPaths.ConfigFile);
            Log.Info($"Migrated configuration from {AppPaths.LegacyConfigFile} to {AppPaths.ConfigFile}");
            return false;
        }

        Save(new AppShortcutConfig());
        Log.Info($"Created empty configuration at {AppPaths.ConfigFile}");
        return true;
    }

    /// <summary>
    /// Reads the configuration file. Throws <see cref="JsonException"/> if it is malformed.
    /// </summary>
    public static AppShortcutConfig? Load()
    {
        return Deserialize(File.ReadAllText(AppPaths.ConfigFile));
    }

    /// <summary>
    /// Writes the configuration file, replacing it atomically so a crash mid-write
    /// cannot leave a truncated file behind.
    /// </summary>
    public static void Save(AppShortcutConfig config)
    {
        Directory.CreateDirectory(AppPaths.ConfigDirectory);
        var tempFile = AppPaths.ConfigFile + ".tmp";
        File.WriteAllText(tempFile, Serialize(config));
        File.Move(tempFile, AppPaths.ConfigFile, overwrite: true);
    }
}
