// How the session list looks: arranged by who needs you, by folder or by hand; three sizes (roomy, slim, hexes); a second line
// that says what a session is doing. Page preferences list.arrange, list.size and list.line on top of config.json. tabs.js
// asks ListView while it draws. The place of the list is tabs.position (tabstrip.js).
(function () {
  "use strict";
  const OPT = {
    arrange: [
      ["need", "Needs you first"],
      ["folder", "Folder"],
      ["mine", "My order"],
    ],
    size: [
      ["roomy", "Roomy"],
      ["slim", "Slim"],
      ["hex", "Hexes"],
    ],
    line: [
      ["doing", "Doing"],
      ["folder", "Folder"],
      ["none", "Nothing"],
    ],
  };
  const DEF = { arrange: "mine", size: "roomy", line: "doing" };
  const get = k => {
    const v = CFG.list && CFG.list[k];
    return OPT[k].some(o => o[0] === v) ? v : DEF[k];
  };
  // what a session is doing: key for the order and colour, word for the second line and the tooltip
  function state(t) {
    if (t.ended) return ["quiet", "Ended"];
    if (t.asking) return ["need", "Waiting for you"];
    if (t.limit) return ["need", "Plan limit reached"];
    if (t.error) return ["need", "Stopped with an error"];
    if (t.busy) return ["work", "Working"];
    if (t.done) return ["done", "Finished"];
    return ["quiet", t.kind === "claude" || t.agentExe ? "Ready" : "Shell"];
  }
  const SEC = [
    ["need", "Needs you"],
    ["work", "Working"],
    ["done", "Finished"],
    ["quiet", "Quiet"],
  ];
  // the list in sections: [{key,name,list}]; null = my order (tabs.js draws it with the user's groups)
  function sections(list) {
    const a = get("arrange");
    if (a === "mine") return null;
    if (a === "need")
      return SEC.map(([k, n]) => ({ key: k, name: n, list: list.filter(t => state(t)[0] === k) })).filter(
        s => s.list.length,
      );
    const by = new Map();
    for (const t of list) {
      const k = t.machine ? "m" + t.machine.mid : (t.cwd || "").replace(/[\\/]+$/, "").toLowerCase();
      if (!by.has(k))
        by.set(k, {
          key: "folder",
          name: t.machine ? Machines.nameOf(t.machine.mid) : leaf(t.cwd || "") || "No folder",
          tip: t.cwd || "",
          list: [],
        });
      by.get(k).list.push(t);
    }
    return [...by.values()];
  }
  const order = () => {
    const s = sections(tabs);
    return s ? s.flatMap(x => x.list) : tabs;
  };
  function sub(t, where) {
    const l = get("line");
    if (l === "none") return "";
    if (l === "folder" || t.machine) return where;
    const f = t.cwd ? leaf(t.cwd) : "";
    return state(t)[1] + (f ? "  ·  " + f : "");
  }
  function set(k, v) {
    if (k === "arrange") setPrefExt("list.arrange", v);
    else if (k === "size") setPrefExt("list.size", v);
    else setPrefExt("list.line", v);
    CFG.list = { ...(CFG.list || {}), [k]: v };
    apply();
    drawCards();
  }
  let was = "";
  function apply() {
    const s = get("size"),
      b = document.body.classList;
    b.toggle("list-slim", s === "slim");
    b.toggle("list-hex", s === "hex");
    b.toggle("list-one", get("line") === "none");
    if (was && was !== s) requestAnimationFrame(() => fitAll());
    was = s;
  }

  // the look panel: every choice shows at once in the list behind it
  const ICON = {
    need: "bell",
    folder: "folder",
    mine: "order",
    roomy: "roomy",
    slim: "slim",
    hex: "comb",
    doing: "pulse",
    none: "minus",
    left: "side",
    right: "tools",
    top: "top",
    bottom: "bottom",
    on: "eye",
    off: "eyeOff",
  };
  let box = null,
    from = null;
  const mk = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x != null) e.textContent = x;
    return e;
  };
  function close() {
    if (!box) return;
    box.remove();
    box = null;
    document.removeEventListener("mousedown", out, true);
    document.removeEventListener("keydown", key, true);
  }
  const out = e => {
    if (box && !box.contains(e.target) && !(from && from.contains(e.target))) close();
  };
  const key = e => {
    if (e.key !== "Escape") return;
    e.preventDefault();
    e.stopPropagation();
    const f = from;
    close();
    if (f) f.focus();
  };
  function pick(name, opts, cur, fn) {
    const r = mk("div", "lvr"),
      g = mk("div", "lvs");
    g.setAttribute("role", "radiogroup");
    g.setAttribute("aria-label", name);
    for (const [v, l] of opts) {
      const b = mk("button", v === cur ? "on" : ""),
        i = mk("i");
      i.innerHTML = svg(ICON[v]);
      i.setAttribute("aria-hidden", "true");
      b.append(i, mk("span", "", l));
      b.type = "button";
      b.setAttribute("role", "radio");
      b.setAttribute("aria-checked", v === cur);
      b.onclick = () => {
        fn(v);
        draw();
        const f =
          box &&
          [...box.querySelectorAll("button")].find(
            x => x.textContent === l && x.closest('[aria-label="' + name + '"]'),
          );
        if (f) f.focus();
      };
      g.append(b);
    }
    r.append(mk("span", "", name), g);
    return r;
  }
  const listPlace = () => (CFG.tabs && CFG.tabs.position) || "left";
  function draw() {
    if (!box) return;
    box.textContent = "";
    box.append(
      mk("h3", "", "Session list"),
      pick("Arrange by", OPT.arrange, get("arrange"), v => set("arrange", v)),
      pick("Size", OPT.size, get("size"), v => set("size", v)),
      pick("Second line", OPT.line, get("line"), v => set("line", v)),
      pick(
        "Place",
        [
          ["left", "Left"],
          ["right", "Right"],
          ["top", "Top"],
          ["bottom", "Bottom"],
        ],
        listPlace(),
        v => {
          setTabPosition(v);
          put();
        },
      ),
      pick(
        "Files panel",
        [
          ["on", "Shown"],
          ["off", "Hidden"],
        ],
        showExp ? "on" : "off",
        v => {
          if ((v === "on") !== showExp) toggleExp();
        },
      ),
    );
    put();
  }
  function put() {
    if (!box) return;
    const a = [from, $("#bLook"), $("#tLook"), $("#sSet")].find(e => e && e.offsetWidth);
    const r = a.getBoundingClientRect(),
      w = box.offsetWidth,
      h = box.offsetHeight;
    from = a;
    // beside the list, never over it: the list shows what each choice does. Too narrow for that: under the button
    let x = r.left,
      y = r.bottom + h + 8 > innerHeight ? r.top - h - 6 : r.bottom + 6;
    const place = listPlace(),
      e = place === "left" || place === "right" ? $("#side") : $("#tstrip"),
      l = e && e.offsetWidth ? e.getBoundingClientRect() : null;
    if (l && place === "left" && l.right + w + 14 <= innerWidth) {
      x = l.right + 8;
      y = r.top;
    } else if (l && place === "right" && l.left - w - 14 >= 0) {
      x = l.left - w - 8;
      y = r.top;
    } else if (l && place === "top") y = l.bottom + 6;
    else if (l && place === "bottom") y = l.top - h - 6;
    box.style.left = Math.max(6, Math.min(x, innerWidth - w - 6)) + "px";
    box.style.top = Math.max(6, Math.min(y, innerHeight - h - 6)) + "px";
  }
  function open(a) {
    if (box) {
      close();
      return;
    }
    from = a || null;
    $("#menu").classList.remove("on");
    box = mk("div", "");
    box.id = "lview";
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-label", "Look of the session list");
    document.body.append(box);
    draw();
    document.addEventListener("mousedown", out, true);
    document.addEventListener("keydown", key, true);
  }
  for (const [id, before] of [
    ["bLook", $("#bNew")],
    ["tLook", $("#tstrip .tsp")],
  ])
    if (before) {
      const b = mk("button", id === "bLook" ? "ib" : "tsp");
      b.id = id;
      b.type = "button";
      b.title = "Look of the list: order, size, place";
      b.setAttribute("aria-label", "Look of the session list");
      b.innerHTML = svg("comb");
      b.onclick = e => {
        e.stopPropagation();
        open(b);
      };
      before.before(b);
    }
  const items0 = window.items;
  window.items = function () {
    const L = items0();
    L.push({ label: "Session list: change the look", hint: "order, size, place", fn: () => open() });
    L.push(
      { label: "Session list: needs you first", hint: "arrange", fn: () => set("arrange", "need") },
      { label: "Session list: by folder", hint: "arrange", fn: () => set("arrange", "folder") },
      { label: "Session list: my order", hint: "arrange", fn: () => set("arrange", "mine") },
    );
    return L;
  };
  const cfg0 = window.applyConfig;
  window.applyConfig = function () {
    const r = cfg0.apply(this, arguments);
    apply();
    return r;
  };
  window.ListView = { get, set, state, sections, order, sub, open, OPT };
  apply();
  if (tabs.length) drawCards();
})();
