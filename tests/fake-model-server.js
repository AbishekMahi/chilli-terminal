// Stands in for Ollama, LM Studio and llama.cpp in tests: node tests/fake-model-server.js <kind> [port]
// Prints its port on the first line and ends when its input closes. Kinds: see ANSWERS and the switch below.
"use strict";
const http = require("http");
const kind = process.argv[2] || "ollama";
const GB = 1e9;
let loaded = false;

const ollamaModels = [
  { name: "qwen3.5:9b", model: "qwen3.5:9b", size: 6.6 * GB, capabilities: ["completion", "tools"] },
  { name: "gemma4:e4b", model: "gemma4:e4b", size: 5.3 * GB },
  { name: "tiny-chat:1b", model: "tiny-chat:1b", size: 0.8 * GB, capabilities: ["completion"] },
  { name: "nomic-embed-text:latest", size: 0.3 * GB, capabilities: ["embedding"] },
  {
    name: "gpt-oss:120b-cloud",
    size: 384,
    remote_host: "https://ollama.com:443",
    capabilities: ["completion", "tools"],
  },
  { name: "far:latest", size: 384, remote_model: "far", capabilities: ["completion", "tools"] },
];
const hostile = [
  "a'; calc; '",
  "$(calc)",
  "-m",
  "x\u202egnp.exe",
  "line\nbreak",
  "<img src=x onerror=alert(1)>",
  "\ud800",
  "m".repeat(5000),
];

const ollama = {
  "/api/version": () => ({ version: "0.15.2" }),
  "/api/tags": () => ({ models: ollamaModels }),
  "/api/ps": () => ({
    models: loaded ? [{ name: "gemma4:e4b", context_length: 4096 }] : [],
  }),
  "/api/show": body =>
    body.model === "tiny-chat:1b"
      ? { capabilities: ["completion"] }
      : body.model === "qwen3.5:9b"
        ? {
            capabilities: ["completion", "tools"],
            model_info: { "general.architecture": "qwen35", "qwen35.context_length": 262144 },
            serving_context_length: 65536,
          }
        : {
            capabilities: ["completion", "tools"],
            model_info: { "general.architecture": "gemma4", "gemma4.context_length": 131072 },
          },
  "/api/generate": () => {
    loaded = true;
    return { done: true, done_reason: "load" };
  },
};

const ANSWERS = {
  ollama,
  hostile: {
    "/api/version": () => ({ version: "0.15.2" }),
    "/api/tags": () => ({
      models: [
        ...hostile.map(name => ({ name, size: 1, capabilities: ["completion", "tools"] })),
        null,
        7,
        { name: 5 },
      ],
    }),
    "/api/ps": () => ({ models: "no" }),
    "/api/show": () => [],
  },
  lmstudio: {
    // LM Studio answers unknown addresses with 200 and an error text
    "*": () => ({ error: "Unexpected endpoint or method." }),
    "/api/v1/models": () => ({
      models: [
        {
          type: "llm",
          key: "google/gemma-4-26b-a4b",
          display_name: "Gemma 4 26B A4B",
          size_bytes: 17990911801,
          loaded_instances: [{ id: "google/gemma-4-26b-a4b", config: { context_length: 4096 } }],
          max_context_length: 262144,
          capabilities: { trained_for_tool_use: true },
        },
        {
          type: "llm",
          key: "qwen/qwen3.5-9b",
          display_name: "Qwen 3.5 9B",
          size_bytes: 6600000000,
          loaded_instances: [],
          max_context_length: 131072,
          capabilities: { trained_for_tool_use: true },
        },
        { type: "embedding", key: "nomic", size_bytes: 1, loaded_instances: [] },
      ],
    }),
  },
  llamacpp: {
    "/v1/models": () => ({
      data: [
        {
          id: "C:\\models\\my-model-Q4_K_M.gguf",
          object: "model",
          owned_by: "llamacpp",
          meta: { size: 2000000000, n_ctx_train: 131072 },
        },
      ],
    }),
    "/props": () => ({ default_generation_settings: { n_ctx: 32768 }, chat_template_caps: { supports_tools: true } }),
  },
  website: { "*": () => ({ hello: "world" }) },
};

const server = http.createServer((request, response) => {
  const send = (status, text, headers) => {
    response.writeHead(status, { "content-type": "application/json", ...headers });
    response.end(text);
  };
  switch (kind) {
    case "key":
      return send(401, '{"error":"key"}');
    case "redirect":
      return send(302, "", { location: "http://127.0.0.1:" + (process.argv[4] || 1) + request.url });
    case "silent":
      return; // takes the call and never answers
    case "broken":
      return send(200, '{"version": "1", "models": [');
    case "endless": {
      response.writeHead(200, { "content-type": "application/json" });
      const part = '{"version":"' + "x".repeat(65536);
      const timer = setInterval(() => response.write(part), 1);
      return response.on("close", () => clearInterval(timer));
    }
  }
  let body = "";
  request.on("data", part => (body += part));
  request.on("end", () => {
    const answers = ANSWERS[kind],
      answer = answers[request.url] || answers["*"];
    if (!answer) return send(404, "404 page not found");
    let asked = {};
    try {
      asked = JSON.parse(body);
    } catch {
      // a GET has no body
    }
    const wait = request.url === "/api/generate" ? +process.env.FAKE_LOAD_MS || 0 : 0;
    setTimeout(() => send(200, JSON.stringify(answer(asked))), wait);
  });
});
server.listen(+process.argv[3] || 0, "127.0.0.1", () => console.log(server.address().port));
process.stdin.on("end", () => process.exit(0)).resume();
