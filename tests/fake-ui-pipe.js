// A stand-in window (pipe Chilli.ui.<profile>) and a stand-in session host (Chilli.cli.<profile>: status, list, send) for the
// chilli-cli tests. Answers as docs/UI-AGENT-API.txt says, errors included, and records every request, so a test can prove that
// a refused send never reached the host. chilli-cli trusts it only when it runs as Chilli.exe of the same installation.
//   <dir>\Chilli.exe tests\fake-ui-pipe.js --profile uicli [--serve ui,host] [--enabled] [--all-known]
// --all-known: every id is known and not asking. The test steers it on either pipe:
//   {"op":"_ctl","set":{...}} | {"op":"_ctl","log":true} | {"op":"_ctl","reset":true}
"use strict";
const net = require("net");
const argv = process.argv.slice(2),
  arg = (k, d) => {
    const i = argv.indexOf(k);
    return i >= 0 ? argv[i + 1] : d;
  };
const profile = arg("--profile", "uicli");
if (!/^[A-Za-z0-9]{1,16}$/.test(profile)) {
  console.error("bad profile");
  process.exit(2);
}
const serve = arg("--serve", "ui,host").split(",");
const UI = "\\\\.\\pipe\\Chilli.ui." + profile,
  HOST = "\\\\.\\pipe\\Chilli.cli." + profile;

const fresh = () => ({
  enabled: argv.includes("--enabled"),
  uiMode: "normal", // normal | slow | huge | garbage | notproto | down
  fence: {}, // id -> {known, asking, kind} overrides (anything, also malformed values)
  allKnown: argv.includes("--all-known"), // every id: known, not asking (a stand-in window for the real-host tests)
  force: {}, // op -> error code the window answers with (refused, rate_limited, window_busy, internal ...)
  hostSessions: [
    { id: 3, kind: "claude", alive: true, name: "agent" },
    { id: 5, kind: "shell", alive: true, name: "build" },
  ],
});
let sc = fresh(),
  log = { sends: [], ui: [] },
  nextNew = 100;

const err = (code, message) => ({ ok: false, error: code, message });
const ok = data => ({ ok: true, data });
const isId = v => Number.isInteger(v) && v >= 0;
const known = id => sc.hostSessions.some(s => s.id === id) || (id >= 100 && id < nextNew);

function state() {
  return {
    version: 1,
    window: { width: 1400, height: 900, maximized: true, theme: "warm", renderer: "webgl", tabStripPosition: "top" },
    activeTab: 3,
    tabs: [
      {
        id: 3,
        name: "agent",
        custom: true,
        kind: "claude",
        cwd: "C:\\work\\app",
        alive: true,
        busy: true,
        asking: !!(sc.fence[3] && sc.fence[3].asking === true),
        group: "Web shop",
        pinned: true,
        sid: "0b4c2f7e",
        inSplit: true,
        viewId: 1,
      },
      {
        id: 5,
        name: "build\u001b[31mRED",
        custom: false,
        kind: "shell",
        cwd: "C:\\work\\app",
        alive: true,
        busy: false,
        asking: false,
        group: "Web shop",
        pinned: false,
        inSplit: true,
        viewId: 1,
      },
      {
        id: 7,
        name: "notes",
        custom: false,
        kind: "shell",
        cwd: "C:\\Users",
        alive: false,
        busy: false,
        asking: false,
        group: null,
        pinned: false,
        inSplit: false,
        viewId: null,
      },
    ],
    groups: [{ name: "Web shop", collapsed: false, tabIds: [3, 5] }],
    views: [
      {
        id: 1,
        focusedSession: 3,
        zoomed: null,
        tree: {
          type: "split",
          dir: "right",
          share: 0.6,
          a: { type: "pane", session: 3 },
          b: {
            type: "split",
            dir: "down",
            share: 0.5,
            a: { type: "pane", session: 5 },
            b: { type: "pane", session: 7 },
          },
        },
      },
    ],
    panels: {
      explorer: { open: true, root: "C:\\work\\app" },
      viewer: {
        open: true,
        active: 1,
        tabs: [
          { kind: "md", name: "README.md", path: "C:\\work\\app\\README.md" },
          { kind: "folder", name: "app", path: "C:\\work\\app" },
        ],
      },
      activity: { open: false },
      preview: { open: false },
      help: { open: false },
    },
  };
}

function uiOp(r) {
  if (!r || typeof r !== "object" || typeof r.op !== "string") return err("bad_request", "not a request");
  if (r.op === "hello") return ok({ version: 1, enabled: sc.enabled, app: "Chilli", appVersion: "1.4.0" });
  if (r.op === "fence") {
    const ids = Array.isArray(r.sessions) ? r.sessions : sc.hostSessions.map(s => s.id);
    return ok({
      sessions: ids.map(id => {
        if (sc.fence[id] !== undefined) return { id, ...sc.fence[id] };
        const h = sc.hostSessions.find(s => s.id === id);
        if (sc.allKnown) return { id, kind: h ? h.kind : "shell", known: true, asking: false };
        return h ? { id, kind: h.kind, known: true, asking: false } : { id, known: false };
      }),
    });
  }
  if (!sc.enabled) return err("disabled", "Let an agent control the window is off");
  if (sc.force[r.op]) return err(sc.force[r.op], "forced by the test");
  const sess = () => isId(r.session) && known(r.session);
  switch (r.op) {
    case "state":
      return ok(state());
    case "split":
      if (!sess()) return err("no_such_session", "no session");
      if (
        !["right", "down"].includes(r.side) ||
        !["shell", "claude"].includes(r.kind) ||
        (r.cwd !== undefined && typeof r.cwd !== "string")
      )
        return err("bad_request", "bad split");
      return ok({ newSession: nextNew++, view: 1 });
    case "focus":
    case "close-pane":
      return sess() ? ok({}) : err("no_such_session", "no session");
    case "move":
      if (!sess()) return err("no_such_session", "no session");
      if ("target" in r)
        return isId(r.target) && known(r.target) && ["left", "right", "top", "bottom"].includes(r.edge)
          ? ok({})
          : err("bad_request", "bad move");
      if ("index" in r) return isId(r.index) ? ok({}) : err("bad_request", "bad index");
      if ("group" in r)
        return r.group === null || typeof r.group === "string" ? ok({}) : err("bad_request", "bad group");
      return err("bad_request", "move needs target, index or group");
    case "rename":
      return !sess()
        ? err("no_such_session", "no session")
        : typeof r.name === "string" && r.name.length
          ? ok({})
          : err("bad_request", "bad name");
    case "rename-group":
      return r.group === "Web shop"
        ? typeof r.name === "string"
          ? ok({})
          : err("bad_request", "bad name")
        : err("no_such_group", "no group");
    case "group":
      return !sess()
        ? err("no_such_session", "no session")
        : r.group === null || typeof r.group === "string"
          ? ok({})
          : err("bad_request", "bad group");
    case "open-file":
      return typeof r.path === "string" &&
        /^[A-Za-z]:\\/.test(r.path) &&
        ["viewer", "editor"].includes(r.mode) &&
        (r.line === undefined || isId(r.line))
        ? ok({})
        : err("bad_request", "bad path");
    case "panel":
      return ["explorer", "viewer", "activity", "help"].includes(r.name) && typeof r.open === "boolean"
        ? ok({})
        : err("bad_request", "bad panel");
    case "processes": {
      // same shape as the real window (app\UiAgent.cs UiProcesses, docs\UI-AGENT-API.txt); session 9 = not running
      const one = id =>
        id === 9
          ? { session: id, running: false, process: null }
          : {
              session: id,
              running: true,
              process: {
                pid: 4000 + id,
                name: "pwsh.exe",
                children: [
                  { pid: 5000 + id, name: "node.exe", parentPid: 4000 + id },
                  { pid: 6000 + id, name: "esbuild\u001b]0;x\u0007.exe", parentPid: 5000 + id },
                ],
              },
            };
      if (r.session !== undefined)
        return sess() ? ok({ sessions: [one(r.session)] }) : err("no_such_session", "no session");
      return ok({ sessions: sc.hostSessions.map(s => one(s.id)) });
    }
    case "screenshot":
      return ok({
        path: "C:\\Users\\test\\AppData\\Local\\Temp\\chilli-ui\\shot-1.png",
        width: r.fullPage ? 2800 : 1400,
        height: r.fullPage ? 1800 : 900,
      });
    default:
      return err("bad_request", "unknown op " + r.op);
  }
}

function hostOp(r) {
  if (!r || typeof r.op !== "string") return { ok: false, error: "bad_request", data: { message: "not a request" } };
  const hok = data => ({ ok: true, error: null, data }),
    herr = (code, message) => ({ ok: false, error: code, data: { message } });
  switch (r.op) {
    case "_ctl":
      if (r.reset) {
        sc = fresh();
        log = { sends: [], ui: [] };
        nextNew = 100;
        applyUi();
      }
      if (r.set) {
        Object.assign(sc, r.set);
        applyUi();
      }
      return hok({ log, sc });
    case "status":
      return hok({ profile, pid: process.pid, sessions: sc.hostSessions.length });
    case "list":
      return hok(
        sc.hostSessions.map(s => ({
          id: s.id,
          name: s.name,
          cwd: "C:\\work",
          kind: s.kind,
          alive: s.alive,
          pid: 1,
          cols: 80,
          rows: 24,
          exit_code: null,
          window_attached: true,
          from_cli: false,
        })),
      );
    case "send": {
      const s = sc.hostSessions.find(x => x.id === r.id);
      if (!s) return herr("no_such_session", "no session " + r.id);
      log.sends.push({ id: r.id, text: r.text, keys: r.keys, enter: !!r.enter });
      return hok({ id: r.id, sent: 1 });
    }
    default:
      return herr("bad_request", "fake host: unknown op " + r.op);
  }
}

// newline-delimited JSON lines on a socket; handler returns the reply object (or undefined = say nothing)
function lines(sock, onLine) {
  let buf = "";
  sock.on("data", d => {
    buf += d.toString("utf8");
    if (buf.length > 256 * 1024) {
      sock.destroy();
      return;
    }
    let i;
    while ((i = buf.indexOf("\n")) >= 0) {
      const l = buf.slice(0, i);
      buf = buf.slice(i + 1);
      onLine(l);
    }
  });
  sock.on("error", () => {});
}
const parse = l => {
  try {
    return JSON.parse(l);
  } catch (e) {
    return null;
  }
};

let uiServer = null;
function uiConn(sock) {
  lines(sock, l => {
    const r = parse(l);
    if (r && r.op === "_ctl") {
      sock.write(JSON.stringify(hostOp(r)) + "\n");
      return;
    } // test control also on the window pipe
    log.ui.push(r);
    switch (sc.uiMode) {
      case "slow":
        return; // never answers
      case "huge":
        sock.write("x".repeat(300 * 1024));
        return; // over 256 KB, no newline
      case "garbage":
        sock.write("this is not json\n");
        return;
      case "notproto":
        sock.write('{"hello":"world"}\n');
        return;
      default:
        sock.write(JSON.stringify(uiOp(r)) + "\n"); // the connection stays open: a request/response loop
    }
  });
}
function applyUi() {
  if (!serve.includes("ui")) return;
  const want = sc.uiMode !== "down";
  if (want && !uiServer) {
    uiServer = net.createServer(uiConn);
    uiServer.listen(UI);
  }
  if (!want && uiServer) {
    uiServer.close();
    uiServer = null;
  }
}
if (serve.includes("host"))
  net
    .createServer(sock =>
      lines(sock, l => {
        sock.end(JSON.stringify(hostOp(parse(l))) + "\n");
      }),
    )
    .listen(HOST);
applyUi();
console.log("fake-ui-pipe ready " + profile + " " + serve.join(","));
// ends by itself after 10 minutes, so a failed test never leaves it behind
setTimeout(() => process.exit(0), 10 * 60 * 1000).unref();
setInterval(() => {}, 60000);
