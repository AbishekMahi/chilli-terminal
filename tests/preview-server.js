// Tiny web server for the preview test, on 127.0.0.1 only.   node tests/preview-server.js <port>
//   /                  logs to the console, throws, fails a fetch, asks for a blocked CDN script and image
//   /heavy             20 000 table rows
//   /slow              answers after 1.2 s
//   /slowrace?ms=N     answers after N ms (at most 10 s): requests that end after the page changed
//   /missing           404
//   /redirect-out      302 to https://example.com/ (must be blocked)
//   /redir?to=/path    302 to a local path
//   /download          a file download (must be blocked)
//   /set-cookie        sets the cookie "pv=preview-side"
//   /iframe?mark=X     logs "X frame console" and fetches /missing?mark=X; /iframe-host?mark=X embeds it
"use strict";
const http = require("http");
const port = +process.argv[2] || 9412;
const small = `<!doctype html><html><head><meta charset="utf-8"><title>Preview test page</title>
<style>body{font:16px system-ui,sans-serif;margin:24px;color:#222}h1{font-size:22px}.box{padding:12px;border:1px solid #ccc;border-radius:8px;margin:8px 0}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(160px,1fr));gap:8px}.grid div{background:#f3ece6;padding:14px;border-radius:6px}</style></head>
<body><h1>Chilli preview test page</h1><p id="w"></p><div class="box">Cookie seen by this page: <code id="ck"></code></div>
<div class="grid"><div>One</div><div>Two</div><div>Three</div><div>Four</div><div>Five</div><div>Six</div></div>
<p><a id="ext" href="https://example.com/" target="_blank">External link (new window)</a> · <a id="red" href="/redirect-out">Redirect out</a></p>
<img src="http://8.8.8.8/pixel.png" alt="" width="1" height="1">
<script src="https://cdn.jsdelivr.net/npm/nothing-here@1/x.js"></script>
<script>
document.getElementById("w").textContent = "Viewport width: " + innerWidth + " px";
document.getElementById("ck").textContent = document.cookie || "(none)";
console.log("hello from the test page");
console.warn("a warning from the test page");
console.error("boom from test page");
fetch("/missing").then(r => console.log("missing status " + r.status));
fetch("/slow").then(r => r.text()).then(t => console.log("slow done " + t));
fetch("https://example.com/api?token=SECRET123").catch(e => console.log("external fetch failed as expected"));
setTimeout(() => { throw new Error("uncaught test error"); }, 50);
</script></body></html>`;
function heavy() {
  let rows = "";
  for (let i = 0; i < 20000; i++)
    rows += `<tr><td>${i}</td><td>Row ${i}</td><td style="color:hsl(${i % 360},60%,40%)">${(i * 7919) % 10007}</td></tr>`;
  return `<!doctype html><html><head><meta charset="utf-8"><title>Heavy page</title></head><body><h1>Heavy DOM</h1><table>${rows}</table></body></html>`;
}
http
  .createServer((req, res) => {
    const u = req.url.split("?")[0];
    if (u === "/") {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      return res.end(small);
    }
    if (u === "/heavy") {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      return res.end(heavy());
    }
    if (u === "/slow")
      return setTimeout(() => {
        res.writeHead(200, { "Content-Type": "text/plain" });
        res.end("ok");
      }, 1200);
    if (u === "/slowrace") {
      const ms = Math.min(10000, Math.max(0, +new URLSearchParams(req.url.split("?")[1] || "").get("ms") || 0));
      return setTimeout(() => {
        res.writeHead(200, { "Content-Type": "text/plain" });
        res.end("late");
      }, ms);
    }
    const mk = () =>
      (new URLSearchParams(req.url.split("?")[1] || "").get("mark") || "").replace(/[^A-Za-z0-9]/g, "").slice(0, 20);
    if (u === "/iframe") {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      return res.end(
        `<title>frame</title><p>${mk()} frame</p><script>console.log("${mk()} frame console");fetch("/missing?mark=${mk()}").then(()=>{});</script>`,
      );
    }
    if (u === "/iframe-host") {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      return res.end(`<title>frame host</title><p>host</p><iframe src="/iframe?mark=${mk()}"></iframe>`);
    }
    if (u === "/redir") {
      const to = new URLSearchParams(req.url.split("?")[1] || "").get("to") || "/";
      res.writeHead(302, { Location: /^\/[^\/\\]/.test(to) ? to : "/" });
      return res.end();
    }
    if (u === "/redirect-out") {
      res.writeHead(302, {
        Location: "https://example.com/" + (req.url.includes("long") ? "?sidt=" + "LONGKEY".repeat(200) : ""),
      });
      return res.end();
    }
    if (u === "/download") {
      res.writeHead(200, {
        "Content-Type": "application/octet-stream",
        "Content-Disposition": "attachment; filename=x.bin",
      });
      return res.end("data");
    }
    if (u === "/set-cookie") {
      res.writeHead(200, { "Content-Type": "text/html", "Set-Cookie": "pv=preview-side; Path=/" });
      return res.end("<title>cookie set</title>ok");
    }
    res.writeHead(404, { "Content-Type": "text/plain" });
    res.end("not found");
  })
  .listen(port, "127.0.0.1", () => console.log("preview test server on http://127.0.0.1:" + port + "/"));
