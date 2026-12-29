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
    MAX_FILE_BYTES = 32 * 1024 * 1024, // as in app/DocText.cs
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
    busypage: "The open page does not answer. Wait until it has loaded, or select its text and copy it.",
    nopage: "No page with text is open. Open one in the browser of Chilli first (Ctrl+Shift+U), then try again.",
    nottext:
      "Chilli cannot read this kind of file. It reads text, CSV, PDF, Word, Excel, PowerPoint, OpenDocument, EPUB and RTF.",
    large: "This file is too large. A file may have up to 32 MB.",
    olddoc:
      "This file is from an old version of Office, or has a password. Save it as .docx, .xlsx or .pptx and attach it again.",
    locked: "This PDF is protected. Save a copy without the protection, then attach that.",
    scan: "This PDF has no text, only pictures of pages. Use a copy with text recognition (OCR).",
    notext: "There is no text in this file.",
    broken: "This file is damaged or too complex to read. Open it in its own program and save it again.",
    unread: "A file could not be read. Check that it is still there and that you may open it.",
    import: "This file is not a chat saved with Chilli.",
    svcgone: "The service of this chat was deleted. Choose another model.",
    svckey: "The service refused your key. Check the key and what it may do.",
    svckeytext: "This key has blanks or characters that no key has. Copy it again.",
    svckeyagain: "The address is another one now. Paste the key again, so that it does not go to the wrong place.",
    svclimit:
      "The service says a limit is reached, or there is no credit left. Try again later, or look at your account there.",
    svcmodel: "The service does not know this model or address. Check both.",
    svcdown: "The service has a problem right now. Try again in a few minutes.",
    svcconnect: "No connection to the service. Check the address and your network, and that the service runs.",
    svcslow: "The service did not answer in time. Try again.",
    svcrefused: "The service refused the question.",
    svcmoved:
      "The service sends Chilli to another address. Chilli does not follow with your key: enter the right address.",
    svcanswer: "The service answered in a way Chilli does not understand. Check that its address is OpenAI-compatible.",
    svccut: "The connection ended before the answer was complete. Try again.",
    svcaddress:
      "This address cannot be used. It starts with https://, or with http:// for this computer and your own network.",
    svcmodels: "Enter at least one model name, and at most 30.",
    svcmany: "You have 20 services. Delete one first.",
    svcnolist: "The service gives no list of its models. Type the names as they stand in its manual.",
    svcsave: "The key could not be sealed, so nothing was saved. Try again.",
    short: "There is nothing to compact yet: the model keeps the last question and its answer.",
    nosummary: "The model wrote no summary. The chat is as it was. Try again, or choose another model.",
    webset: "Set up web search first.",
    webkeytext: "Paste the key of the search service.",
    webaddress:
      "This address cannot be used. It starts with https://, or with http:// for this computer and your own network.",
    webkey: "The search service refused your key. Nothing was sent to the model.",
    weblimit: "The search service says your limit is reached. Turn off the search, or try again later.",
    webfree: "The free search has no answer now. Try again later, turn off the search, or use a key of your own.",
    webconnect: "No connection to the search service. Check your network, or turn off the search.",
    webanswer: "The search service did not give results. Try again, or turn off the search.",
    webformat: "SearXNG gives no JSON. Add json to search: formats: in its settings.yml, and restart it.",
    disk: "The chat could not be saved. Check that your disk has free space.",
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  const problemText = (code, other) => (has(PROBLEMS, code) ? PROBLEMS[code] : other ? other(code) : "Try again.");

  // what a service wrote about it, behind Chilli's own sentence
  const saidText = detail => (detail ? " It says: “" + String(detail) + "”" : "");

  const ENDS = {
    length: "Stopped at the longest answer you set.",
    full: "No room left in the context. Choose a larger context size, or start a new chat.",
    limit: "Stopped: this chat is as large as Chilli can save. Start a new one.",
    cut: "Not finished.",
  };
  const endText = end => (has(ENDS, end) ? ENDS[end] : "");

  const SEARCHES = [
    {
      id: "free",
      name: "Free search",
      free: true,
      goes: "You.com, then to Exa and Wikipedia if there is no answer",
      note: "No key and no account, about 100 searches a day. It asks You.com first. If there is no answer, your question also goes to Exa, then to Wikipedia.",
    },
    { id: "tavily", name: "Tavily", key: true, note: "From app.tavily.com. Kept sealed on this computer." },
    {
      id: "brave",
      name: "Brave Search",
      key: true,
      note: "From api-dashboard.search.brave.com. Kept sealed on this computer.",
    },
    {
      id: "searxng",
      name: "SearXNG, your own",
      note: "Your own server. It asks other search engines and needs json in its search formats.",
    },
  ];
  // names, one on each line
  const lines = text => [...new Set(text.split("\n").map(l => l.trim()))].filter(Boolean);
  // The links in a question that Chilli opens for the model, found the same way as in app/ChatPage.cs
  const MOST_LINKS = 3;
  const many = (text, sign) => text.split(sign).length;
  function linksIn(text) {
    const found = [];
    for (let url of String(text).match(/https:\/\/[^\s<>"'`\\]+/gi) || []) {
      while (
        /[.,;:!?*_|}»”’…]$/.test(url) ||
        (url.endsWith(")") && many(url, ")") > many(url, "(")) ||
        (url.endsWith("]") && many(url, "]") > many(url, "["))
      )
        url = url.slice(0, -1);
      try {
        const u = new URL(url);
        if (url.length > 2000 || u.protocol !== "https:" || u.port || u.username || u.password) continue;
        if (!/[.:]/.test(u.hostname) || found.some(f => f.url === url)) continue;
        found.push({ url, host: u.hostname });
      } catch {
        // half an address
      }
    }
    return found.slice(0, MOST_LINKS);
  }
  const hostOf = url => {
    try {
      return new URL(url).hostname;
    } catch {
      return "";
    }
  };
  // Who learns about a link, said before it is sent
  const opensText = links =>
    links.length
      ? "Chilli opens " +
        (links.length > 1 ? "these links" : "this link") +
        " and gives the text to the model. A page that Chilli cannot read itself is read by Jina AI (r.jina.ai), which then gets its address."
      : "";
  const MISSED = {
    login: "it needs a login. Open it in the browser of Chilli, then choose Use the open page under the clip",
    refused: "the site does not let programs in. Copy its text into your message",
    gone: "there is no such page",
    kind: "it is not a text page",
    pdf: "it is a PDF without readable text",
    large: "it is too large",
    empty: "it has no text",
    address: "it is not on the open internet",
    moved: "it leads to an address that cannot be opened",
    answer: "the site did not answer",
  };
  const missedText = (host, why) =>
    host + " was not read: " + (Object.hasOwn(MISSED, why) ? MISSED[why] : MISSED.answer) + ".";

  // What leaves this computer with the next message, "" = nothing. service: of this chat or null. search: id or ""
  function goesTo(service, search, links = []) {
    const text = asked(service, search),
      opens = opensText(links);
    return !opens ? text : opens + " " + (text || "The rest of the chat stays on this computer.");
  }
  function asked(service, search) {
    const found = SEARCHES.find(s => s.id === search),
      name = found ? found.goes || found.name.split(",")[0] : "",
      where = service && !service.here ? service.name + " (" + service.host + ")" : "";
    if (where && name)
      return (
        "This chat with its files goes to " +
        where +
        ". Your question and words from this chat also go to " +
        name +
        "."
      );
    if (where) return "This chat with its files goes to " + where + ".";
    if (name)
      return "Your question and words from this chat go to " + name + ". The rest of the chat stays on this computer.";
    return "";
  }
  // a preset does not decide who gets the text
  const atHome = s => ({ ...s, context: 0, service: "", model: "", web: false });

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
    { value: "auto", text: "Auto", note: "The model decides if it thinks before it answers." },
    { value: "on", text: "On", note: "Thinks before it answers: better, but slower." },
    { value: "short", text: "Short", note: "Thinks only a little before it answers." },
    { value: "off", text: "Off", note: "Answers at once: the fastest." },
  ];
  const LONGEST = [
    { value: 0, text: "No limit", note: "The model stops when it is done." },
    { value: 512, text: "Short", note: "Stops after about 350 words." },
    { value: 2048, text: "Medium", note: "Stops after about 1,500 words." },
    { value: 8192, text: "Long", note: "Stops after about 6,000 words." },
  ];
  // the words beside the slider
  const moodOf = t =>
    t == null
      ? "Model's own"
      : t < 0.3
        ? "Exact"
        : t < 0.6
          ? "Careful"
          : t <= 0.9
            ? "Balanced"
            : t <= 1.3
              ? "Creative"
              : "Wild";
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
  const NOT_COMPARED = ["context", "service", "model", "web"];
  // two settings that ask for the same, whatever the order. Who answers is not one of them
  function sameSettings(a, b) {
    const key = s =>
      JSON.stringify(
        Object.keys(s || {})
          .filter(
            k =>
              !NOT_COMPARED.includes(k) && s[k] != null && s[k] !== "" && s[k] !== false && (k !== "longest" || s[k]),
          )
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

  // How full the context of a chat is, as of its last answer. null = nothing to say yet. context 0 = the size is not known
  function room(c, context) {
    const m = ((c && c.messages) || []).filter((x, i) => i >= (c.from || 0) && x.used > 0).pop();
    if (!m) return null;
    const count = n => (n < 1000 ? String(n) : (n / 1000).toFixed(n < 100000 ? 1 : 0) + "k"),
      full = context > 0 ? Math.min(100, Math.round((m.used / context) * 100)) : 0,
      exact = n => n.toLocaleString("en-US");
    return {
      full,
      text:
        context > 0 ? `Context: ${count(m.used)} of ${count(context)} (${full}%)` : `Context: ${count(m.used)} tokens`,
      title:
        (context > 0 ? `${exact(m.used)} of ${exact(context)} tokens used` : `${exact(m.used)} tokens used`) +
        " after the last answer." +
        (context > 0 ? " When it gets full, the oldest messages are left out. Click to change the size." : ""),
    };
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

  // the numbers below 0 as in app/ChatHost.cs
  const waitText = read =>
    read === -2
      ? "Searching the web…"
      : read === -7
        ? "Making the chat shorter…"
        : read === -5
          ? "Choosing the search words…"
          : read === -6
            ? "Reading the best pages…"
            : read === -4
              ? "Reading the page…"
              : read === -3
                ? "Waiting for the service…"
                : read < 0
                  ? "Loading the model…"
                  : read < 100
                    ? "Reading the chat… " + read + "%"
                    : "Thinking…";

  return {
    MAX_MESSAGE,
    MAX_FILES,
    MAX_FILE_TEXT,
    MAX_FILE_BYTES,
    MAX_PRESETS,
    stops,
    sameSettings,
    saidText,
    SEARCHES,
    lines,
    goesTo,
    atHome,
    PROBLEMS,
    THINKING,
    LONGEST,
    moodOf,
    NUMBERS,
    problemText,
    endText,
    sizeName,
    sizeOptions,
    number,
    facts,
    room,
    groupOf,
    waitText,
    linksIn,
    hostOf,
    missedText,
  };
});
