/* Built-in local models: the texts, the order and the rules of the Models dialog and the switch menu. No page access, tested in
   tests/test-models.js. The window decides again what may happen; here is only what a person reads. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.ModelsCore = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const GB = 1e9,
    MB = 1e6,
    MAX_WORDS = 200,
    MAX_ROWS = 200;

  const PROBLEMS = {
    space: "There is not enough free disk space. Free some space, then try again.",
    net: "The connection failed. Check that you are online, then try again.",
    gated: "Hugging Face asks you to sign in for this model. Choose another model.",
    gone: "This file is not there any more. Search again and choose another one.",
    changed: "The file changed while it was downloading. Cancel it and download it again.",
    limit: "This is over a limit. Remove a model you do not use, or choose a smaller file.",
    notGguf: "Chilli cannot read this file. Choose a model file that ends in .gguf.",
    unsupported: "Chilli cannot run this kind of model yet. Choose another one.",
    memory: "This computer does not have enough free memory. Close other programs or choose a smaller model.",
    computer: "Built-in models do not work on this computer yet. Ollama and LM Studio may work: + > Local model…",
    smaller:
      "This model holds less text than the running sessions need. Close those sessions first, or choose another model.",
    engine: "The model engine did not start. Try again, or restart Chilli.",
    answering: "The chat is using this model. Wait for the answer or stop it, then switch.",
    busy: "Chilli is still busy with another step. Wait a moment, then try again.",
    path: "Chilli cannot use a file in this place. Move it to a folder on this computer, then add it again.",
  };
  const problemText = code => {
    if (!code) return "";
    return Object.prototype.hasOwnProperty.call(PROBLEMS, code) ? PROBLEMS[code] : "That did not work. Try again.";
  };

  // names come from files and the internet: no control or direction characters, never endless
  const UNSEEN = /[\u0000-\u001f\u007f-\u009f\u00ad\u061c\u200b-\u200f\u2028-\u202e\u2060-\u2069\ufeff]/g;
  const clean = (s, max) =>
    String(s == null ? "" : s)
      .slice(0, (max || 200) * 4)
      .replace(UNSEEN, "")
      .trim()
      .slice(0, max || 200);
  const nameOf = m => clean(m && m.label) || "(no name)";

  function sizeText(bytes) {
    if (!(bytes > 0)) return "";
    if (bytes < GB) return Math.max(1, Math.round(bytes / MB)) + " MB";
    return (bytes >= 10 * GB ? Math.round(bytes / GB) : (bytes / GB).toFixed(1)) + " GB";
  }
  // memory is sold in binary gigabytes
  const memoryText = bytes => (bytes > 0 ? Math.round(bytes / 2 ** 30) + " GB" : "");
  const contextText = tokens => (tokens > 0 ? Math.round(tokens / 1024) + "k context" : "");

  const FITS = {
    good: { text: "Runs well here", cls: "good", rank: 0 },
    tight: { text: "Tight fit, may be slow", cls: "tight", rank: 1 },
    weak: { text: "Fits only strongly compressed, weaker answers", cls: "tight", rank: 1 },
    unknown: { text: "Fit not known", cls: "unknown", rank: 2 },
    no: { text: "Too big for this computer", cls: "no", rank: 3 },
  };
  const fitInfo = level => (Object.prototype.hasOwnProperty.call(FITS, level) ? FITS[level] : FITS.unknown);

  // why this model cannot be started, or ""
  function modelProblem(m) {
    if (m.missing) return "The file is not there any more. It was moved or deleted.";
    if (m.tools === false) return "Cannot use tools, so an agent cannot work with it.";
    if (m.fit === "no") return "It needs more memory than this computer can give.";
    return "";
  }
  // can the engine run it at all; a model without tools can still be switched to by hand
  const usable = m => !m.missing && m.fit !== "no";

  const inUse = (engine, id) => !!engine && !!id && engine.model === id && engine.state !== "failed";

  // the one in use first, then those most likely to work, missing files last
  function libraryRows(models, engine) {
    const rank = m => (inUse(engine, m.id) ? -1 : m.missing ? 9 : fitInfo(m.fit).rank);
    return (models || [])
      .filter(m => m && typeof m.id === "string" && m.id)
      .slice(0, MAX_ROWS)
      .sort((a, b) => rank(a) - rank(b) || nameOf(a).localeCompare(nameOf(b)));
  }
  function facts(m) {
    return [
      sizeText(m.size),
      contextText(m.context),
      m.tools === true ? "can use tools" : m.tools === false ? "no tools" : "",
      clean(m.from),
    ].filter(Boolean);
  }
  // the suggested file first, then from small to big
  const fileRows = files =>
    (files || [])
      .filter(f => f && typeof f.file === "string" && f.file)
      .slice(0, MAX_ROWS)
      .sort((a, b) => !!b.suggested - !!a.suggested || (a.size || 0) - (b.size || 0));
  const skippedText = n =>
    n > 0
      ? n + (n === 1 ? " file is" : " files are") + " not shown: Chilli cannot use split or incomplete files yet."
      : "";

  const percent = (done, size) => (size > 0 ? Math.max(0, Math.min(100, Math.floor((done / size) * 100))) : 0);
  const jobFor = (jobs, repo, file) => (jobs || []).find(j => j.repo === repo && j.file === file) || null;
  function jobText(j) {
    const p = percent(j.done, j.size),
      of = j.size > 0 ? " · " + (sizeText(j.done) || "0 MB") + " of " + sizeText(j.size) : "";
    switch (j.state) {
      case "running":
        return "Downloading " + p + "%" + of;
      case "paused":
        return "Paused at " + p + "%" + of;
      case "checking":
        return "Checking the file…";
      case "failed":
        return problemText(j.problem) || "The download stopped. Try again.";
      default:
        return "";
    }
  }
  const leaf = path =>
    clean(
      String(path || "")
        .split("/")
        .pop(),
      160,
    ) || "(no name)";
  const count = n =>
    !(n > 0) ? "0" : n >= 1e6 ? (n / 1e6).toFixed(1) + "M" : n >= 1e3 ? Math.round(n / 1e3) + "k" : String(n);
  const repoFacts = r =>
    [
      count(r.downloads) + " downloads",
      count(r.likes) + " likes",
      r.gated ? "needs a Hugging Face sign-in" : "",
    ].filter(Boolean);

  // the file Chilli would suggest from this model: { text, fit }. s = the answer of the window, undefined = not there yet
  function repoSize(s) {
    if (!s) return { text: "Checking the size…", fit: "" };
    if (s.problem) return { text: s.problem === "gone" ? "" : "Size not known", fit: "" };
    if (!(s.size > 0))
      return {
        text: s.split ? "Split into several files: cannot run in Chilli yet" : "No file here can run in Chilli",
        fit: "",
      };
    const fit = s.weak && (s.fit === "good" || s.fit === "tight") ? "weak" : s.fit || "unknown";
    return { text: [sizeText(s.size), clean(s.quant, 24)].filter(Boolean).join(" · "), fit };
  }

  const searchWords = text => clean(text, MAX_WORDS);
  const isLink = text => /^(https?:\/\/|huggingface\.co\/)/i.test(String(text || "").trim());

  const byId = (models, id) => (models || []).find(m => m.id === id) || null;
  const labelOf = (models, id) => {
    const m = byId(models, id);
    return m ? nameOf(m) : "the model";
  };

  // what to say about the engine above the list, or null: { text, percent, action, bad }
  function engineNote(engine, models) {
    if (!engine) return null;
    const p = engine.percent > 0 ? Math.min(100, Math.floor(engine.percent)) : null,
      shown = p === null ? "" : " " + p + "%";
    switch (engine.state) {
      case "none":
        return {
          text: "Chilli needs its model engine once before a model can run.",
          action: "Get the engine",
          percent: null,
        };
      case "downloading":
        return { text: "Getting the model engine…" + shown, percent: p };
      case "loading":
        return { text: "Loading " + labelOf(models, engine.model) + "…" + shown, percent: p };
      case "failed":
        return {
          text: problemText(engine.problem || "engine"),
          action: engine.model ? "" : "Try again",
          percent: null,
          bad: true,
        };
      default:
        return null;
    }
  }
  // the words beside the model that is chosen
  function useText(engine) {
    if (!engine) return "In use";
    if (engine.state === "loading") return "Loading…";
    return engine.state === "sleeping" ? "In use, resting" : "In use";
  }

  const SWITCH_WARNING =
    "All sessions that use the built-in model change together. The first answer after a switch takes longer, " +
    "because the model reads the conversation again.";
  // the answer to a switch: { text, bad }
  function switchResult(o, models) {
    const wanted = labelOf(models, o.id);
    if (o.ok) return { text: "Now using " + wanted + ".", bad: false };
    const back = byId(models, o.back);
    return {
      text:
        "Could not switch to " +
        wanted +
        ". " +
        (problemText(o.problem) || "That did not work.") +
        " " +
        (back ? "Still using " + nameOf(back) + "." : "No model is running now."),
      bad: true,
    };
  }

  return {
    MAX_WORDS,
    PROBLEM_CODES: Object.keys(PROBLEMS),
    SWITCH_WARNING,
    problemText,
    clean,
    nameOf,
    sizeText,
    memoryText,
    contextText,
    fitInfo,
    modelProblem,
    usable,
    inUse,
    libraryRows,
    facts,
    fileRows,
    skippedText,
    percent,
    jobFor,
    jobText,
    leaf,
    repoFacts,
    repoSize,
    searchWords,
    isLink,
    labelOf,
    engineNote,
    useText,
    switchResult,
  };
});
