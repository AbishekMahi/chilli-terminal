// Small site with a login for the sign-in tests (127.0.0.1 only): node tests/login-server.js [port]
//   /            "Signed in as Maya Fernandes" or a sign-in form (cookie "sid"), reports localStorage to /ls
//   /login       POST or GET: session cookie sid=<random> (no expiry, HttpOnly), redirect to /
//   /seen        JSON for the test: what the server saw (sid present?, host, last localStorage report). Never the value.
"use strict";
const http = require("http"),
  crypto = require("crypto");
const port = +process.argv[2] || 9584,
  known = new Set(["import-abc-123"]);
let last = {},
  ls = null;
const page =
  b => `<!doctype html><html><head><meta charset="utf-8"><title>Harbour Records</title><style>body{font:16px system-ui,sans-serif;margin:32px;color:#222}main{max-width:420px}button{padding:8px 16px}</style></head><body><main><h1>Harbour Records</h1>${b}</main>
<script>fetch("/ls?had="+(localStorage.getItem("mark")||"none"));localStorage.setItem("mark","kept")</script></body></html>`;
http
  .createServer((q, r) => {
    const u = q.url.split("?")[0],
      sid = (/(?:^|; )sid=([^;]+)/.exec(q.headers.cookie || "") || [])[1],
      inn = !!sid && known.has(sid);
    if (u === "/seen") {
      r.writeHead(200, { "Content-Type": "application/json" });
      return r.end(JSON.stringify({ last, ls }));
    }
    if (u === "/reset") {
      last = {};
      ls = null;
      return r.end("ok");
    }
    if (u === "/ls") {
      ls = new URLSearchParams(q.url.split("?")[1]).get("had");
      return r.end("ok");
    }
    if (u === "/login") {
      const v = crypto.randomBytes(12).toString("hex");
      known.add(v);
      r.writeHead(302, { "Set-Cookie": `sid=${v}; Path=/; HttpOnly; SameSite=Lax`, Location: "/" });
      return r.end();
    }
    if (u === "/favicon.ico") {
      r.writeHead(404);
      return r.end();
    }
    last = { path: u, host: q.headers.host, sent: !!sid, signedIn: inn, n: (last.n || 0) + 1 };
    r.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" });
    r.end(
      page(
        inn
          ? `<p>Signed in as <b>Maya Fernandes</b></p><p>Next release: Tidal Lines</p><script>console.log("PRIVATE console line")</script>`
          : `<p>You are signed out.</p><form action="/login" method="post"><button>Sign in</button></form>`,
      ),
    );
  })
  .listen(port, "127.0.0.1");
