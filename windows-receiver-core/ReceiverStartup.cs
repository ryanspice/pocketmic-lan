using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PocketMicReceiver;

/// <summary>A cancellable sign-in wait, shared by both interfaces. Never opens audio or contacts a phone.</summary>
public sealed class ReceiverStartup
{
    public const int MaximumDelaySeconds = 300;
    public const int NetworkWaitSeconds = 60;
    private readonly Func<bool> _networkReady;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public ReceiverStartup(Func<bool>? networkReady = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _networkReady = networkReady ?? HasNetworkAddress;
        _delay = delay ?? Task.Delay;
    }

    public async Task<bool> WaitAsync(bool signInLaunch, int delaySeconds, bool waitForNetwork,
        Action<string> report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!signInLaunch) return true;
        for (var remaining = Math.Clamp(delaySeconds, 0, MaximumDelaySeconds); remaining > 0; remaining--)
        {
            report($"Automatic start in {remaining} s — Start receiver skips the wait.");
            await _delay(TimeSpan.FromSeconds(1), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }
        if (!waitForNetwork) return true;
        for (var elapsed = 0; elapsed < NetworkWaitSeconds; elapsed++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_networkReady()) return true;
            report($"Waiting for a network ({NetworkWaitSeconds - elapsed} s) — Start receiver skips the wait.");
            await _delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (_networkReady()) return true;
        report("No network address yet. Connect this PC to your LAN, then choose Start receiver.");
        return false;
    }

    private static bool HasNetworkAddress()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Any(adapter =>
                adapter.OperationalStatus == OperationalStatus.Up &&
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                adapter.GetIPProperties().UnicastAddresses.Any(item =>
                    item.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item.Address) &&
                    !item.Address.Equals(IPAddress.Any) && !item.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)));
        }
        catch (NetworkInformationException) { return false; }
    }
}
