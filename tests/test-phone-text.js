// How the phone reads the text of a chat (web/remote-phone/text.js): formatting, links and what must never become a link.
"use strict";
const T = require("../web/remote-phone/text.js");
let pass = 0,
  fail = 0;
const ok = (n, c, x) => {
  c ? pass++ : fail++;
  if (!c) console.log("FAIL " + n, JSON.stringify(x));
};
const kinds = s =>
  T.inline(s)
    .map(t => t.k + ":" + t.x)
    .join("|");
ok("plain", kinds("hello") === "text:hello");
ok(
  "code and bold",
  kinds("run `npm test` **now**") === "text:run |code:npm test|text: |bold:now",
  kinds("run `npm test` **now**"),
);
ok(
  "a full stop is not part of the address",
  kinds("see https://a.dev/x.") === "text:see |link:https://a.dev/x|text:.",
  kinds("see https://a.dev/x."),
);
ok("brackets around it", kinds("(https://a.dev/x)") === "text:(|link:https://a.dev/x|text:)");
ok("brackets inside it", T.links("https://a.dev/x_(y)")[0].href === "https://a.dev/x_(y)");
ok(
  "a named link shows where it goes",
  kinds("[docs](https://evil.example/a)") === "link:docs (evil.example)",
  kinds("[docs](https://evil.example/a)"),
);
for (const s of ["[https://google.com](https://le.com/)", "[https://bank.com/?evil.io](https://evil.io/)"])
  ok("a name that looks like another address: " + s, / \((le\.com|evil\.io)\)/.test(kinds(s)), kinds(s));
for (const s of [
  "javascript:alert(1)",
  "[x](javascript:alert(1))",
  "data:text/html,x",
  "file:///etc/passwd",
  "[x](file:///a)",
  "https://user:pw@a.dev/",
  "https://a.dev/?key=\u2022\u2022\u2022",
  "https://a.dev/?t=[redacted]",
])
  ok("no link: " + s, !T.links(s).some(u => /javascript|data:|file:|user|\u2022|redacted/.test(u.href)), T.links(s));
for (const s of ["http://localhost:3000/", "http://127.0.0.1:80/", "http://[::1]:5/", "http://app.localhost/"])
  ok("only on the computer: " + s, T.links(s)[0] && T.links(s)[0].local, T.links(s));
ok("a public address", !T.links("https://localhost.example.com/")[0].local);
const B = T.blocks(
  "# Head\n\ntext\nmore\n\n- one\n  - two\n1. three\n\n```js\na # b\n\n- c\n```\n> q\n\n| a | b |\n|---|---|\n| 1 | 2 |\n---",
);
ok(
  "blocks",
  B.map(b => b.k).join() === "h,p,li,li,li,code,quote,table,hr",
  B.map(b => b.k),
);
ok("code stays as it is", B[5].x === "a # b\n\n- c" && B[5].n === "js");
ok("table without its line", B[7].x.length === 2 && B[7].x[1][1] === "2");
ok("depth and number", B[3].d === 1 && B[4].n === "1.");
ok("an open code block ends with the text", T.blocks("```\nabc")[0].x === "abc");
const t0 = Date.now();
T.blocks("*".repeat(6000));
T.inline("[".repeat(6000));
T.inline("**a".repeat(2000));
T.inline("https://".repeat(800));
ok("no text takes long", Date.now() - t0 < 500, Date.now() - t0);
console.log(`phone text: ${pass}/${pass + fail} passed`);
process.exit(fail ? 1 : 0);
