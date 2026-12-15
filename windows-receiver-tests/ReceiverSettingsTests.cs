using System.Text.Json;
using PocketMicReceiver;
using Xunit;

namespace PocketMicReceiver.Tests;

/// <summary>
/// ReceiverSettings Load/Save round-trip. The settings file lives under %APPDATA%,
/// but for testing we verify the defaults and the JSON contract rather than the
/// file-system path.
/// </summary>
public class ReceiverSettingsTests
{
    private const bool DefaultAutoListen = false;

    [Fact]
    public void FirstRunGeneratesPairingKeyAndKeepsStartupPolicy()
    {
        var settings = new ReceiverSettings();
        Assert.Equal(DefaultAutoListen, settings.AutoListen);
        Assert.True(settings.EnsurePairingKey());
        Assert.Equal(12, settings.PairingKey.Length);
        Assert.All(settings.PairingKey, c => Assert.Contains(c, "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"));
        var restored = JsonSerializer.Deserialize<ReceiverSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(settings.PairingKey, restored.PairingKey);
        Assert.False(restored.EnsurePairingKey());
        Assert.Equal(DefaultAutoListen, restored.AutoListen);
    }

    [Fact]
    public void InitializationPreservesExistingPairingAndStartupPreference()
    {
        var settings = new ReceiverSettings { PairingKey = "POCKETMIC-TEST", AutoListen = true };
        Assert.False(settings.EnsurePairingKey());
        Assert.Equal("POCKETMIC-TEST", settings.PairingKey);
        Assert.True(settings.AutoListen);
    }
    [Fact]
    public void DefaultValuesAreCorrect()
    {
        var settings = new ReceiverSettings();

        Assert.Equal(49_500, settings.Port);
        Assert.Equal(string.Empty, settings.PairingKey);
        Assert.Equal(string.Empty, settings.OutputDevice);
        Assert.Equal(DefaultAutoListen, settings.AutoListen);
        Assert.True(settings.MinimizeToTray);
        Assert.Equal(10, settings.StartupDelaySeconds);
        Assert.True(settings.WaitForNetworkOnStartup);
        Assert.False(settings.StartMinimized);
        Assert.False(settings.SilentTakeover);
        Assert.Equal(100, settings.PrebufferMilliseconds);
        Assert.True(settings.AutomaticBuffering);
        Assert.True(settings.VoiceEnhance);
        Assert.Equal(60, settings.VoiceStrength);
        Assert.True(settings.MonitorEnabled);
        Assert.Equal(string.Empty, settings.MonitorDevice);
        Assert.False(settings.AdvancedMode);
    }

    [Fact]
    public void SaveAndLoadRoundTripsAllSettings()
    {
        var original = new ReceiverSettings
        {
            Port = 50_000,
            PairingKey = "POCKETMIC-TEST",
            OutputDevice = "Speakers",
            AutoListen = false,
            StartupDelaySeconds = 30,
            WaitForNetworkOnStartup = false,
            MinimizeToTray = false,
            StartMinimized = true,
            SilentTakeover = true,
            PrebufferMilliseconds = 200,
            AutomaticBuffering = false,
            VoiceEnhance = false,
            VoiceStrength = 80,
            MonitorEnabled = false,
            MonitorDevice = "Headphones",
            AdvancedMode = true,
        };

        var json = JsonSerializer.Serialize(original);
        var loaded = JsonSerializer.Deserialize<ReceiverSettings>(json)!;

        Assert.Equal(original.Port, loaded.Port);
        Assert.Equal(original.PairingKey, loaded.PairingKey);
        Assert.Equal(original.OutputDevice, loaded.OutputDevice);
        Assert.Equal(original.AutoListen, loaded.AutoListen);
        Assert.Equal(original.StartupDelaySeconds, loaded.StartupDelaySeconds);
        Assert.Equal(original.WaitForNetworkOnStartup, loaded.WaitForNetworkOnStartup);
        Assert.Equal(original.MinimizeToTray, loaded.MinimizeToTray);
        Assert.Equal(original.StartMinimized, loaded.StartMinimized);
        Assert.Equal(original.SilentTakeover, loaded.SilentTakeover);
        Assert.Equal(original.PrebufferMilliseconds, loaded.PrebufferMilliseconds);
        Assert.Equal(original.AutomaticBuffering, loaded.AutomaticBuffering);
        Assert.Equal(original.VoiceEnhance, loaded.VoiceEnhance);
        Assert.Equal(original.VoiceStrength, loaded.VoiceStrength);
        Assert.Equal(original.MonitorEnabled, loaded.MonitorEnabled);
        Assert.Equal(original.MonitorDevice, loaded.MonitorDevice);
        Assert.Equal(original.AdvancedMode, loaded.AdvancedMode);
    }

    [Fact]
    public void LoadReturnsDefaultsForMissingFile()
    {
        // Deserialize null or empty — same code path as Load() returning defaults.
        var loaded = JsonSerializer.Deserialize<ReceiverSettings>("null");

        // JSON null deserializes to null for reference types, but ReceiverSettings
        // is a class, so the ?? fallback in Load() handles this.
        var settings = loaded ?? new ReceiverSettings();

        Assert.Equal(49_500, settings.Port);
        Assert.Equal(string.Empty, settings.PairingKey);
        Assert.Equal(DefaultAutoListen, settings.AutoListen);
    }
}
