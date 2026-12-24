// Local models: texts, order and warnings of the dialog (web/local-model.js), and the rules that keep a local session local
"use strict";
const fs = require("fs");
const path = require("path");
const M = require("../web/local-model.js");
let passed = 0,
  failed = 0;
const ok = (name, good, shown) => {
  if (good) passed++;
  else {
    failed++;
    console.log("FAIL " + name + (shown === undefined ? "" : "  " + JSON.stringify(shown)));
  }
};
const GB = 1e9;
const model = more => ({
  name: "qwen3.5:9b",
  label: "qwen3.5:9b",
  size: 6.6 * GB,
  tools: true,
  context: 65536,
  loaded: true,
  nameOk: true,
  ...more,
});
const server = (kind, port, ...models) => ({ kind, port, state: "ok", models });
const only = (kind, port, more) => M.rows([server(kind, port, model(more))])[0];

let r = only("ollama", 11434);
ok("facts", r.facts.join("|") === "Ollama|6.6 GB|can use tools|66k context", r.facts);
ok("nothing to warn about", M.warnings(r, 16 * GB).length === 0);
ok("other port is named", only("ollama", 5000).facts[0] === "Ollama on port 5000");
ok("llama.cpp has two usual ports", only("llamacpp", 8080).facts[0] === "llama.cpp");
r = only("ollama", 11434, { context: 0, loaded: false });
ok("ollama tells the context at the start", r.facts.includes("context: checked at the start"), r.facts);
ok("no warning while it is not known", !M.warnings(r, 0).length);
r = only("lmstudio", 1234, { context: 0, loaded: false });
ok("lm studio: load it first", r.facts.includes("not loaded yet") && /Load this model/.test(M.warnings(r, 0)[0].text));
r = only("ollama", 11434, { context: 4096 });
ok(
  "4k is too small",
  r.level === "low" && M.warnings(r, 0)[0].level === "bad" && r.facts[3] === "4k context, too small",
);
ok(
  "the fix fits the program",
  /Ollama app/.test(M.warnings(r, 0)[0].text) && /--ctx-size/.test(M.problemText("context", { server: "llamacpp" })),
);
ok("32k is small", only("ollama", 11434, { context: 32768 }).level === "small");
ok("a big model is slow", /as much memory/.test(M.warnings(only("ollama", 11434, { size: 14 * GB }), 16 * GB)[0].text));
ok("no tools", /Cannot use tools/.test(only("ollama", 11434, { tools: false }).problem));
ok("tools not known is allowed", !only("ollama", 11434, { tools: null }).problem);
ok("a bad name", !!only("ollama", 11434, { nameOk: false }).problem);
ok("llama.cpp with a path: use an alias", /--alias/.test(only("llamacpp", 9931, { nameOk: false }).problem));
ok(
  "servers that are not ready give no rows",
  M.rows([{ kind: "ollama", port: 1, state: "key", models: [model()] }]).length === 0,
);
ok("nothing at all", M.rows(undefined).length === 0);

const order = M.rows(
  [
    server(
      "ollama",
      11434,
      model({ name: "z-last", label: "z-last", loaded: false }),
      model({ name: "a-no", label: "a-no", tools: false }),
      model({ name: "a-big", label: "a-big", size: 40 * GB }),
      model({ name: "a-short", label: "a-short", context: 4096 }),
      model({ name: "b", label: "b", loaded: false }),
      model({ name: "c-loaded", label: "c-loaded" }),
    ),
  ],
  { model: "z-last", server: "ollama" },
  16 * GB,
).map(x => x.name);
ok("last one, then what works best, unusable last", order.join() === "z-last,c-loaded,b,a-short,a-big,a-no", order);

ok("opencode first", M.firstAgent(["claude", "codex", "opencode"]) === "opencode");
ok("codex before claude", M.firstAgent(["claude", "codex"]) === "codex");
ok("the last one is remembered", M.firstAgent(["claude", "codex"], "claude") === "claude");
ok("an uninstalled last one is not", M.firstAgent(["codex"], "opencode") === "codex");
ok("none", M.firstAgent([]) === "" && M.firstAgent() === "");
ok(
  "claude says it is not supported",
  /Anthropic does not support this/.test(M.AGENTS.find(a => a.id === "claude").note),
);

const problem = (agent, kind, port, name = "m") => M.agentProblem(agent, { server: kind, port, name });
ok("codex not with llama.cpp", !!problem("codex", "llamacpp", 9931));
ok("codex only on the usual port", !!problem("codex", "ollama", 5000) && !problem("codex", "ollama", 11434));
ok(
  "claude not with its own names",
  !!problem("claude", "ollama", 1, "opus") && !problem("claude", "ollama", 1, "my-opus"),
);
ok("opencode with all", !problem("opencode", "llamacpp", 8080, "a b"));

const empty = (servers, installed) => M.emptyState({ servers, installed });
ok("nothing installed", empty([], []).kind === "none");
ok("installed but closed", empty([], ["ollama"]).title === "Ollama is not running");
ok("no model yet", empty([server("ollama", 11434)], []).kind === "noModel");
ok("asks for a key", empty([{ port: 1234, state: "key" }], []).kind === "key");
ok("some web page on 8080 is no model program", empty([{ port: 8080, state: "key" }], []).kind === "none");

for (const code of "context,unknown,down,gone,tools,skips,lost,name,claudeName,codexPort,codexServer,codexName,server,agent".split(
  ",",
))
  ok("words for " + code, M.problemText(code, { server: "ollama", agent: "codex", port: 1, model: "m" }).length > 20);
ok(
  "details",
  /127\.0\.0\.1:11434, 66k context/.test(
    M.details({ agent: "claude", server: "ollama", port: 11434, model: "m", context: 65536 }),
  ),
);
ok("details: not known", M.details({}).length > 10);

// the page and the window must agree on the limits and the agents
const rules = fs.readFileSync(path.join(__dirname, "..", "app", "LocalModels.cs"), "utf8");
ok(
  "the same smallest context as the window",
  /MinContext = 25000/.test(rules) && M.contextLevel(24999) === "low" && M.contextLevel(25000) === "small",
);

console.log(passed + "/" + (passed + failed) + " passed");
process.exit(failed ? 1 : 0);
