(() => {
'use strict';
const $ = selector => document.querySelector(selector);
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const nf1 = new Intl.NumberFormat('en-CA', {minimumFractionDigits:1, maximumFractionDigits:1});
const version = $('#dlSub').getAttribute('data-default-version');
$('#heroCtaLbl').textContent = 'Download ' + version;

const motion = matchMedia('(prefers-reduced-motion: reduce)');
const hero = $('.hardware');
let scheduled = false;
function lift() {
  if (scheduled || motion.matches || scrollY > innerHeight * 1.5) return;
  scheduled = true;
  requestAnimationFrame(() => {
    hero.style.setProperty('--lift', -Math.min(scrollY * .075, 65) + 'px');
    scheduled = false;
  });
}
window.addEventListener('scroll', lift, {passive:true});
motion.addEventListener('change', lift);
lift();

const T = {
  standby:"Standby", live:"Local mic", sim:"Simulation",
  mic:"Use microphone", micStop:"Stop microphone", simB:"Simulate voice", simStop:"Stop simulation",
  mute:"Mute", unmute:"Unmute",
  noteIdle:"The sample waveform is illustrative. Start a simulation or choose your microphone.",
  noteLive:"Your microphone is on. Audio stays in this browser.",
  noteSim:"Simulated input. The animation and packet-rate readout are illustrative.",
  noteMuted:"LOCAL BROWSER DEMO MUTED — NO AUDIO IS SENT TO POCKETMIC.",
  noteNoApi:"Microphone input is unavailable. Try the simulation.",
  noteDenied:"Couldn’t open the microphone ({e}). You can still try the simulation.",
  pkts:"Frames", localOnly:"Browser only"
};
let permissionId = 0;
let inView = false;
const network = $('.network-demo');

var cvM = $('#txMeter'), cvL = $('#linkCv'), cvS = $('#rxScope');
var lamp = $('#lamp'), txStatus = $('#txStatus'), txTime = $('#txTime');
var conMode = $('#conMode'), liveChip = $('#liveChip'), dbRead = $('#dbRead');
var latRead = $('#latRead'), pktRead = $('#pktRead'), note = $('#demoNote');
var micBtn = $('#micBtn'), simBtn = $('#simBtn'), muteBtn = $('#muteBtn');
var gainEl = $('#gain');

var mode = 'idle', muted = false, t0 = 0, raf = null, last = 0;
var actx = null, analyser = null, stream = null, td = null, gUser = null, gMute = null;
var lastDb = -90, dispDb = -90, gainV = 1;
var sim = { t:0, amp:0, target:0, next:0, buf:[] };
var txHist = new Array(140).fill(0);
var link = { P:null, packets:[], acc:0, count:0, countT:1 };
var dims = new Map();
function refreshDemoUI(){
  micBtn.textContent = (mode === 'live') ? T.micStop : T.mic;
  micBtn.setAttribute('aria-pressed', String(mode === 'live'));
  simBtn.textContent = (mode === 'sim') ? T.simStop : T.simB;
  simBtn.setAttribute('aria-pressed', String(mode === 'sim'));
  muteBtn.disabled = (mode === 'idle');
  muteBtn.textContent = muted ? T.unmute : T.mute;
  muteBtn.setAttribute('aria-pressed', String(muted));
  var st = (mode === 'live') ? T.live : (mode === 'sim') ? T.sim : T.standby;
  conMode.textContent = st;
  txStatus.textContent = st;
  cvS.setAttribute('aria-label', mode === 'idle' ? 'Illustrative waveform' : st + ' waveform');
  lamp.classList.toggle('on', mode !== 'idle');
  liveChip.classList.toggle('off', mode === 'idle');
  // The packet illustration never measures the network.
  latRead.textContent = T.localOnly;
  if(mode === 'idle'){
    note.textContent = T.noteIdle;
    txTime.textContent = '00:00';
    dbRead.textContent = '— dBFS';
    pktRead.textContent = T.pkts + ' 0 /s';
  }else{
    note.textContent = muted ? T.noteMuted : (mode === 'live' ? T.noteLive : T.noteSim);
  }
}
function setMode(m){
  mode = m;
  muted = false; txHist.fill(0); link.count = 0; link.countT = 1;
  if(m !== 'idle'){ t0 = performance.now(); dispDb = -90; link.packets.length = 0; }
  refreshDemoUI();
  if(m === 'idle'){ drawIdle(); }
  ensureLoop();
}
function stopStream(){
  permissionId++;
  if(stream){ stream.getTracks().forEach(function(t){ t.stop(); }); stream = null; }
  if(actx){ actx.close().catch(function(){}); actx = null; analyser = null; td = null; gUser = null; gMute = null; }
}
function startLive(){
  const request = ++permissionId;
  if(!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia){
    stopAll();
    note.textContent = T.noteNoApi;
    return;
  }
  note.textContent = 'Waiting for microphone permission…';
  navigator.mediaDevices.getUserMedia({audio:{echoCancellation:false, noiseSuppression:false, autoGainControl:false}})
    .then(function(s){
      if(request !== permissionId || document.hidden || !inView){
        s.getTracks().forEach(track => track.stop());
        return;
      }
      muted = false;
      stream = s;
      for (const track of stream.getAudioTracks()) {
        track.addEventListener('ended', () => {
          if (stream === s) { stopAll(); note.textContent = 'Microphone disconnected.'; }
        }, {once:true});
      }
      var AC = window.AudioContext || window.webkitAudioContext;
      if(!AC){ stopAll(); note.textContent = T.noteNoApi; return; }
      actx = new AC();
      if(actx.state === 'suspended'){ actx.resume(); }
      analyser = actx.createAnalyser();
      analyser.fftSize = 1024;
      td = new Uint8Array(analyser.fftSize);
      gUser = actx.createGain(); gUser.gain.value = gainV;
      gMute = actx.createGain(); gMute.gain.value = muted ? 0 : 1;
      actx.createMediaStreamSource(s).connect(gUser);
      gUser.connect(gMute);
      gMute.connect(analyser);
      setMode('live');
      note.textContent = T.noteLive;
    })
    .catch(function(err){
      if (request !== permissionId) return;
      stopAll();
      note.textContent = T.noteDenied.replace('{e}', (err && err.name) || 'ERROR');
    });
}
function startSim(){
  stopStream();
  sim.t = 0; sim.amp = 0; sim.target = 0; sim.next = 0; sim.buf = [];
  setMode('sim');
  note.textContent = T.noteSim;
}
function stopAll(){ stopStream(); setMode('idle'); }

micBtn.addEventListener('click', function(){ (mode === 'live') ? stopAll() : startLive(); });
simBtn.addEventListener('click', function(){ (mode === 'sim') ? stopAll() : startSim(); });
muteBtn.addEventListener('click', function(){
  muted = !muted;
  if (muted) sim.buf.length = 0;
  if(gMute){ gMute.gain.value = muted ? 0 : 1; }
  muteBtn.textContent = muted ? T.unmute : T.mute;
  muteBtn.setAttribute('aria-pressed', String(muted));
  note.textContent = muted ? T.noteMuted : (mode === 'live' ? T.noteLive : T.noteSim);
});
gainEl.addEventListener('input', function(){
  gainV = (+gainEl.value) / 100;
  gainEl.nextElementSibling.value = gainEl.value + '%';
  if(gUser){ gUser.gain.value = gainV; }
});

function fit(cv){
  var r = cv.getBoundingClientRect();
  if(r.width < 4 || r.height < 4){ return; }
  var d = Math.min(2, devicePixelRatio || 1);
  cv.width = Math.round(r.width * d);
  cv.height = Math.round(r.height * d);
  var ctx = cv.getContext('2d');
  ctx.setTransform(d, 0, 0, d, 0, 0);
  dims.set(cv, { w:r.width, h:r.height, ctx:ctx });
  if(cv === cvL){ link.P = mkPath(r.width, r.height, r.height > r.width); }
}
function fitAll(){
  [cvM, cvL, cvS].forEach(fit);
  if(mode === 'idle'){ drawIdle(); }
}
var ro = new ResizeObserver(fitAll);
[cvM, cvL, cvS].forEach(function(c){ ro.observe(c); });

function mkPath(w, h, vert){
  return vert
    ? [{x:w*.55,y:2},{x:w*.02,y:h*.32},{x:w*.98,y:h*.68},{x:w*.45,y:h-2}]
    : [{x:2,y:h*.62},{x:w*.32,y:h*.05},{x:w*.68,y:h*.95},{x:w-2,y:h*.42}];
}
function pt(t){
  var P = link.P, u = 1 - t;
  return {
    x: u*u*u*P[0].x + 3*u*u*t*P[1].x + 3*u*t*t*P[2].x + t*t*t*P[3].x,
    y: u*u*u*P[0].y + 3*u*u*t*P[1].y + 3*u*t*t*P[2].y + t*t*t*P[3].y
  };
}
function currentLevel(){
  if(mode === 'live' && analyser){
    analyser.getByteTimeDomainData(td);
    var s = 0;
    for(var i = 0; i < td.length; i++){ var v = (td[i] - 128) / 128; s += v * v; }
    lastDb = clamp(20 * Math.log10(Math.sqrt(s / td.length) + 1e-7), -90, 0);
    return clamp((lastDb + 60) / 60, 0, 1);
  }
  if(mode === 'sim'){
    var m = muted ? 0 : 1, g = gainV, N = 512, s2 = 0;
    for(var j = 0; j < N; j++){
      sim.t += 1 / 6000;
      if(sim.t > sim.next){
        sim.target = Math.random() < .22 ? .04 : .3 + Math.random() * .7;
        sim.next = sim.t + .12 + Math.random() * .35;
      }
      sim.amp += (sim.target - sim.amp) * .08;
      var w = sim.amp * m * g * ( .62 * Math.sin(sim.t * Math.PI * 2 * 132)
        + .27 * Math.sin(sim.t * Math.PI * 2 * 264 + 1.7)
        + .16 * Math.sin(sim.t * Math.PI * 2 * 88 + .4)
        + .2 * (Math.random() * 2 - 1) );
      s2 += w * w;
      if((j & 63) === 0){ sim.buf.push(clamp(w, -1, 1)); if(sim.buf.length > 240){ sim.buf.shift(); } }
    }
    lastDb = clamp(20 * Math.log10(Math.sqrt(s2 / N) + 1e-7), -90, 0);
    return clamp((lastDb + 60) / 60, 0, 1);
  }
  lastDb = -90;
  return 0;
}
function drawTx(lvl){
  var d = dims.get(cvM);
  if(!d){ return; }
  var ctx = d.ctx, w = d.w, h = d.h;
  ctx.clearRect(0, 0, w, h);
  ctx.strokeStyle = 'rgba(241,239,226,.12)';
  ctx.lineWidth = 1;
  ctx.beginPath(); ctx.moveTo(0, h / 2 + .5); ctx.lineTo(w, h / 2 + .5); ctx.stroke();
  txHist.push(lvl); txHist.shift();
  var n = txHist.length, bw = w / n;
  for(var i = 0; i < n; i++){
    var v = txHist[i];
    var bh = Math.max(1, v * h * .92);
    ctx.fillStyle = v > .02 ? 'rgba(80,137,255,' + (.35 + v * .65).toFixed(2) + ')' : 'rgba(241,239,226,.14)';
    ctx.fillRect(i * bw, (h - bh) / 2, Math.max(1, bw * .66), bh);
  }
}
function drawLink(dt, lvl){
  var d = dims.get(cvL);
  if(!network.open || !d || !link.P){ return; }
  var ctx = d.ctx;
  ctx.clearRect(0, 0, d.w, d.h);
  ctx.strokeStyle = 'rgba(241,239,226,.18)';
  ctx.lineWidth = 1;
  ctx.setLineDash([4, 6]);
  ctx.beginPath();
  ctx.moveTo(link.P[0].x, link.P[0].y);
  ctx.bezierCurveTo(link.P[1].x, link.P[1].y, link.P[2].x, link.P[2].y, link.P[3].x, link.P[3].y);
  ctx.stroke();
  ctx.setLineDash([]);
  if(mode === 'idle'){ return; }
  var rate = 8 + lvl * 44;
  link.acc += dt * rate;
  while(link.acc >= 1){
    link.acc--;
    link.packets.push({ t:0, sp:.55 + Math.random() * .3 });
    link.count++;
  }
  for(var i = link.packets.length - 1; i >= 0; i--){
    var p = link.packets[i];
    p.t += p.sp * dt;
    if(p.t >= 1){ link.packets.splice(i, 1); continue; }
    var a = pt(p.t);
    ctx.fillStyle = 'rgba(80,137,255,.28)';
    ctx.beginPath(); ctx.arc(a.x, a.y, 4.4, 0, 7); ctx.fill();
    ctx.fillStyle = '#79e7ff';
    ctx.beginPath(); ctx.arc(a.x, a.y, 2.2, 0, 7); ctx.fill();
  }
}
// The idle illustration is a static sheet of phase-shifted curves.
// Once started, render the selected input against its recent level history.
function drawRx(){
  const d = dims.get(cvS);
  if(!d) return;
  const {w, h, ctx} = d;
  ctx.clearRect(0, 0, w, h);
  const colour = ctx.createLinearGradient(0, 0, w, 0);
  colour.addColorStop(0, '#2175ff11');
  colour.addColorStop(.15, '#389aff');
  colour.addColorStop(.33, '#71fbff');
  colour.addColorStop(.56, '#5380ff');
  colour.addColorStop(.78, '#d399ff');
  colour.addColorStop(1, '#7e5fff22');
  ctx.strokeStyle = colour;
  ctx.lineJoin = 'round';
  if(mode === 'idle'){
    for(let band = 0; band <= 28; band++){
      const k = band/28;
      ctx.beginPath();
      for(let x = 0; x <= w; x += 1.5){
        const u = x/w;
        const envelope = Math.sin(u * Math.PI) ** 1.5;
        const y = Math.sin(26*u + 3*k) * .73 + Math.cos(11*u - k * 4) * .27;
        ctx.lineTo(x, h * (.5 + .46 * envelope * y));
      }
      ctx.globalAlpha = band % 7 ? .43 : .95;
      ctx.lineWidth = band % 7 ? 1 : 2;
      ctx.stroke();
    }
    ctx.globalAlpha = 1;
    return;
  }
  const data = mode === 'live' ? td : sim.buf;
  if(!data?.length) return;
  ctx.beginPath();
  const step = Math.max(1, Math.floor(data.length/w));
  for(let i = 0; i < data.length; i += step){
    const v = mode === 'live' ? (data[i]-128)/128 : data[i];
    ctx.lineTo(i * w/(data.length-1), h*(.5 - .44 * v));
  }
  ctx.lineWidth = 2;
  ctx.stroke();
}
function drawIdle(){ drawTx(0); drawLink(0, 0); drawRx(); }
function ensureLoop(){
  if(inView && mode !== 'idle' && raf == null){
    last = performance.now();
    raf = requestAnimationFrame(tick);
  }
}
function tick(now){
  raf = null;
  if (!inView || mode === 'idle') return;
  if (now - last < (motion.matches ? 130 : 30)){ raf = requestAnimationFrame(tick); return; }
  var dt = Math.min(.15, Math.max(0, (now - last) / 1000));
  last = now;
  var lvl = currentLevel();
  dispDb += (lastDb - dispDb) * .18;
  if(mode !== 'idle'){
    var el = (now - t0) / 1000;
    var mm = String(Math.floor(el / 60)).padStart(2, '0');
    var ss = String(Math.floor(el % 60)).padStart(2, '0');
    txTime.textContent = mm + ':' + ss;
    dbRead.textContent = nf1.format(clamp(dispDb, -90, 0)) + ' dBFS';
    link.countT -= dt;
    if(link.countT <= 0){
      pktRead.textContent = T.pkts + ' ' + link.count + ' /s';
      link.count = 0;
      link.countT = 1;
    }
  }
  drawTx(lvl);
  drawLink(dt, lvl);
  drawRx();
  if(mode !== 'idle'){ raf = requestAnimationFrame(tick); }
}
// Don't keep an invisible microphone running. A simulation may pause and resume.
new IntersectionObserver(entries => {
  inView = entries[entries.length - 1].isIntersecting;
  if (inView) ensureLoop();
  else if (mode !== 'sim') stopAll();
  else permissionId++;
}).observe($('#console'));
document.addEventListener('visibilitychange', () => {
  if(document.hidden) stopAll();
});
window.addEventListener('pagehide', stopAll);
$('.listen').addEventListener('click', event => {
  if (!event.metaKey && !event.ctrlKey && !event.shiftKey) startSim();
});
network.addEventListener('toggle', fitAll);
refreshDemoUI();
fitAll();
})();
