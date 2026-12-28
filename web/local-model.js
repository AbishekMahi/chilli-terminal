/* Local models: the texts, the order and the warnings of the list. No page access, tested in tests/test-local-model.js.
   The window decides again what may start (app/LocalModels.cs); here is only what a person reads. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.LocalModel = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const MIN_CONTEXT = 25000,
    GOOD_CONTEXT = 64000,
    ADVISED = "64000",
    GB = 1e9,
    MEMORY_SHARE = 0.75; // a model that needs more of the computer's memory than this leaves too little for the rest
  const SERVERS = { chilli: "Built in", ollama: "Ollama", lmstudio: "LM Studio", llamacpp: "llama.cpp" };
  const DEFAULT_PORT = { chilli: [1], ollama: [11434], lmstudio: [1234], llamacpp: [9931, 8080] };
  const AGENTS = [
    { id: "opencode", name: "OpenCode", note: "Asks before it changes files or runs commands." },
    { id: "codex", name: "Codex", note: "Works with models from Ollama and LM Studio." },
    {
      id: "claude",
      name: "Claude Code",
      note: "Works with many local models, but Anthropic does not support this.",
    },
  ];
  const serverName = kind => SERVERS[kind] || "Model program";
  const agentName = id => (AGENTS.find(a => a.id === id) || { name: "The agent" }).name;

  function sizeText(bytes) {
    if (!(bytes > 0)) return "";
    return (bytes >= 10 * GB ? Math.round(bytes / GB) : (bytes / GB).toFixed(1)) + " GB";
  }
  const contextText = tokens => (tokens > 0 ? Math.round(tokens / 1000) + "k" : "");
  const contextLevel = tokens =>
    !(tokens > 0) ? "unknown" : tokens < MIN_CONTEXT ? "low" : tokens < GOOD_CONTEXT ? "small" : "good";

  // how to give a model more context, for one program
  function contextFix(server) {
    switch (server) {
      case "chilli":
        return "Choose a smaller model in Models, or close other programs.";
      case "ollama":
        return "In the Ollama app, open Settings and move the context length to 64k. Then choose Check again.";
      case "lmstudio":
        return "In LM Studio, load the model again with a context length of " + ADVISED + ". Then choose Check again.";
      default:
        return "Start llama-server again with --ctx-size " + ADVISED + ". Then choose Check again.";
    }
  }

  // why this model cannot be started at all, or ""
  function modelProblem(model, server) {
    if (!model.nameOk)
      return server === "llamacpp"
        ? "Start llama-server with a short name, for example --alias my-model."
        : "The name has characters Chilli does not pass on.";
    if (model.tools === false) return "Cannot use tools, so an agent cannot work with it.";
    return "";
  }

  // why this agent cannot use this model, or ""
  function agentProblem(agent, row) {
    if (!row) return "";
    if (agent === "codex") {
      if (row.server === "chilli") return "Codex does not work with built-in models yet. Choose another agent.";
      if (row.server === "llamacpp") return "Codex does not work with llama.cpp here. Choose another agent.";
      if (!DEFAULT_PORT[row.server].includes(row.port))
        return "Codex needs " + serverName(row.server) + " on its usual port " + DEFAULT_PORT[row.server][0] + ".";
      if (!/^[A-Za-z0-9._:/-]+$/.test(row.name))
        return "Codex cannot use a model with this name. Choose another agent.";
    }
    if (agent === "claude" && /claude|^(default|best|inherit|opus|sonnet|haiku|fable|opusplan)$/i.test(row.name))
      return "Claude Code would take this name for one of its own models. Choose another agent.";
    return "";
  }

  // One line of the list per model: what is known, in words. First the last one used, then those most likely to work well
  function rows(servers, last, memory) {
    const list = [];
    for (const s of servers || [])
      for (const m of s.state === "ok" ? s.models || [] : []) {
        const problem = modelProblem(m, s.kind);
        list.push({
          id: s.port + "|" + m.name,
          name: m.name,
          label: m.label || "(no name)",
          server: s.kind,
          port: s.port,
          size: m.size || 0,
          tools: m.tools,
          context: m.context || 0,
          loaded: !!m.loaded,
          problem,
          facts: [
            serverName(s.kind) + (DEFAULT_PORT[s.kind].includes(s.port) ? "" : " on port " + s.port),
            sizeText(m.size),
            m.tools === true ? "can use tools" : m.tools === false ? "" : "tools: not known",
            contextFact(m, s.kind),
          ].filter(Boolean),
          level: contextLevel(m.context),
        });
      }
    const wasLast = r => !!last && r.name === last.model && r.server === last.server;
    const rank = r =>
      r.problem
        ? 100
        : wasLast(r)
          ? 0
          : 1 + (tooBig(r, memory) ? 4 : 0) + (r.level === "low" ? 2 : 0) + (r.loaded ? 0 : 1);
    return list.sort((a, b) => rank(a) - rank(b) || a.label.localeCompare(b.label));
  }
  const tooBig = (row, memory) => row.size > 0 && memory > 0 && row.size > memory * MEMORY_SHARE;
  function contextFact(m, server) {
    if (m.context > 0) return contextText(m.context) + " context" + (m.context < MIN_CONTEXT ? ", too small" : "");
    return server === "ollama" ? "context: checked at the start" : m.loaded ? "context: not known" : "not loaded yet";
  }

  // what a person should know about the chosen model before the start: [{ level: "bad" | "warn", text }]
  function warnings(row, memory) {
    if (!row || row.problem) return [];
    const list = [];
    if (row.level === "low") list.push({ level: "bad", text: problemText("context", row) });
    else if (row.level === "small")
      list.push({ level: "warn", text: "The context of this model is small: fine for small tasks." });
    else if (row.level === "unknown" && row.server === "lmstudio" && !row.loaded)
      list.push({ level: "bad", text: problemText("unknown", row) });
    if (tooBig(row, memory))
      list.push({
        level: "warn",
        text: "This model needs about as much memory as this computer has. It may be very slow or not start.",
      });
    return list;
  }

  // the codes of the window (app/LocalModels.cs, app/LocalProbe.cs) as sentences
  function problemText(code, info) {
    const program = serverName(info.server);
    switch (code) {
      case "context":
        return (
          "The model holds only " +
          (contextText(info.context) || "a few thousand") +
          " tokens of text at a time. An agent needs at least 25k, better 64k. " +
          contextFix(info.server)
        );
      case "unknown":
        return info.server === "lmstudio"
          ? "Load this model in LM Studio first, with a context length of " + ADVISED + ". Then choose Check again."
          : program + " does not say how much text this model holds at a time. If it is under 25k, agents fail.";
      case "down":
        return program + " does not answer on this computer. Open it, then choose Check again.";
      case "gone":
        return program + " does not have this model any more.";
      case "tools":
        return "This model cannot use tools, so an agent cannot work with it.";
      case "skips":
        return "Your settings start Claude Code without its questions. Chilli does not do that with a local model. Remove the option from claude.command in the settings file.";
      case "lost":
        return "Chilli does not know any more which model this session used, so it started nothing.";
      case "name":
        return modelProblem({ nameOk: false }, info.server);
      default:
        return (
          agentProblem(info.agent, { server: info.server, port: info.port, name: info.model || info.name || "" }) ||
          "This model cannot be started with " + agentName(info.agent) + "."
        );
    }
  }

  // nothing to choose from: what to say, and which help fits
  function emptyState(found) {
    const servers = found.servers || [],
      installed = found.installed || [];
    const known = servers.find(s => s.state === "ok");
    if (known)
      return {
        kind: "noModel",
        server: known.kind,
        title: serverName(known.kind) + " has no model for agents yet",
        text:
          known.kind === "ollama"
            ? "Choose a model in the list on the Ollama website. Then get it with the command: ollama pull, a space, and its name."
            : "Get a model that can use tools in " + serverName(known.kind) + ", then choose Check again.",
      };
    const key = servers.find(s => s.state === "key" && s.port !== 8080);
    if (key)
      return {
        kind: "key",
        title: "The program on port " + key.port + " asks for a key",
        text: "Chilli does not keep keys for local models. Turn the key off in that program, then choose Check again.",
      };
    if (installed.length) {
      const name = serverName(installed[0]);
      return {
        kind: "stopped",
        title: name + " is not running",
        text:
          installed[0] === "lmstudio"
            ? "Open LM Studio, load a model and turn on its local server. Then choose Check again."
            : "Open " + name + ", then choose Check again.",
      };
    }
    return {
      kind: "none",
      title: "No model program is running on this computer",
      text: "A model program holds the model and runs it. Install Ollama or LM Studio from its website, then choose Check again. Chilli installs nothing by itself.",
    };
  }

  // the agent chosen first: the last one, else the first installed one. Claude Code only when nothing else is there
  function firstAgent(installed, last) {
    const here = AGENTS.map(a => a.id).filter(id => (installed || []).includes(id));
    if (last && here.includes(last)) return last;
    return here[0] || "";
  }

  const chipText = info => "local: " + (info && info.model ? info.model : "not known");
  function details(info) {
    if (!info || !info.model) return "This session was started with a local model.";
    const stays = "The model runs on this computer. The agent may still open web pages and check for updates.";
    return (
      agentName(info.agent) +
      " was started with " +
      info.model +
      " in " +
      serverName(info.server) +
      " (127.0.0.1:" +
      info.port +
      (info.context > 0 ? ", " + contextText(info.context) + " context" : "") +
      "). " +
      stays +
      (info.server === "lmstudio" ? " LM Studio itself can pass work to another computer (LM Link)." : "") +
      (info.agent === "codex" ? " If you start codex again by hand, it uses its own settings." : "")
    );
  }
  return {
    AGENTS,
    DEFAULT_PORT,
    serverName,
    agentName,
    sizeText,
    contextText,
    contextLevel,
    agentProblem,
    rows,
    warnings,
    problemText,
    emptyState,
    firstAgent,
    chipText,
    details,
  };
});
