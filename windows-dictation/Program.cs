using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
#if POCKETMIC_DICTATION
using PocketMicReceiver;
#endif

internal sealed class Dictation : Form
{
#if POCKETMIC_PREVIEW
    const string ActivationName = "PocketMic.Dictation.LocalPreview";
#else
    const string ActivationName = "PocketMic.Dictation";
#endif
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
#if POCKETMIC_DICTATION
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
        }, null), applicationId: ActivationName).GetAwaiter().GetResult();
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
    Action? capture;
    bool stopping;
    bool cancelledByUser;

    public Dictation()
    {
#if POCKETMIC_PREVIEW
        Text = $"PocketMic Dictation · {typeof(Dictation).Assembly.GetName().Version!.ToString(3)} Local Preview";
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
        language.SelectedIndex = RecognitionPreference.Read(RecognitionPreference.FilePath);
        previous = language.SelectedIndex;
        language.SelectedIndexChanged += (_, _) =>
        {
            if (language.SelectedIndex != 4)
            {
                if (previous != language.SelectedIndex && language.SelectedIndex >= 0)
                {
                    previous = language.SelectedIndex;
                    if (!RecognitionPreference.Save(RecognitionPreference.FilePath, previous))
                        status.Text = "Model selected · Could not save preference";
                }
                return;
            }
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
        var save = new Button { Text = "Save as…", Width = 94, Height = 38, Enabled = false };
        transcript.TextChanged += (_, _) => save.Enabled = copy.Enabled = transcript.TextLength > 0;
        copy.Enabled = false;
        save.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog { Filter = "Text document (*.txt)|*.txt",
                FileName = $"PocketMic-{DateTime.Now:yyyy-MM-dd-HHmm}.txt", DefaultExt = "txt" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { File.WriteAllText(dialog.FileName, transcript.Text); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { MessageBox.Show(this, "Could not save. Choose another location or copy the text."); }
        };
        actions.Controls.AddRange([start, cancel, copy, save, clear]);
        grid.Controls.Add(actions);
        grid.Controls.Add(shortcut);
        Controls.Add(grid);
        start.Click += (_, _) => Toggle();
        cancel.Click += (_, _) => { cancelledByUser = true; session?.Cancel(); };
        clear.Click += (_, _) =>
        {
            if (transcript.TextLength > 0 && MessageBox.Show(this, "Clear all text in this window?",
                "Clear transcript", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes) transcript.Clear();
        };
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
        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing && (session != null || transcript.TextLength > 0) &&
                MessageBox.Show(this, "Close dictation and discard any pending audio and text in this window?",
                    "Close dictation?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            if (shortcut.Checked) UnregisterHotKey(Handle, 1);
            session?.Cancel();
        };
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && m.WParam == 1) start.PerformClick();
        base.WndProc(ref m);
    }

    async void Toggle()
    {
        if (session != null)
        {
            if (capture == null || stopping) return;
            stopping = true;
            start.Enabled = false;
            cancel.Enabled = false;
            status.Text = "Finishing the last phrase…";
            session.CancelAfter(TimeSpan.FromSeconds(60));
            try { capture(); }
            catch (InvalidOperationException) { session.Cancel(); }
            return;
        }
        cancelledByUser = false;
        using var owner = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        void Report(string message)
        {
            if (!IsDisposed && !Disposing) status.Text = message;
        }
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
            // Give cold Vulkan shader compilation its own budget after model verification.
            owner.CancelAfter(TimeSpan.FromSeconds(language.SelectedIndex >= 2 ? 180 : 60));
            var mode = RecognitionPreference.Mode(language.SelectedIndex);
            await DictationCapture.Run(AppContext.BaseDirectory, mode, owner, speech, detector.Path, input =>
            {
                capture = input;
                start.Text = "Stop";
                start.Enabled = true;
                Report($"Listening · CABLE Output · Model source: {speech.Source}");
            }, text => transcript.AppendText((transcript.TextLength == 0 ? "" : Environment.NewLine) + text),
                () => stopping);
            Report("Stopped · Microphone off");
        }
        catch (OperationCanceledException)
        {
            Report(cancelledByUser ? "Cancelled · Pending audio discarded" :
                stopping ? "Stop timed out · Pending audio discarded" :
                "Model startup timed out · Check the selected model and retry.");
        }
        catch (InvalidOperationException ex) { Report(ex.Message); }
        catch (Exception) { Report("Stopped · Check Node.js, speech dependencies and VB-Cable."); }
        finally
        {
            capture = null;
            session = null;
            stopping = false;
            if (!IsDisposed && !Disposing)
            {
                start.Text = "Start";
                start.Enabled = clear.Enabled = language.Enabled = manage.Enabled = true;
                cancel.Enabled = false;
                if (missing) Manage();
            }
        }
    }

}
