#if POCKETMIC_DICTATION
using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Forms = System.Windows.Forms;
using D = System.Drawing;

namespace PocketMicReceiver.WinUI;

public sealed partial class MainWindow
{
    private readonly WarmModel _warm = new();
    private readonly DispatcherTimer _releaseModel = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly ToggleSwitch _keepWarm = new(), _drafts = new(), _floating = new(), _commands = new();
    private readonly TextBox _terms = new()
    {
        Header = "Custom vocabulary", AcceptsReturn = true, MaxLength = 4000,
        PlaceholderText = "Pocket Mike = PocketMic\nWinUI", MinHeight = 80, MaxHeight = 160
    };
    private readonly TextBlock _draft = Text("", caption: true);
    private readonly StackPanel _options = new() { Spacing = 8 };
    private ListeningBar? _bar;

    private void ReleaseModel()
    {
        _releaseModel.Stop();
        _warm.Dispose();
    }

    private sealed record Preferences(bool Warm, bool Drafts, bool Floating, bool Commands, string Vocabulary);
    private UIElement BuildSpeechOptions()
    {
        _releaseModel.Tick += (_, _) => ReleaseModel();
        var file = Path.Combine(Path.GetDirectoryName(RecognitionPreference.FilePath)!, "dictation-options.json");
        Preferences prefs = new(false, true, true, false, "");
        try { if (File.Exists(file)) prefs = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file)) ?? prefs; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        _keepWarm.IsOn = prefs.Warm;
        _drafts.IsOn = prefs.Drafts;
        _floating.IsOn = prefs.Floating;
        _commands.IsOn = prefs.Commands;
        _terms.Text = prefs.Vocabulary ?? "";
        void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, JsonSerializer.Serialize(new Preferences(_keepWarm.IsOn,
                    _drafts.IsOn, _floating.IsOn, _commands.IsOn, _terms.Text)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { _speechStatus.Text = "Could not save dictation options."; }
        }
        void Option(string icon, string label, ToggleSwitch toggle, string description)
        {
            _options.Children.Add(SwitchRow(icon, label, toggle, Text(description, caption: true)));
            toggle.Toggled += (_, _) => { ReleaseModel(); Save(); };
        }
        Option("\uE823", "Keep model warm", _keepWarm, "Keep the model in memory for five minutes after Stop. Capture stays off.");
        Option("\uE8A5", "Live preview", _drafts, "Show provisional words as you speak. Uses more processing power.");
        Option("\uE767", "Floating indicator", _floating, "Show audio levels and previews above the taskbar.");
        Option("\uE720", "Voice commands", _commands, "Say a command on its own. Try “new paragraph”, “delete that”, “undo”, “comma” or “question mark”.");
        _options.Children.Add(_terms);
        _options.Children.Add(Text("One term per line. For corrections use spoken form = preferred spelling.", caption: true));
        var saveDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saveDelay.Tick += (_, _) => { saveDelay.Stop(); Save(); };
        _terms.RegisterPropertyChangedCallback(TextBox.TextProperty, (_, _) => { saveDelay.Stop(); saveDelay.Start(); });
        _terms.LostFocus += (_, _) => { saveDelay.Stop(); Save(); };
        _draft.Visibility = Visibility.Collapsed;
        return new Expander { Header = "Dictation options and vocabulary", Content = _options,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    }
}

// An owned-by-process, nonactivating tool window. Never take the editor's focus.
internal sealed class ListeningBar : Forms.Form
{
    private readonly Forms.Timer ticker = new() { Interval = 60 };
    private readonly int[] bars = new int[15];
    private int peak;
    private string state = "Preparing…", draft = "";
    protected override bool ShowWithoutActivation => true;
    protected override Forms.CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80 | 0x20; // NOACTIVATE, TOOLWINDOW, TRANSPARENT
            return p;
        }
    }

    internal ListeningBar()
    {
        FormBorderStyle = Forms.FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = Forms.FormStartPosition.Manual;
        AutoScaleMode = Forms.AutoScaleMode.None;
        TopMost = true;
        DoubleBuffered = true;
        var area = Forms.Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        Location = new D.Point(area.Left + area.Width / 2, area.Bottom - 100);
        _ = Handle;
        int Dip(int n) => n * DeviceDpi / 96;
        int width = Math.Min(area.Width, Dip(430)), height = Dip(58);
        Bounds = new D.Rectangle(area.Left + (area.Width - width) / 2, area.Bottom - height - Dip(18), width, height);
        var contrast = Forms.SystemInformation.HighContrast;
        BackColor = contrast ? D.SystemColors.Window : D.Color.FromArgb(31, 35, 42);
        ForeColor = contrast ? D.SystemColors.WindowText : D.Color.White;
        if (!contrast) Opacity = 0.96;
        int corner = 2;
        DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
        ticker.Tick += (_, _) =>
        {
            int next = (int)Math.Min(100, Math.Sqrt(Interlocked.Exchange(ref peak, 0)) * 0.85);
            if (next == 0 && Array.TrueForAll(bars, n => n == 0)) return;
            Array.Copy(bars, 1, bars, 0, bars.Length - 1);
            bars[^1] = next;
            Invalidate();
        };
        ticker.Start();
    }

    internal void Level(int value) { if (value > Volatile.Read(ref peak)) Interlocked.Exchange(ref peak, value); }
    internal void State(string value) { state = value; Invalidate(); }
    internal void Draft(string value) { draft = value; Invalidate(); }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        float scale = DeviceDpi / 96f;
        int Dip(int n) => (int)(n * scale);
        var accent = Forms.SystemInformation.HighContrast ? ForeColor : D.Color.FromArgb(101, 206, 255);
        using var brush = new D.SolidBrush(accent);
        for (int i = 0; i < bars.Length; i++)
        {
            int h = Dip(3 + bars[i] * 30 / 100);
            e.Graphics.FillRectangle(brush, Dip(16 + 5 * i), (Height - h) / 2, Dip(3), h);
        }
        var flags = Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.VerticalCenter |
            Forms.TextFormatFlags.EndEllipsis | Forms.TextFormatFlags.NoPrefix;
        int x = Dip(102);
        using var font = new D.Font("Segoe UI", 10);
        Forms.TextRenderer.DrawText(e.Graphics, state, font,
            new D.Rectangle(x, 0, Width - x - Dip(10), draft.Length == 0 ? Height : Dip(31)), accent, flags);
        if (draft.Length > 0)
        {
            string tail = draft.Length > 80 ? "…" + draft[^80..] : draft;
            while (tail.Length > 3 && Forms.TextRenderer.MeasureText(e.Graphics, tail, font).Width > Width - x - Dip(14))
                tail = tail[(tail.StartsWith("…") ? 3 : 2)..].Insert(0, "…");
            Forms.TextRenderer.DrawText(e.Graphics, tail, font,
                new D.Rectangle(x, Dip(26), Width - x - Dip(10), Dip(26)), ForeColor, flags);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ticker.Dispose();
        base.Dispose(disposing);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
#endif
