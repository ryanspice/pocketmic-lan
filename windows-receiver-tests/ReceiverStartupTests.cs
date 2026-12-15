using Microsoft.Win32;
using Xunit;

namespace PocketMicReceiver.Tests;

public sealed class ReceiverStartupTests
{
    [Fact]
    public async Task ManualLaunchSkipsDelayAndNetworkProbe()
    {
        var startup = new ReceiverStartup(() => throw new Exception("Do not probe"), (_, _) => throw new Exception("Do not delay"));
        Assert.True(await startup.WaitAsync(false, 300, true, _ => { }, CancellationToken.None));
    }

    [Fact]
    public async Task SignInWaitsForDelayThenNetworkBecomesReady()
    {
        var seconds = 0;
        var reports = new List<string>();
        var startup = new ReceiverStartup(() => seconds >= 5, (duration, _) =>
        { Assert.Equal(TimeSpan.FromSeconds(1), duration); seconds++; return Task.CompletedTask; });
        Assert.True(await startup.WaitAsync(true, 3, true, reports.Add, CancellationToken.None));
        Assert.Equal(5, seconds);
        Assert.Contains(reports, message => message.Contains("Waiting for a network"));
    }

    [Fact]
    public async Task MissingNetworkStopsAfterBoundedWaitWithoutStarting()
    {
        var waits = 0;
        var reports = new List<string>();
        var startup = new ReceiverStartup(() => false, (_, _) => { waits++; return Task.CompletedTask; });
        Assert.False(await startup.WaitAsync(true, 0, true, reports.Add, CancellationToken.None));
        Assert.Equal(ReceiverStartup.NetworkWaitSeconds, waits);
        Assert.Contains("choose Start receiver", reports.Last());
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(999, ReceiverStartup.MaximumDelaySeconds)]
    public async Task StoredDelayIsBoundedAndNetworkWaitCanBeDisabled(int storedDelay, int expectedWaits)
    {
        var waits = 0;
        var startup = new ReceiverStartup(() => throw new Exception("Do not probe"), (_, _) => { waits++; return Task.CompletedTask; });
        Assert.True(await startup.WaitAsync(true, storedDelay, false, _ => { }, CancellationToken.None));
        Assert.Equal(expectedWaits, waits);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(0)]
    public async Task ManualOverrideOrExitCancelsDuringDelayOrNetworkWait(int delay)
    {
        using var cancellation = new CancellationTokenSource();
        var startup = new ReceiverStartup(() => false, (_, _) => { cancellation.Cancel(); return Task.CompletedTask; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            startup.WaitAsync(true, delay, true, _ => { }, cancellation.Token));
    }

    [Fact]
    public async Task AlreadyCancelledWaitCannotStartEvenWithNoDelay()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReceiverStartup().WaitAsync(
            true, 0, false, _ => { }, new CancellationToken(true)));
    }
}

/// <summary>Real registry IO under an isolated test key; never touches the Windows Run key.</summary>
public sealed class WindowsStartupRegistrationTests : IDisposable
{
    private readonly string _key = @"Software\PocketMic.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "PocketMic startup tests " + Guid.NewGuid().ToString("N"));

    private string Executable(string name = "PocketMicReceiver.exe")
    {
        Directory.CreateDirectory(_directory);
        var executable = Path.Combine(_directory, name);
        File.WriteAllText(executable, "Test placeholder; never launched.");
        return executable;
    }

    [Fact]
    public void RegistrationIsOptInQuotedAndReversible()
    {
        var executable = Executable();
        var registration = new WindowsStartupRegistration(executable, Registry.CurrentUser, _key);
        Assert.Equal(StartupRegistrationState.NotRegistered, registration.Read());
        Assert.Null(Registry.CurrentUser.OpenSubKey(_key));
        registration.SetEnabled(true);
        Assert.Equal(StartupRegistrationState.ThisCopy, registration.Read());
        using (var key = Registry.CurrentUser.OpenSubKey(_key))
            Assert.Equal($"\"{executable}\" --startup", key!.GetValue("PocketMic Receiver"));
        registration.SetEnabled(false);
        Assert.Equal(StartupRegistrationState.NotRegistered, registration.Read());
    }

    [Fact]
    public void OtherCopyCannotReplaceOrDeleteOwnersEntry()
    {
        var owner = new WindowsStartupRegistration(Executable(), Registry.CurrentUser, _key);
        owner.SetEnabled(true);
        var other = new WindowsStartupRegistration(Executable("other.exe"), Registry.CurrentUser, _key);
        Assert.Equal(StartupRegistrationState.OtherCopy, other.Read());
        Assert.Throws<InvalidOperationException>(() => other.SetEnabled(true));
        Assert.Throws<InvalidOperationException>(() => other.SetEnabled(false));
        Assert.Equal(StartupRegistrationState.ThisCopy, owner.Read());
    }

    [Fact]
    public void PackagedModernUsesRootLauncherAndMissingExecutableIsNotRegistered()
    {
        var launcher = Executable();
        var modern = Path.Combine(_directory, "modern", "PocketMicReceiver.WinUI.exe");
        Assert.Equal(launcher, WindowsStartupRegistration.LauncherPath(modern));
        var registration = new WindowsStartupRegistration(Path.Combine(_directory, "missing.exe"), Registry.CurrentUser, _key);
        Assert.Throws<FileNotFoundException>(() => registration.SetEnabled(true));
        Assert.Equal(StartupRegistrationState.NotRegistered, registration.Read());
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
