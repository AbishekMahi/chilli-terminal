"use strict";
const $ = id => document.getElementById(id);
const el = (tag, cls, text) => Object.assign(document.createElement(tag), { className: cls || "", textContent: text || "" });
const calm = matchMedia("(prefers-reduced-motion: reduce)");
// text below the scene instead of beside it, as in style.css
const stacked = matchMedia("(max-width: 900px) and (min-height: 521px)");

// The download for this computer comes first, and so does its picture
const mac = /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent);
document.documentElement.classList.toggle("not-mac", !mac);
if (!mac) {
  for (const img of document.querySelectorAll('img[src^="assets/mac-split"]')) {
    const win = s => s.replaceAll("assets/mac-split", "assets/win-split");
    img.srcset = win(img.srcset);
    img.src = win(img.getAttribute("src"));
    img.alt = img.alt.replace("on a Mac", "on Windows");
  }
  const awake = document.querySelector(".foot .awake");
  if (awake) awake.textContent = "PC stays awake";
}
for (const get of document.querySelectorAll(".get")) {
  const other = get.querySelector(mac ? '[data-os="win"]' : '[data-os="mac"]');
  other.classList.add("second");
  get.append(other);
}
// On a phone the links are in a menu, and the bar makes room while the page is scrolled down
const menu = on => {
  $("menu").setAttribute("aria-expanded", on);
  $("nav").classList.toggle("on", on);
};
$("menu").onclick = () => menu(!$("nav").classList.contains("on"));
addEventListener("keydown", e => {
  if (e.key !== "Escape" || !$("nav").classList.contains("on")) return;
  menu(false);
  $("menu").focus();
});
addEventListener("pointerdown", e => $("top").contains(e.target) || menu(false));
let last = scrollY;
addEventListener("scroll", () => {
  const y = scrollY;
  if (Math.abs(y - last) < 6) return;
  // the bar never covers the window of the story on a phone
  const r = (innerWidth <= 900 || innerHeight <= 520) && $("story") && $("story").getBoundingClientRect();
  const down = (y > last && y > 80) || (r && r.top < 90 && r.bottom > 400);
  $("top").classList.toggle("up", down);
  if (down) menu(false);
  last = y;
}, { passive: true });
$("top").addEventListener("focusin", e => e.target.matches(":focus-visible") && $("top").classList.remove("up"));
if ($("copy"))
  $("copy").onclick = async () => {
    try {
      await navigator.clipboard.writeText($("brew").textContent);
      $("copy").lastChild.textContent = "Copied";
    } catch {
      getSelection().selectAllChildren($("brew"));
      $("copy").lastChild.textContent = "Selected, now copy it";
    }
    setTimeout(() => ($("copy").lastChild.textContent = "Copy"), 2500);
  };
for (const b of document.querySelectorAll(".pick button"))
  b.onclick = () => {
    $("sample").dataset.look = b.dataset.look;
    for (const x of document.querySelectorAll(".pick button")) x.setAttribute("aria-pressed", x === b);
  };
if ($("story")) night();
if ($("shows")) shows();

function night() {
  /* ---------- the sky: colour, height of the sun and the moon in % of the screen, stars ---------- */
  const SKY = {
    sunset: [[255, 138, 0], 34, 120, 0],
    evening: [[244, 92, 52], 62, 120, 0],
    dusk: [[96, 34, 92], 108, 70, 0.3],
    night: [[33, 25, 78], 125, 3, 0.9],
    deep: [[18, 18, 52], 125, 8, 1],
    dawn: [[255, 178, 138], 58, -40, 0],
    day: [[207, 230, 238], -70, -40, 0],
    // the next evening: the moon stays away, so it never crosses the text
    again: [[255, 138, 0], 34, -40, 0],
  };
  // [sun, moon, stars, how much of the sun shows] when the text is below the scene: they fade, so they never cross the text
  const LOW = new Map([[SKY.sunset, [70, 1, 0, 1]], [SKY.evening, [42, 1, 0, 1]], [SKY.dusk, [42, 1, 0.3, 0]], [SKY.night, [42, 1, 0.9, 0]], [SKY.deep, [42, 1, 1, 0]], [SKY.dawn, [42, 1, 0, 1]], [SKY.day, [70, 1, 0, 0]], [SKY.again, [70, 1, 0, 1]]]);
  const sun = el("div", "sun"), moon = el("div", "moon"), stars = el("div", "stars");
  // stars only near the top and the bottom edge, where no text is read
  stars.style.boxShadow = Array.from({ length: 70 }, (_, n) => {
    const x = (n * 61.8034) % 100, y = (n * 37.7) % 34, big = n % 6 === 0;
    return `${x.toFixed(1)}vw ${(y < 19 || stacked.matches ? y / 5 : y + 64).toFixed(1)}vh 0 ${big ? 1 : 0}px ${big ? "#ffd23f" : "#fff1dc"}`;
  }).join();
  document.body.prepend(stars, moon, sun);
  const marks = [...document.querySelectorAll("[data-sky]")], chapters = [...document.querySelectorAll(".chapters article")];
  const lum = c => c.map(v => ((v /= 255) <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)).reduce((a, v, i) => a + v * [0.2126, 0.7152, 0.0722][i], 0);
  let scene = -1;
  function paint() {
    const small = stacked.matches, mid = innerHeight / 2, root = document.documentElement;
    const at = marks.map(m => {
      const r = m.getBoundingClientRect();
      // on a phone the scene changes when the top of its part comes up, so the colour does too
      return { y: small && chapters.includes(m) ? r.top + innerHeight * 0.08 : r.top + r.height / 2, k: SKY[m.dataset.sky] };
    });
    // the first section is higher than its middle suggests: at the very top the sky is a full sunset
    at[0].y = Math.min(at[0].y, mid - scrollY);
    let i = at.findIndex(a => a.y > mid);
    if (i < 0) i = at.length;
    const a = at[Math.max(0, i - 1)], b = at[Math.min(at.length - 1, i)];
    // the colour holds while a text is read and changes between two texts
    let p = b.y > a.y ? (mid - a.y) / (b.y - a.y) : 0;
    p = Math.min(1, Math.max(0, (p - 0.25) / 0.5));
    p = p * p * (3 - 2 * p);
    // on a phone the text is below the window: the sun looks out beside the window and the moon stays above
    const val = (k, n) => (small ? LOW.get(k)[n - 1] : k[n] ?? 1);
    const mix = n => val(a.k, n) + (val(b.k, n) - val(a.k, n)) * p, c = a.k[0].map((v, n) => Math.round(v + (b.k[0][n] - v) * p));
    root.style.setProperty("--sky", `rgb(${c})`);
    root.style.setProperty("--ink", lum(c) > 0.19 ? "#1a1026" : "#fff1dc");
    sun.style.transform = `translateY(${mix(1)}vh)`;
    moon.style.transform = `translateY(${mix(2)}vh)`;
    stars.style.opacity = mix(3);
    sun.style.opacity = mix(4);
    moon.style.opacity = small ? mix(3) : 1;
    const g = $("grow").getBoundingClientRect(), t = Math.min(1, Math.max(0, (innerHeight - g.top) / (innerHeight * 0.8)));
    $("grow").style.transform = calm.matches ? "" : `perspective(1400px) rotateX(${(1 - t) * 14}deg) scale(${0.84 + 0.16 * t})`;
    let near = 0;
    chapters.forEach((ch, n) => {
      // small screens: the scene changes at the moment when the next text reaches its place below it
      const from = small && n ? $("shut").parentElement.offsetHeight + 14 : innerHeight * 0.6;
      if (ch.getBoundingClientRect().top < from) near = n;
    });
    if (near !== scene) go(near);
    chapters.forEach((ch, n) => ch.classList.toggle("now", n === near));
  }
  let asked = false;
  const later = () => {
    if (asked) return;
    asked = true;
    requestAnimationFrame(() => ((asked = false), paint()));
  };
  addEventListener("scroll", later, { passive: true });
  addEventListener("resize", later);
  const jump = n => chapters[n].scrollIntoView({ block: stacked.matches ? "start" : "center", behavior: calm.matches ? "auto" : "smooth" });

  /* ---------- a small model of the window. "?" stops and asks, + and - are lines of a change ---------- */
  const S = [
    { name: "Limit repeated sign-ins", dir: "api-server", at: 3, files: ["src/", "tests/", "package.json", "README.md"], steps: [
      "> Block an address after five wrong passwords", "● Reading src/sign-in.js", "● I need to run the sign-in tests.", "?npm test -- sign-in",
      "● 14 passed, 0 failed", "+ if (tries > 5) return wait(minutes(15));", "● Added the limit and a clear message.", "● Now I want to check the style.",
      "?npm run lint", "● No problems found", "● Writing a test for the waiting time", "● 15 passed, 0 failed", "● Checking the sign-up page for the same case" ] },
    { name: "Rewrite the install page", dir: "docs-site", at: 3, files: ["docs/", "theme/", "package.json", "README.md"], steps: [
      "> Make the install page shorter", "● Reading docs/install.md", "● Three steps say the same thing.", "- Before you begin, please make sure that", "+ You need Node 22 or later.",
      "● Checking every link on the page", "● 18 links work, 1 is old", "+ [Release notes](/changes)", "● Reading it once more from the start" ] },
    { name: "Add a discount code", dir: "web-shop", at: 4, files: ["docs/", "src/", "tests/", "package.json", "README.md"], steps: [
      "> Add a discount code field to the checkout", "● Reading src/checkout.js", "- const total = sum(items);", "+ const total = sum(items) - off(code);",
      "● Running the checkout tests", "● 12 passed, 0 failed", "● Trying a code that does not exist", "+ showNote('This code is not known');", "● Looking at the page on a small screen" ] },
    { name: "Test watcher", dir: "web-shop", at: 2, shell: true, files: ["docs/", "src/", "tests/", "package.json", "README.md"], steps: [
      "$ npm test -- --watch", "Waiting for changes", "checkout.js changed", "12 passed, 0 failed", "cart.js changed", "31 passed, 0 failed" ] },
  ];
  const KEEP = 40, icons = JSON.parse($("icons").textContent);
  for (const s of S) {
    s.lines = s.steps.slice(0, s.at).map(text => ({ text }));
    s.missed = 0;
  }
  let cur = S[0], open = true, panel = false;
  const asking = () => S.find(s => s.asks);
  function add(s, text) {
    s.lines.push({ text, fresh: !open });
    if (s.lines.length > KEEP) s.lines.shift();
    if (!open) s.missed++;
  }
  function step(s) {
    if (s.asks) return;
    if (s.at >= s.steps.length) s.at = 1;
    const x = s.steps[s.at];
    if (x[0] !== "?") return s.at++, add(s, x);
    // a question waits for the part of the page that tells about it
    if (scene === 1 || scene === 3) s.asks = x.slice(1);
  }
  // brings the first session to its next question, so the part about questions always has one
  function ask() {
    for (let n = 0; !asking() && n < 30; n++) step(S[0]);
  }
  const kind = t => ({ ">": "me", "+": "add", "-": "del", $: "dim", "●": "say" })[t[0]] || "";
  for (const s of S) {
    const li = el("li"), b = el("button"), nm = el("span", "nm"), hex = el("span", "hex");
    hex.innerHTML = s.shell ? icons.term : icons.claude;
    hex.setAttribute("aria-hidden", "true");
    nm.append(el("span", "", s.name), el("i"));
    b.append(hex, nm, el("small"));
    b.onclick = () => ((cur = s), draw());
    s.row = b;
    li.append(b);
    $("list").append(li);
    s.bg = el("li");
    s.bg.append(el("span", "", s.name), el("span"));
    $("bg").append(s.bg);
  }
  function draw() {
    const q = asking();
    $("count").textContent = q ? 1 : 0;
    $("count").className = q ? "" : "zero";
    for (const s of S) {
      s.row.className = (s.asks ? "ask" : "work") + (s.shell ? " shell" : "");
      s.row.setAttribute("aria-current", s === cur);
      s.row.lastChild.textContent = (s.asks ? "Waiting for you · " : "Working · ") + s.dir;
      s.bg.className = s.asks ? "ask" : "";
      s.bg.lastChild.textContent = s.asks ? "waits for you" : s.missed + (s.missed === 1 ? " new line" : " new lines");
    }
    $("out").replaceChildren(...cur.lines.map(l => el("p", kind(l.text) + (l.fresh ? " new" : ""), l.text)));
    $("root").textContent = cur.dir;
    $("cwd").textContent = "~/" + cur.dir;
    $("tree").replaceChildren(...cur.files.map(f => {
      const li = el("li");
      li.innerHTML = (f.endsWith("/") ? icons.right : "<i></i>") + icons.files[f];
      li.append(f.replace("/", ""));
      return li;
    }));
    $("panel").hidden = !panel;
    $("needs").setAttribute("aria-expanded", panel);
    $("ask").hidden = !q;
    $("none").hidden = !!q;
    if (q) {
      $("who").textContent = q.name;
      $("where").textContent = "Claude Code · ~/" + q.dir;
      $("cmd").textContent = $("pcmd").textContent = q.asks;
    }
    $("pn").textContent = S[0].name;
    $("ps").textContent = q ? "needs you" : "working";
    $("ps").className = q ? "ask" : "";
    $("pq").hidden = !q;
    $("pc").replaceChildren(...S[0].lines.slice(-7).map(l => el("p", l.text[0] === ">" ? "me" : "", l.text.replace(/^[>●] /, ""))));
  }
  function answer(yes) {
    const s = asking();
    if (!s) return;
    add(s, (yes ? "● Running " : "● Skipped ") + s.asks);
    s.asks = null;
    s.at++;
    cur = s;
    panel = false;
    $("say").textContent = s.name + " goes on.";
    if (open) $("needs").focus({ preventScroll: true });
    draw();
  }
  $("yes").onclick = $("pyes").onclick = () => answer(true);
  $("no").onclick = $("pno").onclick = () => answer(false);
  $("needs").onclick = () => ((panel = !panel), draw());
  $("hide").onclick = () => ((panel = false), $("needs").focus({ preventScroll: true }), draw());
  $("close").onclick = () => jump(2);
  $("open").onclick = () => jump(4);

  function show(id, on, cls) {
    $(id).classList.toggle(cls, cls === "off" ? !on : on);
    $(id).inert = !on;
  }
  function go(n) {
    const was = open;
    scene = n;
    open = n !== 2 && n !== 3;
    if (was && !open) for (const s of S) (s.missed = 0), s.lines.forEach(l => (l.fresh = false));
    if (n === 1 || n === 3) ask();
    if (n === 2) S.forEach(step);
    // by the morning every session has written something, also for a visitor who scrolls fast
    if (n === 4) {
      open = false;
      for (const s of S) while (!s.asks && s.missed < 3 && s.steps[s.at]?.[0] !== "?") step(s);
      open = true;
      cur = S.reduce((a, b) => (b.missed > a.missed ? b : a));
    }
    if (n < 2) for (const s of S) s.lines.forEach(l => (l.fresh = false));
    panel = n === 1;
    show("win", open, "off");
    show("shut", n === 2, "on");
    show("phone", n === 3, "on");
    draw();
  }
  let seen = false, turn = 0;
  new IntersectionObserver(e => (seen = e[e.length - 1].isIntersecting)).observe(document.querySelector(".desk"));
  setInterval(() => {
    if (!seen || document.hidden || calm.matches) return;
    step(S[turn++ % S.length]);
    draw();
  }, 900);
  paint();
}

/* ---------- the features after the story ---------- */
function shows() {
  // marks one button of a group as chosen and tells which one it is
  const choose = (query, then) => {
    const all = [...document.querySelectorAll(query)];
    for (const b of all)
      b.onclick = () => {
        for (const x of all) x.setAttribute("aria-pressed", x === b);
        then(b, all.indexOf(b));
      };
  };
  choose("#split .seg button", b => ($("panes").dataset.l = b.dataset.l));
  choose(".pg button", b => {
    $("tag").textContent = b.dataset.t;
    $("qn").textContent = b.dataset.q;
    $("res").textContent = "";
  });
  $("send").onclick = () => ($("res").textContent = "● " + $("tag").textContent + " sent to Add a discount code");
  const about = ["Who calls this function?", "Why was this changed?", "What if the code is unknown?", "Can this be negative?", "Is there a test for this?", "Is this rounded?"];
  choose(".ln button", (b, i) => {
    $("lno").textContent = "Line " + b.querySelector("i").textContent;
    $("lq").textContent = about[i];
  });
  // the old picture stays until the new one is ready, and the last click wins
  let mood = 0;
  choose("#mb button", b => {
    const turn = ++mood, next = new Image();
    next.onload = () => {
      if (turn !== mood) return;
      $("mood").src = next.src;
      $("mood").alt = b.dataset.alt;
      if (!calm.matches) $("mood").animate({ opacity: [0.3, 1] }, 300);
    };
    next.src = b.dataset.src;
  });
  $("rain").onclick = () => document.querySelector('[data-src$="mood-rain.webp"]').click();
  let at = 0;
  $("nx").onclick = () => {
    const all = [...$("tasks").children];
    at = at < all.length ? at + 1 : 0;
    all.forEach((li, i) => (li.className = i < at ? "done" : i === at ? "run" : ""));
    $("nx").textContent = at < all.length ? "Finish this task" : "Start again";
  };
}
