import { TranscribeModel } from 'transcribe-cpp';
import { createReadStream } from 'node:fs';
import { createHash } from 'node:crypto';
import { homedir } from 'node:os';
import { join } from 'node:path';

const root = process.env.POCKETMIC_MODELS || join(homedir(), '.t3', 'userdata', 'speech', 'models');
const send = data => console.log(JSON.stringify(data));

async function verified(name, digest, directory = root) {
  const selected = name.startsWith('silero-') ? process.env.POCKETMIC_VAD_FILE : process.env.POCKETMIC_SPEECH_FILE;
  const path = selected || join(directory, name + '.gguf');
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(path)) hash.update(chunk);
  const actual = hash.digest('hex');
  const t3Whisper = name === 'whisper-large-v3-turbo-Q8_0' &&
    actual === 'b2e30cc286bc9f3aba4db9099fc7403543497c05ce7100d0d83091ddfd25a183';
  if (actual !== digest && !t3Whisper) throw Error('Unexpected model');
  return path;
}

async function main() {
  const mode = process.argv[2] || 'en';
  const whisper = mode === 'whisper-de' || mode === 'whisper-en';
  const german = mode === 'de' || mode === 'whisper-de';
  const local = join(process.env.LOCALAPPDATA, 'PocketMic', 'Dictation', 'models');
  const speech = whisper
    ? await verified('whisper-large-v3-turbo-Q8_0',
      '257aa7ec9121c22c167d5e2c49e3e76b4ba0e6e27ebc13074eba0a80f8190220', local)
    : german
    ? await verified('parakeet-primeline-Q8_0',
      'dbd1ec2985aea64d16550a0068ea9153c0bc01955bf2a5c18b74ca213546d3cd',
      local)
    : await verified('parakeet-unified-en-0.6b-Q8_0',
      '4b50b6dd862bf6e346929aaf4f5eaacec003bfa3f56462d6c874b41ef2f38795');
  const detector = await verified('silero-vad-v6.2-F32',
    '0d871a800c420fdd5d1b17a3aea4296d1c39608f0ff4a9295eb76457eb1c88e6');
  const backend = whisper ? 'vulkan' : 'cpu';
  const model = await TranscribeModel.load(speech, { backend });
  const silero = await TranscribeModel.load(detector, { backend: 'cpu' });
  const asr = model.createSession({ nThreads: 3 });
  const vad = silero.createVadSession({ nThreads: 1 });
  const options = german ? { language: 'de' } : whisper ? { language: 'en' } : {};
  // First-use Vulkan shader compilation can exceed the live audio queue.
  // Warm up with synthetic silence before Windows starts capturing.
  if (whisper) await asr.run(new Float32Array(16000), options);
  send({ ready: true });

  // 32 ms Silero frames. Preserve more surrounding context in German.
  const lead = german ? 18 : 10;
  const pause = german ? 44 : 20;
  const limit = whisper && german ? 900 : german ? 1000 : 625;
  let frames = [], voiced = 0, quiet = 0;
  async function finish() {
    if (voiced >= 3) {
      const pcm = new Float32Array(frames.length * 512);
      frames.forEach((frame, i) => pcm.set(frame, i * 512));
      const start = performance.now();
      const { text } = await asr.run(pcm, options);
      if (process.argv.includes('--benchmark'))
        send({ inferenceMs: Math.round(performance.now() - start), samples: pcm.length });
      if (text.trim()) send({ text: text.trim() });
    }
    frames = [];
    voiced = quiet = 0;
  }

  async function feed(bytes) {
    const pcm = new Float32Array(512);
    for (let i = 0; i < 512; i++) pcm[i] = bytes.readInt16LE(i * 2) / 32768;
    const { probs } = await vad.streamFeed(pcm);
    frames.push(pcm);
    if (probs.some(p => p >= (german && voiced ? 0.35 : 0.5))) {
      voiced++;
      quiet = 0;
    } else if (voiced) quiet++;
    else if (frames.length > lead) frames.shift();
    if (quiet >= pause || frames.length >= limit) await finish();
  }

  let rest = Buffer.alloc(0);
  for await (const data of process.stdin) {
    const bytes = Buffer.concat([rest, data]);
    let offset = 0;
    for (; offset + 1024 <= bytes.length; offset += 1024)
      await feed(bytes.subarray(offset, offset + 1024));
    rest = bytes.subarray(offset);
  }
  if (rest.length) {
    const last = Buffer.alloc(1024);
    rest.copy(last);
    await feed(last);
  }
  await finish();
  vad.dispose();
  asr.dispose();
  silero.dispose();
  model.dispose();
  send({ done: true });
}

main().catch(error => {
  // Never print paths, transcripts or native exception details into logs.
  send({ error: error.code === 'ENOENT' || error.message === 'Unexpected model'
    ? 'Model missing or changed. Check POCKETMIC_MODELS.'
    : process.argv[2]?.startsWith('whisper-')
      ? 'Whisper failed. Check Vulkan or select Parakeet for CPU dictation.'
      : 'Speech engine failed. Check the runtime and retry.' });
  process.exit(1);
});
