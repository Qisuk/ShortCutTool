using System.Text.Json;
using ShortCutTool;
using Xunit;

namespace ShortCutTool.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void ExistingConfigWithoutHoldTrigger_DefaultsToNone()
    {
        var config = ConfigStore.Deserialize("""{ "shortcuts": [ { "key": "C", "applicationPath": "C:\\code.exe" } ] }""");

        Assert.Equal(HoldTrigger.None, config!.HoldTrigger);
        Assert.Single(config.Shortcuts);
    }

    [Theory]
    [InlineData("Escape", HoldTrigger.Escape)]
    [InlineData("escape", HoldTrigger.Escape)]
    [InlineData("CapsLock", HoldTrigger.CapsLock)]
    [InlineData("capsLock", HoldTrigger.CapsLock)]
    public void HoldTrigger_IsReadByName(string value, HoldTrigger expected)
    {
        Assert.Equal(expected, ConfigStore.Deserialize($$"""{ "holdTrigger": "{{value}}" }""")!.HoldTrigger);
    }

    [Fact]
    public void HoldTrigger_IsWrittenByName_AndRoundTrips()
    {
        var json = ConfigStore.Serialize(new AppShortcutConfig { HoldTrigger = HoldTrigger.CapsLock });

        Assert.Contains("\"HoldTrigger\": \"CapsLock\"", json);
        Assert.Equal(HoldTrigger.CapsLock, ConfigStore.Deserialize(json)!.HoldTrigger);
    }

    [Theory]
    [InlineData("\"Space\"")]
    [InlineData("1")]
    public void UnknownHoldTrigger_IsRejected(string value)
    {
        Assert.Throws<JsonException>(() => ConfigStore.Deserialize($$"""{ "holdTrigger": {{value}} }"""));
    }
}
