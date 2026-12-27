// node tests/test-preview.js : localhost preview, pure parts (web/preview-url.js).
// The URL cases are shared with the C# validator (tests/cs/PreviewTests.cs reads the same tests/preview-url-cases.json).
"use strict";
const path = require("path"),
  fs = require("fs"),
  assert = require("assert");
const P = require(path.join(__dirname, "..", "web", "preview-url.js"));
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

const cases = JSON.parse(fs.readFileSync(path.join(__dirname, "preview-url-cases.json"), "utf8"));
for (const c of cases)
  t("check " + JSON.stringify(c.u).slice(0, 70) + (c.allow ? " allow=" + JSON.stringify(c.allow) : ""), () => {
    const r = P.previewCheck(c.u, c.allow || []);
    assert.strictEqual(r.ok, c.ok, "got " + JSON.stringify(r));
    if (c.ok && c.url) assert.strictEqual(r.url, c.url);
    if (!c.ok) assert.ok(typeof r.why === "string" && r.why.length > 0, "a refusal carries a reason");
  });
t("check non-string", () => {
  assert.strictEqual(P.previewCheck(null, []).ok, false);
  assert.strictEqual(P.previewCheck(5, []).ok, false);
});
t("check long", () => {
  const long = n => "https://accounts.example.com/SetSID?sidt=" + "a".repeat(n);
  assert.strictEqual(P.previewCheck(long(20000), [], true).ok, true, "the address of a sign-in");
  assert.strictEqual(P.previewCheck(long(70000), [], true).ok, false);
});

// host classes
const hc = {
  localhost: "loopback",
  "x.localhost": "loopback",
  "127.9.9.9": "loopback",
  "::1": "loopback",
  "0.0.0.0": "unspecified",
  "10.1.2.3": "private",
  "172.20.0.1": "private",
  "172.32.0.1": "public",
  "192.168.0.1": "private",
  "169.254.1.1": "private",
  "100.64.1.1": "private",
  "100.128.0.1": "public",
  "fd12::1": "private",
  "fe80::1": "private",
  "2001:db8::1": "public",
  "8.8.8.8": "public",
  "dev.test": "name",
};
for (const h in hc) t("hostClass " + h, () => assert.strictEqual(P.previewHostClass(h), hc[h]));

// allowHosts cleaning: public IP literals and junk are dropped
t("cleanAllow", () =>
  assert.deepStrictEqual(
    P.previewCleanAllow([
      "Dev.Test",
      "*.app.test",
      "8.8.8.8",
      "192.168.1.2",
      "[fd00::2]",
      "2001:db8::1",
      "a b",
      "",
      7,
      "*.",
      "0x7f.1",
      "127.0.0.1",
    ]),
    ["dev.test", "*.app.test", "192.168.1.2", "fd00::2", "127.0.0.1"],
  ),
);
t("cleanAllow non-array", () => assert.deepStrictEqual(P.previewCleanAllow("dev.test"), []));

// URL bar typing -> URL to check (never changes the host typed)
const inp = [
  ["5173", "http://localhost:5173/"],
  [":3000", "http://localhost:3000"],
  [":3000/app", "http://localhost:3000/app"],
  ["localhost:5173", "http://localhost:5173"],
  ["127.0.0.1:8080/x", "http://127.0.0.1:8080/x"],
  ["https://localhost/", "https://localhost/"],
  ["C:\\site\\index.html", "file:///C:/site/index.html"],
  ["C:\\my site\\a#b.html", "file:///C:/my%20site/a%23b.html"],
  ["javascript:alert(1)", "javascript:alert(1)"],
  ["evil.com", "http://evil.com"],
  ["  ", ""],
];
for (const [a, b] of inp) t("fromInput " + a, () => assert.strictEqual(P.previewFromInput(a), b));
t("fromInput result for a typed evil host is refused", () =>
  assert.strictEqual(P.previewCheck(P.previewFromInput("evil.com"), []).ok, false),
);
t("fromInput drive path is accepted end to end", () =>
  assert.strictEqual(P.previewCheck(P.previewFromInput("C:\\my site\\index.html"), []).ok, true),
);

// words that are no address are a search; what looks like an address never leaves as one
const G = "https://www.google.com/search?q=";
for (const [a, b] of [
  ["how to bake bread", G + "how%20to%20bake%20bread"],
  ["example", G + "example"],
  ["a&b #1", G + "a%26b%20%231"],
  ["என் இசை", G + encodeURIComponent("என் இசை")],
  ["what is example.org", G + "what%20is%20example.org"],
  ["example.org", ""],
  ["example.org/pricing?a=1", ""],
  ["localhost", ""],
  ["localhost:3000/a", ""],
  ["nas/admin?token=abc", ""],
  ["devbox?key=abc", ""],
  ["127.0.0.1:8080/report?token=abc def", ""],
  ["http//localhost:3000/?token=abc", ""],
  ["and/or in music?", G + "and%2For%20in%20music%3F"],
  ["is 2+2=4?", G + "is%202%2B2%3D4%3F"],
  ["5173", ""],
  [":5173", ""],
  ["devbox:3000", ""],
  ["https://a.com/x y", ""],
  ["javascript:alert(1)", ""],
  ["C:\\my site\\index.html", ""],
  ["/home/me/a b.html", ""],
  ["", ""],
])
  t("search " + a, () => {
    assert.strictEqual(P.previewSearch(a), b);
    if (b) assert.strictEqual(P.previewCheck(b, [], true).ok, true);
  });
for (const [a, b] of [
  ["https://example.org/pricing?token=1#x", "https://example.org/pricing"],
  ["https://a.com/reset/abcdefghijklmnopqrstuvwxyz0123", "https://a.com/"],
])
  t("kept on the disk " + a, () => assert.strictEqual(P.previewPlainUrl(a), b));

// terminal URL detection (the chip never opens anything by itself)
const seen = [
  ["  VITE v5  ready\n  ➜  Local:   http://localhost:5173/\n", "http://localhost:5173/"],
  ["Server listening on http://127.0.0.1:3000.", "http://127.0.0.1:3000/"],
  ["open http://[::1]:8080/app, done", "http://[::1]:8080/app"],
  ["Next: - Local: http://localhost:3000", "http://localhost:3000/"],
  ["see https://example.com/", ""],
  ["http://localhost@evil.com/", ""],
  ["http://localhost.evil.com/", ""],
  ["nothing here", ""],
  ["http://app.localhost:4000/x?y=1", "http://app.localhost:4000/x?y=1"],
];
for (const [a, b] of seen)
  t("findLocalUrl " + JSON.stringify(a).slice(0, 50), () => assert.strictEqual(P.previewFindLocalUrl(a), b));
t("findLocalUrl huge input is cut, not scanned whole", () =>
  assert.strictEqual(P.previewFindLocalUrl("x".repeat(500000) + " http://localhost:1234/"), "http://localhost:1234/"),
);

console.log(n - fail + "/" + n + " passed");
process.exit(fail ? 1 : 0);
