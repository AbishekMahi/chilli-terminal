// Where the sessions are: "left" (a panel, the default), "right" (the same panel mirrored), "top" or "bottom" (a strip). The one #cards
// list is moved between the places. Body classes: "tabs-top" for both strips, plus "tabs-bottom", and "tabs-right".
(function () {
  "use strict";
  const css = `
#tstrip{display:none}
body.tabs-top #app{grid-template-rows:40px 34px 1fr 32px}
body.tabs-top #tstrip{display:flex;align-items:stretch;min-width:0;background:var(--bar);border-bottom:1px solid var(--line);height:34px}
body.tabs-top #side,body.tabs-top #bSide{display:none}
#tsc{flex:1;min-width:0;overflow-x:auto;overflow-y:hidden;scrollbar-width:none;display:flex;overscroll-behavior:contain}
#tsc::-webkit-scrollbar{display:none}
#tstrip .tsa,#tstrip .tsp{flex:none;width:26px;border:0;background:none;color:var(--muted);cursor:pointer;font:15px/1 Inter,sans-serif;display:grid;place-items:center}
#tstrip .tsa:hover,#tstrip .tsp:hover{color:var(--fg);background:var(--hover)}
#tstrip .tsa[hidden]{display:none}#tstrip .tsp svg{width:15px;height:15px;fill:none;stroke:currentColor;stroke-width:1.6;stroke-linecap:round}
body.tabs-top #cards{display:flex;flex-direction:row;flex:none;overflow:visible;align-items:stretch}
body.tabs-top #cards .card{height:34px;min-width:96px;max-width:220px;padding:0 4px 0 9px;gap:7px;border-bottom:0;border-right:1px solid var(--line);border-top:2px solid transparent;box-sizing:border-box}
body.tabs-top #cards .card.grouped{border-top-color:var(--gc)}
body.tabs-top #cards .card .b,body.tabs-top #cards .card .cm{display:none}
body.tabs-top #cards .card .ci{width:18px;height:20px}body.tabs-top #cards .card .ci svg{width:11px;height:11px}
body.tabs-top #cards .card.on{background:var(--sel);box-shadow:inset 0 -2px var(--accent)}
body.tabs-top #cards .card.on::before{display:none}
.card .cx{display:none}
body.tabs-top #cards .card .cx{display:grid;place-items:center;flex:none;width:20px;height:20px;border:0;border-radius:5px;background:none;color:var(--muted);cursor:pointer;font:15px/1 Inter,sans-serif;opacity:.55}
body.tabs-top #cards .card:hover .cx,body.tabs-top #cards .card.on .cx{opacity:1}body.tabs-top #cards .card .cx:hover{background:var(--hover);color:var(--fg)}
body.tabs-top #cards .card.dropB::after,body.tabs-top #cards .card.dropA::after{top:4px;bottom:4px;left:auto;right:auto;width:2px;height:auto}
body.tabs-top #cards .card.dropB::after{left:-1px}body.tabs-top #cards .card.dropA::after{right:-1px}
body.tabs-top #cards .ghead{margin:5px 3px 5px 6px;padding:0 9px;border:1px solid var(--gc);border-radius:12px;background:color-mix(in srgb,var(--gc) 18%,transparent);color:var(--fg);flex:none;max-width:170px;gap:6px}
body.tabs-top #cards .ghead.dropB{box-shadow:-3px 0 0 var(--accent)}body.tabs-top #cards .ghead.dropA{box-shadow:3px 0 0 var(--accent)}
body.tabs-top #cards .ghead.shut .gcar{transform:rotate(90deg)}
body.tabs-top #cards .gtail{min-height:0;flex:none;width:28px}
body.tabs-top #cards .note{padding:9px 12px;white-space:nowrap}
body.tabs-bottom #app{grid-template-rows:40px 1fr 34px 32px}
body.tabs-bottom #tstrip{border-bottom:0;border-top:1px solid var(--line)}
body.tabs-bottom #cards .card{border-top:0;border-bottom:2px solid transparent}
body.tabs-bottom #cards .card.grouped{border-bottom-color:var(--gc)}
body.tabs-bottom #cards .card.on{box-shadow:inset 0 2px var(--accent)}
body.tabs-right #side{order:5;border-right:0;border-left:1px solid var(--line)}
body.tabs-right #side .grip{right:auto;left:-3px}
body.tabs-right #body.narrow #side{left:auto;right:0;box-shadow:-8px 0 24px #000a}
body.tabs-right #cards .card.on::before{left:auto;right:0;border-radius:3px 0 0 3px}
body.tabs-right #cards .card.grouped{padding-left:14px;padding-right:22px;box-shadow:inset -2px 0 0 color-mix(in srgb,var(--muted) 30%,transparent)}`;
  const st = document.createElement("style");
  st.textContent = css;
  document.head.appendChild(st);

  const strip = document.createElement("div");
  strip.id = "tstrip";
  const left = document.createElement("button"),
    right = document.createElement("button"),
    sc = document.createElement("div"),
    plus = document.createElement("button");
  left.className = right.className = "tsa";
  left.textContent = "‹";
  right.textContent = "›";
  left.title = "Earlier sessions";
  right.title = "Later sessions";
  sc.id = "tsc";
  plus.className = "tsp";
  plus.title = "New session or launcher";
  plus.innerHTML = svg("plus");
  strip.append(left, sc, right, plus);
  $("#app").insertBefore(strip, $("#body"));
  left.onclick = () => sc.scrollBy({ left: -240, behavior: "smooth" });
  right.onclick = () => sc.scrollBy({ left: 240, behavior: "smooth" });
  plus.onclick = e => {
    e.stopPropagation();
    plusMenu(plus);
  };
  // the wheel scrolls the strip sideways
  sc.addEventListener(
    "wheel",
    e => {
      if (Math.abs(e.deltaY) > Math.abs(e.deltaX)) {
        sc.scrollLeft += e.deltaY;
        e.preventDefault();
      }
    },
    { passive: false },
  );
  // near an edge while dragging a tab: keep scrolling that way
  sc.addEventListener("dragover", e => {
    const r = sc.getBoundingClientRect(),
      edge = 36;
    if (e.clientX < r.left + edge) sc.scrollLeft -= 14;
    else if (e.clientX > r.right - edge) sc.scrollLeft += 14;
  });
  let arT = 0;
  const arrows = () => {
    if (arT) return;
    arT = requestAnimationFrame(() => {
      arT = 0;
      const over = sc.scrollWidth > sc.clientWidth + 1;
      left.hidden = !over || sc.scrollLeft <= 0;
      right.hidden = !over || sc.scrollLeft + sc.clientWidth >= sc.scrollWidth - 1;
    });
  };
  sc.addEventListener("scroll", arrows, { passive: true });
  new ResizeObserver(arrows).observe(sc);

  // On the right the edge to drag is the left one. Handled in the capture phase, before the handler in layout.js, which measures from the
  // panel's left side.
  const side = $("#side");
  side.addEventListener(
    "mousedown",
    e => {
      const g = e.target;
      if (pos !== "right" || !g.classList || !g.classList.contains("grip")) return;
      e.preventDefault();
      e.stopPropagation();
      const key = g.dataset.w || "sw",
        rgt = side.getBoundingClientRect().right;
      g.classList.add("on");
      document.body.style.userSelect = "none";
      let width = 0;
      const mv = ev => {
        width = Math.max(160, Math.min(600, rgt - ev.clientX));
        document.documentElement.style.setProperty("--" + key, width + "px");
      };
      const up = () => {
        if (width) store.set(key, Math.round(width));
        removeEventListener("mousemove", mv);
        removeEventListener("mouseup", up);
        g.classList.remove("on");
        document.body.style.userSelect = "";
        fitAll();
      };
      addEventListener("mousemove", mv);
      addEventListener("mouseup", up);
    },
    true,
  );

  const cards = $("#cards"),
    home = cards.parentNode,
    homeNext = cards.nextSibling;
  const POS = ["left", "top", "bottom", "right"];
  let pos = "left";
  const norm = p => (POS.includes(p) ? p : "left");
  const want = () => norm(CFG.tabs && CFG.tabs.position);
  const horiz = p => p === "top" || p === "bottom";
  function apply() {
    const p = want();
    if (p === pos) return;
    pos = p;
    lastOn = null;
    const b = document.body.classList;
    b.toggle("tabs-top", horiz(p));
    b.toggle("tabs-bottom", p === "bottom");
    b.toggle("tabs-right", p === "right");
    if (horiz(p)) {
      sc.appendChild(cards);
      $("#app").insertBefore(strip, p === "bottom" ? $("#status") : $("#body"));
    } else home.insertBefore(cards, homeNext && homeNext.parentNode === home ? homeNext : null);
    drawCards();
    arrows();
    requestAnimationFrame(() => {
      if (typeof fitAll === "function") fitAll();
    });
  }
  window.tabPositions = POS;
  // saved like the other choices of the user; config.json can have it too: "tabs": {"position": "top"}
  window.setTabPosition = function (p) {
    p = norm(p);
    if (typeof setPrefExt === "function") setPrefExt("tabs.position", p);
    CFG.tabs = { ...(CFG.tabs || {}), position: p };
    apply();
  };
  // Only when the active tab changes. On every redraw it would jump back under the mouse of a user who scrolled the strip.
  let lastOn = null;
  const draw0 = window.drawCards;
  window.drawCards = function () {
    draw0();
    if (horiz(pos)) {
      arrows();
      const on = cards.querySelector(".card.on"),
        id = on ? on.dataset.id : null;
      if (on && id !== lastOn) on.scrollIntoView({ inline: "nearest", block: "nearest" });
      lastOn = id;
    }
  };
  const cfg0 = window.applyConfig;
  window.applyConfig = function () {
    cfg0.apply(this, arguments);
    apply();
  };
  apply();
})();
