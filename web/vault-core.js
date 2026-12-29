/* Project API keys: texts and rules of the settings page and of the question, without a page. Tests: tests/test-vault.js */
(function (root) {
  "use strict";
  const PROBLEMS = {
    name: "The name needs letters, digits and _, and cannot be one that the system uses, such as PATH.",
    value: "Paste the key. With an address it is one line without special characters.",
    service: "Choose a service.",
    url: "The address starts with https:// or http:// and has no ? or #.",
    header: "This header name cannot be used.",
    folder: "Choose a project folder on this computer.",
    use: "Add an address, or allow commands to use the key. Else nothing can use it.",
    user: "Enter the user name. It cannot have a colon.",
    test: "This key cannot be tested this way.",
    exists: "There is a key with this name for this project. Edit that one.",
    many: "Chilli saves up to 100 keys. Delete some first.",
    gone: "This key was deleted in the meantime.",
    none: "Tick at least one key.",
    unsaved: "It could not be saved. Everything is as before.",
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  // a code of the window, or its own sentence
  const problemText = why => (has(PROBLEMS, why) ? PROBLEMS[why] : String(why || "").slice(0, 200));
  // what the service said about a key: VaultServices.State in app/VaultServices.cs
  const STATES = {
    works: { good: true, short: "Works", long: "The service takes the key." },
    limited: {
      good: true,
      short: "Few rights",
      long: "The server is right, but the key was not allowed to do the test. It may have few rights.",
    },
    answers: {
      good: true,
      short: "Server answers",
      long: "The server answers. The first use shows if the key is right.",
    },
    refused: {
      good: false,
      short: "Refused",
      long: "The service refused this key. Check it and paste it again, or give it more rights.",
    },
    address: { good: false, short: "Wrong address", long: "The server has no such address. Check it under More." },
    trouble: { good: false, short: "Error", long: "The server answered with an error. Try again later." },
    offline: { good: false, short: "Not reached", long: "The server could not be reached. Check the address." },
  };
  const stateOf = k => (has(STATES, k) ? STATES[k] : { good: true, short: "Not tested", long: "It was not tested." });
  // characters that hide or turn text around are written out, so the question shows what is really sent
  const plain = text =>
    String(text).replace(
      /(?![ \n])[\s\p{Cc}\p{Cf}\p{Cs}\p{Default_Ignorable_Code_Point}]/gu,
      c => "\\u" + c.codePointAt(0).toString(16).padStart(4, "0"),
    );
  // one argument as it would be typed: quotes only show where it starts and ends
  const word = w => (/^[\w@%+=:,./\\-]+$/.test(w) ? w : JSON.stringify(w));
  const commandText = list => list.map(w => plain(word(String(w)))).join(" ");
  // http sends the key readable for everyone on the way; inside this computer that is no matter
  const openAddress = url =>
    /^http:\/\//i.test(url) && !/^http:\/\/(localhost|127\.0\.0\.1|\[::1\])(:|\/|$)/i.test(url);

  // the server that gets the key, without the rest of the address; "" = no address yet
  const serverOf = url => {
    try {
      return /^https?:\/\//i.test(url) ? new URL(url).host : "";
    } catch {
      return "";
    }
  };

  const el = (t, c, x) => {
    const e = document.createElement(t);
    if (c) e.className = c;
    if (x !== undefined) e.textContent = x;
    return e;
  };
  // Where a key goes, large: a long address in a field hides its end, and the end of the name says who owns the server
  function goesTo(box, url) {
    const server = serverOf(url);
    box.textContent = "";
    if (server)
      box.append(el("small", "", "Your key goes to"), el("b", "", plain(server)), el("small", "", plain(url)));
    else if (url)
      box.append(el("small", "", "Chilli cannot tell which server this is. Do not paste a key: " + plain(url)));
    if (openAddress(url))
      box.append(el("small", "", "This address starts with http://, so others in the network can read the key."));
  }

  function question(a) {
    const names = (a.names || []).map(n => plain(n)),
      list = names.join(", ");
    if (a.use === "run")
      return {
        title: names.length === 1 ? "Give this key to a command?" : "Give these keys to a command?",
        about:
          "The command can read " +
          (names.length === 1 ? "the key" : "the keys") +
          " and use " +
          (names.length === 1 ? "it" : "them") +
          " for anything. In what the command prints, Chilli shows only the name.",
        rows: [
          [names.length === 1 ? "Key" : "Keys", list],
          ["Project", plain(a.folder)],
          ["Command", commandText(a.command || [])],
          ["Program", a.file ? plain(a.file) : ""],
          ["Runs in", a.in ? plain(a.in) : ""],
        ],
        once: "Allow this time",
        always: "Always for this project",
        alwaysNote:
          "Always: every command in this project gets " + (names.length === 1 ? "it" : "them") + " without a question.",
      };
    const change = a.use !== "read";
    return {
      title: change ? "Send this request? It can change something." : "Let this session read with your key?",
      about: change
        ? "Chilli sends it with your key and gives the session the answer."
        : "Chilli sends the request. The session gets the answer, not the key.",
      rows: [
        ["Key", list],
        ["Project", plain(a.folder)],
        ["Request", plain(a.method + " " + a.address)],
        ["Content", a.body ? plain(a.body) : ""],
      ],
      once: change ? "Send it" : "Allow this time",
      always: "Always read",
      alwaysNote: change
        ? ""
        : "Always read: this project reads with the key without a question. Requests that look like a change still ask.",
      everything: "Always everything",
      everythingNote:
        "Always everything: every agent in this project does whatever the key may do without a question, also change and delete. You can take it back in Settings > API keys.",
    };
  }

  const api = {
    PROBLEMS,
    STATES,
    stateOf,
    problemText,
    plain,
    commandText,
    openAddress,
    serverOf,
    el,
    goesTo,
    question,
  };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.VaultCore = api;
})(typeof window !== "undefined" ? window : this);
