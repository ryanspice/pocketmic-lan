using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
#if POCKETMIC_PREVIEW
using PocketMicReceiver;
#endif

internal sealed class Dictation : Form
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
#if POCKETMIC_PREVIEW
        // Queue SHOW even during startup, before the main form has a handle.
        using var ui = new WindowsFormsSynchronizationContext();
        Dictation? window = null;
        var result = ReceiverActivation.StartOrActivateAsync(() => ui.Post(_ =>
        {
            if (window is null || window.IsDisposed || window.Disposing) return;
            if (window.WindowState == FormWindowState.Minimized)
                window.WindowState = FormWindowState.Normal;
            var target = window.OwnedForms.FirstOrDefault(form => form.Visible && form.Modal) ?? window;
            target.Activate();
        }, null), applicationId: "PocketMic.Dictation.LocalPreview").GetAwaiter().GetResult();
        if (result.Status == ReceiverActivationStatus.ExistingUnresponsive)
            MessageBox.Show("PocketMic Dictation did not respond. Check the existing window and try again.");
        if (result.Status != ReceiverActivationStatus.Primary) return;
        using var activation = result.Instance;
        window = new Dictation();
        Application.Run(window);
#else
        Application.Run(new Dictation());
#endif
    }

    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    readonly Label status = new() { Text = "Ready · Microphone off", Dock = DockStyle.Fill, AutoEllipsis = true };
    readonly TextBox transcript = new() { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
        Font = new Font("Segoe UI", 13), PlaceholderText = "Your words appear here after each pause." };
    readonly Button start = new() { Text = "Start", Width = 105, Height = 38 };
    readonly Button cancel = new() { Text = "Cancel", Enabled = false, Height = 38 };
    readonly Button copy = new() { Text = "Copy", Height = 38 };
    readonly Button clear = new() { Text = "Clear", Height = 38 };
    readonly CheckBox shortcut = new() { Text = "Global shortcut   Ctrl + Alt + D", AutoSize = true };
    readonly ComboBox language = new() { DropDownStyle = ComboBoxStyle.DropDownList,
        Dock = DockStyle.Fill, AccessibleName = "Recognition model" };
    readonly ModelStore models = ModelStore.Default();
    readonly Button manage = new() { Text = "Manage models…", Dock = DockStyle.Fill };
    int previous;
    Pack Selection => language.SelectedIndex switch
    {
        0 => ModelStore.English, 1 => ModelStore.German, _ => ModelStore.Whisper
    };

    void Manage()
    {
        if (session != null || !Enabled) return;
        using var dialog = new ModelsDialog(models, Selection);
        dialog.ShowDialog(this);
        status.Text = "Ready · Microphone off";
    }
    CancellationTokenSource? session;
    WasapiCapture? capture;
    bool stopping;

    public Dictation()
    {
#if POCKETMIC_PREVIEW
        Text = "PocketMic Dictation · 0.2.0 Local Preview";
#else
        Text = "PocketMic Dictation · Model library";
#endif
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(640, 490);
        MinimumSize = new Size(580, 450);
        StartPosition = FormStartPosition.CenterScreen;
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(18) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 40, 38, 48, 32, 0, 55, 30 })
            grid.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        grid.Controls.Add(new Label { Text = "Local dictation", Font = new Font("Segoe UI", 16, FontStyle.Bold),
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft });
        language.Items.AddRange(["English · Parakeet Unified (original)", "Deutsch · Parakeet PrimeLine",
            "English · Whisper Large v3 Turbo", "Deutsch · Whisper Large v3 Turbo", "Manage models…"]);
        // Keep German Whisper selected even on first use. Missing files open the
        // model manager on Start, without downloading or changing engines silently.
        language.SelectedIndex = 3;
        previous = language.SelectedIndex;
        language.SelectedIndexChanged += (_, _) =>
        {
            if (language.SelectedIndex != 4) { previous = language.SelectedIndex; return; }
            language.SelectedIndex = previous;
            BeginInvoke(Manage);
        };
        manage.Click += (_, _) => Manage();
        var picker = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 164));
        picker.Controls.Add(language);
        picker.Controls.Add(manage);
        grid.Controls.Add(picker);
        grid.Controls.Add(new Label { Text = "Whisper uses Vulkan GPU · Parakeet uses CPU · Captures all VB-Cable audio.\nNo automatic saving or pasting.", Dock = DockStyle.Fill });
        grid.Controls.Add(status);
        grid.Controls.Add(transcript);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        actions.Controls.AddRange([start, cancel, copy, clear]);
        grid.Controls.Add(actions);
        grid.Controls.Add(shortcut);
        Controls.Add(grid);
        start.Click += (_, _) => Toggle();
        cancel.Click += (_, _) => session?.Cancel();
        clear.Click += (_, _) => transcript.Clear();
        copy.Click += (_, _) =>
        {
            if (transcript.TextLength == 0) return;
            try { Clipboard.SetText(transcript.Text); }
            catch (ExternalException) { MessageBox.Show(this, "Clipboard busy. Try copying again."); }
        };
        shortcut.CheckedChanged += (_, _) =>
        {
            if (!shortcut.Checked) UnregisterHotKey(Handle, 1);
            else if (!RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.D))
            {
                shortcut.Checked = false;
                MessageBox.Show(this, "Shortcut already in use.");
            }
        };
        FormClosing += (_, _) =>
        {
            if (shortcut.Checked) UnregisterHotKey(Handle, 1);
            session?.Cancel();
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && m.WParam == 1) start.PerformClick();
        base.WndProc(ref m);
    }

    static MMDevice Cable()
    {
        using var devices = new MMDeviceEnumerator();
        var matches = devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
            .Where(d => d.FriendlyName.StartsWith("CABLE Output (VB-Audio Virtual Cable)", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 1) return matches[0];
        foreach (var device in matches) device.Dispose();
        throw new InvalidOperationException("Expected one active VB-Audio CABLE Output. No other microphone was opened.");
    }

    async void Toggle()
    {
        if (session != null)
        {
            if (capture == null || stopping) return;
            stopping = true;
            start.Enabled = false;
            status.Text = "Finishing the last phrase…";
            session.CancelAfter(TimeSpan.FromSeconds(30));
            try { capture.StopRecording(); }
            catch (InvalidOperationException) { session.Cancel(); }
            return;
        }
        using var owner = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        session = owner;
        start.Enabled = clear.Enabled = language.Enabled = manage.Enabled = false;
        cancel.Enabled = true;
        status.Text = language.SelectedIndex >= 2
            ? "Preparing Whisper on the GPU · Wait for Listening before speaking…"
            : "Checking models and loading local speech engine…";
        bool missing = false;
        try
        {
            var selected = Selection;
            var speech = await Task.Run(() => models.ForDictation(selected, owner.Token));
            var detector = await Task.Run(() => models.Find(ModelStore.Vad, owner.Token));
            owner.Token.ThrowIfCancellationRequested();
            if (speech == null || detector == null)
            {
                missing = true;
                return;
            }
            using var cable = Cable();
            await Run(cable, owner, speech, detector.Path);
            status.Text = "Stopped · Microphone off";
        }
        catch (OperationCanceledException) { status.Text = "Cancelled or timed out · Pending audio discarded"; }
        catch (InvalidOperationException ex) { status.Text = ex.Message; }
        catch (Exception) { status.Text = "Stopped · Check Node.js, speech dependencies and VB-Cable."; }
        finally
        {
            capture = null;
            session = null;
            stopping = false;
            start.Text = "Start";
            start.Enabled = clear.Enabled = language.Enabled = manage.Enabled = true;
            cancel.Enabled = false;
            if (missing && !IsDisposed) Manage();
        }
    }

    async Task Run(MMDevice cable, CancellationTokenSource owner, Found speech, string detector)
    {
        var token = owner.Token;
        string mode = language.SelectedIndex switch
        {
            1 => "de", 2 => "whisper-en", 3 => "whisper-de", _ => "en"
        };
#if POCKETMIC_PREVIEW
        var node = Path.Combine(AppContext.BaseDirectory, "node.exe");
        if (!File.Exists(node) || !File.Exists(Path.Combine(AppContext.BaseDirectory, "worker.mjs")))
            throw new InvalidOperationException("Missing bundled node.exe or worker.mjs. Restore the preview package.");
#else
        const string node = "node.exe";
#endif
        using var process = new Process { StartInfo = new ProcessStartInfo(node, $"worker.mjs {mode}")
        {
            WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8
        }};
        process.StartInfo.Environment["POCKETMIC_SPEECH_FILE"] = speech.Path;
        process.StartInfo.Environment["POCKETMIC_VAD_FILE"] = detector;
        using var input = new WasapiCapture(cable) { WaveFormat = new WaveFormat(16000, 16, 1) };
        process.Start();
        process.BeginErrorReadLine();
        void Terminate()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
        }
        using var registration = token.Register(Terminate);
        // Never block a WASAPI callback on inference or pipe backpressure.
        var queue = Channel.CreateBounded<byte[]>(40);
        input.DataAvailable += (_, e) =>
        {
            if (!queue.Writer.TryWrite(e.Buffer.AsSpan(0, e.BytesRecorded).ToArray()))
                queue.Writer.TryComplete(new InvalidOperationException("Speech engine fell behind. Start again."));
        };
        input.RecordingStopped += (_, e) => queue.Writer.TryComplete(e.Exception);
        Task? writer = null;
        try
        {
            while (await process.StandardOutput.ReadLineAsync(token) is string line)
            {
                token.ThrowIfCancellationRequested();
                using var json = JsonDocument.Parse(line);
                var msg = json.RootElement;
                if (msg.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString());
                if (msg.TryGetProperty("ready", out _))
                {
                    input.StartRecording();
                    capture = input;
                    owner.CancelAfter(Timeout.Infinite);
                    start.Text = "Stop";
                    start.Enabled = true;
                    status.Text = $"Listening · CABLE Output · Model source: {speech.Source}";
                    writer = Task.Run(async () =>
                    {
                        try
                        {
                            await foreach (var block in queue.Reader.ReadAllAsync(token))
                                await process.StandardInput.BaseStream.WriteAsync(block, token);
                            process.StandardInput.Close();
                        }
                        catch { Terminate(); throw; }
                    });
                }
                if (msg.TryGetProperty("text", out var text))
                    transcript.AppendText((transcript.TextLength == 0 ? "" : Environment.NewLine) + text.GetString());
                if (msg.TryGetProperty("done", out _) && stopping) return;
            }
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Speech worker stopped unexpectedly. Start to retry.");
        }
        finally
        {
            queue.Writer.TryComplete();
            Terminate();
            if (writer != null)
            {
                try { await writer; }
                catch when (token.IsCancellationRequested) { }
            }
        }
    }
}
