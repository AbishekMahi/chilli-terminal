// The reader that other tests use to check rules in the source (tests/source.js).   node tests/test-source.js
"use strict";
const assert = require("assert");
const fs = require("fs");
const path = require("path");
const vm = require("vm");
const { ROOT, raw, dense, flat, declaration, statement, value } = require("./source.js");

let count = 0;
const same = (name, got, wanted) => {
  assert.strictEqual(got, wanted, name);
  count++;
};

same("spaces, trailing commas and last semicolons go", dense("f( a,\n  b,\n);\nif (x) { y(); }"), "f(a,b);if(x){y()}");
same("comments go", dense("a(); // b()\n/* c() */ d();"), "a();d();");
same("a comment sign in a string stays", dense("x = 'http://a'; // b"), 'x="http://a";');
same("words stay apart", dense("return typeof x in y"), "return typeof x in y");
same("signs stay apart", dense("a + +b"), "a+ +b");
same("a regular expression stays as it is", dense("x.test( / a[/]b \\/ /i )"), "x.test(/ a[/]b \\/ /i)");
same("a division is no regular expression", dense("a / b / c; // d"), "a/b/c;");
same(
  "nested templates stay",
  dense("`a ${ b ? `c ${ {d: 1}.d } ` : '}' } // e` + f"),
  "`a ${ b ? `c ${ {d: 1}.d } ` : '}' } // e`+f",
);

const code =
  "const a = 1,\n  b = { c: [1, 2], d: ';' };\nasync function go(x = {}) {\n  return '}' + x;\n}\nfunction gone() {}";
same("one constant of several", declaration(code, "b"), "const b = { c: [1, 2], d: ';' };");
same("its value", value(code, "b").c.length, 2);
same("one function", declaration(code, "go"), "async function go(x = {}) {\n  return '}' + x;\n}");
assert.throws(() => declaration(code, "missing"), /missing/);
same(
  "one statement",
  statement("if (a) {\n  w.go = x => {\n    b();\n    c();\n  };\n  d();\n}", "w.go="),
  "w.go=x=>{b();c()}",
);
assert.throws(() => statement(code, "w.go="), /w\.go=/);

same("C#: comments go, strings stay", flat('A( "// x", 1 ); // y\n  .B( );'), 'A("// x", 1);.B();');

// dense() must keep every script of the page valid
for (const folder of ["web", "web/remote-phone"])
  for (const file of fs.readdirSync(path.join(ROOT, folder)).filter(name => name.endsWith(".js"))) {
    new vm.Script(dense(raw(folder + "/" + file)), { filename: file });
    count++;
  }
console.log(count + " passed");
