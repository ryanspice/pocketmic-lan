using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

// Capture delivers variable sized chunks. Limit outstanding audio by elapsed time,
// then close input normally so the recognizer can return its pending phrase.
internal sealed class SpeechBuffer
{
    internal const int Capacity = 15 * 16000 * sizeof(short);
    readonly Channel<byte[]> blocks = Channel.CreateUnbounded<byte[]>(
        new UnboundedChannelOptions { SingleReader = true });
    int queued;
    int overflow;

    public bool Overflowed => Volatile.Read(ref overflow) != 0;
    public void Complete(Exception? error = null) => blocks.Writer.TryComplete(error);

    public void Offer(ReadOnlySpan<byte> pcm)
    {
        if (pcm.IsEmpty || Overflowed) return;
        if (Interlocked.Add(ref queued, pcm.Length) > Capacity)
        {
            Interlocked.Add(ref queued, -pcm.Length);
            Interlocked.Exchange(ref overflow, 1);
            Complete();
            return;
        }
        if (!blocks.Writer.TryWrite(pcm.ToArray())) Interlocked.Add(ref queued, -pcm.Length);
    }

    public async Task Drain(Stream stream, CancellationToken token, bool framed = false, Action<int>? level = null)
    {
        await foreach (var block in blocks.Reader.ReadAllAsync(token))
        {
            if (level != null)
            {
                int peak = 0;
                for (int i = 0; i + 1 < block.Length; i += 8)
                    peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(block, i)));
                level(peak);
            }
            if (framed) await stream.WriteAsync(BitConverter.GetBytes(block.Length), token);
            await stream.WriteAsync(block, token);
            Interlocked.Add(ref queued, -block.Length);
        }
        if (framed) await stream.WriteAsync(new byte[4], token);
    }
}

internal static class RecognitionPreference
{
    public static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PocketMic", "Dictation", "recognition.txt");
    static readonly string[] Modes = ["en", "de", "whisper-en", "whisper-de"];
    public static string Mode(int index) => Modes[index];
    public static int Read(string file)
    {
        try
        {
            int choice = Array.IndexOf(Modes, File.ReadAllText(file).Trim());
            if (choice >= 0) return choice;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return 3;
    }

    public static bool Save(string file, int index)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Mode(index));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

// The receiver supplies one 10 ms block of signed little-endian mono PCM at a time.
// Low-pass before decimation. Mirrored history avoids wrapping in the inner loop.
internal sealed class PhoneSpeechInput(SpeechBuffer queue, Action onOverflow)
{
    const int Taps = 97;
    static readonly double[] weights = LowPass();
    readonly short[] history = new short[Taps * 2];
    int cursor;
    int closed;
    long lastFrame;

    public long LastFrame => Interlocked.Read(ref lastFrame);

    static double[] LowPass()
    {
        // Blackman-windowed sinc at 6.5 kHz, leaving a transition band below 8 kHz.
        var taps = new double[Taps];
        double sum = 0;
        for (int i = 0; i < Taps; i++)
        {
            int n = i - Taps / 2;
            double angle = 2 * Math.PI * i / (Taps - 1);
            const double cutoff = 6500d / 48000;
            double sinc = n == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * n) / (Math.PI * n);
            sum += taps[i] = sinc * (0.42 - 0.5 * Math.Cos(angle) + 0.08 * Math.Cos(2 * angle));
        }
        for (int i = 0; i < Taps; i++) taps[i] /= sum;
        return taps;
    }

    public void Receive(ReadOnlyMemory<byte> frame)
    {
        if (frame.Length != 960 || Volatile.Read(ref closed) != 0) return;
        Interlocked.Exchange(ref lastFrame, Environment.TickCount64);
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(frame.Span);
        Span<short> output = stackalloc short[160];
        for (int i = 0; i < samples.Length; i++)
        {
            history[cursor] = history[cursor + Taps] = samples[i];
            if (++cursor == Taps) cursor = 0;
            if (i % 3 != 2) continue;
            double value = 0;
            for (int j = 0; j < Taps; j++) value += history[cursor + j] * weights[j];
            output[i / 3] = (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);
        }
        queue.Offer(System.Runtime.InteropServices.MemoryMarshal.AsBytes(output));
        if (queue.Overflowed && Interlocked.Exchange(ref closed, 1) == 0) onOverflow();
    }

    public void Stop()
    {
        Interlocked.Exchange(ref closed, 1);
        queue.Complete();
    }
}

// Only complete utterances can be commands. Corrections never become commands.
internal readonly record struct SpeechEdit(string Remove, string Insert)
{
    public SpeechEdit Inverse => new(Insert, Remove);
}

internal sealed class SpeechComposer
{
    readonly Dictionary<string,string> vocabulary = new(StringComparer.OrdinalIgnoreCase);
    readonly Regex? substitutions;
    readonly Stack<SpeechEdit> changes = new();
    readonly bool commands;
    string session = "";
    string? expected;
    string previous = "";
    SpeechEdit? deletion;

    public SpeechComposer(string entries, bool commands)
    {
        this.commands = commands;
        foreach (var line in entries.Split('\n'))
        {
            var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts[0].Length > 0 && parts[^1].Length > 0) vocabulary[parts[0]] = parts[^1];
        }
        if (vocabulary.Count != 0)
            substitutions = new Regex(@"(?<![\p{L}\p{N}_])(?:" +
                string.Join("|", vocabulary.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) +
                @")(?![\p{L}\p{N}_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(80));
    }

    public string Correct(string text)
    {
        try { return substitutions?.Replace(text, m => vocabulary.GetValueOrDefault(m.Value, m.Value)) ?? text; }
        catch (RegexMatchTimeoutException) { return text; }
    }

    public SpeechEdit Apply(string phrase, string transcript, out string result)
    {
        result = transcript;
        // A manual edit or Clear breaks ownership of previously inserted words.
        if (expected != transcript) { previous = transcript; session = ""; changes.Clear(); deletion = null; }
        string command = commands ? phrase.Trim().TrimEnd('.',',','!','?',':',';').ToLowerInvariant() : "";
        string? mark = command switch
        {
            "comma" or "komma" => ",", "period" or "full stop" or "punkt" => ".",
            "question mark" or "fragezeichen" => "?", "exclamation mark" or "exclamation point" or "ausrufezeichen" => "!",
            "colon" or "doppelpunkt" => ":", "semicolon" or "semikolon" => ";",
            "new line" or "neue zeile" => "\r", "new paragraph" or "neuer absatz" => "\r\r",
            _ => null
        };
        bool undo = command is "undo" or "rückgängig";
        SpeechEdit edit;
        if (undo || command is "delete that" or "das löschen")
        {
            if (undo && deletion is SpeechEdit restore)
            {
                edit = restore;
                changes.Push(edit);
            }
            else
            {
                if (changes.Count == 0) return new("", "");
                edit = changes.Pop().Inverse;
            }
        }
        else if (mark != null)
        {
            bool replace = mark[0] != '\r' && session.Length > 0 && ".,;:!?".Contains(session[^1]);
            edit = new(replace ? session[^1..] : "", mark);
        }
        else
        {
            var words = Correct(phrase.Trim());
            if (words.Length == 0) return new("", "");
            string separator = session.Length == 0 || session.EndsWith('\r') || ".,;:!?)]}".Contains(words[0]) ? "" : " ";
            edit = new("", separator + words);
        }
        bool deleting = command is "delete that" or "das löschen";
        deletion = deleting ? edit.Inverse : null;
        if (!undo && !deleting) changes.Push(edit);
        session = session[..^edit.Remove.Length] + edit.Insert;
        var prefix = session.Length > 0 && previous.Length > 0 && !previous.EndsWith('\r') &&
            !previous.EndsWith('\n') ? "\r" : "";
        expected = result = previous + prefix + session;
        return edit;
    }
}
