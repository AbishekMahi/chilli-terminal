// Pictures whose path a session printed: small previews in the terminal and in a corner of it.
"use strict";
const IMG_RE = Os.mac
  ? /(^|\x1b\[[\d;?]*[A-Za-z]|[^\w\/.:~-])(\/[^\s"'<>|*?`\x1b\x07]+?\.(?:png|jpe?g|gif|webp)\b)/gi
  : /[A-Za-z]:\\[^\s"'<>|*?`\x1b\x07]+?\.(?:png|jpe?g|gif|webp)\b/gi;
function scanImages(t, data) {
  if (t.replay || data.length > 300000 || !/\.(?:png|jpe?g|gif|webp)/i.test(data)) return;
  IMG_RE.lastIndex = 0;
  let m,
    n = 0;
  while ((m = IMG_RE.exec(data)) && n < 4) {
    const p = m[2] || m[0];
    if (t.images.has(p.toLowerCase())) continue;
    t.images.add(p.toLowerCase());
    capSet(t.images, 2000);
    (t.shotsDue = t.shotsDue || new Set()).add(p.toLowerCase());
    n++;
    J({ t: "thumb", path: p });
  }
}
// a preview beside the line that names the picture; it scrolls with the text. Not for an agent: it draws its screen again and
// again, so the preview would stay behind on top of its input. Its pictures are in the corner
function placeInline(t, item) {
  if (CFG.ui && CFG.ui.inlineImages === false) return;
  if (t.kind === "claude" || t.agentExe) return;
  try {
    const term = t.term,
      b = term.buffer.active,
      name = leaf(item.path).toLowerCase();
    let y = -1;
    for (let i = b.length - 1; i >= Math.max(0, b.length - 600); i--) {
      const ln = b.getLine(i);
      if (ln && ln.translateToString(true).toLowerCase().includes(name)) {
        y = i;
        break;
      }
    }
    if (y < 0) return;
    const cellW = term.element.clientWidth / term.cols || 8,
      cellH = term.element.clientHeight / term.rows || 20;
    const W = Math.min(Math.ceil(170 / cellW), Math.floor(term.cols / 3)),
      H = Math.max(3, Math.ceil(96 / cellH));
    // it ends on the line that names the picture, so the prompt below stays free
    const top = Math.max(0, y - H + 1);
    if (t.shots.some(x => x !== item && x.dec && !x.dec.isDisposed && Math.abs(x.dec.marker.line - top) < H)) return;
    const marker = term.registerMarker(top - (b.baseY + b.cursorY));
    if (!marker) return;
    const dec = term.registerDecoration({
      marker,
      x: Math.max(0, term.cols - W - 1),
      width: W,
      height: H,
      layer: "top",
    });
    if (!dec) return;
    dec.onRender(el => {
      if (el.dataset.p) return;
      el.dataset.p = "1";
      el.className += " ipv";
      el.style.pointerEvents = "auto";
      const i = document.createElement("img");
      i.src = item.data;
      i.title = item.path + " (click to open)";
      el.appendChild(i);
      el.onclick = () => openFile(item.path);
    });
    item.dec = dec;
  } catch (e) {
    // the picture is still in the corner
  }
}
function dropInline(item) {
  if (item.dec) item.dec.dispose();
}
function onThumb(o) {
  for (const t of tabs) {
    // the activity list asks for the same picture: its answer must not bring back one that was cleared
    if (!t.shotsDue || !t.shotsDue.delete(o.path.toLowerCase()) || !o.ok) continue;
    if (t.shots.some(x => x.path === o.path)) continue;
    const it = { path: o.path, data: o.data };
    t.shots.push(it);
    placeInline(t, it);
    if (t.shots.length > 12) dropInline(t.shots.shift());
  }
  drawShots();
}
function drawShots() {
  const box = $("#shots");
  box.textContent = "";
  const list = active ? active.shots : [];
  box.classList.toggle("on", list.length > 0);
  if (!list.length) return;
  const hd = document.createElement("div");
  hd.className = "hd";
  const sp = document.createElement("span");
  sp.textContent = "Captured images (" + list.length + ")";
  const cl = document.createElement("button");
  cl.textContent = "Clear";
  cl.title = "Hide these previews";
  cl.onclick = () => {
    active.shots.forEach(dropInline);
    active.shots = [];
    drawShots();
  };
  hd.append(sp, cl);
  const row = document.createElement("div");
  row.className = "row2";
  for (const it of list) {
    const d = document.createElement("div");
    d.className = "th";
    d.title = it.path;
    const i = document.createElement("img");
    i.src = it.data;
    const x = document.createElement("b");
    x.textContent = "×";
    d.append(i, x);
    d.onclick = e => {
      if (e.target === x) {
        dropInline(it);
        active.shots = active.shots.filter(y => y !== it);
        drawShots();
      } else openFile(it.path);
    };
    row.appendChild(d);
  }
  box.append(hd, row);
}
