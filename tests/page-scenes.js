// Scenes for tests/page-shots.js. Made-up sessions and folders only.
"use strict";
const fs = require("fs"),
  path = require("path");
const S = [
  { id: 1, kind: "claude", cwd: "C:\\work\\shop-app", name: "" },
  { id: 2, kind: "shell", cwd: "C:\\work\\api", name: "Dev server" },
  {
    id: 3,
    kind: "claude",
    cwd: "C:\\work\\a-very-long-folder-name-for-a-customer-project\\frontend",
    name: "Rewrite the checkout page and all of its tests today",
  },
];
const NOW = () => Date.now();
async function setup(p, s) {
  const names = JSON.stringify({ 1: "claude.exe", 3: "claude.exe" });
  await p.ev(`(()=>{localStorage.clear();Object.assign(__reply,{
    kinds:o=>({t:"kinds",ids:[1,3],agents:${names},solo:[1,3],rid:o.rid}),
    attach:o=>["O"+o.id+"\\nPS C:\\\\work> \\r\\n","Z"+o.id+"\\n"],
    ls:o=>({t:"ls",rid:o.rid,path:o.path,items:[{n:"src",d:true},{n:"tests",d:true},{n:"package.json"},{n:"README.md"}]}),
    mach:o=>o.op==="list"?{t:"mach",op:"list",machines:window.__mach||[]}:o.op==="online"?(window.__mach||[]).map(m=>({t:"mach",op:"online",mid:m.id,online:m.id!=="b2"})):o.rid&&window.__machReply&&__machReply[o.op]?{t:"mach",op:"done",rid:o.rid,...__machReply[o.op](o)}:null,
    remote:o=>o.op==="state"&&window.__phone?{t:"remote",op:"state",...__phone}:null,
    preview:o=>o.op==="status"?{t:"preview",ev:"state",open:false}:null,
    queueLoad:()=>({t:"queueData",data:""}),queueWho:o=>({t:"queueWho",id:o.id,seq:o.seq,agent:"claude"}),
    gitTrustList:()=>({t:"gitTrustList",items:window.__git||[]}),
    start:o=>o.op==="scan"?{t:"startInfo",version:"1.5.0",npm:false,agents:[{id:"claude",found:true},{id:"codex",found:false},{id:"opencode",found:false}],folders:o.folders}:null,
    mem:()=>({t:"mem",host:4e7,web:1.4e8,dmn:0})})})()`);
  if (s.before) await p.ev(s.before);
  // the page asked these at load time, before the answers above existed
  await p.host({
    t: "config",
    cfg: Object.assign({ theme: p.theme, help: { tourDone: true } }, s.cfg || {}),
    os: 26000,
    ver: "1.5.0",
    home: "C:\\Users\\me",
  });
  await p.host({ t: "mach", op: "list", machines: await p.ev("window.__mach||[]") });
  await p.host({ t: "queueData", data: "" });
  await p.host({
    t: "sessions",
    list: s.none ? [] : S.map(x => ({ ...x, alive: true })),
    saved: s.none ? [] : S.map(x => ({ ...x, hard: true })),
  });
  if (s.none) await p.host({ t: "newTab", kind: "claude", cwd: "", initial: true });
  await p.wait(500);
  await p.ev(`$("#toast").classList.remove("on");clearTimeout(toast.t)`);
}
const text = (id, s) => "O" + id + "\n" + s;
async function prompt(p, id, name) {
  const j = JSON.parse(fs.readFileSync(path.join(__dirname, "fixtures", "real-prompts", name + ".json"), "utf8")),
    rows = j.lines.slice(j.base).map(x => x[1]);
  await p.ev(`(()=>{const t=byId[${id}];t.fit.fit=()=>{};t.term.resize(${j.cols},${rows.length})})()`);
  await p.host(text(id, "\x1b[2J\x1b[3J\x1b[H" + rows.join("\r\n")));
  await p.wait(700);
}
const needs = async p => {
  await prompt(p, 3, "bash-fullscreen");
  await p.ev(
    `(()=>{const t=byId[2];t.done=true;agentFinished(t);t.doneAt=Date.now()-240000;NeedsYou.put({key:"w",session:0,title:"Watcher tickets",header:"",login:false,where:"Works on its own",text:"2 questions were left for you",note:"They were answered No, or are still open. ",command:"Dev server: git push origin main\\n  on the never-allowed list: git-push",buttons:[{label:"Watcher panel",main:true,fn(){}},{label:"Mark as read",fn(){}}]})})()`,
  );
};
const MACH = [
  {
    id: "a1",
    name: "Home server",
    address: "me@192.168.1.20",
    system: "Linux",
    key: "chilli",
    hasKey: true,
    access: "full",
    tmux: "yes",
    unlocked: true,
    connected: true,
  },
  {
    id: "b2",
    name: "A laptop with a very long name in the living room",
    address: "someone@laptop.long-domain-name.example.com:2222",
    key: "mine",
    access: "full",
  },
  {
    id: "c3",
    name: "Files only",
    address: "chilli-files@files.example.com",
    key: "chilli",
    hasKey: true,
    access: "folders",
  },
  { id: "d4", name: "New one", address: "me@10.0.0.4", key: "chilli", hasKey: false, access: "full" },
];
const mach =
  "window.__mach=" +
  JSON.stringify(MACH) +
  ";window.__machReply={check:()=>({data:{tmux:'yes',running:['s1']}}),hosts:()=>({data:['work-pi','backup']}),setup:()=>({data:{add:'mkdir -p ~/.ssh && echo \\'restrict,pty ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFakeFakeFakeFakeFakeFakeFakeFakeFakeFakeFake chilli\\' >> ~/.ssh/authorized_keys',line:'restrict,pty ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFake chilli',script:'sudo useradd chilli-files'}})}";
const phone = o =>
  "window.__phone=" +
  JSON.stringify(Object.assign({ on: false, devices: [], connected: [], fetch: -1, helper: true, left: 7000 }, o));
const WATCH = {
  t: "watcherList",
  active: true,
  autoWorkers: 3,
  list: [
    {
      info: {
        id: "w1",
        name: "tickets-12-23",
        state: "active",
        reason: "",
        root: 1,
        autonomy: "unattended",
        dryRun: false,
        scope: "chosen",
        sessions: [2, 3],
        workers: [3],
        ops: 41,
        maxOps: 2000,
        minutesLeft: 312,
        quiet: "",
        needsYou: 2,
        tasksTotal: 3,
        tasksOpen: 2,
      },
      needs: [
        {
          session: 3,
          tool: "Bash command",
          count: 2,
          at: "10:41",
          reason: "git-push",
          command: "git push origin main",
        },
        { session: 2, tool: "Fetch", count: 1, at: "10:52", reason: "network", command: "https://example.com/a" },
      ],
      tasks: [
        { id: 1, status: "done", title: "Fix the login error", doneWhen: "npm test passes" },
        { id: 2, status: "doing", title: "Write the migration" },
        { id: 3, status: "todo", title: "Update the docs" },
      ],
      log: ["10:40 read 3 ok", "10:41 answer 3 no"],
    },
  ],
};
const open = k => p => p.ev(`openSettings("${k}")`);
const SCENES = [
  {
    name: "main",
    go: async p => {
      await p.host({ t: "awake", held: true, why: "", n: 2 });
    },
  },
  { name: "needs-empty", go: p => p.click("#bNeeds") },
  {
    name: "needs",
    go: async p => {
      await needs(p);
      await p.click("#bNeeds");
      await p.wait(900);
    },
  },
  {
    name: "bell",
    go: async p => {
      await needs(p);
      await p.ev(`notify("exit",byId[2],"Exit code 1",true);notify("done",byId[3],"All 41 tests pass",true)`);
      await p.click("#bBell");
    },
  },
  { name: "awake-settings", go: open("awake") },
  {
    name: "problem-report",
    go: async p => {
      await p.ev(
        `__reply.report=()=>({t:"report",text:${JSON.stringify(
          "Chilli problem report\nChilli 1.6.0\nMicrosoft Windows 10.0.26300 X64\nPage engine WebView2 143.0.3650.96\n\nLast errors:\n2026-12-26 10:12:01 page: TypeError\n  preview.js:120:14 app.js:88:3\n",
        )}});openSettings("about")`,
      );
      await p.wait(400);
      await p.ev('[...document.querySelectorAll("button")].find(b=>b.textContent==="Problem report…").click()');
      await p.wait(400);
      if (!(await p.ev('/TypeError/.test(document.querySelector("#cfm .report").value)'))) throw new Error("no report");
      await p.ev('__sent.length=0;pageError(new TypeError("x"));pageError("text")');
      await p.wait(200);
      if ((await p.ev("__sent.filter(m=>/pageError/.test(m)).length")) !== 2)
        throw new Error("page errors are not logged");
    },
  },
  {
    name: "queue-empty",
    go: async p => {
      await p.ev("queueOpen(byId[1])");
      await p.wait(200);
    },
  },
  {
    name: "queue",
    go: async p => {
      await p.ev("queueOpen(byId[1])");
      await p.wait(200);
      for (const t of ["Fix the login error and run npm test", "Then update the change log. ".repeat(8)]) {
        await p.click("#qov textarea");
        await p.type(t);
        await p.click('=[...document.querySelectorAll("#qov .pill.go")][0]');
      }
      await p.host({ t: "queueTick" });
      await p.wait(200);
      await p.shot("top");
      await p.ev(`document.querySelector("#qov .qs").scrollTop=9999`);
    },
  },
  {
    name: "start",
    none: true,
    go: async p => {
      await p.wait(300);
      await p.click('.sag[data-a="codex"]');
      await p.wait(150);
      if (!(await p.ev("Os.mac||!!document.querySelector('#start .bsw')"))) throw new Error("no setup");
    },
  },
  {
    name: "start-recent",
    before: `store.set("recents",[{p:"C:\\\\work\\\\shop-app",a:"claude",c:""},{p:"C:\\\\work\\\\a-very-long-folder-name-for-a-customer-project\\\\frontend",a:"typed",c:"aider --model x"}])`,
    go: async p => {
      await p.ev("startPage.open()");
      await p.wait(300);
      await p.host({ t: "startFolder", ok: false, path: "C:\\nope" });
      await p.shot("top");
      await p.ev(`$("#start").scrollTop=9999`);
    },
  },
  {
    name: "missing",
    go: async p => {
      await p.ev("activate(byId[1])");
      await p.host({ t: "agentMissing", id: 1, agent: "codex", cwd: "C:\\work" });
      await p.wait(200);
    },
  },
  {
    name: "preview-empty",
    go: async p => {
      await p.host(text(1, "Local: http://localhost:5173/\r\n"));
      await p.wait(300);
      await p.ev("openPreview()");
      await p.wait(500);
    },
  },
  {
    name: "preview-on",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      await p.host({
        t: "preview",
        ev: "state",
        open: true,
        url: "http://localhost:5173/checkout",
        title: "Shop",
        back: true,
        blocked: 3,
        blockedHosts: ["cdn.example.com"],
        external: false,
        agent: false,
        agentPaused: true,
        keep: true,
        signed: true,
        engine: "separate",
        loadMs: 240,
        watch: true,
      });
      await p.host({ t: "preview", ev: "refused", why: "not a page on this PC", url: "https://example.com" });
      await p.ev("Preview.panel(true)");
      await p.wait(100);
    },
  },
  ...[
    ["down", { fail: "down" }],
    ["cert", { fail: "cert", url: "https://localhost:5173/", cert: { key: "localhost:5173", fp: "ab".repeat(32) } }],
    ["crashed", { fail: "crashed" }],
    ["waiting", { waiting: true, loading: true }],
  ].map(([n, x]) => ({
    name: "preview-" + n,
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, url: "http://localhost:5173/", ...x });
      await p.wait(100);
    },
  })),
  {
    // every session has its own preview; nothing of one shows in another
    name: "preview-two-sessions",
    go: async p => {
      const must = async (what, code) => {
        if (!(await p.ev(code)))
          throw new Error(
            "preview of two sessions: " +
              what +
              " " +
              (await p.ev("JSON.stringify([active&&active.id,V.path,V.tabs,tabs.map(t=>[t.id,t.vs])])")),
          );
      };
      await p.ev("__reply.preview=()=>null;activate(byId[1]);openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", sid: 1, open: true, url: "http://localhost:5173/", title: "One" });
      await p.wait(100);
      await must("shown in the first", "V.path===PVP&&Preview.isOpen()&&Preview.url()==='http://localhost:5173/'");
      await p.ev("window.__sent.length=0;activate(byId[2])");
      await p.wait(200);
      await must("not in the second", "!V.tabs.includes(PVP)&&!document.querySelector('.pv')&&!Preview.isOpen()");
      await must(
        "hidden, not closed",
        `(s=>s.some(o=>o.op==="rect"&&o.sid===1&&o.away)&&!s.some(o=>o.op==="close"))(__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.t==="preview"))`,
      );
      await p.host({ t: "preview", ev: "state", sid: 1, open: true, url: "http://localhost:5173/late", title: "Late" });
      await must("a late message draws nothing", "!document.querySelector('.pv')");
      await p.ev("openPreview('http://localhost:3000/')");
      await p.wait(200);
      await p.host({ t: "preview", ev: "state", sid: 2, open: true, url: "http://localhost:3000/", title: "Two" });
      await p.wait(100);
      await must("own address", "document.querySelector('.pvurl').value==='localhost:3000'");
      await p.ev("activate(byId[1])");
      await p.wait(200);
      await must("back again", "document.querySelector('.pvurl').value==='localhost:5173/late'");
      await p.ev("window.__sent.length=0;closeFile(PVP)");
      await must(
        "closing ends only this one",
        `__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.op==="close").map(o=>o.sid).join()==="1"`,
      );
    },
  },
  {
    // tabs: a new one waits for an address, a link of the page opens one, and a message goes to its own tab
    name: "preview-tabs",
    go: async p => {
      const must = async (what, code) => {
        if (!(await p.ev(code)))
          throw new Error("tabs: " + what + " " + (await p.ev("JSON.stringify([Preview.tabs(),V.path,V.tabs])")));
      };
      const sent = f =>
        p.ev(
          `__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.t==="preview"&&(${f})(o)).map(o=>[o.op,o.sid,o.tab,o.url||""].join(" ")).join()`,
        );
      const state = (tab, url, title, more) =>
        p.host({ t: "preview", ev: "state", sid: 1, tab, open: true, url, title, loadMs: 80, ...more });
      await p.ev("__reply.preview=()=>null;activate(byId[1]);openPreview('http://localhost:5173/')");
      await p.wait(400);
      await state(1, "http://localhost:5173/", "Shop");
      await must("one tab with its title", "Preview.tabs().map(t=>t.title).join()==='Shop'");
      await p.click(".vtadd");
      await p.wait(200);
      await must("a new one in front", "Preview.tabs().map(t=>t.title+t.on).join()==='Shopfalse,New tabtrue'");
      await must(
        "it waits for an address",
        "document.activeElement===document.querySelector('.pvurl')&&!document.activeElement.value",
      );
      await p.ev("__sent.length=0;Preview.go('example.org',{typed:true})");
      if ((await sent("o=>o.op==='open'")) !== "open 1 2 https://example.org/") throw new Error(await sent("()=>1"));
      await state(2, "https://example.org/", "Example", { web: true });
      await state(1, "http://localhost:5173/cart", "Cart");
      await must(
        "a message goes to its own tab",
        "Preview.url()==='https://example.org/'&&Preview.tabs().map(t=>t.title).join()==='Cart,Example'",
      );
      await p.host({ t: "preview", ev: "newTab", sid: 1, tab: 2, url: "https://example.org/pricing", web: true });
      await p.wait(200);
      await state(3, "https://example.org/pricing", "Pricing", { web: true });
      await must(
        "a link opens a tab",
        "Preview.tabs().map(t=>t.title+t.on).join()==='Cartfalse,Examplefalse,Pricingtrue'",
      );
      await p.ev("__sent.length=0");
      await p.click(".vtab.on .vtx");
      await p.wait(200);
      if ((await sent("o=>o.op==='close'")) !== "close 1 3 ") throw new Error("close: " + (await sent("()=>1")));
      await state(3, "https://example.org/pricing", "Late");
      await must("a closed one stays closed", "Preview.tabs().map(t=>t.title+t.on).join()==='Cartfalse,Exampletrue'");
      // a link that the page chose does not count as opened by the user, and the window learns which tab is in front now
      await p.wait(800); // a page gets one new tab at a time
      await p.ev("__sent.length=0");
      await p.host({ t: "preview", ev: "newTab", sid: 1, tab: 2, url: "http://localhost:5173/x", web: false });
      await p.wait(900);
      await p.click(".vtab.on .vtx");
      await p.wait(200);
      if (
        !(await p.ev(
          '__sent.some(m=>/"op":"open"/.test(m)&&/"link":true/.test(m)&&!/"typed"/.test(m))&&__sent.some(m=>/"op":"close"/.test(m)&&/"front":[12]\\b/.test(m))',
        ))
      )
        throw new Error("link: " + (await p.ev("JSON.stringify(__sent)")));
      await p.ev("Preview.pickTab(2)");
      // the globe hides the tabs and brings the same ones back; nothing is closed or loaded again
      const was = await p.ev("JSON.stringify(Preview.tabs())");
      await p.ev("closeView(true);__sent.length=0");
      await must("closing the viewer ends them", "!Preview.isOpen()&&!Preview.tabs().length");
      if (!/Example/.test(was)) throw new Error("tabs: " + was);
      // closed and opened again: an empty one, neither the page from before nor what a terminal printed
      await p.ev("byId[1].pvSeen='http://localhost:3100/';document.querySelector('#bPv').click()");
      await p.wait(500);
      if (await sent("o=>o.op==='open'")) throw new Error("again: " + (await sent("()=>1")));
      await must("empty again", "Preview.tabs().map(t=>t.title).join()==='New tab'");
      await state(1, "https://example.org/", "Example", { web: true });
      await p.click(".vtadd");
      await state(2, "http://localhost:5173/", "Shop");
      await p.wait(200);
    },
  },
  {
    // the page is drawn over everything of Chilli, so a phone has to shrink with the room that is left
    name: "preview-phone-console",
    go: async p => {
      await p.ev("__reply.preview=()=>null;activate(byId[1]);openPreview('http://localhost:5173/')");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", sid: 1, open: true, url: "http://localhost:5173/", title: "Shop" });
      await p.host({ t: "preview", ev: "agentTab", sid: 1, id: 7, what: "size", size: "phone", w: 0, h: 0 });
      await p.wait(200);
      const inside = async what => {
        await p.wait(300);
        const r = await p.ev(
          "(()=>{const a=document.querySelector('.pvframe').getBoundingClientRect(),b=document.querySelector('.pvstage').getBoundingClientRect();return a.top>=b.top&&a.bottom<=b.bottom&&a.left>=b.left&&a.right<=b.right?'':[a.top,a.bottom,b.top,b.bottom].map(Math.round).join()})()",
        );
        if (r) throw new Error("the phone lies over Chilli, " + what + ": " + r);
      };
      await inside("no console");
      await p.ev("Preview.panel(true)");
      await inside("console open");
      // what the line under the page says does not change the size of the page
      const high = "document.querySelector('.pvframe').getBoundingClientRect().height";
      const now = o =>
        p.host({ t: "preview", ev: "state", sid: 1, open: true, url: "http://localhost:5173/", title: "Shop", ...o });
      const blocked = { blocked: 120, blockedHosts: ["cdn.example.com"], external: false, loadMs: 1234 };
      const seen = [];
      for (const o of [blocked, { loading: true }, blocked, { ...blocked, agent: true }]) {
        await now(o);
        await p.wait(300);
        seen.push(await p.ev(high));
      }
      if (new Set(seen).size > 1) throw new Error("the phone changed its size: " + seen.join());
      const cut = await p.ev(
        "[...document.querySelectorAll('.pvfoot button')].filter(b=>!b.hidden&&(b.getBoundingClientRect().right>innerWidth||b.offsetWidth<90)).map(b=>b.textContent).join()",
      );
      if (cut) throw new Error("does not fit: " + cut);
    },
  },
  ...["empty", "looking", "looked"].map(n => ({
    // the models on this computer, and the search through every folder
    name: "models-" + n,
    go: async p => {
      await p.ev("localModels.models(),true");
      await p.wait(400);
      const row = (id, label, from) => ({ id, label, size: 5e9, quant: "Q4_K", fit: "good", from });
      const look = {
        empty: { on: false, folders: 0, found: 0, end: "" },
        looking: { on: true, folders: 18422, found: 1, end: "" },
        looked: { on: false, folders: 240118, found: 2, end: "done" },
      }[n];
      const models =
        n === "empty" ? [] : [row("a", "gemma-4-E4B-it-Q4_K", "local-llm"), row("b", "qwen-coder-7B", "LM Studio")];
      await p.host({ t: "modelsList", engine: { state: "ready" }, memory: 17179869184, models, jobs: [], look });
      await p.wait(300);
      const text = await p.ev("document.querySelector('.mdlook').innerText"),
        want = {
          empty: /Search this computer/,
          looking: /18,422 folders, 1 model found[^]*Stop/,
          looked: /finished: 2 models/,
        }[n];
      if (!want.test(text)) throw new Error(n + ": " + text);
    },
  })),
  ...["steps", "handover", "paused", "asks"].map(n => ({
    // what the user reads while an agent uses the page
    name: "preview-agent-" + n,
    go: async p => {
      await p.ev("activate(byId[1]);openPreview()");
      await p.wait(400);
      const on = { open: true, url: "http://localhost:5173/checkout", title: "Shop", loadMs: 240 };
      await p.host({ t: "preview", ev: "state", sid: 1, ...on, agent: true, act: true, agentWeb: true });
      for (const say of ["Opening localhost", "Reading the page", 'Clicking "Save"'])
        await p.host({ t: "preview", ev: "agentStep", sid: 1, say });
      const hold = {
        byUser: n === "paused",
        text: n === "paused" ? "" : "Please sign in, then click Done",
        fill: true,
      };
      const risk = {
        id: 1,
        site: "shop.example",
        text: 'wants to click "Place order" on shop.example. It can cost money.',
      };
      if (n === "asks") await p.host({ t: "preview", ev: "agentRisk", sid: 1, risk });
      else if (n !== "steps") await p.host({ t: "preview", ev: "agentHold", sid: 1, hold });
      await p.wait(150);
      const at = n === "steps" ? ".pvnow .t" : ".pvmsg",
        shown = await p.ev(`document.querySelector('${at}').textContent`),
        want = {
          steps: /Clicking "Save"/,
          handover: /needs you: Please sign in/,
          paused: /You have the page/,
          asks: /wants to click "Place order"/,
        }[n];
      if (!want.test(shown)) throw new Error(n + ": " + shown);
      if ((await p.ev("document.querySelector('.pvpause').hidden")) !== /handover|paused/.test(n))
        throw new Error("the pause button");
    },
  })),
  {
    // an agent gives the page a size: only this tab, and a hidden session answers too
    name: "preview-agent-size",
    go: async p => {
      const ask = async (sid, id, size, w, h) => {
        await p.ev("__sent.length=0");
        await p.host({ t: "preview", ev: "agentTab", sid, id, what: "size", size, w, h });
        await p.wait(200);
        return p.ev(
          "(m=>m&&[m.id,m.w,m.h,m.why].join())(__sent.filter(m=>m[0]==='J').map(m=>JSON.parse(m.slice(1))).find(m=>m.op==='agentTab'))",
        );
      };
      const must = (what, got, want) => {
        if (got !== want) throw new Error("size: " + what + ": " + got + ", not " + want);
      };
      await p.ev("__reply.preview=()=>null;activate(byId[1]);openPreview('http://localhost:5173/')");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", sid: 1, open: true, url: "http://localhost:5173/", title: "Shop" });
      must("phone", await ask(1, 7, "phone", 0, 0), "7,400,860,");
      must("shown", await p.ev("document.querySelector('.dev')?'yes':'no'"), "yes");
      must("own", await ask(1, 8, "custom", 1000, 700), "8,1000,700,");
      must("another session", await ask(2, 9, "tablet", 0, 0), "9,820,1180,");
      must("the size for new tabs stays", await p.ev("String(store.get('preview.preset','fit'))"), "fit");
      must("fit", await ask(1, 10, "fit", 0, 0), "10,0,0,");
      must("fits", await p.ev("document.querySelector('.dev')?'yes':'no'"), "no");
      await ask(1, 11, "phone", 0, 0);
    },
  },
  {
    // the first empty preview offers the choices about the browser; a yes needs the question, and Done ends it for good
    name: "preview-setup",
    go: async p => {
      const must = async (what, js) => {
        if (!(await p.ev(js))) throw new Error("setup: " + what);
      };
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(500);
      await must("shown", "document.querySelectorAll('.pv .bsw [role=switch][aria-checked=false]').length===2");
      await p.ev("__sent.length=0;document.querySelector('[data-bsw=always]').click()");
      await p.wait(200);
      await must("asked first", "!__sent.some(m=>/agentAlways/.test(m))");
      await p.ev("[...document.querySelectorAll('button')].find(b=>b.textContent==='Always allow').click()");
      await must("sent", '__sent.some(m=>/agentAlways/.test(m)&&/"on":true/.test(m))');
      await p.host({ t: "preview", ev: "state", sid: await p.ev("active.id"), open: false, agentAlways: true });
      await p.wait(200);
      await must("follows", "document.querySelector('[data-bsw=always]').getAttribute('aria-checked')==='true'");
      if (process.env.STOP_AT === "setup") return;
      await p.ev("[...document.querySelectorAll('.bsw .pill')].pop().click();Preview.newTab()");
      await p.wait(200);
      await must("done", "!document.querySelector('.bsw')&&!browserSetup()");
      await p.ev("store.set('preview.setup',0)");
    },
  },
  {
    // the globe hides the preview and brings back the tabs of this session as they were; another session starts empty
    name: "preview-globe",
    go: async p => {
      const must = async (what, js) => {
        if (!(await p.ev(js)))
          throw new Error(
            "globe: " + what + " " + (await p.ev("JSON.stringify([Preview.tabs(),V.path,V.tabs,__sent])")),
          );
      };
      const globe = async () => {
        await p.click("#bPv");
        await p.wait(300);
      };
      const page = (tab, url, title) =>
        p.host({ t: "preview", ev: "state", sid: 1, tab, open: true, web: true, url, title, loadMs: 5 });
      const names = "Preview.tabs().map(t=>t.title+t.on).join()";
      const quiet = '!__sent.some(m=>/"op":"(open|close)"/.test(m))';
      await p.ev("__reply.preview=()=>null;activate(byId[1]);openPreview('https://example.org/',{typed:true})");
      await p.wait(400);
      await page(1, "https://example.org/", "Example");
      await p.click(".vtadd");
      await p.ev("Preview.go('https://a.com/',{typed:true})");
      await page(2, "https://a.com/", "A");
      await p.ev("Preview.pickTab(1);__sent.length=0");
      await globe();
      await must("hidden", "!V.tabs.includes(PVP)&&!document.querySelector('.pv')&&" + quiet);
      await must("no agents", "!document.querySelector('#bPv').classList.contains('agents')");
      await p.host({
        t: "preview",
        ev: "state",
        sid: 1,
        tab: 1,
        open: true,
        web: true,
        agent: true,
        url: "https://example.org/",
        title: "Example",
      });
      await must("a sign for agents", "document.querySelector('#bPv').classList.contains('agents')");
      await globe();
      await must("the same tabs", names + "==='Exampletrue,Afalse'&&V.path===PVP&&" + quiet);
      // next to a file, and with another session in between
      await p.ev("V.tabs.push('C:\\\\work\\\\a.txt');drawVTabs()");
      await globe();
      await must("the file stays", "V.tabs.length===1&&V.path!==PVP&&" + quiet);
      await p.ev("activate(byId[2])");
      await globe();
      await must("another session is empty", names + "==='New tabtrue'&&!Preview.isOpen()&&" + quiet);
      await p.ev("activate(byId[1])");
      await globe();
      await must("back in the first", names + "==='Exampletrue,Afalse'&&" + quiet);
      // closing every tab: from scratch
      await p.click(".vtab.on .vtx");
      await p.wait(200);
      await p.click(".vtab.on .vtx");
      await p.wait(200);
      await p.ev("__sent.length=0");
      await globe();
      await must("from scratch", names + "==='New tabtrue'&&!Preview.isOpen()&&" + quiet);
    },
  },
  {
    // a new tab offers the pages the user has been to
    name: "preview-new-tab",
    go: async p => {
      await recent(p);
      await p.ev("openPreview()");
      await p.wait(700);
      const got = await p.ev('[...document.querySelectorAll(".pvgo .a")].map(x=>x.textContent).join()');
      if (got !== "Example: A sample site,Pricing | Example,GitHub,localhost:3000") throw new Error("start: " + got);
      await p.ev('document.querySelectorAll(".pvdel")[1].click()');
      const kept = await p.ev(
        'PvBar.visited("https://a.com/","https://a.com/cb?code=1");PvBar.visited("https://b.com/","b.com/x");const k=PvBar.list().slice(0,2).map(x=>x.t).join();PvBar.forget("https://a.com/");PvBar.forget("https://b.com/");k',
      );
      if (kept !== ",") throw new Error("an address is kept as a title: " + kept);
      await p.ev("document.body.classList.add('noshot')");
      if (
        await p.ev(
          '[".pvstart",".pvt",".pvurl"].some(q=>getComputedStyle(document.querySelector(q)).visibility!=="hidden")',
        )
      )
        throw new Error("an agent's picture shows the pages");
      await p.ev("document.body.classList.remove('noshot')");
      const left = await p.ev('PvBar.list().map(x=>x.t).join()+document.querySelectorAll(".pvgo").length');
      if (left !== "Example: A sample site,GitHub,3") throw new Error("one is forgotten: " + left);
    },
  },
  {
    // words under the address: pages that fit, or a search
    name: "preview-suggest",
    go: async p => {
      await recent(p);
      await p.ev(
        'window.__opened=()=>__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.op==="open").map(o=>o.url+" "+!!o.web).join()',
      );
      await p.ev("__reply.preview=o=>o.op==='still'?null:null;openPreview('http://localhost:5173/')");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, url: "http://localhost:5173/", title: "Shop", loadMs: 20 });
      const rows = () =>
        p.ev(
          '[...document.querySelectorAll(".pvsr")].map(x=>[...x.querySelectorAll("span")].map(y=>y.textContent).join(" / ")).join(" | ")',
        );
      const must = async (what, want) => {
        const got = await rows();
        if (got !== want) throw new Error(what + ": " + got);
      };
      await p.click(".pvurl");
      if ((await p.ev("document.querySelector('.pvurl').value")) !== "http://localhost:5173/")
        throw new Error("not the whole address");
      await p.type("how to bake bread");
      await must("words", "how to bake bread / Search with Google");
      await p.ev("__sent.length=0");
      await p.key("Enter", "Enter", 13);
      if ((await p.ev("__opened()")) !== "https://www.google.com/search?q=how%20to%20bake%20bread true")
        throw new Error("search: " + (await p.ev("__opened()")));
      await p.click(".pvurl");
      await p.ev("document.querySelector('.pvurl').select()");
      await p.type("exa");
      await must(
        "pages",
        "exa / Search with Google | Example: A sample site / example.org | Pricing | Example / example.org/pricing",
      );
      await p.key("ArrowDown", "ArrowDown", 40);
      await p.ev("__sent.length=0");
      await p.key("Enter", "Enter", 13);
      if ((await p.ev("__opened()+document.querySelectorAll('#pvsug').length")) !== "https://example.org/ true0")
        throw new Error("picked: " + (await p.ev("__opened()")));
      await p.click(".pvurl");
      await p.ev("document.querySelector('.pvurl').select()");
      await p.type("exa");
      await p.wait(500);
    },
  },
  {
    // what is open in one session never shows in another, and comes back with its own
    name: "session-own-panels",
    go: async p => {
      const see = () =>
          p.ev(
            '[active.id,V.path,V.tabs.length,!!showExp,[...EX.open].join("+"),document.querySelector("#view").classList.contains("on")].join("|")',
          ),
        to = async id => (await p.ev("activate(byId[" + id + "])"), await p.wait(150), see()),
        must = (what, got, want) => {
          if (got !== want) throw new Error(what + ": " + got + ", not " + want);
        };
      await p.host({ t: "uiAgentSwitch", on: true, shot: true, type: false, answer: false, read: false });
      await to(1);
      await p.ev("if(showExp)toggleExp()");
      await p.ev("exStart=false;for(const t of tabs)t.exs=null");
      await p.ev(
        "openFile('C:\\\\work\\\\one.png');toggleExp();EX.open.add('C:\\\\x');toggleActivity();if(!showExp)toggleExp()",
      );
      must("first", await see(), "1|activity:view|2|true|C:\\x|true");
      must("another session", await to(3), "3||0|false||false");
      // an agent of the first session opens a picture while the third is on the screen
      await p.host({
        t: "uiAgent",
        rid: 1,
        op: "open-file",
        args: { path: "C:\\work\\two.png", mode: "viewer", by: 1 },
      });
      await p.wait(400);
      must("not in this one", await see(), "3||0|false||false");
      must("back", await to(1), "1|C:\\work\\two.png|3|true|C:\\x|true");
      must("second time", await to(3), "3||0|false||false");
      await p.host({
        t: "uiAgent",
        rid: 1,
        op: "open-file",
        args: { path: "C:\\work\\three.png", mode: "viewer", by: 3 },
      });
      await p.wait(400);
      must("its own", await see(), "3|C:\\work\\three.png|1|false||true");
      must("first again", await to(1), "1|C:\\work\\two.png|3|true|C:\\x|true");
    },
  },
  {
    // one page and two files with the real mouse: the page moves too, stays under the pointer, and the order stays
    name: "viewer-tab-mix",
    go: async p => {
      const order = () => p.ev('[...document.querySelectorAll("#vtabs .vtab span")].map(x=>x.textContent).join()'),
        must = async (what, want) => {
          const got = await order();
          if (got !== want) throw new Error("order: " + what + ": " + got + ", not " + want);
        },
        spot = (i, part) =>
          p.ev(
            "(r=>[r.left+r.width*" +
              part +
              ",r.top+r.height/2])(document.querySelectorAll('#vtabs .vtab')[" +
              i +
              "].getBoundingClientRect())",
          ),
        drag = async (from, to, part) => {
          const a = await spot(from, 0.4),
            b = await spot(to, part);
          await p.drag(a[0], a[1], b[0], b[1]);
          await p.wait(150);
        };
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, web: true, url: "https://example.org/", title: "Page" });
      await p.ev("V.tabs.push('C:\\\\work\\\\a.txt','C:\\\\work\\\\b.txt');drawVTabs()");
      await p.wait(500);
      await must("at first", "Page,a.txt,b.txt");
      await drag(0, 2, 0.9);
      await must("the only page to the end", "a.txt,b.txt,Page");
      await drag(2, 1, 0.1);
      await must("between the files", "a.txt,Page,b.txt");
      const here = await p.ev("active.id");
      await p.ev("activate(tabs.find(t=>t!==active))");
      await p.ev("activate(byId[" + here + "])");
      await p.wait(200);
      await must("after another session", "a.txt,Page,b.txt");
      await p.ev("Preview.newTab()");
      await p.wait(200);
      await must("a new page beside the page", "a.txt,Page,New tab,b.txt");
      await p.ev("closeFile('C:\\\\work\\\\a.txt')");
      await must("one closed", "Page,New tab,b.txt");
      // while it is held
      const a = await spot(0, 0.4);
      const off = await p.ev(
        "(()=>{const bar=document.querySelector('#vtabs'),d=bar.querySelector('.vtab');bar.setPointerCapture=()=>{};const go=(n,x)=>d.dispatchEvent(new PointerEvent(n,{bubbles:true,pointerId:1,button:0,buttons:1,clientX:x,clientY:" +
          a[1] +
          "}));const x=" +
          a[0] +
          ",l=d.getBoundingClientRect().left;go('pointerdown',x);go('pointermove',x+20);go('pointermove',x+40);return d.getBoundingClientRect().left-l})()",
      );
      if (Math.abs(off - 40) > 1.5) throw new Error("the tab is not under the pointer: " + off);
    },
  },
  {
    // tabs change places: with the mouse, with the keys, not with Escape; and a drag is not a click
    name: "viewer-tab-order",
    go: async p => {
      const order = () => p.ev('[...document.querySelectorAll("#vtabs .vtab span")].map(x=>x.textContent).join()'),
        must = async (what, want) => {
          const got = await order();
          if (got !== want) throw new Error("order: " + what + ": " + got + ", not " + want);
        },
        drag = (from, to, end) =>
          p.ev(`(async()=>{const t=[...document.querySelectorAll("#vtabs .vtab")],bar=document.querySelector("#vtabs");
          const at=(i,part)=>{const r=t[i].getBoundingClientRect();return r.left+r.width*part};
          const go=(type,x,el)=>el.dispatchEvent(new PointerEvent(type,{bubbles:true,cancelable:true,pointerId:1,button:0,buttons:1,clientX:x,clientY:100}));
          bar.setPointerCapture=()=>{};
          const a=at(${from},.4),b=at(${to},${to > from ? 0.9 : 0.1});go("pointerdown",a,t[${from}].querySelector("span"));
          for(let i=1;i<=12;i++)go("pointermove",a+(b-a)*i/12,bar);
          ${end === "Escape" ? 'dispatchEvent(new KeyboardEvent("keydown",{key:"Escape",bubbles:true}));' : ""}go("pointerup",b,bar)})()`);
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(400);
      await p.ev("Preview.newTab();Preview.newTab()");
      const names = ["One", "Two", "Three"];
      for (let i = 0; i < 3; i++)
        await p.host({
          t: "preview",
          ev: "state",
          tab: i + 1,
          open: true,
          url: "http://localhost:517" + i + "/",
          title: names[i],
        });
      await p.ev(
        "V.tabs.push('C:\\\\work\\\\a.txt','C:\\\\work\\\\b.txt');drawVTabs();document.querySelector('#view').style.minWidth='min(700px,100vw)'",
      );
      await p.wait(500); // the pane has its new width
      await must("at first", "One,Two,Three,a.txt,b.txt");
      await drag(0, 2);
      await must("the first page to the end", "Two,Three,One,a.txt,b.txt");
      await drag(0, 4);
      await must("a page behind the files", "Three,One,a.txt,b.txt,Two");
      await drag(4, 2);
      await must("and between them", "Three,One,Two,a.txt,b.txt");
      await drag(4, 0);
      await must("a file before all pages", "b.txt,Three,One,Two,a.txt");
      await drag(4, 0, "Escape");
      await must("Escape puts it back", "b.txt,Three,One,Two,a.txt");
      await p.ev(
        `(d=>{d.focus();d.dispatchEvent(new KeyboardEvent("keydown",{key:"ArrowLeft",ctrlKey:true,metaKey:Os.mac,shiftKey:true,bubbles:true}))})(document.querySelectorAll("#vtabs .vtab")[2])`,
      );
      await must("with the keys", "b.txt,One,Three,Two,a.txt");
      await p.ev("drawVTabs()");
      await must("drawn again", "b.txt,One,Three,Two,a.txt");
      // real mouse: a drag does not pick the tab, a click does
      const front = () => p.ev('document.querySelector("#vtabs .on span").textContent'),
        was = await front();
      if (was !== "Three") throw new Error("front: " + was);
      await p.click("#vtabs .vtab:nth-child(2) span");
      await p.wait(200);
      if ((await front()) !== "One") throw new Error("click: " + (await front()));
      await must("after a click", "b.txt,One,Three,Two,a.txt");
      // the row is drawn again between press and release, for example because a page is ready: the click still counts
      await p.ev("addEventListener('pointerdown',()=>setTimeout(drawVTabs,0),{once:true})");
      await p.click("#vtabs .vtab:nth-child(4) span");
      await p.wait(200);
      if ((await front()) !== "Two") throw new Error("a click was lost: " + (await front()));
      await p.click("#vtabs .vtab:nth-child(2) span");
      await p.wait(200);
      const [x, y, x2] = await p.ev(
        '(t=>{const a=t[3].getBoundingClientRect(),b=t[1].getBoundingClientRect();return [a.left+40,a.top+a.height/2,b.left+12]})([...document.querySelectorAll("#vtabs .vtab")])',
      );
      await p.drag(x, y, x2, y + 160); // the pointer may leave the row
      await p.wait(200);
      await must("with the real mouse", "b.txt,Two,One,Three,a.txt");
      if ((await front()) !== "One") throw new Error("a drag picked a tab: " + (await front()));
      if (await p.ev('!!document.querySelector("#vtabs .drag")||!!tabDrag')) throw new Error("the drag did not end");
    },
  },
  {
    // a menu over the page: the page stays to be seen as a picture, and is itself again when the menu closes
    name: "preview-behind-menu",
    go: async p => {
      const shows = () =>
        p.ev(
          `(l=>JSON.stringify([l.length&&l[l.length-1].show,!document.querySelector(".pvstill").hidden,document.querySelector(".pvph").textContent]))(__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.op==="rect"))`,
        );
      const must = async (what, want) => {
        const got = await shows();
        if (got !== want) throw new Error("menu: " + what + ": " + got + ", not " + want);
      };
      await p.ev(
        `window.__page=(()=>{const c=document.createElement("canvas");c.width=460;c.height=700;const x=c.getContext("2d");x.fillStyle="#fbf7ef";x.fillRect(0,0,460,700);x.fillStyle="#1b0f33";x.font="600 34px sans-serif";x.fillText("Your releases,",28,120);x.fillText("on one page.",28,164);x.fillStyle="#4b34c9";x.fillRect(28,200,150,44);return c.toDataURL("image/jpeg")})();
        window.__late=0;__reply.preview=o=>o.op==="still"&&!__late?{t:"preview",ev:"still",sid:o.sid,tab:o.tab,n:o.n,picture:__page}:null;openPreview()`,
      );
      await p.wait(400);
      await p.host({
        t: "preview",
        ev: "state",
        open: true,
        web: true,
        url: "https://example.org/",
        title: "Example",
        loadMs: 90,
      });
      await p.wait(150);
      await must("the page", '[true,false,""]');
      await p.click('.pvbar [title="More"]');
      await p.wait(300);
      await must("its picture under the menu", '[false,true,""]');
      await p.ev("$('#menu').classList.remove('on')");
      await p.wait(500);
      await must("the page again", '[true,false,""]');
      // the picture does not come: the menu is not held back for long
      await p.ev("window.__late=1");
      await p.click('.pvbar [title="More"]');
      await p.wait(700);
      await must("no picture", '[false,false,""]');
      await p.ev("$('#menu').classList.remove('on');window.__late=0");
      await p.wait(400);
      await p.click('.pvbar [title="More"]');
      await p.wait(300);
      await must("the picture the next time", '[false,true,""]');
      const pic = await p.ev(
        "(i=>[i.naturalWidth>400,i.getBoundingClientRect().height>300,document.querySelector('.pvbar input').value].join())(document.querySelector('.pvstill'))",
      );
      if (pic !== "true,true,example.org") throw new Error("menu: the picture is not seen: " + pic);
    },
  },
  {
    // an address that a terminal printed is offered only while something answers there
    name: "preview-dead-address",
    go: async p => {
      await p.ev(
        "__reply.preview=o=>o.op==='alive'?{t:'preview',ev:'alive',sid:o.sid,url:o.url,ok:/5173/.test(o.url)}:null;activate(byId[2])",
      );
      await p.host(text(2, "http://127.0.0.1:9690/\r\n"));
      await p.wait(400);
      if (await p.ev("!document.querySelector('#cPv').classList.contains('none')"))
        throw new Error("a dead address is offered");
      await p.host(text(2, "Local: http://localhost:5173/\r\n"));
      await p.wait(400);
      if (await p.ev("document.querySelector('#cPv').classList.contains('none')")) throw new Error("a live one is not");
      await p.ev(
        "__reply.preview=o=>o.op==='alive'?{t:'preview',ev:'alive',sid:o.sid,url:o.url,ok:false}:null;__sent.length=0;openPreview()",
      );
      await p.wait(500);
      if (
        await p.ev(
          "__sent.some(m=>/\"op\":\"open\"/.test(m))||!document.querySelector('#cPv').classList.contains('none')",
        )
      )
        throw new Error("its server ended, and it is still opened or offered");
      if (await p.ev("/running in this session/.test(document.body.innerText)"))
        throw new Error("the empty preview still offers it");
    },
  },
  {
    // a typed website opens here, and a page it came from is one step back
    name: "preview-website",
    go: async p => {
      const sent = () =>
        p.ev(
          '__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.t==="preview"&&o.op==="open").map(o=>o.url+" "+!!o.web).join()',
        );
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, url: "http://localhost:5173/" });
      await p.ev("window.__sent.length=0;Preview.go('example.org',{typed:true})");
      if ((await sent()) !== "https://example.org/ true") throw new Error("website: " + (await sent()));
      await p.host({
        t: "preview",
        ev: "state",
        open: true,
        web: true,
        url: "https://example.org/",
        title: "Example",
        loadMs: 300,
      });
      await p.ev("window.__sent.length=0");
      await p.click('.pvbar [title="Back"]');
      if ((await sent()) !== "http://localhost:5173/ false") throw new Error("back: " + (await sent()));
    },
  },
  {
    // a program that uses the mouse opens links itself, so a Ctrl+click on one must reach only Chilli
    name: "link-one-place",
    go: async p => {
      await p.ev(
        "window.__opened=[];window.open=u=>(__opened.push('browser '+u),null);window.openPreview=u=>(__opened.push('preview '+u),Promise.resolve());activate(byId[3])",
      );
      await p.host(
        text(
          3,
          "\x1b[2J\x1b[H\x1b[?1000h\x1b[?1006hhttp://localhost:5173/a\r\nhttps://example.org/b\r\nplain words here\r\n",
        ),
      );
      await p.wait(400);
      const click = async (row, ctrl) => {
        await p.ev("__opened.length=0;__sent.length=0");
        await p.ev(`(async()=>{
          const t=byId[3],s=t.el.querySelector(".xterm-screen"),r=s.getBoundingClientRect(),
            o={clientX:r.left+60,clientY:r.top+r.height/t.term.rows*(${row}+0.5),button:0,ctrlKey:${ctrl},bubbles:true,cancelable:true,view:window};
          s.dispatchEvent(new MouseEvent("mousemove",o));
          await new Promise(f=>setTimeout(f,150));
          s.dispatchEvent(new MouseEvent("mousedown",{...o,buttons:1}));
          s.dispatchEvent(new MouseEvent("mouseup",o));
          s.dispatchEvent(new MouseEvent("click",o));
        })()`);
        await p.wait(400);
        return p.ev("__opened.join()+'|'+__sent.filter(m=>/\\x1b\\[</.test(m)).length");
      };
      const want = [
        [0, true, "preview http://localhost:5173/a|0"],
        [1, true, "browser https://example.org/b|0"],
        [0, false, "|2"], // without Ctrl the click belongs to the program
        [2, true, "|2"], // and so does Ctrl+click on something else
      ];
      for (const [row, ctrl, w] of want) {
        const got = await click(row, ctrl);
        if (got !== w) throw new Error("row " + row + " ctrl " + ctrl + ": " + got + ", not " + w);
      }
    },
  },
  {
    name: "preview-pick-wait",
    go: async p => {
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, url: "http://localhost:5173/" });
      await p.ev("Preview.pick(true)");
      await p.wait(300);
    },
  },
  {
    name: "preview-pick",
    go: async p => {
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, web: true, url: "https://example.org/", title: "Example" });
      await p.ev("Preview.pick(true)");
      await p.wait(300);
      const picture = await p.ev(
        "(()=>{const c=document.createElement('canvas');c.width=190;c.height=90;const x=c.getContext('2d');x.fillStyle='#271d6b';x.fillRect(0,0,190,90);x.fillStyle='#fff';x.fillRect(22,20,146,50);return c.toDataURL()})()",
      );
      await p.host({
        t: "preview",
        ev: "picked",
        web: true,
        url: "https://example.org/",
        title: "Example",
        picture,
        pick: {
          element: "a.btn.btn-primary",
          selector: "main > a",
          inside: "body > main",
          text: "Start free",
          name: "",
          styles: "",
          html: "",
          x: 60,
          y: 437,
          w: 145,
          h: 56,
          vw: 1280,
          vh: 800,
        },
      });
      await p.ev(
        "(q=>{q.value='Make this button bigger on a phone';q.dispatchEvent(new Event('input'))})(document.querySelector('.pvask textarea'))",
      );
      await p.wait(200);
      if (await p.ev("document.querySelector('.pvask .go').disabled")) throw new Error("cannot send");
    },
  },
  ...["see", "act"].map(what => ({
    name: "preview-ask-" + what,
    go: async p => {
      await p.host({ t: "preview", ev: "agentAsk", sid: 3, act: what === "act" });
      await p.wait(500);
      await p.ev("NeedsYou.toggle()");
      await p.wait(300);
      if (!(await p.ev("NeedsYou.list().filter(e=>/use the browser/.test(e.title)).length===1")))
        throw new Error("no card");
    },
  })),
  {
    name: "preview-allow-act",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", sid: 3, open: true, url: "http://localhost:5173/", agent: true });
      await p.click('.pvbar [title="More"]');
      await p.ev("[...document.querySelectorAll('#menu div')].find(d=>/Let agents/.test(d.textContent)).click()");
      await p.wait(200);
    },
  },
  {
    // the card of an agent leads to the question, and the yes goes to the session with everything it covers
    name: "preview-allow-browser",
    go: async p => {
      const sent = op =>
        p.ev(
          '__sent.filter(m=>m[0]==="J").map(m=>JSON.parse(m.slice(1))).filter(o=>o.t==="preview"&&o.op==="' +
            op +
            '").map(o=>JSON.stringify(o)).join()',
        );
      await p.ev("__reply.preview=()=>null;openPreview()");
      await p.wait(400);
      const sid = await p.ev("active.id"),
        site = {
          t: "preview",
          ev: "state",
          open: true,
          web: true,
          url: "https://example.org/",
          title: "Example",
          loadMs: 300,
        };
      await p.host(site);
      if (await p.ev("!document.querySelector('.pvag').hidden")) throw new Error("a sign without a yes");
      await p.host({ t: "preview", ev: "agentTab", sid, id: 7, what: "new" });
      await p.host({ t: "preview", ev: "agentTab", sid, id: 8, what: "close", n: 9 });
      await p.host({ t: "preview", ev: "agentTab", sid, id: 9, what: "pick", n: 1 });
      await p.host({ t: "preview", ev: "agentTab", sid, id: 10, what: "close", n: 2 });
      await p.host({ t: "preview", ev: "agentTab", sid, id: 11, what: "close" });
      const got = JSON.parse("[" + (await sent("agentTab")) + "]").map(o =>
        [o.id, o.front, o.tabs.join(""), o.why].join("|"),
      );
      const want = ["7|2|12|", "8|2|12|there is no tab 9", "9|1|12|", "10|1|1|", "11|1|1|the last tab stays open"];
      if (got.join() !== want.join()) throw new Error("tabs: " + got.join());
      await p.click('.pvbar [title="More"]');
      const rows = await p.ev(
        "[...document.querySelectorAll('#menu .pvsw')].map(x=>x.parentNode.textContent.trim()).join('|')",
      );
      if (
        rows !== "Console and networkOff|Auto-reload on file changesOff|Let agents use the browserOff|Stay signed inOff"
      )
        throw new Error("menu: " + rows);
      await p.ev("[...document.querySelectorAll('#menu div')].find(d=>/Let agents/.test(d.textContent)).click()");
      await p.wait(200);
      if (await sent("agent")) throw new Error("allowed without the question");
      if (process.env.STOP_AT !== "question") {
        await p.ev("[...document.querySelectorAll('button')].find(b=>b.textContent==='Allow').click()");
        const yes = JSON.parse(await sent("agent"));
        if (!yes.web || !yes.act || !yes.on || yes.sid !== sid) throw new Error("yes: " + JSON.stringify(yes));
        await p.host({ ...site, agent: true, act: true, agentWeb: true });
        await p.wait(200);
        // the mouse is still there, so its name is with the tooltip
        await p.ev("[...document.querySelectorAll('.pvbar > .ib')].pop().click()");
        await p.wait(100);
        if (
          !(await p.ev(
            "[...document.querySelectorAll('#menu [aria-checked=true]')].map(x=>x.textContent.trim()).join()==='Let agents use the browserOn'",
          ))
        )
          throw new Error("the menu does not say that it is on");
        // a signed-in page of this PC: the same single yes covers it too
        await p.ev("document.querySelector('#menu').classList.remove('on')");
        await p.host({ ...site, web: false, url: "http://localhost:5173/", keep: true, signed: true, agentPaused: true, signGen: 4, agent: false, act: false, agentWeb: true }); // prettier-ignore
        await p.wait(200);
        await p.ev("__sent.length=0");
        await p.click(".pvag");
        await p.wait(200);
        await p.ev("[...document.querySelectorAll('button')].find(b=>b.textContent==='Allow').click()");
        const both = JSON.parse("[" + (await sent("agent")) + "]").map(o => [o.web, o.gen, o.tab > 0].join("|"));
        if (both.join() !== "true|4|true") throw new Error("signed in: " + both.join());
        await p.ev("[...document.querySelectorAll('.pvbar > .ib')].pop().click()");
        await p.wait(200);
        // they still have the websites, so the row says On and turns everything off
        const row =
          "[...document.querySelectorAll('#menu [role=menuitemcheckbox]')].find(d=>/Let agents/.test(d.textContent))";
        if ((await p.ev(row + ".getAttribute('aria-checked')")) !== "true")
          throw new Error("Off while agents have access");
        if (process.env.STOP_AT !== "menu") {
          await p.ev("__sent.length=0");
          await p.ev(row + ".click()");
          if (!/"on":false/.test(await sent("agent"))) throw new Error("not turned off");
        }
      }
    },
  },
  {
    name: "preview-max",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      await p.host({ t: "preview", ev: "state", open: true, url: "http://localhost:5173/", http: 500 });
      await p.click(".pvdev");
      await p.ev("[...document.querySelectorAll('#menu div')].find(d=>/Tablet/.test(d.textContent)).click()");
      await p.ev("Preview.max(true)");
      await p.wait(200);
    },
  },
  {
    // an incognito tab: marked, nothing of it is kept; the other tabs come back after a restart
    name: "preview-incognito",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      const sid = await p.ev("active.id");
      const state = (tab, url, more) =>
        p.host({ t: "preview", ev: "state", sid, tab, open: true, url, title: "Page " + tab, loadMs: 5, ...more });
      await state(1, "https://example.com/a?token=abc&x=1", { web: true });
      await p.ev("__sent.length=0;Preview.newTab('',{secret:true})");
      await p.wait(700);
      if (!(await p.ev('__sent.some(m=>/"op":"secret"/.test(m)&&/"tab":2/.test(m))')))
        throw new Error("not made secret");
      if (
        !/forgets everything/.test(
          await p.ev("(document.querySelector('.pvsecret')||document.querySelector('.pv')).textContent"),
        )
      )
        throw new Error(
          "the empty tab does not say what it is: " +
            (await p.ev("document.querySelector('.pv').innerText+JSON.stringify(Preview.tabs())")),
        );
      if (process.env.STOP_AT === "empty") return;
      await state(2, "https://secret.example/", { web: true, secret: true });
      await p.wait(900);
      const kept = await p.ev('JSON.stringify(store.get("preview.tabs",{}))');
      if (/secret\.example|abc/.test(kept) || !/example\.com\/a/.test(kept)) throw new Error("kept: " + kept);
      if (await p.ev("PvBar.list().some(x=>/secret/.test(x.u))")) throw new Error("it is in the recent pages");
      if (!/Incognito/.test(await p.ev("document.querySelector('.pvfoot,.pv').textContent")))
        throw new Error("not marked");
      // the session closes its preview: nothing is left
      await p.ev("closeFile(PVP)");
      if (await p.ev('!!store.get("preview.tabs",{})[' + sid + "]")) throw new Error("closed tabs are kept");
      // what a restart finds: it sleeps, and the program hears of it
      await p.ev(
        '__sent.length=0;store.set("preview.tabs",{' +
          sid +
          ':{cur:1,tabs:[{u:"http://localhost:3000/",w:0,t:"Shop"},{u:"https://example.com/",w:1,t:"Example"},{u:"javascript:alert(1)",w:1,t:"bad"}]}});openPreview()',
      );
      await p.wait(500);
      const names = await p.ev("Preview.tabs().map(x=>x.title+(x.on?'*':'')).join()");
      // this stand-in for the program knows no page for the one in front
      if (!/^Shop,[^,]+\*$/.test(names)) throw new Error("back: " + names);
      if ((await p.ev('__sent.filter(m=>/"op":"later"/.test(m)).length')) !== 2)
        throw new Error("the program was not told");
      await p.ev("Preview.newTab('',{secret:true})");
      await p.wait(300);
      const lab = { web: true, secret: true, lab: true, agent: true, agentWeb: true };
      await state(3, "https://secret.example/", lab);
      await p.wait(200);
      // what the user opens never lands in the tab that an agent sees through
      await p.ev("__sent.length=0;Preview.go('localhost:3000')");
      await p.wait(200);
      if (!(await p.ev('__sent.some(m=>/"op":"open"/.test(m)&&/"tab":4/.test(m))')))
        throw new Error("no tab of its own");
      if (await p.ev('__sent.some(m=>/"op":"open"/.test(m)&&/"tab":3/.test(m))'))
        throw new Error("opened for the agent");
      await p.ev("Preview.pickTab(3)");
      await state(3, "https://secret.example/", lab);
      await p.wait(200);
    },
  },
  {
    name: "preview-menu",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      await p.host({
        t: "preview",
        ev: "state",
        open: true,
        url: "http://localhost:5173/",
        keep: true,
        signed: true,
        agentPaused: true,
      });
      await p.click('.pvbar [title="More"]');
    },
  },
  {
    name: "preview-import",
    go: async p => {
      await p.host({
        t: "preview",
        ev: "import",
        id: 1,
        file: "cookies.txt",
        sites: [
          { host: "localhost", ok: true, count: 2 },
          { host: "a-very-long-host-name-in-the-company-network.test", ok: true, count: 1 },
          { host: "example.com", ok: false, count: 9 },
        ],
        expired: 2,
        keep: true,
      });
      await p.wait(400);
    },
  },
  {
    // the sign-in page of a website asks to stay signed in, only while that is off and only until the user said no
    name: "preview-sign-ask",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      const sid = await p.ev("active.id");
      const at = async (url, more) => {
        await p.host({
          t: "preview",
          ev: "state",
          sid,
          open: true,
          web: true,
          title: "Sign in",
          loadMs: 5,
          url,
          ...more,
        });
        await p.wait(150);
        return p.ev("/stay signed in\\?/.test((document.querySelector('.pvmsg:not([hidden])')||{}).textContent||'')");
      };
      const G = "https://accounts.google.com/v3/signin/identifier";
      const want = async (yes, what, url, more) => {
        if ((await at(url, more)) !== yes) throw new Error((yes ? "does not ask: " : "asks: ") + what);
      };
      await want(true, "Google", G);
      await want(true, "a path", "https://example.com/login?next=%2F");
      await want(false, "a usual page", "https://example.com/blog/how-to-login-faster?to=/login/");
      await want(false, "a page of this PC", "http://localhost:5173/login", { web: false });
      await want(false, "it is on", G, { keep: true, keepWeb: true });
      await want(true, "on for this PC only", G, { keepWeb: false });
      await p.ev("[...document.querySelectorAll('.pvmsg button')].find(b=>/^Stay/.test(b.textContent)).click()");
      await p.wait(500);
      if (!(await p.ev("/keeps your sign-ins on websites/.test(document.body.innerText)")))
        throw new Error("the button does not ask");
      await p.ev("[...document.querySelectorAll('button')].filter(b=>b.textContent==='Cancel').pop().click()");
      await p.wait(300);
      await p.ev("[...document.querySelectorAll('.pvmsg button')].find(b=>/^Don/.test(b.textContent)).click()");
      await want(false, "after Don't ask again", G);
      await p.ev("store.set('preview.signAsk','')");
      await want(true, "asked again", G);
    },
  },
  {
    // × hides the question for this run of Chilli, on every sign-in page
    name: "preview-sign-later",
    go: async p => {
      await p.ev("openPreview()");
      await p.wait(400);
      const sid = await p.ev("active.id");
      const at = async url => {
        await p.host({ t: "preview", ev: "state", sid, open: true, web: true, title: "Sign in", loadMs: 5, url });
        await p.wait(150);
        return p.ev("!!document.querySelector('.pvmsg:not([hidden])')");
      };
      if (!(await at("https://accounts.google.com/"))) throw new Error("does not ask");
      await p.ev("document.querySelector('.pvmsg .pvc').click()");
      if (await at("https://github.com/login")) throw new Error("asks again after ×");
    },
  },
  {
    name: "preview-settings",
    go: async p => {
      await p.ev(`openSettings("preview")`);
      await p.wait(400);
      // the graphics card: a click asks the program, and the switch follows config.json
      const sw = "document.querySelector('[aria-label=\"Smooth pages\"]')";
      await p.ev("__sent.length=0;" + sw + ".click()");
      if (!(await p.ev('__sent.some(m=>/setgpu/.test(m)&&/"on":true/.test(m))'))) throw new Error("not asked");
      await p.ev("CFG=prefMerge({...CFG,engine:{...CFG.engine,gpu:true}});applyConfig();settingsRefresh()");
      await p.wait(300);
      if ((await p.ev(sw + ".getAttribute('aria-checked')")) !== "true") throw new Error("the switch does not follow");
      // files from other sites: on until the user blocks them
      const st = "document.querySelector('[aria-label=\"Files from other sites\"]')";
      if ((await p.ev(st + ".getAttribute('aria-checked')")) !== "true") throw new Error("other sites are not on");
      await p.ev("__sent.length=0;" + st + ".click()");
      if (!(await p.ev('__sent.some(m=>/"op":"sites"/.test(m)&&/"on":false/.test(m))'))) throw new Error("not sent");
      await p.host({ t: "preview", ev: "state", sid: await p.ev("active.id"), open: false, external: false });
      await p.wait(300);
      if ((await p.ev(st + ".getAttribute('aria-checked')")) !== "false")
        throw new Error("the sites switch does not follow");
      // agents in every session: asks first, only the yes sends it, and the switch follows the program
      const ag = "document.querySelector('[aria-label=\"Agents may use the browser in every session\"]')";
      const sent = '__sent.some(m=>/agentAlways/.test(m)&&/"on":true/.test(m))';
      await p.ev("__sent.length=0;" + ag + ".click()");
      await p.wait(200);
      if (await p.ev(sent)) throw new Error("allowed without a question");
      await p.ev("[...document.querySelectorAll('button')].find(b=>b.textContent==='Always allow').click()");
      if (!(await p.ev(sent))) throw new Error("the yes was not sent");
      await p.host({ t: "preview", ev: "state", sid: await p.ev("active.id"), open: false, agentAlways: true });
      await p.wait(300);
      if ((await p.ev(ag + ".getAttribute('aria-checked')")) !== "true")
        throw new Error("the agent switch does not follow");
    },
  },
  {
    name: "phone-off",
    before: phone({}),
    go: async p => {
      await p.ev(`openSettings("remote")`);
      await p.wait(200);
    },
  },
  {
    name: "phone-server",
    before: phone({}) + `;store.set("phoneMode","server")`,
    go: async p => {
      await p.ev(`openSettings("remote")`);
      await p.wait(200);
      await p.ev(`$("#set .sb").scrollTop=0`);
    },
  },
  {
    name: "phone-on",
    before: phone({
      on: true,
      mode: "quick",
      host: "some-words-here-now.trycloudflare.com",
      link: "https://some-words-here-now.trycloudflare.com/#" + "a".repeat(43) + "." + "b".repeat(22),
      codeLeft: 88,
      devices: [
        { id: "p", name: "Android phone", can: true, lastSeen: 1766400000000 },
        { id: "q", name: "Old tablet with a very long name here ok", can: false },
      ],
      connected: [{ id: "p", name: "Android phone" }],
      answering: true,
    }),
    go: async p => {
      await p.ev(`openSettings("remote")`);
      await p.wait(300);
      await p.shot("top");
      await p.ev(`$("#set .sb").scrollTop=9999`);
    },
  },
  {
    name: "machines-empty",
    go: async p => {
      await p.ev("Machines.openPanel()");
      await p.wait(400);
    },
  },
  {
    name: "machines",
    before: mach,
    go: async p => {
      await p.ev("Machines.openPanel()");
      await p.wait(500);
      await p.click('[data-k="a1m"]');
      await p.click('[data-k="a1c"]');
      await p.wait(200);
    },
  },
  {
    name: "machines-add",
    before: mach,
    go: async p => {
      await p.ev("Machines.openPanel()");
      await p.wait(400);
      await p.click(".mfoot .pri");
      await p.wait(300);
      await p.click(".mfoot .pri");
    },
  },
  {
    name: "machines-setup",
    before: mach,
    go: async p => {
      await p.ev(`Machines.openPanel({setup:"a1"})`);
      await p.wait(500);
    },
  },
  {
    name: "machines-ask",
    before: mach,
    go: async p => {
      await p.host({
        t: "mach",
        op: "ask",
        rid: 5,
        kind: "host",
        name: "Home server",
        address: "192.168.1.20",
        keyType: "ED25519",
        fingerprint: "SHA256:" + "aB3".repeat(14) + "x",
      });
      await p.wait(500);
    },
  },
  { name: "machines-settings", before: mach, go: open("machines") },
  {
    name: "git-ask",
    go: async p => {
      if (p.w < 800) await p.ev("toggleExp()");
      await p.ev(`__reply.git=o=>({t:"git",rid:o.rid,ask:{top:EX.root,nonce:"n"}})`);
      await p.click('#eh [data-p="changes"]');
      await p.wait(200);
    },
  },
  {
    name: "git-why",
    go: async p => {
      if (p.w < 800) await p.ev("toggleExp()");
      await p.ev(`__reply.git=o=>({t:"git",rid:o.rid,ok:false,why:"filter"})`);
      await p.click('#eh [data-p="changes"]');
      await p.wait(200);
    },
  },
  { name: "git-settings-empty", go: open("git") },
  {
    name: "launcher-schedule",
    before: `(()=>{const day=864e5,now=Date.now();store.set("launchers",[{id:1,name:"Test the shop every morning",kind:"claude",folder:"C:\\\\work\\\\shop-app",cmd:"",prompt:"Test the checkout at every size and write down what is wrong",group:""},{id:2,name:"Update the packages",kind:"command",cmd:"npm outdated",folder:"C:\\\\work\\\\api",prompt:"",group:""}]);
      __reply.schedLoad=()=>({t:"schedData",why:"",data:{paused:false,list:[{id:1,every:"days",days:[1,2,4],at:"08:00",hours:6,from:0,last:now-day,open:[],result:{at:now-day,kind:"started",text:""}},{id:2,every:"hours",days:[],at:"09:00",hours:6,from:now-1000,last:now-day,open:[],result:{at:now-day,kind:"missed",text:""}}]}})})()`,
    async go(p) {
      await p.ev('openSettings("launch")');
      await p.wait(500);
      await p.ev(`document.querySelector('#set .lc[data-id="1"] .ltog').click()`);
      await p.ev(`document.querySelector('#set .lc[data-id="1"] .lsched').scrollIntoView({block:"end"})`);
      await p.wait(300);
    },
  },
  {
    name: "api-keys-empty",
    before: `__reply.vault=()=>({t:"vault",broken:false,services:[{id:"coolify",label:"Coolify",name:"COOLIFY_TOKEN",url:"",example:"https://coolify.example.com",header:"",login:false,where:"In Coolify: Keys & Tokens > API tokens."},{id:"github",label:"GitHub",name:"GITHUB_TOKEN",url:"https://api.github.com",example:"https://api.github.com",header:"",login:false,where:"In GitHub: Settings > Developer settings > Fine-grained tokens."},{id:"other",label:"Another service",name:"MY_SERVICE_KEY",url:"",example:"https://api.example.com",header:"",login:false,where:"Make a key only for this."}],keys:[]})`,
    go: open("apikeys"),
  },
  {
    name: "api-keys",
    before: `__reply.vault=()=>({t:"vault",broken:false,services:[{id:"coolify",label:"Coolify",name:"COOLIFY_TOKEN",url:"",example:"https://coolify.example.com",header:"",login:false,where:"In Coolify: Keys & Tokens > API tokens."},{id:"github",label:"GitHub",name:"GITHUB_TOKEN",url:"https://api.github.com",example:"https://api.github.com",header:"",login:false,where:"In GitHub: Settings > Developer settings > Fine-grained tokens."},{id:"other",label:"Another service",name:"MY_SERVICE_KEY",url:"",example:"https://api.example.com",header:"",login:false,where:"Make a key only for this."}],keys:[
      {id:"a",name:"COOLIFY_TOKEN",service:"coolify",url:"https://coolify.example.com",header:"",user:"",state:"works",folder:"",run:false,grants:[{folder:"C:\\\\work\\\\shop-app",use:"read"}]},
      {id:"b",name:"STRIPE_TEST_KEY",service:"other",url:"",header:"",user:"",state:"",folder:"C:\\\\work\\\\a-very-long-folder-name-for-a-customer-project\\\\frontend",run:true,grants:[]}]})`,
    go: open("apikeys"),
  },
  {
    name: "api-keys-form",
    before: `__reply.vault=()=>({t:"vault",broken:false,services:[{id:"coolify",label:"Coolify",name:"COOLIFY_TOKEN",url:"",example:"https://coolify.example.com",header:"",login:false,where:"In Coolify: Keys & Tokens > API tokens."},{id:"github",label:"GitHub",name:"GITHUB_TOKEN",url:"https://api.github.com",example:"https://api.github.com",header:"",login:false,where:"In GitHub: Settings > Developer settings > Fine-grained tokens."},{id:"other",label:"Another service",name:"MY_SERVICE_KEY",url:"",example:"https://api.example.com",header:"",login:false,where:"Make a key only for this."}],keys:[]})`,
    go: async p => {
      await p.ev(`openSettings("apikeys")`);
      await p.wait(400);
      for (const b of ["Add key", "GitHub"])
        await p.ev(
          `[...document.querySelectorAll(".vk button")].find(b=>b.textContent===${JSON.stringify(b)}).click()`,
        );
    },
  },
  {
    name: "api-keys-ask",
    go: async p => {
      await p.host({
        t: "uiAgent",
        rid: 1,
        op: "keys-ask",
        args: {
          id: "x",
          by: 1,
          use: "change",
          names: ["COOLIFY_TOKEN"],
          folder: "C:\\work\\shop-app",
          method: "POST",
          address: "https://coolify.example.com/api/v1/applications/4f2a/restart",
          body: '{"force":true}',
          always: false,
          seconds: 100,
        },
      });
      await p.wait(400);
    },
  },
  ...[1, 2].map(many => ({
    name: "api-keys-setup-" + many,
    go: async p => {
      const item = {
        name: "UMAMI_API_KEY",
        service: "umami",
        label: "Umami",
        where: "In Umami: your profile > Settings > API keys > Create key.",
        example: "https://umami.example.com/api",
        address: "https://umami.example.com/api",
        header: "",
        login: false,
        user: "",
        run: false,
        folder: "C:\\work\\shop-app",
        test: "/websites",
        note: "",
        replace: false,
      };
      const shop = {
        ...item,
        name: "SHOP_KEY",
        label: "",
        address: "https://api.example.com",
        header: "X-Api-Key",
        run: true,
        note: "Shop admin > Integrations > New key",
      };
      await p.host({
        t: "uiAgent",
        rid: 1,
        op: "keys-ask",
        args: { id: "x", by: 1, use: "setup", names: [], items: [item, shop].slice(0, many), folder: item.folder },
      });
      await p.wait(600);
    },
  })),
  {
    name: "api-keys-ask-run",
    go: async p => {
      await p.host({
        t: "uiAgent",
        rid: 1,
        op: "keys-ask",
        args: {
          id: "x",
          by: 1,
          use: "run",
          names: ["STRIPE_TEST_KEY", "DATABASE_URL"],
          folder: "C:\\work\\shop-app",
          command: ["npm", "test", "--", "check out"],
          always: true,
          seconds: 100,
        },
      });
      await p.wait(400);
    },
  },
  {
    name: "git-settings",
    before: `window.__git=[{top:"C:\\\\work\\\\shop-app"},{top:"C:\\\\work\\\\a-very-long-folder-name-for-a-customer-project\\\\frontend\\\\packages\\\\ui"}]`,
    go: open("git"),
  },
  {
    name: "agent-menu",
    go: async p => {
      await p.host({ t: "uiAgentSwitch", on: true, shot: true, type: true, answer: false, read: false });
      await p.wait(100);
      await p.click("#cUiA");
    },
  },
  {
    name: "agent-ask",
    go: async p => {
      await p.ev(`__reply.uiAgentNonce=o=>({t:"uiAgentNonce",which:o.which,nonce:"x"})`);
      await p.ev(`openSettings("system")`);
      await p.click("#uiaToggle");
      await p.wait(200);
    },
  },
  {
    name: "agent-settings",
    go: async p => {
      await p.ev(`openSettings("system")`);
      await p.wait(100);
      await p.shot("top");
      await p.ev(`$("#set .sb").scrollTop=9999`);
    },
  },
  {
    name: "watcher-form",
    go: async p => {
      await p.ev("watcherStartForm()");
      await p.wait(400);
      await p.shot("top");
      await p.ev(`(()=>{const a=$("#wAut");a.value="unattended";a.onchange();a.scrollIntoView()})()`);
      await p.shot("mid");
      await p.ev(`$("#wov .wb").scrollTop=99999`);
    },
  },
  {
    name: "watcher-panel",
    go: async p => {
      await p.host(WATCH);
      await p.wait(300);
      await p.click("#cWat");
      await p.wait(200);
    },
  },
  {
    name: "queue-needs",
    go: async p => {
      await p.ev(`notify=()=>{};queueOpen(byId[1])`);
      await p.click("#qov textarea");
      await p.type("Update the docs");
      await p.click(`=[...document.querySelectorAll("#qov .pill.go")][0]`);
      await p.key("Escape", "Escape", 27);
      const tk = async () => {
        for (let i = 0; i < 4; i++) {
          await p.host({ t: "queueTick" });
          await p.wait(150);
        }
      };
      await tk();
      for (let k = 0; k < 3; k++) {
        await p.ev(`(()=>{const d=Date.now;Date.now=()=>d()+30000})()`);
        await tk();
      }
      await p.ev(`document.querySelector("#np").classList.remove("on")`);
      await p.click("#bNeeds");
      await p.wait(600);
    },
  },
  {
    name: "queue-error",
    go: async p => {
      const n = `NeedsYou.list().filter(e=>e.where==="Task queue"&&/shows an error/.test(e.text)).length`,
        tk = async k => {
          for (let i = 0; i < k; i++) {
            await p.host({ t: "queueTick" });
            await p.wait(150);
          }
        };
      const add = async () => {
        await p.ev(`queueOpen(byId[1])`);
        await p.click("#qov textarea");
        await p.type("Update the docs");
        await p.click(`=[...document.querySelectorAll("#qov .pill.go")][0]`);
      };
      await p.ev(`notify=()=>{}`);
      await add();
      await p.key("Escape", "Escape", 27);
      // the error comes after the task was added: adding one to a session that shows an error means the user saw it
      await p.host(
        text(
          1,
          "\x1b[2J\x1b[H" +
            [
              "> fix it",
              "",
              "● API Error: 529 Overloaded",
              "",
              "─".repeat(38),
              "❯ ",
              "─".repeat(38),
              "",
              "  ⏵⏵ auto mode on (shift+tab to cycle)",
            ].join("\r\n") +
            "\x1b[6;3H",
        ),
      );
      await p.wait(400);
      await tk(2);
      await p.wait(5500 /* the screen must stand still for 4 s */);
      await tk(3);
      if ((await p.ev(n)) !== 1)
        throw new Error(
          "no entry for an error: " +
            (await p.ev(
              `JSON.stringify(NeedsYou.list().map(e=>e.text).concat((queueOpen(byId[1]),$("#qov").innerText)))`,
            )),
        );
      await p.ev(`queueOpen(byId[1])`);
      if (await p.ev(n)) throw new Error("the entry stays while the window is open");
      await p.click(`=[...document.querySelectorAll("#qov button")].find(b=>b.textContent==="Resume")`);
      await tk(2);
      if (await p.ev(n)) throw new Error("the entry is back after Resume");
    },
  },
  { name: "watcher-panel-empty", go: p => p.ev("watcherPanel()") },
  {
    name: "card-menu",
    go: async p => {
      if (p.w < 800) await p.ev("toggleSide()");
      await p.wait(200);
      await p.click(`=document.querySelectorAll("#cards .card")[1]`, "right");
    },
  },
  {
    name: "plus-menu",
    go: async p => {
      await p.click(p.w < 800 ? "#sPlus" : "#bNew");
    },
  },
  {
    name: "filter",
    go: async p => {
      if (p.w < 800) await p.ev("toggleSide()");
      await p.click("#tq");
      await p.type("dev");
      await p.wait(200);
      if ((await p.ev(`document.querySelectorAll("#cards .card").length`)) !== 1)
        throw new Error("the filter does not filter");
    },
  },
  {
    name: "files",
    go: async p => {
      await p.host(text(3, "wrote C:\\work\\shop-app\\README.md\r\n"));
      await p.wait(500);
      await p.ev(`run("chat")`);
      await p.wait(300);
    },
  },
  {
    name: "chat",
    go: async p => {
      await chatPage(p);
      await openSaved(p, CHAT);
      await p.wait(500);
    },
  },
  {
    name: "chat-empty",
    go: async p => {
      await p.ev("window.__noModel=true");
      await chatPage(p);
    },
  },
  {
    name: "chat-settings",
    go: async p => {
      await chatPage(p);
      await openSaved(p, CHAT);
      await p.click('#chat [title="Chat settings"]');
      await p.wait(300);
    },
  },
  {
    name: "chat-alone",
    go: async p => {
      await chatPage(p);
      await openSaved(p, CHAT);
      if (p.w > 800) await p.click(".chtoggle");
      await p.wait(300);
    },
  },
  {
    name: "chat-list",
    go: async p => {
      await chatPage(p);
      await openSaved(p, { ...CHAT, live: { text: "", thought: "" } });
      if (p.w < 800) await p.click(".chtoggle");
      await p.wait(300);
    },
  },
  {
    name: "chat-service",
    go: async p => {
      await p.ev("window.__service={web:true};1");
      await chatPage(p);
      const answer = JSON.parse(JSON.stringify(CHAT));
      answer.chat.settings = { service: "0123456789abcdef", model: "big-model-1", web: true };
      answer.chat.messages[3] = {
        role: "assistant",
        text: "You're welcome [1].",
        end: "stop",
        model: "big-model-1 (OpenRouter)",
        sources: [
          {
            title: "Intl.Collator, a page with a long title that goes over more than one line on a phone",
            url: "https://developer.mozilla.org/x",
          },
          { title: "not a web address", url: "javascript:alert(1)" },
        ],
      };
      await openSaved(p, answer);
    },
  },
  {
    name: "chat-service-menu",
    go: async p => {
      await p.ev("window.__service={};1");
      await chatPage(p);
      await p.click("#chModel");
      await p.wait(300);
    },
  },
  {
    name: "chat-service-form",
    go: async p => {
      await p.ev("window.__service={};1");
      await chatPage(p);
      await p.click('[aria-label="Chat settings"]');
      await p.wait(200);
      await p.ev("[...document.querySelectorAll('.chown button')].find(b=>/^OpenRouter/.test(b.textContent)).click()");
      await p.wait(300);
    },
  },
  {
    name: "chat-web-form",
    go: async p => {
      await chatPage(p);
      await p.click(".chweb");
      await p.wait(300);
    },
  },
  {
    name: "chat-services-settings",
    go: async p => {
      await p.ev("window.__service={};1");
      await chatPage(p);
      await p.click('[aria-label="Chat settings"]');
      await p.ev("document.querySelector('.chown').scrollIntoView();1");
      await p.wait(200);
    },
  },
  {
    name: "phone-page",
    page: "remote-phone/index.html",
    go: async p => {
      await p.wait(500);
    },
  },
];
const recent = p =>
  p.ev(
    `__reply.preview=()=>null;store.set("preview.recent",[{u:"https://example.org/",t:"Example: A sample site"},{u:"https://example.org/pricing",t:"Pricing | Example"},{u:"https://github.com/",t:"GitHub"},{u:"http://localhost:3000/",t:""}])`,
  );

const CHAT_ID = "0f8fad5b-d9cb-469f-a165-70867728950e",
  CHAT = {
    t: "chatOne",
    chat: {
      id: CHAT_ID,
      title: "How do I sort a list of names in JavaScript when some of them have accents?",
      from: 0,
      messages: [
        { role: "user", text: "How do I sort a list of names in JavaScript when some of them have accents?" },
        {
          role: "assistant",
          thought: "localeCompare is the right tool here.",
          text: 'Use `localeCompare`. It knows the order of the language:\n\n```js\nconst names = ["Zoë", "Émile", "anna"];\nnames.sort((a, b) => a.localeCompare(b));\n// a long line that has to scroll inside its own box and never makes the page wider than the window\n```\n\n| Way | Accents | Speed |\n| --- | --- | --- |\n| `sort()` | wrong | fast |\n| `localeCompare` | right | good |\n\n1. It keeps **É** beside E.\n2. For many names, make one [Intl.Collator](https://developer.mozilla.org/) and use it again.\n\n<img src=x onerror="window.__bad=1"><button>Click me</button>',
          end: "stop",
        },
        { role: "user", text: "Thanks!" },
        { role: "assistant", text: "You're welcome.", end: "stop", used: 9000, speed: 38.4 },
      ],
    },
  };
async function openSaved(p, answer) {
  await p.ev(
    `(()=>{const f=__reply.localChat;__reply.localChat=o=>o.op==="open"?${JSON.stringify(answer)}:f(o);document.querySelector(".chopen").click()})()`,
  );
  await p.wait(400);
}
async function chatPage(p) {
  await p.ev(`__reply.localChat=o=>o.op==="list"?{t:"chatState",busy:null,chats:window.__noModel?[]:[{id:"${CHAT_ID}",title:"How do I sort a list of names in JavaScript when some of them have accents?",changed:Date.now()},{id:"1",title:"Ideas for a birthday",changed:Date.now()-9e7},{id:"2",title:"Recipe",changed:Date.now()-9e9}],
    settings:{thinking:"auto",context:0,longest:0,instructions:""},
    services:window.__service?[{id:"0123456789abcdef",name:"OpenRouter",url:"https://openrouter.ai/api/v1",host:"openrouter.ai",here:false,hasKey:true,models:["big-model-1","maker/small-model"]},{id:"0123456789abcdee",name:"Ollama",url:"http://localhost:11434/v1",host:"localhost",here:true,hasKey:false,models:["qwen"]}]:[],
    web:window.__service?{provider:"tavily",url:"",tavily:true,brave:false}:{provider:"",url:"",tavily:false,brave:false},lost:false,
    model:window.__noModel?null:{id:"a",label:"A-model-with-a-very-long-name-12B-instruct-Q4_K",thinks:true,auto:65536,context:65536,sizes:[{tokens:8192,bytes:6e9,fits:true},{tokens:65536,bytes:9e9,fits:true},{tokens:131072,bytes:2e10,fits:false}]}}:null`);
  await p.ev("localModels.chat()");
  await p.wait(400);
}

const NOTE = (n, text, color, archived, group = "", pinned = false) => ({
  group,
  pinned,
  id: "0000000" + n + "-0000-4000-8000-000000000000",
  text,
  color,
  made: 1766000000000 + n * 1e7,
  archived: !!archived,
});
const NOTES = [
  NOTE(4, "Ask about the invoice from March", "pink"),
  NOTE(
    3,
    "Before the release:\n- run all tests\n- look at the page at 400 px\n- write the changelog",
    "",
    false,
    "Work",
    true,
  ),
  NOTE(2, "Server room code is on the board, not here", "blue", false, "Home"),
  NOTE(1, "Averylongwordwithoutanyspacesthatmustnotmakethenotewiderthanthepanelwhatever", "green"),
  NOTE(5, "An old one", "plain", true),
];
const notesScene = (name, list, hidden, more) => ({
  name,
  before: `__reply.notes=o=>o.op==="list"?{t:"notesAll",notes:${JSON.stringify(list)},hidden:${hidden},max:100000}:o.op==="versions"?{t:"noteVersions",id:o.id,versions:[{at:1766000000000,text:"Before the release:\\n- run all tests"}]}:null`,
  go: async p => {
    await p.ev(`document.querySelector("#bNote").click()`);
    await p.wait(500);
    if (more) await p.ev(more);
    await p.wait(300);
  },
});
SCENES.push(
  notesScene("notes", NOTES, 0),
  notesScene("notes-empty", [], 0),
  notesScene(
    "notes-deleted",
    NOTES,
    0,
    `[...document.querySelectorAll("#notes button")].find(b => /^Deleted/.test(b.textContent)).click()`,
  ),
  notesScene(
    "notes-versions",
    NOTES,
    2,
    `document.querySelectorAll('#notes [aria-label="Earlier versions"]')[2].click()`,
  ),
);

module.exports = { SCENES, setup };
