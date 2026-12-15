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
  mic:"Use microphone", micStop:"Stop microphone", simB:"Try a sample", simStop:"Stop simulation",
  mute:"Mute", unmute:"Unmute",
  noteIdle:"Choose Use microphone, then speak. A taller wave means a stronger signal.",
  noteLive:"Your microphone is on. Audio stays in this browser.",
  noteSim:"Sample playing. The animation and packet-rate readout are illustrative.",
  noteMuted:"LOCAL BROWSER DEMO MUTED — NO AUDIO IS SENT TO POCKETMIC.",
  noteNoApi:"Microphone input is unavailable. Try the simulation.",
  noteDenied:"Couldn’t open the microphone ({e}). You can still try the simulation.",
  pkts:"Frames", localOnly:"Browser only"
};
let permissionId = 0;
const visible = {phone:false, lab:false};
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
// The two views share one audio graph. The handset is a demonstration,
// never a connection to a real PC, even when the user chooses local input.
const phone = $('#phone-demo');
const phoneStart = $('#phone-start');
const phoneInput = $('#phone-level');
const phoneStatus = $('#phone-status');
const phoneDetail = $('#phone-detail');
const phoneTime = $('#phone-clock');
const phoneCanvas = $('#phone-wave');
const sampleTab = $('#phone-sample');
const localTab = $('#phone-local');
const tryButton = $('.listen');
const phoneHistory = new Float32Array(41);
const brush = phoneCanvas.getContext('2d');
const tint = brush.createLinearGradient(0, 0, phoneCanvas.width, 0);
tint.addColorStop(0, '#70ffda');
tint.addColorStop(.5, '#58cfff');
tint.addColorStop(1, '#a297ff');
let phoneLocal = false;
let phase = '';
let surface = 'lab';
let pending = false;
let lastBar = 0;

function drawPhone(level, now) {
  const {width, height} = phoneCanvas;
  const pitch = width / phoneHistory.length;
  if (surface !== 'phone' || mode === 'idle') {
    // A static preview before Start. No microphone is opened here.
    for (let i = 0; i < phoneHistory.length; i++) {
      const x = i / phoneHistory.length;
      phoneHistory[i] = (.22 + .78 * Math.sin(i * .54) ** 2) *
        (.12 + .78 * Math.exp(-((x - .42) ** 2) * 25) + .44 * Math.exp(-((x - .8) ** 2) * 160));
    }
  } else {
    if (now - lastBar < 50) return;
    lastBar = now;
    phoneHistory.copyWithin(0, 1);
    phoneHistory[phoneHistory.length - 1] = level;
  }
  brush.clearRect(0, 0, width, height);
  brush.strokeStyle = tint;
  brush.lineWidth = pitch * .6;
  brush.lineCap = 'round';
  brush.beginPath();
  for (let i = 0; i < phoneHistory.length; i++) {
    const x = pitch * (i + .5);
    const size = Math.max(.002, phoneHistory[i]) * height * .47;
    brush.moveTo(x, height / 2 - size);
    brush.lineTo(x, height / 2 + size);
  }
  brush.stroke();
}

function showPhone(message) {
  const active = surface === 'phone' && (mode !== 'idle' || pending);
  phone.toggleAttribute('data-active', active);
  tryButton.toggleAttribute('data-playing', active);
  phoneStart.setAttribute('aria-pressed', String(active));
  phoneStart.querySelector('span').textContent = active ? (pending ? 'Cancel' : 'Stop') : (phoneLocal ? 'Use mic' : 'Start');
  tryButton.querySelector('span').textContent = active ? (pending ? 'Cancel' : 'Stop demo') : 'Try the demo';
  sampleTab.setAttribute('aria-pressed', String(!phoneLocal));
  localTab.setAttribute('aria-pressed', String(phoneLocal));
  phase = '';
  phoneTime.textContent = '00:00';
  phoneStatus.textContent = message || (active ? (pending ? 'Allow microphone' : phoneLocal ? 'Mic on · Local only' : 'Connecting…')
    : phoneLocal ? 'Mic off' : 'Demo PC · Ready');
  phoneDetail.textContent = phoneLocal ? 'Audio stays here' : 'Simulated audio';
  if (active && !pending) {
    phoneHistory.fill(0);
    lastBar = 0;
  } else {
    drawPhone(0, 0);
  }
}

function phoneFrame(now, seconds, time, level) {
  if (phoneTime.textContent !== time) phoneTime.textContent = time;
  if (mode === 'sim') {
    const next = seconds < .45 ? 'Connecting…' : seconds < 1 ? 'Sending…' : 'Demo PC · Live';
    if (phase !== next) {
      phase = next;
      phoneStatus.textContent = phase;
    }
    if (seconds < .45) level = 0;
  }
  const reading = mode === 'sim' ? Math.max(0, Math.floor((seconds - .45) * 100)) + ' demo packets'
    : nf1.format(dispDb) + ' dBFS';
  if (phoneDetail.textContent !== reading) phoneDetail.textContent = reading;
  drawPhone(mode === 'sim' ? level ** 3 : level, now);
}

function chooseInput(local) {
  if (phoneLocal === local) return;
  if (surface === 'phone') stopAll();
  phoneLocal = local;
  showPhone();
}
sampleTab.addEventListener('click', () => chooseInput(false));
localTab.addEventListener('click', () => chooseInput(true));
phoneStart.addEventListener('click', () => {
  if (surface === 'phone' && (pending || mode !== 'idle')) stopAll();
  else if (phoneLocal) startLive('phone');
  else startSim('phone');
});
tryButton.addEventListener('click', () => {
  if (surface === 'phone' && (pending || mode !== 'idle')) {
    stopAll();
    return;
  }
  chooseInput(false);
  phone.scrollIntoView({block:'nearest', behavior:motion.matches ? 'instant' : 'smooth'});
  startSim('phone');
});
phoneInput.addEventListener('input', () => {
  const value = (+phoneInput.value / 10).toFixed(1) + '×';
  phoneInput.previousElementSibling.value = value;
  phoneInput.setAttribute('aria-valuetext', value);
  if (surface === 'phone') applyGain();
});
function applyGain() {
  gainV = surface === 'phone' ? +phoneInput.value / 10 : +gainEl.value / 100;
  if (gUser) gUser.gain.value = gainV;
}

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
  pending = false;
  mode = m;
  muted = false;
  txHist.fill(0);
  link.count = 0;
  link.countT = 1;
  if(m !== 'idle'){
    t0 = performance.now();
    dispDb = -90;
    link.packets.length = 0;
  }
  if(surface === 'phone') showPhone();
  else {
    refreshDemoUI();
    if(m === 'idle') drawIdle();
  }
  ensureLoop();
}
function stopAll(){
  permissionId++;
  if(raf !== null) { cancelAnimationFrame(raf); raf = null; }
  if(stream){ stream.getTracks().forEach(track => track.stop()); stream = null; }
  if(actx){ actx.close().catch(() => {}); actx = analyser = td = gUser = gMute = null; }
  setMode('idle');
}
function prepare(target){
  stopAll();
  surface = target;
  applyGain();
}
function reportFailure(reason, short){
  stopAll();
  if (surface === 'phone') showPhone(short);
  else note.textContent = reason;
}
async function startLive(target){
  prepare(target);
  const request = permissionId;
  const AC = window.AudioContext || window.webkitAudioContext;
  if (!navigator.mediaDevices?.getUserMedia || !AC) {
    reportFailure(T.noteNoApi, 'Mic unavailable');
    return;
  }
  pending = true;
  if (target === 'phone') showPhone();
  else {
    micBtn.textContent = 'Cancel';
    note.textContent = 'Waiting for microphone permission…';
  }
  try {
    const input = await navigator.mediaDevices.getUserMedia({
      audio:{echoCancellation:false, noiseSuppression:false, autoGainControl:false}
    });
    if (request !== permissionId || document.hidden || !visible[target]){
      input.getTracks().forEach(track => track.stop());
      if (request === permissionId) stopAll();
      return;
    }
    stream = input;
    for (const track of input.getAudioTracks()) {
      track.addEventListener('ended', () => {
        if (stream === input) reportFailure('Microphone disconnected.', 'Mic disconnected');
      }, {once:true});
    }
    actx = new AC();
    if (actx.state === 'suspended') await actx.resume();
    if (request !== permissionId) return;
    analyser = actx.createAnalyser();
    analyser.fftSize = 1024;
    td = new Uint8Array(analyser.fftSize);
    gUser = actx.createGain();
    gUser.gain.value = gainV;
    gMute = actx.createGain();
    actx.createMediaStreamSource(input).connect(gUser).connect(gMute).connect(analyser);
    setMode('live');
  } catch(err) {
    if (request === permissionId) reportFailure(T.noteDenied.replace('{e}', err.name),
      err.name === 'NotAllowedError' ? 'Mic blocked' : 'Mic unavailable');
  }
}
function startSim(target){
  prepare(target);
  sim.t = 0; sim.amp = 0; sim.target = 0; sim.next = 0; sim.buf = [];
  setMode('sim');
}
micBtn.addEventListener('click', () => {
  if (surface === 'lab' && (pending || mode === 'live')) stopAll();
  else startLive('lab');
});
simBtn.addEventListener('click', () => {
  if (surface === 'lab' && mode === 'sim') stopAll();
  else startSim('lab');
});
muteBtn.addEventListener('click', function(){
  muted = !muted;
  if (muted) sim.buf.length = 0;
  if(gMute){ gMute.gain.value = muted ? 0 : 1; }
  muteBtn.textContent = muted ? T.unmute : T.mute;
  muteBtn.setAttribute('aria-pressed', String(muted));
  note.textContent = muted ? T.noteMuted : (mode === 'live' ? T.noteLive : T.noteSim);
});
gainEl.addEventListener('input', function(){
  if (surface === 'lab') applyGain();
  gainEl.nextElementSibling.value = gainEl.value + '%';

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
  if(surface !== 'lab' || mode === 'idle'){ drawIdle(); }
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
  if(surface !== 'lab' || mode === 'idle'){ return; }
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
  if(surface !== 'lab' || mode === 'idle'){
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
  if(visible[surface] && mode !== 'idle' && raf == null){
    last = performance.now();
    raf = requestAnimationFrame(tick);
  }
}
function tick(now){
  raf = null;
  if (!visible[surface] || mode === 'idle') return;
  if (now - last < (motion.matches ? 130 : 30)){ raf = requestAnimationFrame(tick); return; }
  var dt = Math.min(.15, Math.max(0, (now - last) / 1000));
  last = now;
  var lvl = currentLevel();
  dispDb += (lastDb - dispDb) * .18;
  if(mode !== 'idle'){
    var el = (now - t0) / 1000;
    var mm = String(Math.floor(el / 60)).padStart(2, '0');
    var ss = String(Math.floor(el % 60)).padStart(2, '0');
    if (surface === 'phone') {
      phoneFrame(now, el, mm + ':' + ss, lvl);
      ensureLoop();
      return;
    }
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
// Closing, switching away or scrolling away must release the microphone,
// including a stream whose permission prompt is still outstanding.
const lab = $('#console');
const observer = new IntersectionObserver(entries => {
  for (const entry of entries) {
    const target = entry.target === phone ? 'phone' : 'lab';
    // A sliver under the sticky navigation is not a visible control.
    visible[target] = entry.isIntersecting && entry.intersectionRatio >= .05;
    if (target !== surface) continue;
    if (visible[target]) ensureLoop();
    else if (pending || mode !== 'idle') stopAll();
  }
}, {rootMargin: '-60px 0px 0px', threshold: [0, .05]});
observer.observe(phone);
observer.observe(lab);
document.addEventListener('visibilitychange', () => {
  if(document.hidden) stopAll();
});
window.addEventListener('pagehide', stopAll);
network.addEventListener('toggle', fitAll);
showPhone();
refreshDemoUI();
fitAll();
})();
