using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// Only a clean, fully drained session can return its model to this UI-owned slot.
internal sealed class WarmModel : IDisposable
{
    private Process? idle;
    private string? key;
    public Found? Speech { get; private set; }
    public Found? Detector { get; private set; }

    public bool Available(string mode, bool live) =>
        idle is { HasExited: false } && key == mode + live;

    public Process? Take(string mode, bool live)
    {
        if (!Available(mode, live)) { Dispose(); return null; }
        var process = idle;
        idle = null;
        return process;
    }

    public void Return(Process process, string mode, bool live, Found speech, string detector)
    {
        idle = process;
        key = mode + live;
        Speech = speech;
        Detector = new Found(detector, "Loaded");
    }

    public void Dispose()
    {
        if (idle == null) return;
        try { if (!idle.HasExited) idle.Kill(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        idle.Dispose();
        idle = null;
    }
}

// One capture path shared by the modern panel and the classic companion.
// The receiver's network thread and playback buffers never wait on recognition.
internal static class DictationCapture
{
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

    public static async Task Run(string directory, string mode, CancellationTokenSource owner,
        Found speech, string detector, Action<Action> ready, Action<string> append, Func<bool> stopping,
        Func<SpeechBuffer, Action>? connectPhone = null, Func<string, Task>? typePhrase = null,
        WarmModel? warm = null, Action<string>? preview = null, Action<int>? level = null)
    {
        var token = owner.Token;
#if POCKETMIC_DICTATION
        var node = Path.Combine(directory, "node.exe");
        if (!File.Exists(node) || !File.Exists(Path.Combine(directory, "worker.mjs")))
            throw new InvalidOperationException("Missing bundled node.exe or worker.mjs. Restore the receiver package.");
#else
        const string node = "node.exe";
#endif
        using var cable = connectPhone == null ? Cable() : null;
        using var input = cable == null ? null : new WasapiCapture(cable) { WaveFormat = new WaveFormat(16000, 16, 1) };
        bool live = preview != null;
        var process = warm?.Take(mode, live);
        if (process == null)
        {
            var args = $"worker.mjs {mode}" + (warm != null ? " --reuse" : "") + (live ? " --live" : "");
            process = new Process { StartInfo = new ProcessStartInfo(node, args)
            {
                WorkingDirectory = directory, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8
            }};
            process.StartInfo.Environment["POCKETMIC_SPEECH_FILE"] = speech.Path;
            process.StartInfo.Environment["POCKETMIC_VAD_FILE"] = detector;
            process.Start();
            process.BeginErrorReadLine();
        }
        bool reusable = false;
        void Terminate()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
        }
        using var registration = token.Register(Terminate);
        // Never block a WASAPI callback on inference or pipe backpressure.
        var queue = new SpeechBuffer();
        Action? disconnect = null;
        int captureLost = 0;
        if (input != null)
        {
            input.DataAvailable += (_, e) =>
            {
                if (queue.Overflowed) return;
                queue.Offer(e.Buffer.AsSpan(0, e.BytesRecorded));
                if (!queue.Overflowed) return;
                // Stop accepting new audio but let the worker finish already queued speech.
                owner.CancelAfter(TimeSpan.FromSeconds(60));
                try { input.StopRecording(); }
                catch (InvalidOperationException) { /* Already stopping. */ }
            };
            input.RecordingStopped += (_, e) =>
            {
                // Drain buffered speech even when the cable disappears mid-phrase.
                if (e.Exception != null) Interlocked.Exchange(ref captureLost, 1);
                queue.Complete();
            };
        }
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
                    owner.CancelAfter(Timeout.Infinite);
                    if (connectPhone != null)
                    {
                        disconnect = connectPhone(queue);
                        ready(disconnect);
                    }
                    else
                    {
                        input!.StartRecording();
                        ready(input.StopRecording);
                    }
                    writer = Task.Run(async () =>
                    {
                        try
                        {
                            await queue.Drain(process.StandardInput.BaseStream, token, warm != null, level);
                            if (warm == null) process.StandardInput.Close();
                        }
                        catch { Terminate(); throw; }
                    });
                }
                if (msg.TryGetProperty("preview", out var draft)) preview?.Invoke(draft.GetString() ?? "");
                if (msg.TryGetProperty("text", out var text))
                {
                    var phrase = text.GetString()!;
                    append(phrase);
                    if (typePhrase != null) await typePhrase(phrase);
                }
                if (msg.TryGetProperty("done", out _))
                {
                    if (queue.Overflowed)
                        throw new InvalidOperationException("Stopped · Audio backlog full. Later audio was missed. Try another model.");
                    if (connectPhone != null && !stopping())
                        throw new InvalidOperationException("Phone audio stopped. Start dictation again.");
                    if (Volatile.Read(ref captureLost) != 0 || !stopping())
                        throw new InvalidOperationException("CABLE Output disconnected. Check the audio device and start again.");
                    reusable = warm != null;
                    return;
                }
            }
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Speech worker stopped unexpectedly. Start to retry.");
        }
        finally
        {
            disconnect?.Invoke();
            queue.Complete();
            if (!reusable) Terminate();
            if (writer != null)
            {
                try { await writer; }
                catch when (token.IsCancellationRequested) { }
                // The read loop reports worker errors and unexpected EOF. A broken input pipe
                // during process teardown must not replace that diagnostic.
                catch (Exception error) when (error is IOException or ObjectDisposedException) { }
            }
            registration.Dispose();
            if (reusable && !token.IsCancellationRequested && !process.HasExited)
                warm!.Return(process, mode, live, speech, detector);
            else process.Dispose();
        }
    }
}
