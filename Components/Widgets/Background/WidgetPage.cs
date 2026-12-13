namespace StreamAssist.Components.Widgets.Background;



// the page every widget's address serves (/widget/<id>, in its frame on its canvas's page, the frame its box's size):
// transparent, it connects back to the app (/ws/widget/<id>) and draws what it's told, fitted to its frame. Mic Bounce: the image, eased between the app's level updates (50 a second) so it
// glides. Wheel: drawn on a canvas, spinning with the same curve the app times its ticks with (1 - (1 - x)^4), then
// the rest of the wheel darkens and the winner shows in front for a while. Plinko: the board (sent when anything about it
// changes) and its balls, sent 50 times a second while there are any, drawn a little behind so each ball glides between
// two of them, then a finished drop's result in front, fading in and out. Clip: Twitch's own clip player filling the
// page (autoplaying, with sound), made when a clip starts and removed when the app says it's over. Image Party: each item
// an image in a canvas-sized area fitted to the page, gliding between the app's updates like plinko's balls; each tells
// the app its shape once it has loaded. Alert: its image or video as wide as the page (or the share it's set to), its
// text under it, centred and wrapping (the picture shrinks, keeping its shape, so the text always fits on the page), faded in and out by the clock from the moment the app said it starts (the app
// starts its sound then too); a video plays muted (the app plays its sound) from then, put back in step if it drifts.
// Dice: the board fitted to the page, each die where the app worked out it would be (its path, sampled, glided between)
// and turned the same way, each face lit and numbered, then the total in front, all fading out at the end.
// Meter: the gauge fitted to the page, its fill easing to each level, sliding down out of the page while empty; full,
// it shakes and glows. Meter Alarm (a meter's Alarm region): laid out in its box; while its meter is full, the text flashing
// in step with the app's sound between two siren lights at its ends (its image, or drawn ones spinning their beams round).
// It only draws while something moves (a level changing, a spin, the winner fading, balls on the board, an alert) and
// sits idle otherwise, also while its widget is off or hidden (it shows nothing).
// If the app goes away it shows nothing and keeps trying to reconnect, so a restart needs nothing done in OBS
public static class WidgetPage
{
    public const string Html = """
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<title>StreamAssist widget</title>
<style>
  html, body { margin: 0; width: 100%; height: 100%; overflow: hidden; background: transparent; }
  #bounce { position: absolute; left: 50%; bottom: 0; display: none; max-width: 100%; }
  #wheel { position: absolute; inset: 0; width: 100%; height: 100%; display: none; }
  #sirens { position: absolute; inset: 0; display: none; }
  #sirens > img { position: absolute; left: 0; top: 0; transform-origin: 0 0; }
  #clip { position: absolute; inset: 0; width: 100%; height: 100%; border: 0; display: none; }
  #party { position: absolute; left: 0; top: 0; transform-origin: 0 0; display: none; }
  #party > * { position: absolute; left: 0; top: 0; object-fit: contain; will-change: transform; }
  #alert { position: absolute; inset: 0; display: none; flex-direction: column; align-items: center; text-align: center; opacity: 0; }
  #alertMedia { flex: 0 1 auto; min-height: 0; width: 100%; display: flex; justify-content: center; }
  #alertMedia > * { display: block; max-height: 100%; object-fit: contain; }
  #alertText { flex: none; width: 100%; }
  #alertText { white-space: pre-wrap; overflow-wrap: anywhere; font-family: "Segoe UI", system-ui, sans-serif; font-weight: bold;
               text-shadow: 0 0 4px rgba(0,0,0,0.9), 0 0 2px rgba(0,0,0,0.9); }
</style>
</head>
<body>
<img id="bounce" alt="">
<div id="sirens"></div>
<canvas id="wheel"></canvas>
<iframe id="clip" allow="autoplay; fullscreen"></iframe>
<div id="party"></div>
<div id="alert"><div id="alertMedia"></div><div id="alertText"></div></div>
<script>
"use strict";
const id = decodeURIComponent(location.pathname.split("/widget/")[1] || "");
const img = document.getElementById("bounce");
const canvas = document.getElementById("wheel");
const sirensBox = document.getElementById("sirens");
const clipFrame = document.getElementById("clip");
const party = document.getElementById("party");
const alertBox = document.getElementById("alert");
const alertMedia = document.getElementById("alertMedia");
const alertText = document.getElementById("alertText");
const ctx = canvas.getContext("2d");

let state = null;          // the widget's settings, as the app last sent them
let level = 0, shown = 0;  // mic bounce: the app's level (0..1), and where the image is now
let talking = false;
let rotation = 0;          // wheel: where it rests (degrees)
let spin = null;           // the spin running: { from, to, lengthMs, slices, winnerIndex, started, frozen (ms in, while paused) }
let winner = null;         // the winner showing: { slices, index, rotation, started, showMs, frozen }
let frames = [];           // plinko: the last few ball updates { t, balls: Map(id -> [x, y, colour]), alpha, counts }
let partyFrames = [];      // image party: the last few updates { t, items: Map(id -> [x, y]) }
const partyItems = new Map(); // image party: id -> { el, key } (the element showing it, and what it was made for)
let roll = null;           // dice: the roll running, as the app sent it, with started / frozen like a spin
let alertShown = null;     // alert: the one showing { run, media, a (as the app last sent it), started }
let socket = null;
let last = performance.now();
let looping = false;       // a frame is coming

// ---- the connection: everything the page draws comes from the app ----

function connect() {
  socket = new WebSocket(`ws://${location.host}/ws/widget/${encodeURIComponent(id)}`);
  socket.onmessage = e => receive(JSON.parse(e.data));
  socket.onclose = () => { state = null; roll = null; alarmStart = null; spin = null; winner = null; frames = []; partyFrames = []; show(); setTimeout(connect, 2000); };
  window.onresize = kick;
}

function receive(m) {
  if (m.type === "state") {
    state = m;
    if (m.kind === "Wheel") {
      rotation = m.rotation;
      spin = m.spin ? startSpin(m.spin) : null; // a winner showing keeps showing (fading out once the app's done with it)
      if (m.showing) winner = { slices: m.showing.slices, index: m.showing.winnerIndex, rotation: m.rotation,
                                started: performance.now() - m.showing.elapsedMs, showMs: m.showing.showMs,
                                frozen: m.showing.paused ? m.showing.elapsedMs : null };
    } else if (m.kind === "Plinko") {
      frames = [];
      addFrame(m.frame);
    } else if (m.kind === "Dice") {
      roll = m.roll ? { ...m.roll, started: performance.now() - m.roll.elapsedMs, frozen: m.roll.paused ? m.roll.elapsedMs : null } : null;
    } else if (m.kind === "ImageParty") {
      partyFrames = [];
      addPartyFrame(m.frame);
    } else if (m.kind === "MeterAlarm") {
      alarmStart = m.alarmMs == null ? null : performance.now() - m.alarmMs;
      if (sirensBox.dataset.src !== (m.sirenUrl || "")) {
        sirensBox.dataset.src = m.sirenUrl || "";
        sirensBox.replaceChildren(...(m.sirenUrl ? sirens.map(() => Object.assign(new Image(), { src: m.sirenUrl })) : []));
      }
    } else if (m.kind === "MicBounce") {
      level = m.level; talking = m.isTalking;
    }
    show();
    kick();
  } else if (m.type === "live") {
    level = m.level;
    if (m.isTalking !== talking) { talking = m.isTalking; show(); }
    kick();
  } else if (m.type === "plinko") {
    addFrame(m);
    kick();
  } else if (m.type === "party") {
    addPartyFrame(m);
    kick();
  } else if (m.type === "spin") {
    winner = null;
    spin = startSpin(m);
    kick();
  }
}

function startSpin(s) {
  return { from: s.from, to: s.to, lengthMs: s.lengthMs, slices: s.slices, winnerIndex: s.winnerIndex,
           showMs: s.showMs, started: performance.now() - (s.elapsedMs || 0), frozen: s.paused ? (s.elapsedMs || 0) : null };
}

function show() {
  const on = state && state.found && !state.disabled && !state.hidden;
  const bounce = on && state.kind === "MicBounce" && state.idleUrl;
  img.style.display = bounce ? "block" : "none";
  if (!(on && state.kind === "MeterAlarm")) sirensBox.style.display = "none"; // shown by the alarm's drawing while it goes off

  // a clip: the player is only made for a new queued clip (states come again for other reasons, which mustn't restart
  // it; the same clip queued twice is two)
  const clip = on && state.kind === "Clip" && state.clip ? state.clip : null;
  const src = clip ? `https://clips.twitch.tv/embed?clip=${encodeURIComponent(clip.id)}&parent=${location.hostname}&autoplay=true&muted=false` : "";
  const clipKey = clip ? `${clip.run}|${src}` : "";
  if (clipFrame.dataset.key !== clipKey) {
    clipFrame.dataset.key = clipKey;
    if (src) clipFrame.src = src; else clipFrame.removeAttribute("src");
  }
  clipFrame.style.display = clip ? "block" : "none";
  canvas.style.display = on && (state.kind === "Wheel" || state.kind === "Plinko" || state.kind === "Dice" || state.kind === "Meter" || state.kind === "MeterAlarm") ? "block" : "none";
  showParty(on && state.kind === "ImageParty" ? state : null);
  showAlert(on && state.kind === "Alert" ? state.alert : null);
  if (bounce) {
    const src = talking && state.talkingUrl ? state.talkingUrl : state.idleUrl;
    if (img.getAttribute("src") !== src) img.setAttribute("src", src);
    img.style.maxHeight = `calc(100% - ${state.height}px)`;
  }
  report();
}

// ---- drawing: only while something moves ----

// a frame is wanted (something changed): the loop runs until nothing moves any more
function kick() {
  if (looping) return;
  looping = true;
  last = performance.now();
  requestAnimationFrame(frame);
}

function frame(now) {
  const dt = Math.min(100, now - last);
  last = now;
  let moving = false;
  const on = state && state.found && !state.disabled && !state.hidden;
  if (on && state.kind === "MicBounce") {
    // glides between the app's updates (50 a second) as smoothly as it's set to; 0 jumps to each one
    shown = state.smoothing > 0 ? shown + (level - shown) * (1 - Math.exp(-dt / Math.min(40, state.smoothing))) : level;
    if (Math.abs(level - shown) < 0.0005) shown = level;
    img.style.transform = `translate(-50%, ${-shown * state.height}px)`;
    moving = shown !== level;
  } else if (on && state.kind === "Wheel") {
    drawWheel(now);
    moving = (spin !== null && spin.frozen == null) || (winner !== null && winner.frozen == null); // paused: drawn once
  } else if (on && state.kind === "Plinko") {
    drawPlinko(now);
    moving = frames.some(f => f.balls.size > 0 || f.result);
  } else if (on && state.kind === "Dice") {
    moving = drawDice(now);
  } else if (on && state.kind === "ImageParty") {
    drawParty(now);
    moving = partyItems.size > 0;
  } else if (on && state.kind === "Alert" && alertShown) {
    moving = drawAlert();
  } else if (on && state.kind === "Meter") {
    moving = drawMeter(now, dt);
  } else if (on && state.kind === "MeterAlarm") {
    moving = drawAlarmPage(now);
  }
  if (moving) requestAnimationFrame(frame);
  else looping = false;
  report();
}

// tells its canvas whether it draws anything now (an idle frame is hidden there, so it never covers a clip) and
// whether a clip is playing (that goes in front)
let reported = null;
function report() {
  const on = state && state.found && !state.disabled && !state.hidden;
  const clip = !!(on && state.kind === "Clip" && state.clip);
  const drawing = !!on && (clip
    || (state.kind === "MicBounce" && !!state.idleUrl)
    || state.kind === "Wheel" || state.kind === "Plinko" || state.kind === "Meter"
    || (state.kind === "Dice" && roll !== null)
    || (state.kind === "MeterAlarm" && alarmStart !== null)
    || (state.kind === "ImageParty" && partyItems.size > 0)
    || (state.kind === "Alert" && alertShown !== null));
  const key = `${drawing}|${clip}`;
  if (key === reported || parent === window) return;
  reported = key;
  parent.postMessage({ streamAssist: "drawing", drawing, clip }, "*");
}

// ---- alert ----

// the alert the app says is showing (null: none, or off / hidden): its elements are made once per alert, so a state
// sent again for another reason doesn't restart its video
function showAlert(a) {
  if (!a) {
    if (alertShown) { alertMedia.replaceChildren(); alertShown = null; }
    alertBox.style.display = "none";
    return;
  }

  if (!alertShown || alertShown.run !== a.run) {
    alertMedia.replaceChildren();
    let media = null;
    if (a.url) {
      media = document.createElement(a.video ? "video" : "img");
      if (a.video) { media.muted = true; media.playsInline = true; media.preload = "auto"; }
      media.src = a.url;
      alertMedia.appendChild(media);
    }
    alertShown = { run: a.run, media, a, started: false };
  }
  alertShown.a = a; // its length can come later (a video's, read by the app)
  alertText.textContent = a.text;
  alertText.style.display = a.text ? "block" : "none";
  alertText.style.fontSize = `${a.fontSize}px`;
  alertText.style.color = a.color;
  if (alertShown.media) alertShown.media.style.width = `${a.mediaWidth}%`;
  alertBox.style.display = "flex"; // the text keeps its room under the picture, which shrinks to fit the page if it must
}

// faded by the clock since it started; a video starts then (later: from where it should be), and is put back in step
// if it drifts. Paused, it's held where the app says (its video too) until a state comes with a new start. Gives
// whether it's still to come or showing (paused: drawn once)
function drawAlert() {
  const a = alertShown.a, paused = a.pausedMs != null;
  const t = paused ? a.pausedMs : Date.now() - a.startAt;
  let alpha = 0;
  if (t >= 0 && t < a.lengthMs)
    alpha = Math.min(a.fadeInMs > 0 ? t / a.fadeInMs : 1, a.fadeOutMs > 0 ? (a.lengthMs - t) / a.fadeOutMs : 1);
  alertBox.style.opacity = Math.max(0, Math.min(1, alpha));

  const video = alertShown.a.video ? alertShown.media : null;
  if (video && t >= 0) {
    const at = t / 1000, before = !(at >= video.duration); // an unknown length (not loaded yet) counts as before its end
    if (paused) {
      if (!video.paused) video.pause();
      if (before && Math.abs(video.currentTime - at) > 0.05) video.currentTime = at;
    } else if (!alertShown.started || (video.paused && before)) {
      alertShown.started = true; // started, or resumed
      if (Math.abs(video.currentTime - at) > 0.1) video.currentTime = at;
      video.play().catch(() => {});
    } else if (!video.paused && Math.abs(video.currentTime - at) > 0.25 && before) {
      video.currentTime = at;
    }
  }
  return !paused && t < a.lengthMs + 100;
}

// ---- image party ----

// its items' elements, made, changed or removed to match the app's list (none while off, hidden or another kind)
function showParty(s) {
  const wanted = new Map((s ? s.items : []).map(i => [i.id, i]));
  for (const [id, shown] of partyItems)
    if (!wanted.has(id) || shown.key !== key(wanted.get(id))) { shown.el.remove(); partyItems.delete(id); }

  for (const [id, item] of wanted) {
    if (!partyItems.has(id)) {
      const el = document.createElement("img");
      el.onload = () => tellShape(id, el.naturalHeight / el.naturalWidth);
      el.src = item.url;
      party.appendChild(el);
      partyItems.set(id, { el, key: key(item) });
    }
    const el = partyItems.get(id).el;
    el.style.width = `${item.w}px`; el.style.height = `${item.h}px`;
  }

  party.style.display = s ? "block" : "none";
  if (s) {
    party.style.width = `${s.canvas[0]}px`; party.style.height = `${s.canvas[1]}px`;
    fitParty();
  }
}

const key = item => item.url;

function tellShape(id, aspect) {
  if (socket && socket.readyState === 1 && aspect > 0) socket.send(JSON.stringify({ type: "aspect", id, aspect }));
}

// the canvas scaled to fit the page, centred
function fitParty() {
  if (!state || !state.canvas) return;
  const [cw, ch] = state.canvas;
  const scale = Math.min(innerWidth / cw, innerHeight / ch);
  party.style.transform = `translate(${(innerWidth - cw * scale) / 2}px, ${(innerHeight - ch * scale) / 2}px) scale(${scale})`;
}

function addPartyFrame(f) {
  if (!f) return;
  const items = new Map();
  for (let i = 0; i + 2 < f.items.length; i += 3) items.set(f.items[i], [f.items[i + 1], f.items[i + 2]]);
  partyFrames.push({ t: performance.now(), items });
  if (partyFrames.length > 20) partyFrames.shift();
}

// each item between the two updates either side of the moment drawn (a little behind, so there's always a next one)
function drawParty(now) {
  fitParty();
  const at = now - plinkoDelay;
  while (partyFrames.length > 2 && partyFrames[1].t <= at) partyFrames.shift();
  const a = partyFrames[0], c = partyFrames.length > 1 ? partyFrames[1] : null;
  if (!a) return;
  const f = c ? Math.min(1, Math.max(0, (at - a.t) / (c.t - a.t))) : 0;
  for (const [id, shown] of partyItems) {
    const to = (c || a).items.get(id), from = c ? a.items.get(id) : null;
    if (!to) continue;
    // a jump (more than a few hundred pixels: it was put somewhere new) isn't glided
    const near = from && Math.abs(to[0] - from[0]) + Math.abs(to[1] - from[1]) < 400;
    const x = near ? from[0] + (to[0] - from[0]) * f : to[0], y = near ? from[1] + (to[1] - from[1]) * f : to[1];
    shown.el.style.transform = `translate(${x}px, ${y}px)`;
  }
}

// ---- plinko ----

const plinkoDelay = 50; // ms behind the newest update, so there's always a next one to glide towards

function addFrame(f) {
  if (!f) return;
  const balls = new Map();
  for (let i = 0; i + 3 < f.balls.length; i += 4) balls.set(f.balls[i], [f.balls[i + 1], f.balls[i + 2], f.balls[i + 3]]);
  frames.push({ t: performance.now(), balls, alpha: f.alpha, counts: f.counts, result: f.result });
  if (frames.length > 20) frames.shift();
}

function drawPlinko(now) {
  const ratio = window.devicePixelRatio || 1;
  const w = canvas.clientWidth, h = canvas.clientHeight;
  if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) {
    canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio);
  }
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
  ctx.clearRect(0, 0, w, h);
  const board = state.board;
  if (!board) return;

  // the board fitted to the page, centred
  const [l, t, r, b] = board.bounds;
  const scale = Math.min(w / (r - l), h / (b - t));
  const X = x => w / 2 + (x - (l + r) / 2) * scale, Y = y => h / 2 + (y - (t + b) / 2) * scale;

  // the two updates either side of the moment drawn (the newest if it's caught up)
  const at = now - plinkoDelay;
  while (frames.length > 2 && frames[1].t <= at) frames.shift();
  const a = frames[0], c = frames.length > 1 ? frames[1] : null;
  const f = c ? Math.min(1, Math.max(0, (at - a.t) / (c.t - a.t))) : 0;
  const counts = (c || a || {}).counts || [];

  // the buckets, tinted (their names go on top of everything, below)
  for (const bucket of board.buckets) {
    const x0 = X(bucket.left), x1 = X(bucket.right), y0 = Y(board.bucketTop), y1 = Y(board.floor);
    ctx.globalAlpha = 0.25; ctx.fillStyle = bucket.color; ctx.fillRect(x0, y0, x1 - x0, y1 - y0); ctx.globalAlpha = 1;
  }

  // the walls, floor and dividers
  ctx.lineCap = "round"; ctx.lineWidth = Math.max(1, 0.06 * scale); ctx.strokeStyle = "rgba(255,255,255,0.85)";
  for (const [x1, y1, x2, y2] of board.walls) { ctx.beginPath(); ctx.moveTo(X(x1), Y(y1)); ctx.lineTo(X(x2), Y(y2)); ctx.stroke(); }

  // the pins
  ctx.fillStyle = "#9e9e9e"; ctx.strokeStyle = "#000000"; ctx.lineWidth = Math.max(1, 0.03 * scale);
  for (let i = 0; i + 1 < board.pins.length; i += 2) {
    ctx.beginPath(); ctx.arc(X(board.pins[i]), Y(board.pins[i + 1]), board.pinRadius * scale, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
  }

  // the balls, each between where it was and where it's going
  if (a) {
    ctx.globalAlpha = c ? a.alpha + (c.alpha - a.alpha) * f : a.alpha;
    ctx.strokeStyle = "rgba(0,0,0,0.6)"; ctx.lineWidth = Math.max(1, 0.04 * scale);
    for (const [id, [x, y, color]] of (c || a).balls) {
      const from = c ? a.balls.get(id) : null;
      const bx = from ? from[0] + (x - from[0]) * f : x, by = from ? from[1] + (y - from[1]) * f : y;
      ctx.beginPath(); ctx.arc(X(bx), Y(by), board.ballRadius * scale, 0, Math.PI * 2);
      ctx.fillStyle = color; ctx.fill(); ctx.stroke();
    }
    ctx.globalAlpha = 1;
  }

  // each bucket's name over how many have landed in it (0 until one does), in its middle, in front of the balls: both
  // as big as the name fits its width (down to the min, then cut with …)
  board.buckets.forEach((bucket, i) => {
    const x0 = X(bucket.left), x1 = X(bucket.right), y0 = Y(board.bucketTop), y1 = Y(board.floor);
    const width = (x1 - x0) * 0.85, mx = (x0 + x1) / 2, my = (y0 + y1) / 2;
    ctx.textAlign = "center"; ctx.textBaseline = "middle"; ctx.fillStyle = "#ffffff"; ctx.strokeStyle = "rgba(0,0,0,0.8)";
    const size = fitSize(bucket.label, board.labelMax * scale, board.labelMin * scale, width);
    ctx.lineWidth = Math.max(2, size * 0.18);
    const label = fit(bucket.label, width), count = fit(`${counts[i] || 0}`, width);
    ctx.strokeText(label, mx, my - size * 0.6); ctx.fillText(label, mx, my - size * 0.6);
    ctx.strokeText(count, mx, my + size * 0.6); ctx.fillText(count, mx, my + size * 0.6);
  });

  // a finished drop's result, in front: a box like the wheel's winner, its border the bucket's colour
  const result = (c || a).result;
  if (result) {
    const size = 1.1 * scale;
    ctx.save();
    ctx.globalAlpha = result.alpha;
    ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`;
    const text = fit(result.text, (r - l) * scale * 0.75);
    const tw = ctx.measureText(text).width, pad = size * 0.5;
    const bw = tw + pad * 2, bh = size * 1.7, cx = X(0), cy = Y(board.resultY);
    ctx.beginPath(); ctx.roundRect(cx - bw / 2, cy - bh / 2, bw, bh, bh * 0.25);
    ctx.fillStyle = "rgba(15,15,15,0.92)"; ctx.fill();
    ctx.lineWidth = Math.max(2, size * 0.12); ctx.strokeStyle = result.color; ctx.stroke();
    ctx.fillStyle = "#ffffff"; ctx.textAlign = "center"; ctx.textBaseline = "middle";
    ctx.fillText(text, cx, cy + size * 0.04);
    ctx.restore();
  }
}

// ---- the wheel ----

const ease = x => 1 - Math.pow(1 - Math.min(1, Math.max(0, x)), 4);

function drawWheel(now) {
  const ratio = window.devicePixelRatio || 1;
  const w = canvas.clientWidth, h = canvas.clientHeight;
  if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) {
    canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio);
  }
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
  ctx.clearRect(0, 0, w, h);

  let slices = state.slices, angle = rotation, highlight = -1, fade = 0;
  if (spin) {
    const x = (spin.frozen ?? now - spin.started) / spin.lengthMs;
    slices = spin.slices;
    angle = spin.from + (spin.to - spin.from) * ease(x);
    if (x >= 1) {
      rotation = spin.to;
      winner = { slices: spin.slices, index: spin.winnerIndex, rotation: spin.to, started: now, showMs: spin.showMs };
      spin = null;
    }
  }
  if (winner) {
    const t = winner.frozen ?? now - winner.started;
    if (t > winner.showMs + 400) winner = null;
    else {
      slices = winner.slices; angle = winner.rotation; highlight = winner.index;
      fade = Math.min(1, t / 300) * Math.min(1, Math.max(0, (winner.showMs + 400 - t) / 400));
    }
  }

  const size = Math.min(w, h);
  const r = size / 2 - Math.max(6, size * 0.06);
  const cx = w / 2, cy = h / 2 + size * 0.03;
  if (r <= 0) return;

  if (!slices.length) {
    ctx.beginPath(); ctx.arc(cx, cy, r, 0, Math.PI * 2);
    ctx.fillStyle = "rgba(40,40,40,0.8)"; ctx.fill();
    drawPointer(cx, cy, r, size);
    return;
  }

  // the slices, 0 degrees at the top, turned by the wheel's rotation
  ctx.save();
  ctx.translate(cx, cy);
  ctx.rotate(angle * Math.PI / 180);
  slices.forEach((s, i) => {
    const a0 = (s.start - 90) * Math.PI / 180, a1 = (s.end - 90) * Math.PI / 180;
    ctx.beginPath(); ctx.moveTo(0, 0); ctx.arc(0, 0, r, a0, a1); ctx.closePath();
    ctx.fillStyle = s.color; ctx.fill();
    ctx.lineWidth = Math.max(1, size * 0.004); ctx.strokeStyle = "rgba(255,255,255,0.85)"; ctx.stroke();

    // the label along the slice's middle, towards the rim: as big as the slice allows, smaller to fit its length
    // (down to the theme's min, a % of the radius), then cut with …
    const mid = (a0 + a1) / 2, span = a1 - a0;
    const min = r * (state.minTextSize || 4) / 100;
    let fontSize = Math.max(min, Math.min(r * 0.11, r * span * 0.45));
    ctx.save();
    ctx.rotate(mid);
    ctx.font = `bold ${fontSize}px "Segoe UI", system-ui, sans-serif`;
    const width = ctx.measureText(s.label).width;
    if (width > r * 0.72) {
      fontSize = Math.max(min, fontSize * r * 0.72 / width);
      ctx.font = `bold ${fontSize}px "Segoe UI", system-ui, sans-serif`;
    }
    ctx.textAlign = "right"; ctx.textBaseline = "middle";
    ctx.fillStyle = contrast(s.color);
    ctx.fillText(fit(s.label, r * 0.72), r * 0.92, 0);
    ctx.restore();
  });

  // the winner: everything else darkens
  if (highlight >= 0 && fade > 0) {
    slices.forEach((s, i) => {
      if (i === highlight) return;
      ctx.beginPath(); ctx.moveTo(0, 0);
      ctx.arc(0, 0, r + 1, (s.start - 90) * Math.PI / 180, (s.end - 90) * Math.PI / 180); ctx.closePath();
      ctx.fillStyle = `rgba(0,0,0,${0.65 * fade})`; ctx.fill();
    });
  }
  ctx.restore();

  // the hub
  ctx.beginPath(); ctx.arc(cx, cy, r * 0.08, 0, Math.PI * 2);
  ctx.fillStyle = "#ffffff"; ctx.fill();
  ctx.lineWidth = Math.max(1, size * 0.006); ctx.strokeStyle = "rgba(0,0,0,0.5)"; ctx.stroke();
  drawPointer(cx, cy, r, size);

  // the winner's name in front
  if (highlight >= 0 && fade > 0) drawWinner(slices[highlight], cx, cy, r, fade);
}

function drawPointer(cx, cy, r, size) {
  const pw = Math.max(8, size * 0.05), ph = Math.max(10, size * 0.07);
  ctx.beginPath();
  ctx.moveTo(cx - pw / 2, cy - r - ph * 0.55);
  ctx.lineTo(cx + pw / 2, cy - r - ph * 0.55);
  ctx.lineTo(cx, cy - r + ph * 0.45);
  ctx.closePath();
  ctx.fillStyle = "#ffffff"; ctx.fill();
  ctx.lineWidth = Math.max(1, size * 0.005); ctx.strokeStyle = "rgba(0,0,0,0.6)"; ctx.stroke();
}

function drawWinner(s, cx, cy, r, alpha) {
  const fontSize = r * 0.16;
  ctx.save();
  ctx.globalAlpha = alpha;
  ctx.font = `bold ${fontSize}px "Segoe UI", system-ui, sans-serif`;
  const text = fit(s.text, r * 1.6);
  const tw = ctx.measureText(text).width, pad = fontSize * 0.5;
  const bw = tw + pad * 2, bh = fontSize * 1.7;
  ctx.beginPath(); ctx.roundRect(cx - bw / 2, cy - bh / 2, bw, bh, bh * 0.25);
  ctx.fillStyle = "rgba(15,15,15,0.92)"; ctx.fill();
  ctx.lineWidth = Math.max(2, fontSize * 0.12); ctx.strokeStyle = s.color; ctx.stroke();
  ctx.fillStyle = "#ffffff"; ctx.textAlign = "center"; ctx.textBaseline = "middle";
  ctx.fillText(text, cx, cy + fontSize * 0.04);
  ctx.restore();
}

// ---- dice (the same maths as DiceMotion / DiceWidget.Frame / DicePreview in the app) ----

const apply = (m, v) => [m[0] * v[0] + m[1] * v[1] + m[2] * v[2], m[3] * v[0] + m[4] * v[1] + m[5] * v[2], m[6] * v[0] + m[7] * v[1] + m[8] * v[2]];
// a quaternion's turn as a matrix (path samples are near enough that interpolating them part by part and normalising
// is smooth; the app keeps neighbouring samples on the same side)
function quatMatrix(q) {
  const n = Math.hypot(...q) || 1, [w, x, y, z] = q.map(v => v / n);
  return [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y),
          2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x),
          2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)];
}
const light = (() => { const l = [-0.35, -0.55, 0.76], n = Math.hypot(...l); return l.map(v => v / n); })();
function shade(hex, k) {
  const n = parseInt(hex.slice(1), 16), c = v => Math.max(0, Math.min(255, Math.round(v * k)));
  return `rgb(${c(n >> 16)},${c((n >> 8) & 255)},${c(n & 255)})`;
}
const holes = document.createElement("canvas"), holesCtx = holes.getContext("2d"); // the negative dice's layer
const dieText = (label, sides) => sides >= 9 && (label === 6 || label === 9) ? `${label}.` : `${label}`;
const dieTextSize = text => { const n = text.replace(/^-/, "").replace(/\.$/, "").length; return (n === 1 ? 1.25 : n === 2 ? 0.95 : 0.7) * (text.startsWith("-") ? 0.8 : 1); };
const numberedUpTo = 100; // dice with more sides have no numbers on their faces (DiceNumbers.NumberedUpTo)

// a face with its number in the middle of what's left of it, as big as fits (DieCut.Moved)
function movedNumber(face, points) {
  const less = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
  const crossed = (a, b) => Math.hypot(a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]);
  let area = 0; const sum = [0, 0, 0];
  for (let i = 1; i + 1 < points.length; i++) {
    const piece = crossed(less(points[i], points[0]), less(points[i + 1], points[0]));
    area += piece;
    for (let k = 0; k < 3; k++) sum[k] += (points[0][k] + points[i][k] + points[i + 1][k]) * piece / 3;
  }
  if (area < 1e-9) return { ...face, size: 0 };
  const center = sum.map(v => v / area);
  let size = face.size;
  for (let i = 0; i < points.length; i++) {
    const edge = less(points[(i + 1) % points.length], points[i]), length = Math.hypot(...edge);
    if (length > 1e-6) size = Math.min(size, crossed(less(center, points[i]), edge) / length);
  }
  return { ...face, center, size };
}

// a part die cut (in its own space: kept where v . n >= c), worked out once per die (DieCut.Apply): each face's kept
// part, its number moved to the middle of that (a strip's stays put), whether it still fits, the cut itself (convex dice), and the kept part's middle
function cutOf(d, shape) {
  if (d.cutShape) return d.cutShape;
  const [nx, ny, nz, c] = d.cut, side = v => v[0] * nx + v[1] * ny + v[2] * nz - c;
  const faces = [], crossings = [], all = [];
  for (const face of shape.faces) {
    const points = face.corners.map(i => shape.vertices[i]), kept = [];
    for (let i = 0; i < points.length; i++) {
      const a = points[i], b = points[(i + 1) % points.length], da = side(a), db = side(b);
      if (da >= 0) kept.push(a);
      if ((da >= 0) === (db >= 0)) continue;
      const t = da / (da - db), p = [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
      kept.push(p); crossings.push(p);
    }
    if (kept.length < 3) continue;
    all.push(...kept);
    const whole = points.every(p => side(p) >= 0);
    const left = whole || shape.mesh || face.label === 0 ? face : movedNumber(face, kept);
    faces.push({ face: left, points: kept, keeps: shape.mesh ? side(face.center) >= face.size * 0.5 : whole || left.size > 0.03 });
  }
  const mean = list => [0, 1, 2].map(k => list.reduce((sum, v) => sum + v[k], 0) / Math.max(1, list.length));
  let cap = null;
  if (!shape.mesh && crossings.length >= 3) {
    const m = mean(crossings), n = [nx, ny, nz];
    const u0 = Math.abs(nx) < 0.9 ? [1, 0, 0] : [0, 1, 0];
    const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    let u = cross(u0, n); const ul = Math.hypot(...u); u = u.map(v => v / ul);
    const w = cross(n, u), dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    const angle = v => { const q = [v[0] - m[0], v[1] - m[1], v[2] - m[2]]; return Math.atan2(dot(q, w), dot(q, u)); };
    cap = { points: [...crossings].sort((a, b) => angle(a) - angle(b)), normal: [-nx, -ny, -nz] };
  }
  return d.cutShape = { faces, cap, middle: mean(all) };
}

// one die where it is (ctx: the canvas or the negative dice's layer); alpha: a taken-away one fading in; settled: its
// big number shows (a taken-away one has none)
function drawDie(ctx, { d, x, y, h: up, turn, alpha = 1, settled }) {
  const shape = roll.shapes[d.shape];
  const r = roll.dieSize / 2 * (1 + 0.3 * up);
  const at = shape.vertices.map(v => { const p = apply(turn, v); return [x + p[0] * r, y + p[1] * r]; }); // each corner once
  const on = v => { const p = apply(turn, v); return [x + p[0] * r, y + p[1] * r]; };
  const sign = d.negative ? "-" : ""; // a negative die's faces say their sign
  const faceText = label => d.texts[label] ?? sign + dieText(label, d.shape); // what a face says (only changed ones are sent)
  const numbered = d.shape <= numberedUpTo;
  const cut = d.cut && !shape.glyph ? cutOf(d, shape) : null;
  const base = ctx.globalAlpha;
  ctx.globalAlpha = base * alpha;

  if (shape.glyph) {
    // a d0: just its 0 in the number colour, about as big as a coin's number, turned with its puck (which isn't drawn)
    const a = apply(turn, [1, 0, 0]), size = r * 0.6;
    ctx.save();
    ctx.translate(x, y); ctx.rotate(Math.atan2(a[1], a[0]));
    ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`; ctx.textAlign = "center"; ctx.textBaseline = "middle";
    ctx.lineJoin = "round"; ctx.lineWidth = Math.max(1, size * 0.08); ctx.strokeStyle = shade(d.numberColor, 0.35);
    ctx.strokeText(shape.glyph, 0, 0);
    ctx.fillStyle = d.numberColor; ctx.fillText(shape.glyph, 0, 0);
    ctx.restore();
  } else if (shape.mesh) {
    // a die that isn't convex (a d0's 0, a d1's strip): its faces towards the viewer, the farthest first, so near parts
    // cover far ones; each edged in its own colour so the seams between faces don't show. Its numbers are drawn just
    // after the faces around them
    const parts = cut ? cut.faces : shape.faces.map(face => ({ face, points: null, keeps: true }));
    const faces = parts.map(({ face, points, keeps }) => ({ face, points, keeps, z: apply(turn, face.center)[2], n: apply(turn, face.normal) })).filter(f => f.n[2] > 1e-3);
    const order = [...faces, ...faces.filter(f => numbered && f.keeps && f.face.label > 0 && f.n[2] >= 0.3).map(f => ({ ...f, one: true, z: f.z + 0.12 }))].sort((p, q) => p.z - q.z);
    ctx.lineJoin = "round"; ctx.lineWidth = Math.max(1, r * 0.02); ctx.textAlign = "center"; ctx.textBaseline = "middle";
    for (const { face, n, one, points } of order) {
      if (one) {
        const text = faceText(face.label), size = face.size * r * dieTextSize(text);
        const [cx, cy] = on(face.center), rt = apply(turn, face.right), u = apply(turn, face.up);
        ctx.save();
        ctx.transform(rt[0], rt[1], -u[0], -u[1], cx, cy);
        ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`;
        ctx.fillStyle = d.numberColor; ctx.fillText(text, 0, 0);
        ctx.restore();
        continue;
      }
      ctx.beginPath();
      (points ? points.map(on) : face.corners.map(c => at[c])).forEach(([px, py], k) => { if (k === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py); });
      ctx.closePath();
      ctx.fillStyle = ctx.strokeStyle = shade(d.color, 0.5 + 0.5 * Math.max(0, n[0] * light[0] + n[1] * light[1] + n[2] * light[2]));
      ctx.fill(); ctx.stroke();
    }
  } else {
    // the faces towards the viewer, one path per shade (a many-sided die has hundreds: drawn one by one, they lag). A
    // coin's rim is edged in its own colour, so it reads as one smooth curve
    // (a part die's kept parts of its faces, and the cut itself)
    const shades = new Map(), labels = [];
    const parts = cut ? [...cut.faces, ...(cut.cap ? [{ face: null, points: cut.cap.points, normal: cut.cap.normal, keeps: false }] : [])]
      : shape.faces.map(face => ({ face, points: null, keeps: true }));
    for (const { face, points, normal, keeps } of parts) {
      const n = apply(turn, face ? face.normal : normal);
      if (n[2] <= 1e-3) continue;
      const level = Math.round(32 * Math.max(0, n[0] * light[0] + n[1] * light[1] + n[2] * light[2]));
      const key = face && shape.smooth && face.label === 0 ? -1 - level : level;
      if (!shades.has(key)) shades.set(key, new Path2D());
      const path = shades.get(key);
      (points ? points.map(on) : face.corners.map(c => at[c])).forEach(([px, py], k) => { if (k === 0) path.moveTo(px, py); else path.lineTo(px, py); });
      path.closePath();
      if (numbered && face && keeps && face.label > 0 && n[2] >= 0.3) labels.push(face);
    }
    ctx.lineJoin = "round"; ctx.lineWidth = Math.max(1, r * 0.03);
    for (const [key, path] of [...shades].sort((p, q) => p[0] - q[0])) { // the rim first, the faces' edges over it
      const fill = shade(d.color, 0.5 + 0.5 * (key < 0 ? -1 - key : key) / 32);
      ctx.fillStyle = fill; ctx.strokeStyle = key < 0 ? fill : shade(d.color, 0.45);
      ctx.fill(path); ctx.stroke(path);
    }

    // their numbers (foreshortened with them), however small (dice with more sides than numberedUpTo have none)
    ctx.fillStyle = d.numberColor; ctx.textAlign = "center"; ctx.textBaseline = "middle";
    for (const face of labels) {
      const text = faceText(face.label);
      const size = face.size * r * dieTextSize(text);
      const [cx, cy] = on(face.center), rt = apply(turn, face.right), u = apply(turn, face.up);
      ctx.save();
      ctx.transform(rt[0], rt[1], -u[0], -u[1], cx, cy);
      ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`;
      ctx.fillText(text, 0, 0);
      ctx.restore();
    }
  }

  // settled: its number big on it (a many-sided die's faces are small; a d4's number is underneath; a decimal one's is
  // between two; a part one counts other than its face): a part one's on what's left of it
  if (settled && d.big) {
    const [bx, by] = cut ? on(cut.middle) : [x, y];
    ctx.font = `bold ${r * (d.bigText.length > 3 ? 0.5 : 0.75)}px "Segoe UI", system-ui, sans-serif`;
    ctx.textAlign = "center"; ctx.textBaseline = "middle";
    ctx.lineWidth = Math.max(1, r * 0.06); ctx.strokeStyle = shade(d.color, 0.35); ctx.strokeText(d.bigText, bx, by);
    ctx.fillStyle = d.numberColor; ctx.fillText(d.bigText, bx, by);
  }
  ctx.globalAlpha = base;
}

// a complex die where it is (the same maths as Duoprism in the app): the real shape (x-y) times the imaginary one
// (z-w), tumbled through 4D, seen in perspective along w, turned about the view's up and tipped towards the viewer;
// drawn as its edges (one path per colour and depth band, far ones faint), the faces each part landed on filled in once
// it has, each edge's number at its face, and its number big once it's landed; a part one (share) keeps that much of
// its drawn width, cut across at cutAngle (on screen, after the projection)
const duoprism = { distance: 2.8, pitch: 0.45, scale: 0.75, offset: 0.45, planes: [[0, 2], [0, 3], [1, 2], [1, 3]], bands: 6 };
function drawComplex(ctx, { d, x, y, h: up, tumble: [alpha, beta, turn], t, alpha: fade = 1, settled }) {
  const c = d.complex, p = c.real.corners.length, q = c.imaginary.corners.length, tau = Math.PI * 2, outer = ctx.globalAlpha;
  ctx.globalAlpha = outer * fade;
  const base = ctx.globalAlpha;
  t = d.reversed ? d.endMs - t : t - d.startMs; // a taken-away one's own time runs backward
  const turned = ([x, y], a) => [Math.cos(a) * x - Math.sin(a) * y, Math.sin(a) * x + Math.cos(a) * y];
  const middle = (part, e) => { const a = part.corners[e], b = part.corners[(e + 1) % part.corners.length]; return [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]; };
  const r = roll.dieSize / 2 * (1 + 0.3 * up), unit = r * duoprism.scale;
  const turns = duoprism.planes.map(([a, b], i) => [a, b, Math.cos(tau * c.tumbles[i] * turn), Math.sin(tau * c.tumbles[i] * turn)]);
  const yaw = c.yaw + c.spin * (1 - turn), cy = Math.cos(yaw), sy = Math.sin(yaw), cp = Math.cos(duoprism.pitch), sp = Math.sin(duoprism.pitch);
  const at = v => {
    for (const [a, b, co, si] of turns) { const va = v[a], vb = v[b]; v[a] = co * va - si * vb; v[b] = si * va + co * vb; }
    const near = duoprism.distance / (duoprism.distance - v[3]);
    let px = v[0] * near, py = v[1] * near, pz = v[2] * near;
    [px, pz] = [cy * px + sy * pz, -sy * px + cy * pz];
    [py, pz] = [cp * py - sp * pz, sp * py + cp * pz];
    return { X: x + px * unit, Y: y - py * unit, depth: pz, near };
  };
  const corners = [];
  for (let j = 0; j < p; j++) for (let k = 0; k < q; k++) corners.push(at([...turned(c.real.corners[j], alpha), ...turned(c.imaginary.corners[k], beta)]));
  const corner = (j, k) => corners[(j % p) * q + (k % q)];
  let lo = Infinity, hi = -Infinity;
  for (const s of corners) { lo = Math.min(lo, s.depth); hi = Math.max(hi, s.depth); }
  const depthOf = z => (z - lo) / Math.max(1e-6, hi - lo); // 0 farthest, 1 nearest
  const share = d.share ?? 1, ca = Math.cos(d.cutAngle), sa = Math.sin(d.cutAngle);
  let from = Infinity, to = -Infinity; // how far it reaches either way along the cut's direction, from its middle
  for (const s of corners) { const along = (s.X - x) * ca + (s.Y - y) * sa; from = Math.min(from, along); to = Math.max(to, along); }
  const cutAt = from + (to - from) * share;
  if (share < 1) {
    ctx.save(); ctx.beginPath();
    [[from - r, -r * 3], [cutAt, -r * 3], [cutAt, r * 3], [from - r, r * 3]].forEach(([a, b], i) => {
      const px = x + a * ca - b * sa, py = y + a * sa + b * ca;
      if (i) ctx.lineTo(px, py); else ctx.moveTo(px, py);
    });
    ctx.clip();
  }

  // the faces each part landed on: a real face is the imaginary polygon at both ends of its edge, and the other way round
  const fill = (points, color) => {
    ctx.beginPath();
    points.forEach((s, i) => i ? ctx.lineTo(s.X, s.Y) : ctx.moveTo(s.X, s.Y));
    ctx.closePath(); ctx.fillStyle = color; ctx.fill();
  };
  ctx.globalAlpha = base * 0.28;
  if (t >= c.real.settleMs)
    for (const j of [c.real.landed, c.real.landed + 1]) fill([...Array(q).keys()].map(k => corner(j, k)), d.color);
  if (t >= c.imaginary.settleMs)
    for (const k of [c.imaginary.landed, c.imaginary.landed + 1]) fill([...Array(p).keys()].map(j => corner(j, k)), c.color);

  // its edges: the real polygon's in its colour, the imaginary one's in theirs
  const paths = [...Array(duoprism.bands * 2)].map(() => new Path2D());
  const band = (a, b) => Math.min(duoprism.bands - 1, Math.floor(depthOf((a.depth + b.depth) / 2) * duoprism.bands));
  for (let j = 0; j < p; j++) for (let k = 0; k < q; k++) {
    const s = corner(j, k), real = corner(j + 1, k), other = corner(j, k + 1);
    const pr = paths[band(s, real) * 2], po = paths[band(s, other) * 2 + 1];
    pr.moveTo(s.X, s.Y); pr.lineTo(real.X, real.Y);
    po.moveTo(s.X, s.Y); po.lineTo(other.X, other.Y);
  }
  ctx.lineCap = "round";
  paths.forEach((path, i) => {
    const near = (Math.floor(i / 2) + 0.5) / duoprism.bands;
    ctx.globalAlpha = base * (0.3 + 0.7 * near);
    ctx.strokeStyle = i % 2 ? c.color : d.color;
    ctx.lineWidth = Math.max(1, r * 0.035 * (0.7 + 0.6 * near));
    ctx.stroke(path);
  });

  // each face's number (unless too small to read), far ones first
  const ox = duoprism.offset * Math.cos(alpha), oy = duoprism.offset * Math.sin(alpha);
  const numbers = [
    ...c.real.numbers.map((text, e) => text && [at([...turned(middle(c.real, e), alpha), 0, 0]), text, d.color]),
    ...c.imaginary.numbers.map((text, e) => text && [at([ox, oy, ...turned(middle(c.imaginary, e), beta)]), text + "i", c.color]),
  ].filter(n => n).sort((m, n) => m[0].depth - n[0].depth);
  ctx.textAlign = "center"; ctx.textBaseline = "middle"; ctx.lineJoin = "round";
  for (const [s, text, color] of numbers) {
    const size = unit * (0.17 + 0.13 * s.near);
    if (size < 6) continue;
    ctx.globalAlpha = base * (0.3 + 0.7 * depthOf(s.depth));
    ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`;
    ctx.lineWidth = Math.max(1, size * 0.2); ctx.strokeStyle = color; ctx.strokeText(text, s.X, s.Y);
    ctx.fillStyle = d.numberColor; ctx.fillText(text, s.X, s.Y);
  }
  ctx.globalAlpha = base;
  if (share < 1) ctx.restore();

  if (settled && d.big) {
    if (share < 1) { x += (from + cutAt) / 2 * ca; y += (from + cutAt) / 2 * sa; } // on what's left of it
    ctx.font = `bold ${r * (d.bigText.length > 3 ? 0.5 : 0.75)}px "Segoe UI", system-ui, sans-serif`;
    ctx.lineWidth = Math.max(1, r * 0.06); ctx.strokeStyle = shade(d.color, 0.35); ctx.strokeText(d.bigText, x, y);
    ctx.fillStyle = d.numberColor; ctx.fillText(d.bigText, x, y);
  }
  ctx.globalAlpha = outer;
}

// draws the roll where it is now; gives whether it still moves (false once it's faded out, or while paused)
function drawDice(now) {
  const ratio = window.devicePixelRatio || 1;
  const w = canvas.clientWidth, h = canvas.clientHeight;
  if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) {
    canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio);
  }
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
  ctx.clearRect(0, 0, w, h);
  ctx.globalAlpha = 1;
  if (!roll) return false;

  const t = roll.frozen ?? now - roll.started;
  const end = roll.lengthMs + roll.showMs;
  if (t > end) return false;
  const [bw, bh] = roll.board;
  const scale = Math.min(w / bw, h / bh);
  ctx.translate((w - bw * scale) / 2, (h - bh * scale) / 2);
  ctx.scale(scale, scale);
  const landed = t >= roll.lengthMs;
  ctx.globalAlpha = landed ? Math.max(0, Math.min(1, (end - t) / 400)) : 1;

  // each die where it is: between its two path samples (x, y, height, then its turn as a quaternion w, x, y, z; a
  // complex die's: its real polygon's turn, its imaginary one's, how far through its tumble)
  // a taken-away die (its path already backward) fades in, a dropped one fades
  // most of the way out; an extra one isn't there until it's thrown (DiceMotion.AlphaAt)
  const dice = roll.dice.filter(d => t >= d.startMs).map(d => {
    const count = d.path.length / 7, own = t - d.startMs, fadeMs = Math.min(400, (d.endMs - d.startMs) * 0.15);
    const at = Math.max(0, Math.min(count - 1, own / roll.sampleMs));
    const i = Math.min(Math.floor(at), Math.max(0, count - 2)), f = count < 2 ? 0 : at - i;
    const p = k => count < 2 ? d.path[k] : d.path[i * 7 + k] + (d.path[(i + 1) * 7 + k] - d.path[i * 7 + k]) * f;
    const alpha = (d.reversed ? Math.max(0, Math.min(1, own / fadeMs)) : 1) * (d.droppedMs != null ? 1 - 0.75 * Math.max(0, Math.min(1, (t - d.droppedMs) / fadeMs)) : 1), settled = t >= d.endMs;
    return d.complex ? { d, x: p(0), y: p(1), h: p(2), tumble: [p(3), p(4), p(5)], t, alpha, settled }
      : { d, x: p(0), y: p(1), h: p(2), turn: quatMatrix([p(3), p(4), p(5), p(6)]), alpha, settled };
  }).sort((a, b) => a.h - b.h);

  // the dice, then the negative ones on their own layer, laid over them so that where one covers a normal die both
  // cancel out (the background shows through), like waves
  for (const die of dice) if (!die.d.negative) (die.d.complex ? drawComplex : drawDie)(ctx, die);
  if (dice.some(die => die.d.negative)) {
    if (holes.width !== canvas.width || holes.height !== canvas.height) { holes.width = canvas.width; holes.height = canvas.height; }
    holesCtx.setTransform(1, 0, 0, 1, 0, 0);
    holesCtx.clearRect(0, 0, holes.width, holes.height);
    holesCtx.setTransform(ctx.getTransform());
    holesCtx.globalAlpha = 1;
    for (const die of dice) if (die.d.negative) drawDie(holesCtx, die);
    ctx.save();
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.globalCompositeOperation = "xor";
    ctx.drawImage(holes, 0, 0);
    ctx.restore();
  }

  // the total, in the middle: a box like the wheel's winner
  if (landed && roll.total != null) {
    const size = bh * 0.07;
    ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`;
    const text = `Total: ${roll.total}`, tw = ctx.measureText(text).width, pad = size * 0.5;
    const boxW = tw + pad * 2, boxH = size * 1.7, top = bh / 2 - boxH / 2;
    ctx.beginPath(); ctx.roundRect(bw / 2 - boxW / 2, top, boxW, boxH, boxH * 0.25);
    ctx.fillStyle = "rgba(15,15,15,0.92)"; ctx.fill();
    ctx.lineWidth = Math.max(2, size * 0.12); ctx.strokeStyle = "#ffffff"; ctx.stroke();
    ctx.fillStyle = "#ffffff"; ctx.textAlign = "center"; ctx.textBaseline = "middle";
    ctx.fillText(text, bw / 2, top + boxH / 2 + size * 0.04);
  }
  return roll.frozen == null;
}

// ---- meter ----

let meterFill = 0;     // meter: where its fill is now (0..1), pulled to the app's level
let meterSpeed = 0;    // how fast it's moving (fill a second)
let meterDrop = 1;     // how far it has slid down out of the page (0: in place, 1: gone), it hides while empty
let alarmStart = null; // meter alarm: when it started (performance.now() time), its flashes keep time with the app's sound

// the canvas at the page's size (sharp at the screen's pixel ratio), cleared; gives the page's size
function sizeCanvas() {
  const ratio = window.devicePixelRatio || 1;
  const w = window.innerWidth, h = window.innerHeight;
  if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) {
    canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio);
  }
  ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
  ctx.clearRect(0, 0, w, h);
  return { w, h };
}

// the gauge, its 200x480 layout fitted to the page (the tube's middle at 129, 240, its title to its left)
const meterW = 200, meterH = 480, gaugeX = 129, gaugeY = 240;

function drawMeter(now, dt) {
  const { w, h } = sizeCanvas();
  const k = Math.min(w / meterW, h / meterH);
  const oy = (h - meterH * k) / 2;
  ctx.translate((w - meterW * k) / 2, oy);
  ctx.scale(k, k);

  const target = state.steps > 0 ? Math.min(1, state.level / state.steps) : 0;
  stepFill(target, dt / 1000);
  const hide = state.level <= 0 && meterFill === 0 ? 1 : 0;
  meterDrop += (hide ? 1 : -1) * dt / 1000; // drifts at a steady pace (a second), eased at both ends below
  meterDrop = Math.min(1, Math.max(0, meterDrop));

  const full = state.steps > 0 && state.level >= state.steps;
  const bottom = meterH + oy / k; // the page's bottom, in the layout
  if (meterDrop < 1) drawGauge(Math.min(1, Math.max(0, meterFill)), meterDrop, full, now, bottom);
  return meterFill !== target || (meterDrop !== hide) || full;
}

// the fill is pulled to the level like a gauge's needle on a spring (a PD controller): it speeds up, then slows into
// place, overshooting a touch and settling; no faster than a full meter in a second and a bit. Stepped in small slices so
// a slow frame doesn't throw it
function stepFill(target, seconds) {
  const w = 2 * Math.PI * 0.8, damping = 0.72, maxSpeed = 0.85;
  for (let left = seconds; left > 0; left -= 0.005) {
    const h = Math.min(0.005, left);
    const pull = w * w * (target - meterFill) - 2 * damping * w * meterSpeed;
    meterSpeed = Math.max(-maxSpeed, Math.min(maxSpeed, meterSpeed + pull * h));
    meterFill += meterSpeed * h;
  }
  if (Math.abs(target - meterFill) < 0.0005 && Math.abs(meterSpeed) < 0.005) { meterFill = target; meterSpeed = 0; }
}

// the gauge: a white tube with a black edge, the red fill, its notches (one per step) across the inside,
// and its title down the left side. Full, it shakes and glows. Dropping, it slides down past the page's bottom
function drawGauge(fill, drop, full, now, bottom) {
  const W = 58, H = 360;
  const eased = drop * drop * (3 - 2 * drop);
  const away = Math.max(0, bottom - (gaugeY - H / 2)) + 60; // far enough down that none of it shows
  ctx.save();
  ctx.translate(gaugeX, gaugeY + eased * away);
  if (full) {
    ctx.translate(Math.sin(now * 0.091) * 3 + Math.sin(now * 0.137) * 2, Math.sin(now * 0.113) * 2.5 + Math.sin(now * 0.071) * 1.5);
    ctx.rotate((Math.sin(now * 0.083) * 1.6 + Math.sin(now * 0.059)) * Math.PI / 180);
  }
  const left = -W / 2, top = -H / 2, r = 10;

  // the title, reading upwards along the left side
  ctx.save();
  ctx.rotate(-Math.PI / 2);
  ctx.font = `54px "${state.titleFont}", "Old English Text MT", serif`;
  ctx.textAlign = "center"; ctx.textBaseline = "middle";
  const title = state.title, maxW = H + 20;
  const tw = ctx.measureText(title).width;
  if (tw > maxW) ctx.font = `${54 * maxW / tw}px "${state.titleFont}", "Old English Text MT", serif`;
  ctx.lineJoin = "round";
  ctx.lineWidth = 7; ctx.strokeStyle = "#000"; ctx.strokeText(title, 0, left - 34);
  ctx.fillStyle = state.color; ctx.fillText(title, 0, left - 34);
  ctx.restore();

  // the tube: glass, the fill, a shine, then its edge
  if (full) { ctx.shadowColor = state.color; ctx.shadowBlur = 30 + 20 * Math.sin(now / 500 * Math.PI); }
  ctx.beginPath(); ctx.roundRect(left, top, W, H, r);
  ctx.fillStyle = "rgba(12,12,12,0.6)"; ctx.fill();
  ctx.shadowBlur = 0;
  ctx.save();
  ctx.clip();
  const fh = H * fill;
  if (fh > 0) {
    const g = ctx.createLinearGradient(0, H / 2, 0, -H / 2);
    g.addColorStop(0, shade(state.color, 0.45)); g.addColorStop(1, shade(state.color, 1.15));
    ctx.fillStyle = g; ctx.fillRect(left, H / 2 - fh, W, fh);
    ctx.fillStyle = "rgba(255,255,255,0.75)"; ctx.fillRect(left, H / 2 - fh, W, 3);
  }
  for (let i = 1; i < state.steps; i++) { // the steps across the inside, like a thermometer's
    const y = H / 2 - H * i / state.steps;
    ctx.fillStyle = "rgba(255,255,255,0.55)"; ctx.fillRect(left, y - 1.5, W * 0.4, 3);
  }
  const shine = ctx.createLinearGradient(left, 0, left + W, 0);
  shine.addColorStop(0, "rgba(255,255,255,0)"); shine.addColorStop(0.18, "rgba(255,255,255,0.28)");
  shine.addColorStop(0.32, "rgba(255,255,255,0)"); shine.addColorStop(1, "rgba(0,0,0,0.2)");
  ctx.fillStyle = shine; ctx.fillRect(left, top, W, H);
  ctx.restore();
  ctx.beginPath(); ctx.roundRect(left, top, W, H, r);
  ctx.lineWidth = 14; ctx.strokeStyle = "#000"; ctx.stroke();
  ctx.lineWidth = 7; ctx.strokeStyle = "#fff"; ctx.stroke();
  ctx.restore();
}

// ---- meter alarm ----

// laid out in its box; while it goes off, the sirens (behind) and the text (on half a second, off half a second, from
// when the app started the sound). Gives whether it's going
function drawAlarmPage(now) {
  const { w, h } = sizeCanvas();
  alarmLayout(w, h);
  const full = alarmStart != null;
  showSirenImages(full);
  if (!full) return false;
  if (!sirenReady()) drawBeams(now); // an image brings its own light
  drawAlarm(now - alarmStart, now, w, h);
  return true;
}

// where the two sirens stand and how they lean, and how big they are (k: 1 is a 400 tall siren), for a w x h box: as
// tall as the box allows (a fifth of a wide one's width at most), one at each end, in the middle top to bottom. The same
// sums as the app's preview (MeterAlarmPreview)
const sirens = [{ x: 0, y: 0, lean: -14, turn: 0 }, { x: 0, y: 0, lean: 14, turn: Math.PI }];
let sirenK = 1, sirenSpace = 0;
function alarmLayout(w, h) {
  const tall = Math.min(h * 0.85, w * 0.22);
  sirenK = tall / 400;
  sirenSpace = tall * 0.95; // what each end's siren takes, leaning
  sirens[0].x = tall * 0.475; sirens[1].x = w - tall * 0.475;
  sirens[0].y = sirens[1].y = h / 2 + tall / 2 - 16 * sirenK;
}
const sirenScale = 1.6; // a drawn siren's, at sirenK 1

// the sirens' beams, swinging round (behind everything)
function drawBeams(now) {
  ctx.save();
  ctx.globalCompositeOperation = "lighter";
  for (const s of sirens) {
    const a = now / 1000 * Math.PI * 2 * 1.2 + s.turn;
    const cx = s.x, cy = s.y - 62 * sirenScale * sirenK;
    for (const side of [0, Math.PI]) {
      const dir = a + side, spread = 0.3, len = 3.75 * 400 * sirenK;
      const g = ctx.createRadialGradient(cx, cy, 0, cx, cy, len);
      g.addColorStop(0, "rgba(255,60,40,0.55)"); g.addColorStop(0.5, "rgba(255,30,20,0.18)"); g.addColorStop(1, "rgba(255,0,0,0)");
      ctx.fillStyle = g;
      ctx.beginPath(); ctx.moveTo(cx, cy); ctx.arc(cx, cy, len, dir - spread, dir + spread); ctx.closePath(); ctx.fill();
    }
  }
  ctx.restore();
}

// the alarm: the sirens (always there while it's going) and the text (on half a second, off half a second), as big as
// fits between the sirens (at most 45% of the box's height), in the middle
function drawAlarm(t, now, w, h) {
  if (!sirenReady()) for (const s of sirens) drawSiren(s, now);
  if (Math.floor(t / 500) % 2 !== 0) return;
  const pop = 1 + 0.08 * Math.exp(-(t % 1000) / 70);
  ctx.save();
  ctx.translate(w / 2, h / 2);
  ctx.rotate(-4 * Math.PI / 180);
  ctx.scale(pop, pop);
  const room = Math.max(w - 2 * sirenSpace, w * 0.45);
  let size = h * 0.45;
  ctx.font = `${size}px Impact, "Arial Black", sans-serif`;
  const tw = ctx.measureText(state.alertText).width;
  if (tw > room) { size *= room / tw; ctx.font = `${size}px Impact, "Arial Black", sans-serif`; }
  const f = size / 240; // its outlines and colours were made for 240px
  ctx.textAlign = "center"; ctx.textBaseline = "middle"; ctx.lineJoin = "round";
  ctx.lineWidth = 34 * f; ctx.strokeStyle = "#000"; ctx.strokeText(state.alertText, 0, 0);
  ctx.lineWidth = 12 * f; ctx.strokeStyle = "#fff"; ctx.strokeText(state.alertText, 0, 0);
  const g = ctx.createLinearGradient(0, -110 * f, 0, 110 * f);
  g.addColorStop(0, shade(state.color, 1.35)); g.addColorStop(0.55, state.color); g.addColorStop(1, shade(state.color, 0.55));
  ctx.fillStyle = g; ctx.fillText(state.alertText, 0, 0);
  ctx.restore();
}

// the siren images (if it has one) are elements under the canvas, not drawn on it: a canvas only ever gets an animated
// image's first frame from an image that isn't in the page, so in OBS they'd stand still
const sirenReady = () => sirensBox.firstChild && sirensBox.firstChild.complete && sirensBox.firstChild.naturalWidth > 0;

// each one standing where a drawn siren would, as tall as alarmLayout says (its bottom middle on the spot, leaning the
// same way)
function showSirenImages(full) {
  const shown = full && sirenReady();
  sirensBox.style.display = shown ? "block" : "none";
  if (!shown) return;
  [...sirensBox.children].forEach((img, i) => {
    const s = sirens[i], h = 400 * sirenK, w = h * img.naturalWidth / img.naturalHeight;
    img.style.width = `${w}px`; img.style.height = `${h}px`;
    img.style.transform = `translate(${s.x}px, ${s.y + 16 * sirenK}px) rotate(${s.lean}deg) translate(${-w / 2}px, ${-h}px)`;
  });
}

// a siren light: a dark base, a red glass dome lit by the lamp turning inside it
function drawSiren(s, now) {
  const a = now / 1000 * Math.PI * 2 * 1.2 + s.turn;
  ctx.save();
  ctx.translate(s.x, s.y);
  ctx.rotate(s.lean * Math.PI / 180);
  ctx.scale(sirenScale * sirenK, sirenScale * sirenK);
  ctx.lineJoin = "round";

  // the dome
  ctx.beginPath(); ctx.moveTo(-50, -14); ctx.lineTo(-50, -60); ctx.arc(0, -60, 50, Math.PI, 0); ctx.lineTo(50, -14); ctx.closePath();
  const facing = Math.cos(a); // 1: the lamp faces us
  const glass = ctx.createRadialGradient(Math.sin(a) * 30, -62, 4, 0, -62, 80);
  glass.addColorStop(0, `rgba(255,${200 + 55 * Math.max(0, facing)},${170 + 85 * Math.max(0, facing)},1)`);
  glass.addColorStop(0.35, `rgb(${200 + 55 * Math.max(0, facing)},20,20)`);
  glass.addColorStop(1, "rgb(110,0,0)");
  ctx.fillStyle = glass; ctx.fill();
  ctx.lineWidth = 6; ctx.strokeStyle = "#000"; ctx.stroke();
  ctx.fillStyle = "rgba(255,255,255,0.45)";
  ctx.beginPath(); ctx.ellipse(-24, -76, 8, 22, 0.3, 0, Math.PI * 2); ctx.fill(); // its shine

  // the base
  ctx.beginPath(); ctx.roundRect(-66, -18, 132, 34, 8);
  const base = ctx.createLinearGradient(0, -18, 0, 16);
  base.addColorStop(0, "#5a5a5a"); base.addColorStop(1, "#1c1c1c");
  ctx.fillStyle = base; ctx.fill();
  ctx.lineWidth = 6; ctx.strokeStyle = "#000"; ctx.stroke();

  // its glow while the lamp faces us
  if (facing > 0) {
    ctx.globalCompositeOperation = "lighter";
    const glow = ctx.createRadialGradient(0, -62, 0, 0, -62, 140);
    glow.addColorStop(0, `rgba(255,80,60,${0.7 * facing})`); glow.addColorStop(1, "rgba(255,0,0,0)");
    ctx.fillStyle = glow; ctx.beginPath(); ctx.arc(0, -62, 140, 0, Math.PI * 2); ctx.fill();
  }
  ctx.restore();
}

// black or white, whichever reads better on the colour
function contrast(hex) {
  const n = parseInt(hex.slice(1), 16);
  const l = 0.299 * (n >> 16) + 0.587 * ((n >> 8) & 255) + 0.114 * (n & 255);
  return l > 150 ? "#111111" : "#ffffff";
}

// the biggest font size from max down to min the text fits the width at (set as the font), for fit() to cut it if even
// the min doesn't fit
function fitSize(text, max, min, width) {
  ctx.font = `bold ${max}px "Segoe UI", system-ui, sans-serif`;
  const tw = ctx.measureText(text).width;
  const size = tw > width ? Math.max(min, max * width / tw) : max;
  ctx.font = `bold ${size}px "Segoe UI", system-ui, sans-serif`;
  return size;
}

// the text cut with … to fit the width (at the current font)
function fit(text, width) {
  if (ctx.measureText(text).width <= width) return text;
  let cut = text;
  while (cut.length > 1 && ctx.measureText(cut + "…").width > width) cut = cut.slice(0, -1);
  return cut + "…";
}

connect();
</script>
</body>
</html>
""";
}
