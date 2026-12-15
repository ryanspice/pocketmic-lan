using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
internal sealed class ModelsDialog : Form
{
    readonly ModelStore store;
    readonly Dictionary<Pack, Button> actions = new();
    readonly Dictionary<Pack, Label> sources = new();
    readonly Dictionary<Pack, Found?> files = new();
    readonly Button browse = new() { Text = "Link folder…", AutoSize = true };
    readonly Button unlink = new() { Text = "Unlink folder", AutoSize = true };
    readonly Button refresh = new() { Text = "Rescan", AutoSize = true };
    readonly Button cancel = new() { Text = "Cancel", AutoSize = true };
    readonly ProgressBar bar = new() { Dock = DockStyle.Fill };
    readonly Label message = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    readonly ToolTip tips = new();
    CancellationTokenSource? operation;
    bool closing;

    public ModelsDialog(ModelStore store, Pack selected)
    {
        this.store = store;
        Text = "PocketMic · Manage models";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(680, 555);
        MinimumSize = new Size(680, 570);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(Control control, int height)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            grid.Controls.Add(control, 0, grid.RowStyles.Count - 1);
        }
        Row(new Label { Text = "Optional speech models", Font = new Font("Segoe UI", 15, FontStyle.Bold), Dock = DockStyle.Fill }, 40);
        Row(new Label { Text = "Use existing files or download from Hugging Face. Shared files stay in place.\nSilero is required once for voice detection. Whisper covers both languages.", Dock = DockStyle.Fill }, 52);
        foreach (var pack in ModelStore.All)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2,
                Padding = new Padding(6), BackColor = pack == selected ? SystemColors.GradientInactiveCaption : SystemColors.Window };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            row.Controls.Add(new Label { Text = $"{pack.Title}   ·   {pack.Size}", Font = new Font(Font, FontStyle.Bold),
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            sources[pack] = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
            row.Controls.Add(sources[pack], 0, 1);
            var button = new Button { Dock = DockStyle.Fill, Margin = new Padding(4, 8, 4, 8), AccessibleName = pack.Title };
            button.Click += (_, _) => Change(pack);
            actions[pack] = button;
            row.Controls.Add(button, 1, 0);
            row.SetRowSpan(button, 2);
            Row(row, 74);
        }
        Row(bar, 18);
        Row(message, 54);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        tools.Controls.AddRange([browse, unlink, refresh, cancel]);
        Row(tools, 48);
        Controls.Add(grid);
        Shown += (_, _) => Scan();
        refresh.Click += (_, _) => Scan(ModelStore.ResetDiscovery);
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "Folder containing the original GGUF filenames", UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) Scan(() => store.SetFolder(dialog.SelectedPath));
        };
        unlink.Click += (_, _) => Scan(() => store.SetFolder(""));
        cancel.Click += (_, _) => operation?.Cancel();
        FormClosing += (_, e) =>
        {
            if (operation == null) return;
            closing = true;
            e.Cancel = true;
            operation.Cancel();
        };
        FormClosed += (_, _) => tips.Dispose();
    }

    void Change(Pack p)
    {
        if (files[p] is Found found)
        {
            if (!found.Owned || MessageBox.Show(this, $"Move PocketMic’s {p.Title} ({p.Size}) to the Recycle Bin?\n" +
                (p == ModelStore.Vad ? "All models need this detector. " : "") + "Shared copies are untouched.",
                "Remove model", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Scan(change: async token => await store.Remove(p, token));
            return;
        }
        var needed = new[] { p, ModelStore.Vad }.Distinct().Where(pack => files[pack] == null).ToArray();
        var repairs = needed.Where(store.HasLocalCopy).ToHashSet();
        var warning = repairs.Count == 0 ? "" :
            "\n\nRepair " + string.Join(", ", repairs.Select(pack => pack.Title)) +
            "? After verification, the previous files stay beside the new models as backups.";
        if (MessageBox.Show(this, "Download from Hugging Face?\n\n" +
            string.Join("\n", needed.Select(pack => $"{pack.Title} · {pack.Size}")) +
            warning + "\n\nCancelled downloads keep partial data for resume.", "Download models",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        Scan(change: async token =>
        {
            foreach (var pack in needed)
            {
                var progress = new Progress<long>(bytes =>
                {
                    if (operation == null || token.IsCancellationRequested) return;
                    bar.Value = (int)(bytes * 100 / pack.Bytes);
                    message.Text = $"{pack.Title} · {bytes / 1e6:0.#} of {pack.Size}";
                });
                message.Text = $"Connecting · {pack.Title}";
                await store.Install(pack, progress, token, repairs.Contains(pack));
            }
        });
    }

    async void Scan(Action? setup = null, Func<CancellationToken, Task>? change = null)
    {
        if (operation != null) return;
        using var current = new CancellationTokenSource();
        operation = current;
        foreach (var button in actions.Values) button.Enabled = false;
        browse.Enabled = unlink.Enabled = refresh.Enabled = false;
        cancel.Enabled = true;
        bar.Value = 0;
        try
        {
            setup?.Invoke();
            if (change != null) await change(current.Token);
            foreach (var p in ModelStore.All)
            {
                message.Text = $"Verifying {p.Title}…";
                var f = await Task.Run(() => store.Find(p, current.Token));
                files[p] = f;
                bool backup = p == ModelStore.Whisper && f?.Owned == true &&
                    await Task.Run(() => store.SharedWhisper(current.Token)) != null;
                sources[p].Text = $"{p.Use}   ·   {f?.Source ?? "Available"}";
                bool repair = f == null && store.HasLocalCopy(p);
                if (repair) sources[p].Text = "Local copy could not be verified";
                if (backup) sources[p].Text = "Using T3 Code · PocketMic copy kept as backup";
                tips.SetToolTip(sources[p], f?.Path ?? p.FileName);
                actions[p].Text = repair ? "Repair…" : backup ? "Remove backup…" : f == null ? "Download" : f.Owned ? "Remove…" : "Shared";
            }
            foreach (var p in ModelStore.All) actions[p].Enabled = files[p]?.Owned != false;
            bar.Value = 100;
            message.Text = string.IsNullOrEmpty(store.Custom)
                ? "Checked PocketMic, T3 Code, Downloads and Hugging Face. Link another folder to reuse matching files."
                : $"Linked folder · {store.Custom}";
            unlink.Enabled = !string.IsNullOrEmpty(store.Custom);
        }
        catch (OperationCanceledException) when (!current.IsCancellationRequested)
        {
            message.Text = "Download timed out. Rescan and retry to resume.";
        }
        catch (OperationCanceledException) { message.Text = "Cancelled. Rescan to continue."; }
        catch (Exception ex) { message.Text = ex is IOException ? ex.Message : "Could not finish. Check network and folder access, then rescan."; }
        finally
        {
            operation = null;
            browse.Enabled = refresh.Enabled = true;
            cancel.Enabled = false;
            if (closing) Close();
        }
    }
}
