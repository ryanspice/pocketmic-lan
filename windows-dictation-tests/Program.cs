using System.Net;
using System.Security.Cryptography;

static void Check(bool ok, string test)
{
    if (!ok) throw new Exception(test);
    Console.WriteLine("PASS " + test);
}
static async Task Reject(Func<Task> action)
{
    try { await action(); }
    catch (IOException) { return; }
    throw new Exception("Expected file operation to be rejected");
}
var dir = Directory.CreateDirectory(Path.GetFullPath(Path.Combine(".ai", "evidence", "dictation",
    "store-" + Guid.NewGuid().ToString("N")))).FullName;
var choicePath = Path.Combine(dir, "mode.txt");
Check(RecognitionPreference.Read(choicePath) == 3, "German Whisper first run");
for (int i = 0; i < 4; i++)
    Check(RecognitionPreference.Save(choicePath, i) && RecognitionPreference.Read(choicePath) == i, $"restore model {i}");
File.WriteAllText(choicePath, "unknown");
Check(RecognitionPreference.Read(choicePath) == 3, "invalid preference fallback");

async Task<double> PhoneTone(int hz)
{
    var queue = new SpeechBuffer();
    var direct = new PhoneSpeechInput(queue, () => throw new Exception("unexpected overflow"));
    var frame = new byte[960];
    direct.Receive(new byte[959]);
    Check(direct.LastFrame == 0, "ignore incomplete phone packet");
    for (int packet = 0; packet < 100; packet++)
    {
        for (int i = 0; i < 480; i++)
            BitConverter.TryWriteBytes(frame.AsSpan(i * 2), (short)(12000 * Math.Sin(2 * Math.PI * hz * (480 * packet + i) / 48000)));
        direct.Receive(frame);
        Array.Clear(frame);
    }
    direct.Stop();
    direct.Receive(frame);
    using var output = new MemoryStream();
    await queue.Drain(output, CancellationToken.None);
    Check(output.Length == 32000, "one second at 16 kHz, no audio after Stop");
    var bytes = output.ToArray();
    return Math.Sqrt(Enumerable.Range(160, 15840).Average(i => Math.Pow(BitConverter.ToInt16(bytes, i * 2), 2)));
}
Check(await PhoneTone(997) is > 8400 and < 8550, "speech band preserved across packet boundaries");
Check(await PhoneTone(10500) < 5, "reject frequencies above speech Nyquist limit");
var full = new SpeechBuffer();
int overflowCount = 0;
var phone = new PhoneSpeechInput(full, () => overflowCount++);
for (int i = 0; i < 1510; i++) phone.Receive(new byte[960]);
Check(full.Overflowed && overflowCount == 1, "phone overflow requests a single graceful stop");

var composer = new SpeechComposer("pocket mike = PocketMic\nWinUI\nfoo = undo", true);
string transcript = "";
string Say(string words) { composer.Apply(words, transcript, out transcript); return transcript; }
Check(Say("Pocket Mike.") == "PocketMic.", "custom spelling");
Check(Say("Comma.") == "PocketMic," && Say("winui") == "PocketMic, WinUI", "punctuation and casing");
Check(Say("Delete that!") == "PocketMic," && Say("Undo.") == "PocketMic, WinUI", "undo deletion");
Check(Say("New paragraph.") == "PocketMic, WinUI\r\r" && Say("foo") == "PocketMic, WinUI\r\rundo", "paragraph and literal replacement");
transcript = "manual";
Check(Say("Undo") == "manual", "do not undo manual edits");
Check(Say("please delete that") == "manual\rplease delete that", "ignore embedded commands");
Check(Say("undo") == "manual", "undo removes only the session separator");
Say("first"); Say("second"); Say("delete that");
Check(Say("delete that") == "manual", "repeated deletion never restores words");
Check(Say("undo") == "manual\rfirst", "undo most recent deletion");
Check(Say("neuer Absatz.") == "manual\rfirst\r\r", "German paragraph command");
var literal = new SpeechComposer("", false);
Check(literal.Apply("undo", "", out _).Insert == "undo", "commands disabled");
var framed = new SpeechBuffer();
framed.Offer(new byte[]{1,2}); framed.Complete();
using var framedResult = new MemoryStream();
await framed.Drain(framedResult, default, true);
Check(framedResult.ToArray().SequenceEqual(new byte[]{2,0,0,0,1,2,0,0,0,0}), "reusable worker boundary");

var buffer = new SpeechBuffer();
var samples = new byte[320];
for (int i = 0; i < SpeechBuffer.Capacity / samples.Length; i++)
{
    samples[0] = (byte)i;
    buffer.Offer(samples);
}
Check(!buffer.Overflowed, "15 seconds of short WASAPI chunks fit");
buffer.Offer(samples);
buffer.Offer(samples);
Check(buffer.Overflowed, "overflow stops accepting capture");
using var sink = new MemoryStream();
await buffer.Drain(sink, CancellationToken.None);
Check(sink.Length == SpeechBuffer.Capacity && sink.GetBuffer()[320] == 1, "overflow drains pending audio intact");
Environment.SetEnvironmentVariable("POCKETMIC_MODELS", null);
Environment.SetEnvironmentVariable("HF_HUB_CACHE", Path.Combine(dir, "hub"));
var data = "a small deterministic model fixture"u8.ToArray();
var pack = ModelStore.English with { FileName = "fixture.gguf", Bytes = data.Length,
    Hash = Convert.ToHexString(SHA256.HashData(data)) };
var cached = Directory.CreateDirectory(Path.Combine(dir, ".t3", "userdata", "speech", "models")).FullName;
var file = Path.Combine(cached, pack.FileName);
var target = Path.Combine(dir, "models", pack.FileName);
var handler = new Fixture(data);
using var client = new HttpClient(handler);
string? recycled = null;
var store = new ModelStore(dir, dir, client, path => recycled = path);
var token = CancellationToken.None;
var progress = new Progress<long>();
Check(await store.Find(pack, token) == null && handler.Count == 0, "offline empty discovery");
File.WriteAllBytes(file, data);
Check(await store.Find(pack, token) is { Owned: false, Source: "T3 Code" }, "shared T3 file");
Directory.CreateDirectory(Path.Combine(dir, "models"));
await Reject(() => store.Remove(pack, token));
Check(recycled == null && File.Exists(file), "external removal blocked");
var linked = Directory.CreateDirectory(Path.Combine(dir, "custom")).FullName;
File.WriteAllBytes(Path.Combine(linked, pack.FileName), data);
store.SetFolder(linked);
Check(await store.Find(pack, token) is { Owned: false, Source: "Linked folder" }, "custom folder");
store.SetFolder("");
Check(await store.Find(pack, token) is { Source: "T3 Code" }, "unlink retains files");
File.WriteAllBytes(target, new byte[data.Length]);
await Reject(() => store.Remove(pack, token));
await Reject(() => store.Install(pack, progress, token));
Check(recycled == null && (await store.Find(pack, token))?.Path == file, "invalid local copy protected and skipped");
await Reject(() => store.Install(pack with { Hash = new string('1', 64) }, progress, token, repair: true));
Check(File.ReadAllBytes(target).SequenceEqual(new byte[data.Length]), "failed repair retains original");
await store.Install(pack, progress, token, repair: true);
Check(File.ReadAllBytes(Directory.GetFiles(Path.GetDirectoryName(target)!, "fixture.gguf.backup-*").Single())
    .SequenceEqual(new byte[data.Length]) && File.ReadAllBytes(target).SequenceEqual(data), "verified repair preserves backup");
await Reject(() => store.Install(pack, progress, token, repair: true));
Check((await store.Find(pack, token))?.Owned == true && (await store.Find(pack, token))?.Owned == true, "repeat discovery");
File.WriteAllBytes(target, new byte[data.Length]);
File.SetLastWriteTimeUtc(target, DateTime.UtcNow.AddSeconds(-30));
Check((await store.Find(pack, token))?.Path == file, "same-size change invalidates cached discovery");
using var stalledClient = new HttpClient(new Stalled());
var slow = new ModelStore(dir, dir, stalledClient, _ => throw new Exception()) { StallTimeout = TimeSpan.FromMilliseconds(100) };
var stuck = pack with { FileName = "stuck.gguf" };
try { await slow.Install(stuck, progress, token); throw new Exception("Expected timeout"); }
catch (OperationCanceledException) { Check(!token.IsCancellationRequested && !slow.HasLocalCopy(stuck), "stalled download distinct from user cancel"); }
var install = pack with { FileName = "resume.gguf" };
var path = Path.Combine(dir, "models", install.FileName);
File.WriteAllBytes(path + ".pocketmic-part", data[..5]);
try { await store.Install(install, progress, new CancellationToken(true)); }
catch (OperationCanceledException) { }
Check(!File.Exists(path), "cancel never publishes");
await store.Install(install, progress, token);
Check(handler.Offset == 5 && await store.Find(install, token) is { Owned: true }, "range resume and hash verification");
await store.Remove(install, token);
Check(recycled == path, "only verified managed copy sent to simulated recycle bin");
var damaged = pack with { FileName = "damaged.gguf", Hash = new string('0', 64) };
await Reject(() => store.Install(damaged, progress, token));
Check(!File.Exists(Path.Combine(dir, "models", damaged.FileName)), "bad hash rejected");

if (args.Contains("--shared-whisper"))
{
    var current = ModelStore.Default();
    var preferred = await current.ForDictation(ModelStore.Whisper, token);
    Check(preferred is { Source: "T3 Code", Owned: false }, "T3 Whisper selected for dictation");
    var owned = await current.Find(ModelStore.Whisper, token);
    Check(owned is { Owned: true } && owned.Path != preferred!.Path, "manager retains independent local copy");
    var isolated = new ModelStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PocketMic", "Dictation"), dir, client, _ => throw new Exception());
    Check(await isolated.ForDictation(ModelStore.Whisper, token) == owned, "owned fallback without T3");
}
if (args.Contains("--online"))
{
    using var live = new HttpClient();
    var test = new ModelStore(dir, dir, live, _ => throw new Exception());
    await test.Install(ModelStore.Vad, progress, token);
    Check(await test.Find(ModelStore.Vad, token) is { Owned: true }, "pinned Silero download in isolated directory");
}

sealed class Fixture(byte[] bytes) : HttpMessageHandler
{
    public int Count;
    public int Offset;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Count++;
        Offset = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
        var result = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes[Offset..]) };
        result.Content.Headers.ContentRange = new(Offset, bytes.Length - 1, bytes.Length);
        return Task.FromResult(result);
    }
}

sealed class Stalled : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Blocked()) });
}
sealed class Blocked : MemoryStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }
}
