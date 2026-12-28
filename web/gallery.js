// The picture view of the file viewer: the other pictures of the folder, zoom, and the whole window for one picture.
// Loaded with the first picture. The rules are tested in tests/test-gallery.js.
(function (root) {
  "use strict";
  const PICTURE = /\.(png|jpe?g|gif|webp|bmp|ico)$/i, // the same kinds as Img in app/Files.cs
    MAX_ZOOM = 16,
    STEP = 1.25,
    LIST_FRESH_MS = 5000;

  // names of the pictures in a folder, in the order a person expects: 2.png before 10.png
  const order = new Intl.Collator(undefined, { numeric: true, sensitivity: "base" });
  const pictures = items =>
    (items || [])
      .filter(x => x && !x.d && typeof x.n === "string" && PICTURE.test(x.n))
      .map(x => x.n)
      .sort(order.compare);
  // the neighbour, round and round; "" = there is no other
  function neighbour(names, name, step) {
    const n = names.length,
      at = names.indexOf(name);
    if (at < 0) return n ? names[step > 0 ? 0 : n - 1] : "";
    return n < 2 ? "" : names[(at + step + n) % n];
  }
  // the scale at which the whole picture is seen; a small one is not blown up
  const fitScale = (w, h, W, H) => (w > 0 && h > 0 && W > 0 && H > 0 ? Math.min(1, W / w, H / h) : 1);
  const clampScale = (s, fit) => Math.max(Math.min(fit, 1), Math.min(MAX_ZOOM, s));
  // how far a picture may be moved from the middle: never out of sight
  const clampMove = (at, size, room) => {
    const most = Math.max(0, (size - room) / 2);
    return Math.max(-most, Math.min(most, at));
  };
  const rules = { pictures, neighbour, fitScale, clampScale, clampMove, isPicture: p => PICTURE.test(p) };
  if (typeof module !== "undefined" && module.exports) {
    module.exports = rules;
    return;
  }

  const style = document.createElement("style");
  style.textContent = `
#vb.gal-on{padding:0;overflow:hidden}
.gal{display:flex;flex-direction:column;width:100%;height:100%;min-height:0;background:var(--bg);outline:none;user-select:none}
.gal.whole{position:fixed;inset:0;z-index:60;height:auto;-webkit-app-region:no-drag}
.gal-stage{position:relative;flex:1;min-height:0;overflow:hidden;touch-action:none;outline:none}
.gal-stage img{position:absolute;left:50%;top:50%;max-width:none;-webkit-user-drag:none}
.gal-stage.big{cursor:grab}.gal-stage.big.drag{cursor:grabbing}
.gal-step{position:absolute;top:50%;width:40px;height:40px;margin-top:-20px;display:grid;place-items:center;border-radius:50%;background:color-mix(in srgb,var(--panel) 85%,transparent);border:1px solid var(--line2);color:var(--fg)}
.gal-step:hover{background:var(--hover)}.gal-step.prev{left:12px;transform:scaleX(-1)}.gal-step.next{right:12px}
.gal-bar{display:flex;align-items:center;gap:4px;flex:none;min-height:44px;padding:4px 12px;border-top:1px solid var(--line);font-size:12px;color:var(--muted)}
.gal-bar .gal-name{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.gal-bar button{min-width:32px;height:32px;padding:0 8px;display:grid;place-items:center;border-radius:6px;color:var(--fg);font-size:12px;flex:none}
.gal-bar button:hover{background:var(--hover)}.gal-bar .gal-zoom{min-width:52px}
.gal-bar svg,.gal-step svg{width:18px;height:18px}`;
  document.head.append(style);

  let box = null, // the view, made once
    img,
    stage,
    nameText,
    zoomText,
    wholeButton,
    steps,
    path = "",
    list = { dir: "", names: [], at: -1e9 },
    scale = 1, // of the picture's own size
    fitted = true, // follows the size of the window until the user zooms
    x = 0,
    y = 0;

  const room = () => ({ w: stage.clientWidth, h: stage.clientHeight });
  const fit = () => fitScale(img.naturalWidth, img.naturalHeight, room().w, room().h);
  function draw() {
    if (!img.naturalWidth) return;
    const r = room();
    if (fitted) scale = fit();
    x = clampMove(x, img.naturalWidth * scale, r.w);
    y = clampMove(y, img.naturalHeight * scale, r.h);
    img.style.transform = `translate(-50%,-50%) translate(${x}px,${y}px) scale(${scale})`;
    zoomText.textContent = Math.round(scale * 100) + "%";
    stage.classList.toggle("big", img.naturalWidth * scale > r.w + 1 || img.naturalHeight * scale > r.h + 1);
  }
  // keeps the point under the pointer where it is; without a pointer the middle
  function zoomTo(want, e) {
    const next = clampScale(want, fit()),
      r = stage.getBoundingClientRect(),
      k = stage.currentCSSZoom || 1,
      px = e ? (e.clientX - r.left - r.width / 2) / k : 0,
      py = e ? (e.clientY - r.top - r.height / 2) / k : 0;
    x = px - ((px - x) * next) / scale;
    y = py - ((py - y) * next) / scale;
    scale = next;
    fitted = Math.abs(next - fit()) < 0.001;
    draw();
  }
  function fitAgain() {
    fitted = true;
    x = y = 0;
    draw();
  }
  function toggleSize(e) {
    if (fitted && fit() < 1) zoomTo(1, e);
    else if (fitted) zoomTo(2, e);
    else fitAgain();
  }
  function step(n) {
    const name = neighbour(list.names, leaf(path), n);
    if (name) window.showInTab(path, list.dir + name);
  }
  const isWhole = () => box.classList.contains("whole");
  function whole(on) {
    if (on === isWhole()) return;
    box.classList.toggle("whole", on);
    if (on) document.body.append(box);
    else $("#vb").append(box);
    wholeButton.title = on ? "Back to the viewer (Esc)" : "Fill the window (F)";
    wholeButton.setAttribute("aria-label", wholeButton.title);
    wholeButton.setAttribute("aria-pressed", String(on));
    stage.focus({ preventScroll: true });
    draw();
  }
  function onKey(e) {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const act = {
      ArrowRight: () => step(1),
      ArrowLeft: () => step(-1),
      "+": () => zoomTo(scale * STEP),
      "=": () => zoomTo(scale * STEP),
      "-": () => zoomTo(scale / STEP),
      0: fitAgain,
      1: () => zoomTo(1),
      f: () => whole(!isWhole()),
      F: () => whole(!isWhole()),
      Escape: isWhole() ? () => whole(false) : null,
    }[e.key];
    if (!act) return;
    e.preventDefault();
    e.stopPropagation();
    act();
  }
  function button(cls, title, inner, act) {
    const b = document.createElement("button");
    b.type = "button";
    b.className = cls;
    b.title = title;
    b.setAttribute("aria-label", title);
    if (P[inner]) b.innerHTML = svg(inner);
    else b.textContent = inner;
    b.onclick = act;
    return b;
  }
  function build() {
    box = document.createElement("div");
    box.className = "gal";
    stage = document.createElement("div");
    stage.className = "gal-stage";
    stage.tabIndex = 0;
    stage.setAttribute("role", "group");
    stage.setAttribute("aria-label", "Picture");
    img = document.createElement("img");
    img.draggable = false;
    img.onload = draw;
    steps = [
      button("gal-step prev", "Previous picture (Left)", "right", () => step(-1)),
      button("gal-step next", "Next picture (Right)", "right", () => step(1)),
    ];
    stage.append(img, ...steps);
    const bar = document.createElement("div");
    bar.className = "gal-bar";
    nameText = document.createElement("span");
    nameText.className = "gal-name";
    nameText.setAttribute("role", "status");
    zoomText = button("gal-zoom", "Fit or full size (double-click the picture)", "100%", () => toggleSize());
    wholeButton = button("gal-whole", "Fill the window (F)", "zoom", () => whole(!isWhole()));
    bar.append(
      nameText,
      button("gal-out", "Zoom out (-)", "minus", () => zoomTo(scale / STEP)),
      zoomText,
      button("gal-in", "Zoom in (+)", "plus", () => zoomTo(scale * STEP)),
      wholeButton,
    );
    box.append(stage, bar);
    box.addEventListener("keydown", onKey);
    stage.addEventListener("dblclick", e => !e.target.closest("button") && toggleSize(e));
    // a pinch arrives as a wheel with Ctrl on Windows and as gestures on a Mac
    stage.addEventListener(
      "wheel",
      e => {
        e.preventDefault();
        e.stopPropagation();
        if (e.ctrlKey || e.metaKey) return zoomTo(scale * Math.exp(-e.deltaY * 0.01), e);
        x -= e.deltaX;
        y -= e.deltaY;
        draw();
      },
      { passive: false },
    );
    let pinch = 1;
    stage.addEventListener("gesturestart", e => {
      e.preventDefault();
      pinch = scale;
    });
    stage.addEventListener("gesturechange", e => {
      e.preventDefault();
      zoomTo(pinch * e.scale, e);
    });
    let from = null;
    stage.addEventListener("pointerdown", e => {
      if (e.button || e.target.closest("button")) return;
      from = { x: e.clientX, y: e.clientY, x0: x, y0: y };
      stage.setPointerCapture(e.pointerId);
      stage.classList.add("drag");
    });
    stage.addEventListener("pointermove", e => {
      if (!from) return;
      const k = stage.currentCSSZoom || 1;
      x = from.x0 + (e.clientX - from.x) / k;
      y = from.y0 + (e.clientY - from.y) / k;
      draw();
    });
    const drop = () => {
      from = null;
      stage.classList.remove("drag");
    };
    stage.addEventListener("pointerup", drop);
    stage.addEventListener("pointercancel", drop);
    new ResizeObserver(draw).observe(stage);
  }
  function label() {
    const at = list.names.indexOf(leaf(path)),
      many = at >= 0 && list.names.length > 1;
    nameText.textContent = (many ? at + 1 + " of " + list.names.length + " · " : "") + leaf(path);
    nameText.title = path;
    for (const b of steps) b.hidden = !many;
  }

  root.Gallery = {
    // o = the answer to "read" with a picture in o.text
    show(b, o) {
      if (!box) build();
      const other = o.path !== path;
      path = o.path;
      if (other) {
        fitted = true;
        x = y = 0;
      }
      img.alt = leaf(path);
      img.src = o.text;
      if (!isWhole()) b.append(box);
      b.classList.add("gal-on");
      const dir = path.slice(0, path.length - leaf(path).length);
      if (dir !== list.dir) list = { dir, names: [], at: -1e9 };
      // each picture of another machine would be fetched over the network
      if (!MPath.is(path) && performance.now() - list.at > LIST_FRESH_MS) {
        list.at = performance.now();
        J({ t: "ls", rid: EX.rid++, path: dir.length > 1 && !/^[A-Za-z]:\\$/.test(dir) ? dir.slice(0, -1) : dir });
      }
      label();
      draw();
    },
    listed(o) {
      if (!box || !list.dir) return;
      const end = /[\\/]$/.test(o.path) ? o.path : o.path + (Os.mac ? "/" : "\\");
      if (end !== list.dir) return;
      list.names = pictures(o.items);
      label();
    },
    // something that is no picture is shown now
    close() {
      if (!box) return;
      whole(false);
      box.remove();
      img.removeAttribute("src"); // a large picture does not stay in memory
      path = "";
      $("#vb").classList.remove("gal-on");
    },
  };
})(typeof self !== "undefined" ? self : this);
