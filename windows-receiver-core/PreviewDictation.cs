#if POCKETMIC_PREVIEW
using System.Diagnostics;

namespace PocketMicReceiver;

public static class PreviewDictation
{
    public const string Title = "PocketMic 0.2.0 · Local Preview";

    public static bool TryOpen(bool modern)
    {
        var root = modern ? Path.GetFullPath("..", AppContext.BaseDirectory) : AppContext.BaseDirectory;
        var folder = Path.Combine(root, "dictation");
        var executable = Path.Combine(folder, "PocketMic.Dictation.exe");
        try
        {
            using var app = Process.Start(new ProcessStartInfo(executable)
                { WorkingDirectory = folder, UseShellExecute = false });
            return app != null;
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
#endif
