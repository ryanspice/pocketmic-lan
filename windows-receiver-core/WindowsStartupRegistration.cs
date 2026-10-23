using Microsoft.Win32;

namespace PocketMicReceiver;

public enum StartupRegistrationState { NotRegistered, ThisCopy, OtherCopy }

/// <summary>Opt-in current-user logon registration. Construction and reads never register the app.</summary>
public sealed class WindowsStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "PocketMic Receiver";
    private readonly string _executable;
    private readonly RegistryKey _root;
    private readonly string _subkey;

    public WindowsStartupRegistration(string executable, RegistryKey? root = null, string? subkey = null)
    {
        _executable = Path.GetFullPath(executable);
        if (_executable.IndexOfAny(['"', '\r', '\n']) >= 0 || !Path.GetExtension(_executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a PocketMic executable.", nameof(executable));
        _root = root ?? Registry.CurrentUser;
        _subkey = subkey ?? RunKey;
    }

    public static WindowsStartupRegistration ForCurrentProcess() => new(LauncherPath(
        Environment.ProcessPath ?? throw new InvalidOperationException("The receiver executable is unavailable.")));

    public static string LauncherPath(string executable)
    {
        var path = Path.GetFullPath(executable);
        var directory = Path.GetDirectoryName(path)!;
        if (Path.GetFileName(directory).Equals("modern", StringComparison.OrdinalIgnoreCase))
        {
            var launcher = Path.Combine(Path.GetDirectoryName(directory)!, "PocketMicReceiver.exe");
            if (File.Exists(launcher)) return launcher;
        }
        return path;
    }

    public string Command => $"\"{_executable}\" --startup";

    public StartupRegistrationState Read()
    {
        using var key = _root.OpenSubKey(_subkey);
        var existing = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return existing is null ? StartupRegistrationState.NotRegistered :
            existing is string command && command.Equals(Command, StringComparison.OrdinalIgnoreCase)
                ? StartupRegistrationState.ThisCopy : StartupRegistrationState.OtherCopy;
    }

    public void SetEnabled(bool enabled)
    {
        // Re-read on each user action. A different installed/development copy owns its entry.
        using var key = _root.CreateSubKey(_subkey, writable: true)
            ?? throw new IOException("Windows startup settings could not be opened.");
        var existing = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (existing is not null && (existing is not string command || !command.Equals(Command, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Another PocketMic copy owns Windows startup. Change it from that copy or Windows Startup apps first.");
        if (enabled)
        {
            if (!File.Exists(_executable)) throw new FileNotFoundException("Keep PocketMic in a permanent folder before enabling Windows startup.");
            if (Command.Length > 260) throw new InvalidOperationException("Move PocketMic to a shorter permanent path before enabling Windows startup.");
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
