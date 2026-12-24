// Scripted stand-in for a coding agent, used only to take the README screenshots (tests/readme-shots/shoot.ps1).
// It is not an AI and runs nothing. The folder it starts in picks the scene. Refuses to run outside a .test-profile.
"use strict";
const fs = require("fs"),
  path = require("path");
const root = process.env.CHILLI_CLAUDE_PROJECTS;
if (!root || !/\.test-profile[\\/]/i.test(root)) {
  console.log("demo agent: test profiles only");
  process.exit(2);
}
const cwd = process.cwd(),
  name = path.basename(cwd),
  si = process.argv.indexOf("--session-id");
const sid =
  si > 0 && /^[0-9a-f-]{36}$/i.test(process.argv[si + 1])
    ? process.argv[si + 1]
    : "00000000-0000-4000-8000-000000000000";
const go = path.join(path.dirname(root), "go");
const out = s => process.stdout.write(s),
  line = (s = "") => out(s + "\r\n"),
  title = t => out("\x1b]0;\u2733 " + t + "\x07");
const dim = s => "\x1b[90m" + s + "\x1b[0m",
  acc = s => "\x1b[38;5;208m" + s + "\x1b[0m",
  ok = s => "\x1b[32m" + s + "\x1b[0m";
const you = s => {
  line();
  line(dim("> ") + s);
  line();
};
const say = s => line(acc("\u25cf ") + s);
const tool = (t, r) => {
  line(ok("\u25cf ") + t);
  line(dim("  \u2514 " + r));
};
const wait = fn => {
  const t = setInterval(() => {
    if (fs.existsSync(go)) {
      clearInterval(t);
      fn();
    }
  }, 300);
};
setInterval(() => {}, 1 << 30);

function transcript() {
  // the activity view reads this, in the shape Claude Code writes
  const dir = path.join(root, cwd.replace(/[^A-Za-z0-9]/g, "-")),
    file = path.join(dir, sid + ".jsonl");
  fs.mkdirSync(dir, { recursive: true });
  let at = Date.now() - 80000,
    n = 0;
  const L = [JSON.stringify({ type: "ai-title", aiTitle: "Add a discount code field", sessionId: sid })];
  const rec = (type, extra, secs) =>
    JSON.stringify(
      Object.assign(
        {
          type,
          cwd,
          sessionId: sid,
          uuid: "u" + ++n,
          isSidechain: false,
          timestamp: new Date((at += secs * 1000)).toISOString(),
        },
        extra,
      ),
    );
  const call = (tname, input, result, secs, bad) => {
    const id = "toolu_demo" + n;
    L.push(
      rec("assistant", { message: { role: "assistant", content: [{ type: "tool_use", id, name: tname, input }] } }, 2),
    );
    L.push(
      rec(
        "user",
        {
          message: {
            role: "user",
            content: [{ type: "tool_result", tool_use_id: id, content: result, is_error: !!bad }],
          },
          toolUseResult: { stdout: result, stderr: "", interrupted: false },
        },
        secs,
      ),
    );
  };
  call("Bash", { command: "git status --short", description: "Show changed files" }, " M src/checkout.js", 0.4);
  call("Read", { file_path: path.join(cwd, "src", "checkout.js") }, "export function total(items) { ... }", 0.2);
  call("Grep", { pattern: "total\\(", path: path.join(cwd, "src") }, "src/checkout.js:3\nsrc/cart.js:12", 0.3);
  call(
    "Bash",
    { command: "npm test", description: "Run the tests" },
    "Exit code 1\nFAIL tests/checkout.test.js\n  expected 90 to equal 100",
    3.1,
    true,
  );
  call(
    "Edit",
    {
      file_path: path.join(cwd, "src", "checkout.js"),
      old_string: "return sum",
      new_string: "return applyCode(sum, code)",
    },
    "The file was updated.",
    0.3,
  );
  call(
    "Bash",
    { command: "npm test", description: "Run the tests again" },
    "PASS tests/checkout.test.js\nPASS tests/cart.test.js",
    3.4,
  );
  call(
    "Write",
    { file_path: path.join(cwd, "docs", "discounts.md"), content: "# Discount codes" },
    "File created.",
    0.2,
  );
  fs.writeFileSync(file, L.join("\n") + "\n");
}

if (name === "web-shop") {
  transcript();
  title("Add a discount code field");
  you("Add a discount code field to the checkout page");
  say("I'll look at how the total is calculated first.");
  tool("Read(src/checkout.js)", "read the file");
  tool('Search("total(")', "2 matches");
  say("The total is computed in one place, so the code can be applied there.");
  tool("Update(src/checkout.js)", "added applyCode()");
  tool("Bash(npm test)", "tests passed");
  line();
  say("Done. The field is below the order summary, and unknown codes show a short message.");
  say("Notes are in " + "docs/discounts.md");
  line();
  out(dim("> "));
} else if (name === "api-server") {
  title("Limit repeated sign-in attempts");
  you("Limit repeated sign-in attempts");
  tool("Read(src/routes/login.js)", "read the file");
  say("I'll add a small rate limit and a test for it.");
  line();
  line("  " + acc("Bash command"));
  line("  npm install rate-limiter-flexible");
  line();
  line("  Do you want to proceed?");
  line("  " + acc("\u276f 1. Yes"));
  line("    2. No, and tell Claude what to do differently");
} else if (name === "docs-site") {
  title("Rewrite the install page");
  you("Rewrite the install page in plain words");
  say("Reading the current page.");
  wait(() => {
    let i = 0;
    const t = setInterval(() => {
      line(dim("  checking section " + ++i + " of the install page for long sentences and unexplained words"));
      if (i === 24) {
        clearInterval(t);
        line();
        say("The install page is rewritten: three short steps.");
        line();
        out(dim("> "));
      }
    }, 200);
  });
} else {
  title("Fix the date picker");
  you("The date picker jumps a month on the 31st. Fix it");
  tool("Read(src/DatePicker.js)", "read the file");
  wait(() => {
    let n = 0;
    setInterval(
      () =>
        out(
          "\r\x1b[2K" +
            acc("\u273b ") +
            "Working on the month arithmetic\u2026 " +
            dim("(" + Math.floor(++n / 4) + " s \u00b7 esc to interrupt)"),
        ),
      250,
    );
  });
}
