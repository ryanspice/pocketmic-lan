using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PocketMicReceiver;

internal static class MicrophoneTray
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    // Draw at notification-area scale. A transparent background lets the taskbar show through.
    internal static Icon Create()
    {
        bool light = Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "SystemUsesLightTheme", 0) is 1;
        var ink = SystemInformation.HighContrast ? SystemColors.WindowText :
            light ? Color.FromArgb(18, 36, 50) : Color.White;
        using var image = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(image);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(ink, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var capsule = new Pen(ink, 10f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawLine(capsule, 16, 6, 16, 14);
        graphics.DrawArc(pen, 6, 4, 20, 20, 0, 180);
        graphics.DrawLine(pen, 16, 24, 16, 29);
        graphics.DrawLine(pen, 11, 29, 21, 29);
        using var accent = new SolidBrush(SystemInformation.HighContrast ? ink :
            light ? Color.FromArgb(0, 106, 118) : Color.FromArgb(92, 222, 206));
        graphics.FillEllipse(accent, 24, 2, 6, 6);
        var handle = image.GetHicon();
        try { using var borrowed = Icon.FromHandle(handle); return (Icon)borrowed.Clone(); }
        finally { DestroyIcon(handle); }
    }

    internal static void AddSettings(ContextMenuStrip menu)
    {
        menu.Items.Add("Microphone privacy settings", null, (_, _) => Open("ms-settings:privacy-microphone"));
        menu.Items.Add("Windows sound settings", null, (_, _) => Open("ms-settings:sound"));
    }

    private static void Open(string uri)
    {
        try { using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show("Open Windows Settings and search for Microphone or Sound.", "PocketMic");
        }
    }
}
