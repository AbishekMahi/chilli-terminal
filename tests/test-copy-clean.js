// node tests/test-copy-clean.js : "Copy clean" and "Copy as one paragraph" (web/copy-clean.js).
"use strict";
const path = require("path"),
  assert = require("assert");
const C = require(path.join(__dirname, "..", "web", "copy-clean.js"));
let n = 0;
const t = (name, fn) => {
  n++;
  try {
    fn();
  } catch (e) {
    process.exitCode = 1;
    console.log("FAIL " + name + ": " + e.message);
  }
};
const lines = (...a) => a.join("\n");
const same = (a, b) => assert.strictEqual(a, b);

t("python: the shared indent goes, the rest stays", () =>
  same(
    C.clean("    def f(x):   \n        if x:\n            return 1\n    f(2)  "),
    "def f(x):\n    if x:\n        return 1\nf(2)",
  ),
);
t("yaml keeps its structure; a blank line does not count", () =>
  same(C.clean("  a:\n    - b: 1\n      c: 2\n\n    - d\n"), "a:\n  - b: 1\n    c: 2\n\n  - d"),
);
t("one line without indent keeps the others as they are", () => same(C.clean("a:\n  b: 1  "), "a:\n  b: 1"));
t("lists", () => same(C.clean("  - one\n  - two\n    1. three"), "- one\n- two\n  1. three"));
t("tabs: only the same characters are shared", () => {
  same(C.clean("\tif a {\n\t\tb()\n\t}"), "if a {\n\tb()\n}");
  same(C.clean("\ta\n    b"), "\ta\n    b");
  same(C.clean("\t  a\n\t b"), " a\nb");
});
t("wide characters and emoji", () => same(C.clean("  日本語 🚀  \n    中文"), "日本語 🚀\n  中文"));
t("Windows line ends", () => same(C.clean("  a \r\n  b\r\n"), "a\nb"));
t("empty selection", () => {
  for (const s of ["", "   ", "\n\n", null, undefined]) {
    same(C.clean(s), "");
    same(C.paragraph(s), "");
  }
});

t("the sign in front of a reply, only in an agent", () => {
  const s = "⏺ Run this:\n\n  npm test\n    --watch";
  same(C.clean(s, "claude"), "Run this:\n\nnpm test\n  --watch");
  same(C.clean(s, ""), s);
  same(C.clean("● passes\n  ok", "codex"), "● passes\n  ok");
  same(C.clean("⏺ a\nb", "claude"), "⏺ a\nb");
});
t("a quote bar on every line", () => same(C.clean("  ▎ one\n  ▎\n  ▎   two", "claude"), "one\n\n  two"));
t("a whole box goes, a part or a table stays", () => {
  same(C.clean("╭────╮\n│ a  │\n│   b│\n╰────╯", "claude"), "a\n  b");
  const part = "│ a │\n│ b │",
    table = "╭───┬───╮\n│ a │ b │\n╰───┴───╯",
    tree = "│   ├── x\n│   └── y";
  for (const s of [part, table, tree]) same(C.clean(s, "claude"), s);
});

const A = "The quick brown fox jumps over the lazy dog and",
  B = "runs far away into the deep dark forest where",
  C_ = "nobody looks.";
t("paragraph: hard-wrapped prose", () =>
  same(
    C.paragraph(lines("  " + A, "  " + B, "  " + C_, "", "  Second."), "claude"),
    A + " " + B + " " + C_ + "\n\nSecond.",
  ),
);
t("paragraph: short lines, commands and comments are never joined", () => {
  for (const s of [
    "rm -rf ./cache\ncd ~",
    "// a comment that is long enough to count as the wrap\nrun();",
    "cp -r build/output/release /srv/www/public/html;\nrm -rf build",
    A + "\nx.\ny.".replace("x.", "ok"),
  ])
    same(C.paragraph(s, "claude").split("\n").length >= 2, true);
  same(C.paragraph("  rm -rf ./cache\n  cd ~", "claude"), "rm -rf ./cache\ncd ~");
});
t("paragraph: list items and what goes on under them", () =>
  same(
    C.paragraph(lines("Do this:", "- " + A, "  " + B, "- second", "10. " + A, "    wraps")),
    lines("Do this:", "- " + A + " " + B, "- second", "10. " + A + " wraps"),
  ),
);
t("paragraph: code blocks, headings and tables keep their lines", () => {
  const s = lines("# Title", "```py", A, B, "```", "| a | b |", "| 1 | 2 |", "> quoted", "> more");
  same(C.paragraph(s), s);
  const code = lines("text:", "", "    " + A, "    " + B);
  same(C.paragraph(code), code);
});
t("paragraph: Chinese and Japanese join without a space", () => {
  const long = "これは長い文章の一行目でここで折り返されます";
  same(C.paragraph(long + "\n次の行です"), long + "次の行です");
  const hangul = "한국어는 띄어쓰기를 하므로 줄을 이을 때 빈칸을 하나 넣어야 합니다 그리고";
  same(C.paragraph(hangul + "\n문장"), hangul + " 문장");
});

console.log("copy clean: " + n + " tests" + (process.exitCode ? ", some failed" : " passed"));
