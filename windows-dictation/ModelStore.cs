using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.VisualBasic.FileIO;

internal sealed record Pack(string Title, string Use, string Repo, string Revision, string FileName, long Bytes, string Hash)
{
    public string Size => $"{Bytes / 1e6:0.#} MB";
    public string Url => $"https://huggingface.co/handy-computer/{Repo}-gguf/resolve/{Revision}/{FileName}";
}

internal sealed record Found(string Path, string Source, bool Owned = false);

internal sealed class ModelStore(string home, string user, HttpClient http, Action<string> recycle)
{
    public static readonly Pack English = new("Parakeet Unified", "English · CPU",
        "parakeet-unified-en-0.6b", "843b1b175ace04f5a89d379c79e2518c0d065b25",
        "parakeet-unified-en-0.6b-Q8_0.gguf", 731357568, "4b50b6dd862bf6e346929aaf4f5eaacec003bfa3f56462d6c874b41ef2f38795");
    public static readonly Pack Whisper = new("Whisper Large v3 Turbo", "English and German · Vulkan GPU",
        "whisper-large-v3-turbo", "18ada752005f5fddef499256f9a458d0b37a203a",
        "whisper-large-v3-turbo-Q8_0.gguf", 886381728, "257aa7ec9121c22c167d5e2c49e3e76b4ba0e6e27ebc13074eba0a80f8190220");
    internal static readonly Pack T3Whisper = Whisper with
    {
        Revision = "5eaf945c7978e564bae5b28a5b1639dd93c2bfb1",
        Bytes = 886381760,
        Hash = "b2e30cc286bc9f3aba4db9099fc7403543497c05ce7100d0d83091ddfd25a183"
    };
    public static readonly Pack German = new("Parakeet PrimeLine", "German · CPU",
        "parakeet-primeline", "cf04224dee82c8ad7184e99562680f2926c82bf7",
        "parakeet-primeline-Q8_0.gguf", 739508640, "dbd1ec2985aea64d16550a0068ea9153c0bc01955bf2a5c18b74ca213546d3cd");
    public static readonly Pack Vad = new("Silero voice detection", "Shared by all dictation models",
        "silero-vad-v6.2", "a9b2d61c20ae4ddf3644edb34969e8185a485448",
        "silero-vad-v6.2-F32.gguf", 1241056, "0d871a800c420fdd5d1b17a3aea4296d1c39608f0ff4a9295eb76457eb1c88e6");
    public static readonly Pack[] All = [English, Whisper, German, Vad];
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(5) };
    public static ModelStore Default() => new(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "PocketMic", "Dictation"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Client,
        path => FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException));
    string Models => Path.Combine(home, "models");
    string Preference => Path.Combine(home, "search-folder.txt");
    string Target(Pack p) => Path.Combine(Models, p.FileName);
    public string? Custom => File.Exists(Preference) ? File.ReadAllText(Preference).Trim() : null;
    public void SetFolder(string path)
    {
        Directory.CreateDirectory(home);
        File.WriteAllText(Preference, path);
    }

    IEnumerable<Found> Candidates(Pack p)
    {
        yield return new(Target(p), "PocketMic", true);
        foreach (var folder in new[] { Custom, Environment.GetEnvironmentVariable("POCKETMIC_MODELS") })
            if (!string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder))
                yield return new(Path.Combine(folder, p.FileName), "Linked folder");
        yield return new(Path.Combine(user, ".t3", "userdata", "speech", "models", p.FileName), "T3 Code");
        yield return new(Path.Combine(user, "Downloads", p.FileName), "Downloads");
        var hf = Environment.GetEnvironmentVariable("HF_HOME") ?? Path.Combine(user, ".cache", "huggingface");
        var hub = Environment.GetEnvironmentVariable("HF_HUB_CACHE") ?? Path.Combine(hf, "hub");
        foreach (var author in new[] { "handy-computer", "voicetide" })
        {
            var repo = Path.Combine(hub, $"models--{author}--{p.Repo}-gguf");
            yield return new(Path.Combine(repo, "blobs", p.Hash), "Hugging Face");
            yield return new(Path.Combine(repo, "snapshots", p.Revision, p.FileName), "Hugging Face");
        }
    }

    // Discovery only. The worker independently hashes every file before loading.
    // Repair, installation and removal always verify the actual bytes.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Bytes, DateTime Stamp, string Hash)> verified = new();
    public static void ResetDiscovery() => verified.Clear();
    static async Task<bool> Matches(string file, Pack p, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info = new FileInfo(file);
        if (info.Length != p.Bytes) return false;
        var key = (info.Length, info.LastWriteTimeUtc, p.Hash);
        if (verified.TryGetValue(file, out var prior) && prior == key) return true;
        if (!await Valid(file, p, token)) return false;
        if (verified.Count >= 128) verified.Clear();
        verified[file] = key;
        return true;
    }

    public static async Task<bool> Valid(string file, Pack p, CancellationToken token)
    {
        using var stream = File.OpenRead(file);
        return stream.Length == p.Bytes && Convert.ToHexString(await SHA256.HashDataAsync(stream, token))
            .Equals(p.Hash, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<Found?> SharedWhisper(CancellationToken token)
    {
        var path = Path.Combine(user, ".t3", "userdata", "speech", "models", T3Whisper.FileName);
        try
        {
            if (File.Exists(path) && await Matches(path, T3Whisper, token))
                return new Found(path, "T3 Code");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    // The manager must still expose the owned fallback for removal.
    public async Task<Found?> ForDictation(Pack p, CancellationToken token)
    {
        if (p == Whisper && await SharedWhisper(token) is Found shared) return shared;
        return await Find(p, token);
    }

    public async Task<Found?> Find(Pack p, CancellationToken token)
    {
        foreach (var item in Candidates(p))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(item.Path)) continue;
                if (await Matches(item.Path, p, token)) return item;
                if (p == Whisper && !item.Owned && await Matches(item.Path, T3Whisper, token)) return item;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    void CheckFolder()
    {
        foreach (var dir in new[] { home, Models })
            if (Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked model storage is read-only.");
    }

    public async Task Remove(Pack p, CancellationToken token)
    {
        CheckFolder();
        var path = Target(p);
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) || !await Valid(path, p, token))
            throw new IOException("File changed. Nothing removed.");
        token.ThrowIfCancellationRequested();
        recycle(path);
    }

    public bool HasLocalCopy(Pack p) => File.Exists(Target(p));

    async Task CheckRepair(Pack p, CancellationToken token)
    {
        CheckFolder();
        var path = Target(p);
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) || await Valid(path, p, token))
            throw new IOException("Model changed or linked. Rescan before repairing.");
    }

    internal TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(90);

    public async Task Install(Pack p, IProgress<long> progress, CancellationToken token, bool repair = false)
    {
        CheckFolder();
        Directory.CreateDirectory(Models);
        var path = Target(p);
        if (repair) await CheckRepair(p, token);
        else if (File.Exists(path)) throw new IOException("A local copy exists. Rescan to check it.");
        // Resume only our own temporary file. Never overwrite another install or an external cache.
        var partial = path + ".pocketmic-part";
        if (File.Exists(partial) && File.GetAttributes(partial).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Unexpected linked download file.");
        using (var file = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                   FileShare.None, 131072, FileOptions.Asynchronous))
        {
            if (file.Length > p.Bytes) throw new IOException("Unexpected download size.");
            file.Position = file.Length;
            var buffer = new byte[131072];
            while (file.Position < p.Bytes)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, p.Url);
                if (file.Position > 0) request.Headers.Range = new RangeHeaderValue(file.Position, null);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.StatusCode == System.Net.HttpStatusCode.PartialContent)
                {
                    var range = response.Content.Headers.ContentRange;
                    if (range?.From != file.Position || range.Length != p.Bytes) throw new IOException("Unexpected download range.");
                }
                else if (file.Position != 0) file.SetLength(0);
                long before = file.Position;
                using var input = await response.Content.ReadAsStreamAsync(token);
                int count;
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
                while (true)
                {
                    stall.CancelAfter(StallTimeout);
                    count = await input.ReadAsync(buffer, stall.Token);
                    stall.CancelAfter(Timeout.InfiniteTimeSpan);
                    if (count == 0) break;
                    if (file.Position + count > p.Bytes) throw new IOException("Unexpected model size.");
                    await file.WriteAsync(buffer.AsMemory(0, count), token);
                    progress.Report(file.Position);
                }
                if (file.Position == before) throw new IOException("Download interrupted. Retry to resume.");
            }
        }
        if (!await Valid(partial, p, token))
        {
            File.Move(partial, partial + ".invalid-" + Guid.NewGuid().ToString("N"));
            throw new IOException("Checksum mismatch. Unverified download isolated.");
        }
        token.ThrowIfCancellationRequested();
        if (repair)
        {
            await CheckRepair(p, token);
            token.ThrowIfCancellationRequested();
            File.Replace(partial, path, path + ".backup-" + Guid.NewGuid().ToString("N"));
        }
        else File.Move(partial, path);
        verified.TryRemove(path, out _);
    }
}
