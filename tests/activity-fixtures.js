// Fixture transcript lines in the shape Claude Code writes (~/.claude/projects/<folder>/<session>.jsonl).
// Used by tests/test-activity.js (parser) and tests/fake-claude.js (live test). Believable content, no real data.
"use strict";
const CWD = "C:\\Users\\demo\\work\\setlist-app";
let clock = Date.parse("2026-12-20T10:00:00.000Z");
const at = ms => new Date(ms).toISOString();
const tick = s => {
  clock += Math.round(s * 1000);
  return at(clock);
};
const base = (type, extra) =>
  Object.assign(
    {
      parentUuid: null,
      isSidechain: false,
      userType: "external",
      cwd: CWD,
      sessionId: "11111111-2222-4333-8444-555555555555",
      version: "2.1.0",
      type,
      uuid: "u" + Math.random().toString(16).slice(2),
      timestamp: tick(0.4),
    },
    extra || {},
  );
const use = (id, name, input, extra) =>
  JSON.stringify(
    base(
      "assistant",
      Object.assign(
        { message: { id: "msg_" + id, role: "assistant", content: [{ type: "tool_use", id, name, input }] } },
        extra,
      ),
    ),
  );
const uses = (pairs, extra) =>
  JSON.stringify(
    base(
      "assistant",
      Object.assign(
        {
          message: {
            role: "assistant",
            content: pairs.map(([id, name, input]) => ({ type: "tool_use", id, name, input })),
          },
        },
        extra,
      ),
    ),
  );
const res = (id, content, opts, secs) => {
  opts = opts || {};
  tick(secs || 1.2);
  const o = base("user", {
    message: {
      role: "user",
      content: [
        Object.assign(
          { tool_use_id: id, type: "tool_result", content },
          opts.isError !== undefined ? { is_error: opts.isError } : {},
        ),
      ],
    },
  });
  if (opts.tur !== undefined) o.toolUseResult = opts.tur;
  if (opts.side) o.isSidechain = true;
  return JSON.stringify(o);
};
const text = t =>
  JSON.stringify(base("assistant", { message: { role: "assistant", content: [{ type: "text", text: t }] } }));
const blob = id =>
  JSON.stringify({
    type: "api-request-blob",
    message: { content: [{ type: "tool_use", id, name: "Bash", input: { command: "echo duplicate" } }] },
  });

function session(startMs) {
  clock = startMs || Date.parse("2026-12-20T10:00:00.000Z");
  const L = [];
  L.push(
    JSON.stringify({
      type: "ai-title",
      aiTitle: "Fix the setlist export",
      sessionId: "11111111-2222-4333-8444-555555555555",
    }),
  );
  L.push(text("Let me look at the project first."));
  L.push(use("toolu_01", "Bash", { command: "git status --short", description: "Show working tree status" }));
  L.push(blob("toolu_01"));
  L.push(
    res("toolu_01", " M src/export.ts\n?? notes/encore.md", {
      isError: false,
      tur: { stdout: " M src/export.ts\n?? notes/encore.md", stderr: "", interrupted: false, isImage: false },
    }),
  );
  L.push(use("toolu_02", "Read", { file_path: CWD + "\\src\\export.ts", offset: 10, limit: 40 }));
  L.push(
    res("toolu_02", "10\texport function toCsv(rows) {\n11\t  return rows.map(r => r.join(',')).join('\\n');\n12\t}", {
      tur: { type: "text", file: { filePath: CWD + "\\src\\export.ts" } },
    }),
  );
  // parallel calls in one assistant message, results come back in another order
  L.push(
    uses([
      ["toolu_03", "Grep", { pattern: "toCsv", path: CWD + "\\src", glob: "*.ts" }],
      ["toolu_04", "Glob", { pattern: "**/*.test.ts" }],
    ]),
  );
  L.push(res("toolu_04", "src\\export.test.ts\nsrc\\songs.test.ts", {}, 0.3));
  L.push(res("toolu_03", "src\\export.ts:10\nsrc\\cli.ts:4", {}, 0.2));
  // a failing command with ANSI colours in its output
  L.push(use("toolu_05", "PowerShell", { command: "npm test -- --runInBand", description: "Run the tests" }));
  L.push(
    res(
      "toolu_05",
      'Exit code 1\n\x1b[31mFAIL\x1b[0m src/export.test.ts\n  expected "Northern Lights,4:12" got "Northern Lights"',
      {
        isError: true,
        tur: {
          stdout: '\x1b[31mFAIL\x1b[0m src/export.test.ts\n  expected "Northern Lights,4:12" got "Northern Lights"',
          stderr: "npm ERR! Test failed.",
          interrupted: false,
          isImage: false,
        },
      },
      6.4,
    ),
  );
  L.push(
    use("toolu_06", "Edit", {
      file_path: CWD + "\\src\\export.ts",
      old_string: "r.join(',')",
      new_string: "r.map(q).join(',')",
    }),
  );
  L.push(res("toolu_06", "<tool_use_error>String to replace not found in file.</tool_use_error>", { isError: true }));
  L.push(
    use("toolu_07", "Edit", {
      file_path: CWD + "\\src\\export.ts",
      old_string: "rows.map(r => r.join(','))",
      new_string: "rows.map(r => r.map(quote).join(','))",
    }),
  );
  L.push(
    res("toolu_07", "The file " + CWD + "\\src\\export.ts has been updated successfully.", {
      tur: { filePath: CWD + "\\src\\export.ts" },
    }),
  );
  // a background command
  L.push(
    use("toolu_08", "Bash", { command: "npm run dev", run_in_background: true, description: "Start the dev server" }),
  );
  L.push(
    res(
      "toolu_08",
      "Command running in background with ID: bk7f2. Output is being written to: C:\\Users\\demo\\AppData\\Local\\Temp\\claude\\tasks\\bk7f2.output",
      {
        tur: {
          stdout: "",
          stderr: "",
          interrupted: false,
          isImage: false,
          backgroundTaskId: "bk7f2",
          backgroundOutputPath: "C:\\Users\\demo\\AppData\\Local\\Temp\\claude\\tasks\\bk7f2.output",
        },
      },
    ),
  );
  // a sub-agent run (its own file under <session>\subagents\agent-<id>.jsonl) and an old-style inline sidechain call
  L.push(
    use("toolu_09", "Agent", {
      description: "Check other CSV exports",
      prompt: "Find every CSV writer in src and report",
      subagent_type: "Explore",
    }),
  );
  L.push(use("toolu_s1", "Bash", { command: "ls src" }, { isSidechain: true }));
  L.push(res("toolu_s1", "cli.ts\nexport.ts\nsongs.ts", { side: true }));
  L.push(
    res(
      "toolu_09",
      [{ type: "text", text: "Found 2 CSV writers: src/export.ts and src/cli.ts." }],
      { tur: { agentId: "a1b2c3d4e5f60718", status: "completed", description: "Check other CSV exports" } },
      14,
    ),
  );
  L.push(use("toolu_10", "WebFetch", { url: "https://example.com/csv-spec", prompt: "quoting rules" }));
  L.push(res("toolu_10", "Fields containing commas must be quoted.", {}));
  L.push(use("toolu_11", "Write", { file_path: CWD + "\\notes\\encore.md", content: "# Encore\nHarbour Song" }));
  L.push(res("toolu_11", "File created successfully at: " + CWD + "\\notes\\encore.md", {}));
  L.push(use("toolu_12", "Bash", { command: "npm test", description: "Run the tests again" }));
  L.push(
    res(
      "toolu_12",
      "PASS src/export.test.ts\nPASS src/songs.test.ts\nTests: 14 passed",
      {
        isError: false,
        tur: {
          stdout: "PASS src/export.test.ts\nPASS src/songs.test.ts\nTests: 14 passed",
          stderr: "",
          interrupted: false,
          isImage: false,
        },
      },
      4.1,
    ),
  );
  return L;
}
// a sub-agent's own transcript
function subagent(startMs) {
  clock = startMs || Date.parse("2026-12-20T10:01:00.000Z");
  return [
    use(
      "toolu_a1",
      "Grep",
      { pattern: "toCsv|writeCsv", path: CWD + "\\src" },
      { isSidechain: true, agentId: "a1b2c3d4e5f60718" },
    ),
    res("toolu_a1", "src\\export.ts:10\nsrc\\cli.ts:22", { side: true }),
    use("toolu_a2", "Read", { file_path: CWD + "\\src\\cli.ts" }, { isSidechain: true, agentId: "a1b2c3d4e5f60718" }),
    res("toolu_a2", "22\twriteCsv(out, rows)", { side: true }),
  ];
}
module.exports = { CWD, use, uses, res, text, blob, session, subagent, tick };
