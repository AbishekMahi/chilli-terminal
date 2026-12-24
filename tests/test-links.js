// node tests/test-links.js : where a link in a terminal goes (web/links.js, pure part) + no browser dialogs left in web/
"use strict";
const fs = require("fs"),
  path = require("path"),
  assert = require("assert");
const { read, core } = require("./source.js");
const { linkCheck, shownHosts, isLocalLink } = require("../web/links.js");
let n = 0,
  fail = 0;
const t = (name, fn) => {
  n++;
  try {
    fn();
  } catch (e) {
    fail++;
    console.log("FAIL " + name + ": " + e.message);
  }
};
for (const u of [
  "http://localhost:5173/",
  "http://localhost",
  "https://LOCALHOST/x?y#z",
  "http://127.0.0.1:3000",
  "http://127.9.9.9/",
  "http://[::1]:8080/a",
  "http://app.localhost:4000/",
])
  t("local " + u, () => {
    assert.ok(isLocalLink(u));
    assert.strictEqual(linkCheck(u, u).kind, "local");
    assert.strictEqual(linkCheck(u, u).says, "");
  });
for (const u of [
  "https://example.com/",
  "http://localhost.evil.com/",
  "http://127.0.0.1.evil.com/",
  "http://notlocalhost/",
  "http://evil.com/localhost",
  "http://192.168.1.5/",
  "http://0.0.0.0:3000/",
  "http://localhost.:80/",
])
  t("web " + u, () => {
    assert.ok(!isLocalLink(u));
    assert.strictEqual(linkCheck(u, u).kind, "web");
  });
for (const u of [
  "http://localhost@evil.com/",
  "http://localhost:80@evil.com/",
  "http://a:b@localhost/",
  "http://localhost\\@evil.com/",
  "http://localhost%2eevil.com/",
  "javascript:alert(1)",
  "data:text/html,x",
  "ms-settings:about",
  "vbscript:x",
  "ftp://x/",
  "about:blank",
  "mailto:a@b.c",
  "",
  "http://",
  "x",
  "http://" + "a".repeat(5000),
])
  t("refused " + u.slice(0, 40), () => {
    const r = linkCheck(u, "x");
    assert.strictEqual(r.kind, "no");
    assert.ok(r.why.length > 5);
    assert.ok(!isLocalLink(u));
  });
t("file goes to the viewer route", () => assert.strictEqual(linkCheck("file:///C:/a/b.md", "b.md").kind, "file"));
const says = [
  ["Open the report", "https://a.com/", ""],
  ["https://bank.com/login", "https://evil.com/", "bank.com"],
  ["bank.com", "https://evil.com/", "bank.com"],
  ["see http://bank.com now", "https://evil.com/x", "bank.com"],
  ["https://github.com/x/y", "https://github.com/x/y/pull/1", ""],
  ["www.github.com", "https://github.com/", ""],
  ["localhost:3000", "https://evil.com/", "localhost"],
  ["https://bank.com@evil.com/", "https://evil.com/", ""],
  ["README.md", "https://github.com/x", ""],
  ["owner/repo#12", "https://github.com/x", ""],
  ["https://bank.com", "file:///C:/x.html", "bank.com"],
  ["ba\u200bnk.com", "https://evil.com/", "bank.com"],
  ["127.0.0.1:80", "http://localhost/", "127.0.0.1"],
  ["v1.4.2", "https://a.com/", ""],
  ["\u0430pple.com", "https://apple.com/", "xn--pple-43d.com"],
];
for (const [text, uri, w] of says) t("says " + text, () => assert.strictEqual(linkCheck(uri, text).says, w));
t("shownHosts empty", () => assert.deepStrictEqual(shownHosts(null), []));
// a browser box cannot be styled, blocks the window and says "app.term says": none may be raised from Chilli's own code
const web = path.join(__dirname, "..", "web");
for (const f of fs.readdirSync(web).filter(f => /\.(js|html)$/.test(f)))
  t("no confirm/alert/prompt box in web/" + f, () => {
    assert.ok(!/(^|[^\w.$])(?:window\.|self\.)?(?:confirm|alert|prompt)\s*\(/.test(read("web/" + f)));
  });
t("the one box in xterm (hyperlinks) is replaced by linkHandler", () => {
  const x = fs.readFileSync(path.join(web, "lib", "xterm.js"), "utf8");
  assert.strictEqual((x.match(/[^\w.$](confirm|alert|prompt)\(/g) || []).length, 1);
  assert.ok(/\blinkHandler:termLinks\.linkHandler\b/.test(core()));
});
console.log(n - fail + "/" + n + " passed");
process.exit(fail ? 1 : 0);
