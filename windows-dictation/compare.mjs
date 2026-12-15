// Run identical public clips through the actual worker. No microphone or user text.
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import assert from 'node:assert/strict';

for (const [language, hash] of [
  ['en', '7835bd6ffb54ce38a2a9bcde3905ba424faed94d50a474f21a9cbe9209b869df'],
  ['de', '5ced4640ec223bd9f59601722534acbb2f47087c71167529c513741a86cdae01']
]) {
  const response = await fetch('https://raw.githubusercontent.com/handy-computer/transcribe.cpp/fcdf11ce393741db1bf7a84c9d3b6d74c6684866/samples/fleurs-' + language + '.wav');
  assert.ok(response.ok);
  const wav = Buffer.from(await response.arrayBuffer());
  assert.equal(createHash('sha256').update(wav).digest('hex'), hash);
  const pcm = wav.subarray(wav.indexOf('data') + 8);
  const silence = Buffer.alloc(64000);
  for (const mode of [language, 'whisper-' + language]) {
    const result = spawnSync(process.execPath, ['worker.mjs', mode, '--benchmark'], {
      input: Buffer.concat([pcm, silence, pcm, silence, pcm, silence]), timeout: 120000
    });
    assert.equal(result.status, 0, result.stdout.toString());
    const events = result.stdout.toString().trim().split(/\r?\n/).map(JSON.parse);
    assert.ok(events[0].ready && events.at(-1).done);
    const times = events.filter(e => e.inferenceMs != null);
    const texts = events.filter(e => e.text).map(e => e.text);
    assert.ok(times.length >= 3 && texts.length >= 3);
    console.log(JSON.stringify({ mode, seconds: pcm.length / 32000, times, texts }));
  }
}
