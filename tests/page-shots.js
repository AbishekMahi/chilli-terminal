// Pictures of the page without a window: headless Edge, a stubbed bridge (no Chilli.exe, no session host, no user data).
//   node tests/page-shots.js [--only name,name] [--w 400,1440] [--theme chilli,light] [--out folder]
// Every scene is in tests/page-scenes.js: { name, go(p) } where p has ev (run in the page), click, key, host (a message from
// the window), wait. Prints page errors and what is cut off. Own port and own profile (.test-profile\pageshots); it stops what it started.
"use strict";
const fs = require("fs"),
  path = require("path"),
  cp = require("child_process"),
  os = require("os");
const ROOT = path.join(__dirname, ".."),
  WEB = path.join(ROOT, "web"),
  PORT = 9677;
const arg = (n, d) => {
  const i = process.argv.indexOf("--" + n);
  return i > 0 ? process.argv[i + 1] : d;
};
const OUT = path.resolve(arg("out", path.join(ROOT, "out-ui2"))),
  only = arg("only", "").split(",").filter(Boolean);
const EDGE = [
  "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
  "C:/Program Files/Microsoft/Edge/Application/msedge.exe",
].find(fs.existsSync);
const MIME = {
  ".html": "text/html",
  ".js": "text/javascript",
  ".css": "text/css",
  ".svg": "image/svg+xml",
  ".png": "image/png",
  ".woff2": "font/woff2",
};
const sleep = ms => new Promise(r => setTimeout(r, ms));
// the bridge: what the page posts is kept in __sent; __reply[type] answers it; __host(message) plays the window
const STUB = `(()=>{const L=[];window.__sent=[];window.__reply={};window.__errs=[];addEventListener("error",e=>__errs.push(e.message));addEventListener("unhandledrejection",e=>__errs.push("rejected: "+(e.reason&&e.reason.message||e.reason)));
 const wv={postMessage(m){__sent.push(m);if(m[0]==="J"){let o;try{o=JSON.parse(m.slice(1))}catch(e){return}const f=__reply[o.t];if(f){const r=f(o);if(r)setTimeout(()=>[].concat(r).forEach(__host),5)}}},postMessageWithAdditionalObjects(){},addEventListener(t,f){if(t==="message")L.push(f)}};
 window.__host=o=>{const d=typeof o==="string"?o:JSON.stringify(o);L.forEach(f=>f({data:d}))};
 const c=window.chrome||(window.chrome={});try{Object.defineProperty(c,"webview",{value:wv,configurable:true})}catch(e){c.webview=wv}})()`;
async function main() {
  const { SCENES, setup } = require("./page-scenes.js");
  const prof = path.join(ROOT, ".test-profile", "pageshots");
  fs.mkdirSync(prof, { recursive: true });
  fs.mkdirSync(OUT, { recursive: true });
  const edge = cp.spawn(
    EDGE,
    [
      "--headless=new",
      "--disable-gpu",
      "--no-first-run",
      "--disable-extensions",
      "--disable-sync",
      "--disable-background-networking",
      "--mute-audio",
      "--remote-debugging-port=" + PORT,
      "--user-data-dir=" + prof,
      "about:blank",
    ],
    { stdio: "ignore", windowsHide: true },
  );
  try {
    os.setPriority(edge.pid, os.constants.priority.PRIORITY_BELOW_NORMAL);
  } catch (e) {}
  let failed = 0;
  try {
    let pg;
    for (let i = 0; i < 60 && !pg; i++) {
      await sleep(250);
      try {
        pg = (await (await fetch(`http://127.0.0.1:${PORT}/json`)).json()).find(p => p.type === "page");
      } catch (e) {}
    }
    if (!pg) throw new Error("headless Edge did not answer");
    const ws = new WebSocket(pg.webSocketDebuggerUrl);
    await new Promise((a, b) => {
      ws.onopen = a;
      ws.onerror = b;
    });
    let id = 0;
    const wait = new Map();
    const send = (method, params = {}) =>
      new Promise((res, rej) => {
        const i = ++id;
        wait.set(i, { res, rej });
        ws.send(JSON.stringify({ id: i, method, params }));
      });
    ws.onmessage = ev => {
      const m = JSON.parse(ev.data);
      if (m.id) {
        const w = wait.get(m.id);
        wait.delete(m.id);
        m.error ? w.rej(new Error(m.error.message)) : w.res(m.result);
        return;
      }
      if (m.method === "Fetch.requestPaused") {
        const u = new URL(m.params.request.url),
          f = path.join(WEB, decodeURIComponent(u.pathname === "/" ? "/index.html" : u.pathname)),
          ok = f.startsWith(WEB) && fs.existsSync(f) && fs.statSync(f).isFile();
        send("Fetch.fulfillRequest", {
          requestId: m.params.requestId,
          responseCode: ok ? 200 : 404,
          responseHeaders: [
            { name: "Content-Type", value: MIME[path.extname(f)] || "text/plain" },
            { name: "Cache-Control", value: "no-store" },
          ],
          body: ok ? fs.readFileSync(f).toString("base64") : "",
        }).catch(() => {});
      }
    };
    const ev = async x => {
      const r = await send("Runtime.evaluate", {
        expression: x,
        awaitPromise: true,
        returnByValue: true,
        userGesture: true,
      });
      if (r.exceptionDetails)
        throw new Error(
          "page: " +
            ((r.exceptionDetails.exception && r.exceptionDetails.exception.description) || r.exceptionDetails.text) +
            "\n  in " +
            x.slice(0, 160),
        );
      return r.result.value;
    };
    await send("Page.enable");
    await send("Fetch.enable", { patterns: [{ urlPattern: "https://app.term/*" }] });
    await send("Page.addScriptToEvaluateOnNewDocument", { source: STUB });
    for (const w of arg("w", "400,1440").split(",").map(Number))
      for (const theme of arg("theme", "chilli,light").split(","))
        for (const s of SCENES) {
          if (only.length && !only.includes(s.name)) continue;
          const tag = `${s.name}-${w}-${theme}`;
          try {
            await send("Emulation.setDeviceMetricsOverride", {
              width: w,
              height: w < 600 ? 820 : 900,
              deviceScaleFactor: 1,
              mobile: false,
            });
            await send("Page.navigate", { url: "https://app.term/" + (s.page || "index.html") });
            await ev("new Promise(r=>document.readyState==='complete'?r():addEventListener('load',()=>r()))");
            const at = async q =>
              ev(
                `(()=>{const e=${q[0] === "=" ? q.slice(1) : `document.querySelector(${JSON.stringify(q)})`};if(!e)return null;e.scrollIntoView({block:"nearest"});const r=e.getBoundingClientRect();return{x:r.left+r.width/2,y:r.top+r.height/2}})()`,
              );
            const p = {
              ev,
              w,
              theme,
              wait: sleep,
              host: o => ev("__host(" + JSON.stringify(typeof o === "string" ? o : JSON.stringify(o)) + ")"),
              click: async (q, button) => {
                const c = await at(q);
                if (!c) throw new Error("not found: " + q);
                for (const type of ["mouseMoved", "mousePressed", "mouseReleased"])
                  await send("Input.dispatchMouseEvent", {
                    type,
                    x: c.x,
                    y: c.y,
                    button: type === "mouseMoved" ? "none" : button || "left",
                    clickCount: 1,
                  });
                await sleep(80);
              },
              key: async (key, code, vk, mod) => {
                for (const type of ["keyDown", "keyUp"])
                  await send("Input.dispatchKeyEvent", {
                    type,
                    key,
                    code: code || key,
                    windowsVirtualKeyCode: vk || 0,
                    modifiers: mod || 0,
                  });
                await sleep(60);
              },
              // the real mouse, from one point to another
              drag: async (x, y, x2, y2) => {
                const go = (type, a, b, held) =>
                  send("Input.dispatchMouseEvent", {
                    type,
                    x: a,
                    y: b,
                    button: held,
                    buttons: type === "mouseMoved" ? 1 : 0,
                    clickCount: 1,
                  });
                await send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y });
                await go("mousePressed", x, y, "left");
                for (let i = 1; i <= 10; i++)
                  await go("mouseMoved", x + ((x2 - x) * i) / 10, y + ((y2 - y) * i) / 10, "left");
                await go("mouseReleased", x2, y2, "left");
              },
              type: t => send("Input.insertText", { text: t }),
              shot: async n => {
                await sleep(120);
                const r = await send("Page.captureScreenshot", { format: "png" });
                fs.writeFileSync(
                  path.join(OUT, `${s.name}${n ? "-" + n : ""}-${w}-${theme}.png`),
                  Buffer.from(r.data, "base64"),
                );
              },
            };
            if (!s.page) await setup(p, s);
            await s.go(p);
            await sleep(250);
            if (!s.own) await p.shot();
            // cut off sideways, off the window, icon-only without a name
            const f =
              await ev(`(()=>{const out=[],vis=e=>e.getClientRects().length&&getComputedStyle(e).visibility!=="hidden";
          for(const e of document.querySelectorAll("button,input,select,textarea,h1,h2,h3,h4,p,small,b,span,label")){if(!vis(e)||e.closest(".xterm,#cards,#eb"))continue;const r=e.getBoundingClientRect();let q=e,scroll=false;while(q=q.parentElement){const o=getComputedStyle(q).overflowX;if(o==="auto"||o==="scroll"||o==="hidden"){scroll=true;break}}
           if((r.right>innerWidth+1||r.left<-1)&&!scroll)out.push("off the window: "+e.tagName+"."+e.className+" "+e.textContent.slice(0,40));
           if(/^(BUTTON|INPUT|SELECT|TEXTAREA)$/.test(e.tagName)&&e.type!=="checkbox"&&e.type!=="radio"){const n=(e.getAttribute("aria-label")||e.title||(e.tagName==="BUTTON"?e.textContent:(e.labels&&e.labels[0]&&e.labels[0].textContent)||"")||"").trim();if(!/[A-Za-z]{2}|^\\W*\\d|×/.test(n))out.push("no name: "+e.tagName+"#"+e.id+"."+e.className+" "+e.outerHTML.slice(0,90));
             if(e.tagName==="BUTTON"&&(r.width<20||r.height<20)&&r.width)out.push("small ("+Math.round(r.width)+"x"+Math.round(r.height)+"): "+(e.id||n).slice(0,40))}
           if(e.children.length===0&&e.textContent.trim()&&e.scrollWidth>e.clientWidth+1&&getComputedStyle(e).textOverflow!=="ellipsis"&&getComputedStyle(e).display!=="inline"&&!scroll)out.push("text cut: "+e.className+" "+e.textContent.slice(0,40))}
          for(const e of document.querySelectorAll("#set .sb,.b5dlg .box,#wov .wb,#ny,#np,#qov .qs,#start,#menu,#vb"))if(vis(e)&&e.scrollWidth>e.clientWidth+1)out.push("scrolls sideways: "+(e.id||e.className)+" "+e.scrollWidth+">"+e.clientWidth);
          return[...new Set(out)].concat(window.__errs?__errs.map(x=>"ERROR "+x):[])})()`);
            console.log(tag + (f.length ? "\n   " + f.join("\n   ") : "  ok"));
          } catch (e) {
            failed++;
            console.log(tag + "  FAILED " + e.message);
          }
        }
    ws.close();
  } finally {
    try {
      cp.spawnSync("taskkill", ["/pid", String(edge.pid), "/t", "/f"], { windowsHide: true });
    } catch (e) {}
  }
  process.exit(failed ? 1 : 0);
}
main().catch(e => {
  console.error(e);
  process.exit(1);
});
