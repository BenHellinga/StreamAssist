namespace StreamAssist.Components.Widgets.Background;



// the page every canvas's address serves (OBS's browser source, set to the canvas's size): transparent, it connects back
// to the app (/ws/canvas/<name>) and lays out a frame per widget as the app says (its box: where, how big, turned round
// its middle; the front one over the rest), each showing that widget's own page (/widget/<id>), drawn at its box's size.
// Frames are only made and removed as widgets come and go: one is never moved in the page (that would reload it), only
// placed again. Bigger or smaller than its canvas (a browser window), the canvas is scaled to fit, centred; anything off
// the canvas is cut off, as in OBS. If the app goes away the frames stay (each shows nothing until the app is back) and it
// keeps trying to reconnect, so a restart needs nothing done in OBS
public static class CanvasPage
{
    public const string Html = """
<!doctype html>
<html>
<head>
<meta charset="utf-8">
<title>StreamAssist canvas</title>
<style>
  html, body { margin: 0; width: 100%; height: 100%; overflow: hidden; background: transparent; }
  #stage { position: absolute; left: 0; top: 0; overflow: hidden; transform-origin: 0 0; }
  #stage > iframe { position: absolute; border: 0; background: transparent; transform-origin: 50% 50%; }
</style>
</head>
<body>
<div id="stage"></div>
<script>
"use strict";
const name = decodeURIComponent(location.pathname.split("/canvas/")[1] || "");
const stage = document.getElementById("stage");
const frames = new Map(); // widget id -> its frame
let layout = null;        // as the app last sent it: { found, width, height, widgets: [{ id, x, y, w, h, r }], back first }

function connect() {
  const socket = new WebSocket(`ws://${location.host}/ws/canvas/${encodeURIComponent(name)}`);
  socket.onmessage = e => {
    const m = JSON.parse(e.data);
    if (m.type === "layout") { layout = m; lay(); }
  };
  socket.onclose = () => setTimeout(connect, 2000);
}

// each widget's frame where its box is (made if it's new, removed if it's gone), the later ones in front
function lay() {
  const wanted = layout && layout.found ? layout.widgets : [];
  const ids = new Set(wanted.map(w => w.id));
  for (const [id, frame] of frames)
    if (!ids.has(id)) { frame.remove(); frames.delete(id); }

  wanted.forEach((w, i) => {
    let frame = frames.get(w.id);
    if (!frame) {
      frame = document.createElement("iframe");
      frame.allow = "autoplay; fullscreen"; // a clip's player inside it plays with sound
      frame.setAttribute("allowtransparency", "true");
      frame.src = `/widget/${encodeURIComponent(w.id)}`;
      frames.set(w.id, frame);
      stage.appendChild(frame);
    }
    Object.assign(frame.style, { left: `${w.x}px`, top: `${w.y}px`, width: `${w.w}px`, height: `${w.h}px`,
                                 transform: `rotate(${w.r}deg)` });
    frame.dataset.layer = `${i}`;
    layer(frame);
  });
  fit();
}

// a frame whose widget draws nothing right now is hidden, and a clip playing goes in front: Twitch's player won't
// play while anything else is over it, even a frame that's see-through (the widget pages say when they draw)
function layer(frame) {
  frame.style.visibility = frame.dataset.drawing === "0" ? "hidden" : "visible";
  frame.style.zIndex = frame.dataset.clip === "1" ? "100000" : frame.dataset.layer;
}

window.addEventListener("message", e => {
  const m = e.data;
  if (!m || m.streamAssist !== "drawing") return;
  for (const frame of frames.values())
    if (frame.contentWindow === e.source) {
      frame.dataset.drawing = m.drawing ? "1" : "0";
      frame.dataset.clip = m.clip ? "1" : "0";
      layer(frame);
    }
});

// the canvas scaled to fit the page, centred (in OBS, set to the canvas's size, that's 1 to 1)
function fit() {
  if (!layout || !layout.found) { stage.style.display = "none"; return; }
  stage.style.display = "block";
  stage.style.width = `${layout.width}px`; stage.style.height = `${layout.height}px`;
  const k = Math.min(innerWidth / layout.width, innerHeight / layout.height);
  stage.style.transform = `translate(${(innerWidth - layout.width * k) / 2}px, ${(innerHeight - layout.height * k) / 2}px) scale(${k})`;
}

window.onresize = fit;
connect();
</script>
</body>
</html>
""";
}
