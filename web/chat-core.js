/* The chat with the built-in model: its texts and rules. No page access, tested in tests/test-chat.js. */
(function (root, factory) {
  if (typeof module === "object" && module.exports) module.exports = factory();
  else root.ChatCore = factory();
})(typeof self !== "undefined" ? self : this, function () {
  "use strict";
  const GB = 2 ** 30,
    DAY_MS = 86400000,
    MAX_MESSAGE = 64000, // these four as in app/ChatCore.cs
    MAX_FILES = 8,
    MAX_FILE_TEXT = 200000,
    MAX_PRESETS = 30;

  // codes of this page; the other ones are in models-core.js
  const PROBLEMS = {
    model: "Choose a model first.",
    busy: "Another answer is still being written. Wait for it, or stop it.",
    loading: "The model is still loading. Wait a moment, then send again.",
    gone: "This chat is not there any more. Start a new one.",
    full: "This chat is full. Start a new one.",
    chats: "You have 500 chats. Delete some you do not need, then try again.",
    long: "Your message is longer than the model can hold. Shorten it, or choose a larger context size in the settings.",
    message: "This message is too long. Send it in smaller parts.",
    files: "Too much text in the files. Attach up to 8 files with 200,000 characters together.",
    nottext: "Only text files can be attached, such as code, notes or tables saved as CSV.",
    unread: "A file could not be read. Check that it is still there and that you may open it.",
    import: "This file is not a chat saved with Chilli.",
    disk: "The chat could not be saved. Check that your disk has free space.",
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  const problemText = (code, other) => (has(PROBLEMS, code) ? PROBLEMS[code] : other ? other(code) : "Try again.");

  const ENDS = {
    length: "Stopped at the longest answer you set.",
    full: "No room left in the context. Choose a larger context size, or start a new chat.",
    limit: "Stopped: this chat is as large as Chilli can save. Start a new one.",
    cut: "Not finished.",
  };
  const endText = end => (has(ENDS, end) ? ENDS[end] : "");

  const sizeName = tokens => Math.round(tokens / 1024) + "k";
  // the choices of the context size.
  function sizeOptions(model, chosen) {
    const list = [{ value: 0, text: "Automatic" + (model && model.auto ? " (" + sizeName(model.auto) + ")" : "") }];
    for (const s of (model && model.sizes) || []) {
      const need = s.bytes > 0 ? ", " + (s.bytes / GB).toFixed(1) + " GB" : "";
      const why = s.fits ? "" : ", too big for this computer";
      list.push({ value: s.tokens, text: sizeName(s.tokens) + need + why, off: !!why && s.tokens !== chosen });
    }
    if (chosen && !list.some(x => x.value === chosen)) list.push({ value: chosen, text: sizeName(chosen) });
    return list;
  }

  const THINKING = [
    { value: "auto", text: "As the model likes" },
    { value: "on", text: "On" },
    { value: "short", text: "Short" },
    { value: "off", text: "Off, faster answers" },
  ];
  const LONGEST = [
    { value: 0, text: "No limit" },
    { value: 512, text: "Short, about 350 words" },
    { value: 2048, text: "Medium, about 1,500 words" },
    { value: 8192, text: "Long, about 6,000 words" },
  ];
  // empty = what the model suggests. The limits are the ones of app/ChatCore.cs
  const NUMBERS = [
    { key: "topP", name: "Top P", least: 0, most: 1, step: 0.05, tip: "Leaves out unlikely words. Lower is stricter." },
    { key: "topK", name: "Top K", least: 0, most: 1000, step: 1, tip: "How many words it chooses from. 0 = all." },
    {
      key: "minP",
      name: "Min P",
      least: 0,
      most: 1,
      step: 0.01,
      tip: "Leaves out words far less likely than the best one.",
    },
    { key: "repeat", name: "Repeat penalty", least: 0.5, most: 2, step: 0.05, tip: "Above 1 it repeats itself less." },
    {
      key: "presence",
      name: "Presence penalty",
      least: -2,
      most: 2,
      step: 0.1,
      tip: "Above 0 it brings in new topics more often.",
    },
    {
      key: "frequency",
      name: "Frequency penalty",
      least: -2,
      most: 2,
      step: 0.1,
      tip: "Above 0 it uses the same words less often.",
    },
    {
      key: "seed",
      name: "Seed",
      least: 0,
      most: 2147483647,
      step: 1,
      tip: "The same number gives the same answer to the same question.",
    },
  ];
  // one on each line, as app/ChatCore.cs takes them
  const stops = text => [...new Set(text.split("\n").filter(l => l && l.length <= 100))].slice(0, 8);
  // two settings that ask for the same, whatever the order; the context size belongs to the engine
  function sameSettings(a, b) {
    const key = s =>
      JSON.stringify(
        Object.keys(s || {})
          .filter(k => k !== "context" && s[k] != null && s[k] !== "" && s[k] !== false && (k !== "longest" || s[k]))
          .filter(k => !(k === "thinking" && s[k] === "auto"))
          .sort()
          .map(k => [k, s[k]]),
      );
    return key(a) === key(b);
  }
  // null = empty, undefined = not usable
  function number(text, field) {
    const t = String(text).trim().replace(",", ".");
    if (!t) return null;
    const n = Number(t);
    if (!Number.isFinite(n) || n < field.least || n > field.most) return undefined;
    return field.step === 1 ? Math.round(n) : n;
  }

  // the line below the last answer
  function facts(m, context) {
    const out = [];
    if (m.speed > 0) out.push((m.speed >= 10 ? Math.round(m.speed) : m.speed) + " tokens a second");
    if (m.used > 0 && context > 0)
      out.push(Math.min(100, Math.round((m.used / context) * 100)) + "% of the context used");
    return out.join(", ");
  }

  // the headings of the list, newest chats first
  function groupOf(changed, now) {
    const start = new Date(now);
    start.setHours(0, 0, 0, 0);
    const today = start.getTime();
    if (changed >= today) return "Today";
    if (changed >= today - DAY_MS) return "Yesterday";
    if (changed >= today - 7 * DAY_MS) return "Last 7 days";
    return "Older";
  }

  const waitText = read =>
    read < 0 ? "Loading the model…" : read < 100 ? "Reading the chat… " + read + "%" : "Thinking…";

  return {
    MAX_MESSAGE,
    MAX_FILES,
    MAX_FILE_TEXT,
    MAX_PRESETS,
    stops,
    sameSettings,
    PROBLEMS,
    THINKING,
    LONGEST,
    NUMBERS,
    problemText,
    endText,
    sizeName,
    sizeOptions,
    number,
    facts,
    groupOf,
    waitText,
  };
});
