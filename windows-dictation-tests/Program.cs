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
