import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';

const voice = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', `
  $ErrorActionPreference = 'Stop'
  Add-Type -AssemblyName System.Speech
  $s = New-Object System.Speech.Synthesis.SpeechSynthesizer
  $buf = New-Object System.IO.MemoryStream
  $format = [System.Speech.AudioFormat.SpeechAudioFormatInfo]::new(16000,16,1)
  $s.SetOutputToAudioStream($buf,$format)
  $s.Speak('The quick brown fox jumps over the lazy dog.')
  $s.Dispose()
  [Convert]::ToBase64String($buf.ToArray())
`], { encoding: 'utf8' });
assert.equal(voice.status, 0, voice.stderr);
const phrase = Buffer.from(voice.stdout.trim(), 'base64');
const silence = Buffer.alloc(64000);
function run(input, env = process.env, expected = 0) {
  const result = spawnSync(process.execPath, ['worker.mjs'], { input, env, timeout: 60000 });
  assert.equal(result.status, expected, result.stderr?.toString());
  return result.stdout.toString().trim().split(/\r?\n/).map(line => JSON.parse(line));
}
assert.ok(run(silence, { ...process.env, POCKETMIC_MODELS: 'missing-fixture' }, 1)[0].error);
assert.deepEqual(run(silence), [{ ready: true }, { done: true }]);
const events = run(Buffer.concat([silence, phrase, silence, phrase]));
console.log(events);
assert.equal(events.length, 4);
assert.ok(events[0].ready && events[3].done);
for (const e of events.slice(1, 3)) assert.match(e.text, /quick brown fox.*lazy dog/i);
console.log('PASS missing model, silence, pause, final flush');

if (process.argv.includes('--german')) {
  const { createHash } = await import('node:crypto');
  const response = await fetch('https://raw.githubusercontent.com/handy-computer/transcribe.cpp/fcdf11ce393741db1bf7a84c9d3b6d74c6684866/samples/fleurs-de.wav');
  assert.ok(response.ok);
  const wav = Buffer.from(await response.arrayBuffer());
  assert.equal(createHash('sha256').update(wav).digest('hex'),
    '5ced4640ec223bd9f59601722534acbb2f47087c71167529c513741a86cdae01');
  const source = wav.subarray(wav.indexOf('data') + 8);
  // Stress signal only. Resampling changes pitch as well as speed.
  const quiet = Buffer.alloc(Math.floor(source.length / 2 / 1.15) * 2);
  for (let i = 0; i < quiet.length / 2; i++)
    quiet.writeInt16LE(source.readInt16LE(Math.floor(i * 1.15) * 2) / 32, i * 2);
  const result = spawnSync(process.execPath, ['worker.mjs', 'de'], {
    input: Buffer.concat([source, silence, quiet]), timeout: 60000
  });
  assert.equal(result.status, 0);
  const messages = result.stdout.toString().trim().split(/\r?\n/).map(line => JSON.parse(line));
  assert.ok(messages.at(-1).done);
  const phrases = messages.filter(m => m.text);
  assert.equal(phrases.length, 2);
  for (const phrase of phrases) assert.match(phrase.text, /Wasser.*Dinosaurier.*gewachsen/i);
  console.log('PASS German FLEURS sample 1738, original and quiet sped-up audio');
}
