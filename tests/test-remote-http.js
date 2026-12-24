// The phone server with raw sockets, so that Host and Origin are exactly what the test says. Run by scripts/test-phone.ps1.
//   node tests/test-remote-http.js [--rport 47901] [--phase main|audit]
"use strict";
const { connect } = require("./cdp.js");
const net = require("net"),
  fs = require("fs"),
  path = require("path"),
  crypto = require("crypto");
const a = process.argv.slice(2),
  arg = (k, d) => {
    const i = a.indexOf(k);
    return i >= 0 ? a[i + 1] : d;
  };
const { profile, port } = require("./test-profile.js")("phone"),
  RP = +arg("--rport", 47901),
  phase = arg("--phase", "main"),
  TUN = "phone.example.com";
if (!process.env.CHILLI_GUARD_EXE) {
  console.error("set CHILLI_GUARD_EXE");
  process.exit(2);
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  const l = (c ? "PASS " : "FAIL ") + n + (x !== undefined ? "  " + JSON.stringify(x).slice(0, 300) : "");
  console.log(l);
};
function raw(req, timeout = 4000) {
  return new Promise(res => {
    const s = net.connect(RP, "127.0.0.1");
    let buf = Buffer.alloc(0);
    const done = () => {
      s.destroy();
      const t = buf.toString("utf8");
      const i = t.indexOf("\r\n\r\n");
      res({ status: +(t.split(" ")[1] || 0), head: i >= 0 ? t.slice(0, i) : t, body: i >= 0 ? t.slice(i + 4) : "" });
    };
    s.on("data", d => {
      buf = Buffer.concat([buf, d]);
    });
    s.on("end", done);
    s.on("error", done);
    s.setTimeout(timeout, done);
    s.write(req);
  });
}
const get = (p, host = "127.0.0.1:" + RP, extra = "") =>
  raw(`GET ${p} HTTP/1.1\r\nHost: ${host}\r\n${extra}Connection: close\r\n\r\n`);
const post = (p, body, origin, host = "127.0.0.1:" + RP) =>
  raw(
    `POST ${p} HTTP/1.1\r\nHost: ${host}\r\n${origin ? "Origin: " + origin + "\r\n" : ""}Content-Type: application/json\r\nContent-Length: ${Buffer.byteLength(body)}\r\nConnection: close\r\n\r\n${body}`,
  );
const O = "http://127.0.0.1:" + RP;
(async () => {
  const c = await connect(port);
  const E = c.evaluate;
  const state = async () => {
    await E(`(J({t:"remote",op:"state"}),true)`);
    await sleep(400);
    return E(
      `(()=>{let s=null;const r0=PageExtras.routes.remote;return new Promise(res=>{PageExtras.routes.remote=o=>{r0(o);if(o.op==="state"){PageExtras.routes.remote=r0;res(o)}};J({t:"remote",op:"state"})})})()`,
    );
  };
  try {
    if (phase === "main") {
      let s = await state();
      ok("off by default (nothing listens)", s.on === false && (await get("/")).status === 0, s.on);
      const start = async () => {
        await E(`(J({t:"remote",op:"start",mode:"server",port:${RP},host:"https://${TUN}/",ssh:"",minutes:60}),true)`);
        await sleep(800);
        s = await state();
      };
      await start();
      ok("does not start without a password", s.on === false && (await get("/")).status === 0, s.note);
      await E(`(J({t:"remote",op:"setPass",p:"blue kettle 9"}),true)`);
      await sleep(900);
      await start();
      ok(
        "started on 127.0.0.1 with the tunnel host cleaned",
        s.on && s.port === RP && s.host === TUN && s.left > 3500 && s.left <= 3600,
        s,
      );
      let r = await get("/");
      ok("GET / serves the phone page", r.status === 200 && /id="pairForm"/.test(r.body), r.status);
      ok(
        "strict headers: CSP default-src 'none', nosniff, no-store, DENY frames",
        /Content-Security-Policy: default-src 'none'; script-src 'self'/.test(r.head) &&
          /X-Content-Type-Options: nosniff/.test(r.head) &&
          /Cache-Control: no-store/.test(r.head) &&
          /X-Frame-Options: DENY/.test(r.head),
        r.head,
      );
      r = await get("/phone.js");
      ok("GET /phone.js", r.status === 200 && /textContent/.test(r.body), r.status);
      r = await get("/favicon.svg");
      ok(
        "GET /favicon.svg (brand mark) as image/svg+xml",
        r.status === 200 && /<svg/.test(r.body) && /Content-Type: image\/svg\+xml/i.test(r.head),
        r.status,
      );
      r = await get("/", "evil.example:" + RP);
      ok("wrong Host (DNS rebinding) -> 421", r.status === 421, r.status);
      r = await get("/", TUN);
      ok("tunnel Host accepted", r.status === 200, r.status);
      r = await get("/", "other.ts.net");
      ok("another https name -> 421", r.status === 421, r.status);
      r = await raw(`GET / HTTP/1.1\r\nHost: 127.0.0.1:${RP}\r\nHost: evil.example\r\n\r\n`);
      ok("two Host headers -> 400", r.status === 400, r.status);
      for (const p of ["/../app/Ui.cs", "/web/app.js", "/index.html", "/api/", "/C:/Windows/win.ini", "/%2e%2e/x"]) {
        r = await get(p);
        ok("no other files: " + p + " -> 404", r.status === 404, r.status);
      }
      r = await raw(`GET / HTTP/1.1\r\nHost: 127.0.0.1:${RP}\r\nX: ${"a".repeat(9000)}\r\n\r\n`);
      ok(
        "header over 8 KiB refused (400, or the connection is reset before the client finishes sending)",
        r.status === 400 || r.status === 0,
        r.status,
      );
      r = await post("/api/pair", "{}", O);
      ok("no POST at all -> 404 or 405", r.status === 404 || r.status === 405, r.status);
      await E(`(J({t:"remote",op:"pair"}),true)`);
      await sleep(500);
      s = await state();
      ok(
        "Chilli shows a link: address # fingerprint . code, valid ~120 s",
        new RegExp("^https://" + TUN.replace(/\./g, "\\.") + "/#[\\w-]{43}\\.[\\w-]{22}$").test(s.link || "") &&
          s.codeLeft > 100,
        { left: s.codeLeft },
      );
      await E(`(J({t:"remote",op:"unpair"}),true)`);
      await sleep(300);
      ok("Cancel takes the code away", (await state()).link === null);
      // WebSocket handshake rules (raw)
      const key = crypto.randomBytes(16).toString("base64");
      r = await get(
        "/api/ws",
        "127.0.0.1:" + RP,
        `Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: ${key}\r\nSec-WebSocket-Version: 13\r\n`,
      );
      ok("WebSocket without Origin -> 403", r.status === 403, r.status);
      r = await get(
        "/api/ws",
        "127.0.0.1:" + RP,
        `Origin: http://evil.example\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: ${key}\r\nSec-WebSocket-Version: 13\r\n`,
      );
      ok("WebSocket from a foreign Origin -> 403", r.status === 403, r.status);
      r = await get(
        "/api/ws",
        "127.0.0.1:" + RP,
        `Origin: ${O}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: ${key}\r\nSec-WebSocket-Version: 13\r\n`,
        1500,
      );
      ok("WebSocket from the page's own Origin -> 101", r.status === 101, r.status);
    } else if (phase === "audit") {
      const dir = path.join(path.dirname(process.env.CHILLI_GUARD_EXE), "..", ".test-profile", profile);
      const log = fs.readFileSync(path.join(dir, "local", "remote-audit.log"), "utf8");
      ok("log has events", /phone access started/.test(log), log.split("\n").length);
      ok("log has no phone name, tunnel name or address", !/Test phone/.test(log) && !log.includes(TUN), "");
      const kf = fs.readFileSync(path.join(dir, "roaming", "remote-key.dat")).toString("latin1");
      ok("this PC's key file is sealed", !kf.includes("\x2a\x86\x48\xce\x3d")); // the marker every plain EC key has
      await E(`(J({t:"remote",op:"stop"}),true)`);
      await sleep(800);
      ok("stop closes the port", (await get("/")).status === 0);
    }
  } catch (e) {
    ok("runner error " + e.message, false);
  } finally {
    c.close();
  }
  console.log(pass + "/" + (pass + fail) + " passed");
  process.exitCode = fail ? 1 : 0; // process.exit can cut off the last lines in a pipe
})();
