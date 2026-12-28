/* Project API keys: texts and rules of the settings page and of the question, without a page. Tests: tests/test-vault.js */
(function (root) {
  "use strict";
  const SERVICES = {
    coolify: {
      label: "Coolify",
      name: "COOLIFY_TOKEN",
      url: "https://coolify.example.com",
      hint: "In Coolify: Keys & Tokens > API tokens. Tick only read-only. Add deploy only if Claude should deploy for you, and leave root and read:sensitive off.",
    },
    posthog: {
      label: "PostHog",
      name: "POSTHOG_KEY",
      url: "https://us.posthog.com",
      hint: "In PostHog: Settings > Personal API keys. Choose one project and only the read scopes you need. In the EU the address is https://eu.posthog.com.",
    },
    other: {
      label: "Another service",
      name: "MY_SERVICE_KEY",
      url: "https://api.example.com",
      hint: "Make a key only for this, with as few rights as the service allows.",
    },
  };
  const PROBLEMS = {
    name: "The name needs letters, digits and _, and cannot be one that the system uses, such as PATH.",
    value: "Paste the key. With an address it is one line without special characters.",
    service: "Choose a service.",
    url: "The address starts with https:// or http:// and has no ? or #.",
    header: "This header name cannot be used.",
    folder: "Choose a project folder on this computer.",
    use: "Add an address, or allow commands to use the key. Else nothing can use it.",
    exists: "There is a key with this name for this project. Edit that one.",
    many: "Chilli saves up to 100 keys. Delete some first.",
    gone: "This key was deleted in the meantime.",
    none: "Tick at least one key.",
    unsaved: "It could not be saved. Everything is as before.",
  };
  const has = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  // a code of the window, or its own sentence
  const problemText = why => (has(PROBLEMS, why) ? PROBLEMS[why] : String(why || "").slice(0, 200));
  const serviceOf = k => (has(SERVICES, k) ? SERVICES[k] : SERVICES.other);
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
    if (a.use === "setup")
      return {
        title: "Set up a new API key?",
        about:
          "Chilli opens the settings with this filled in, and you paste the key there. The session does not see it.",
        rows: [
          ["Name", list],
          ["Your key is sent to this server", plain(serverOf(a.address))],
          ["Full address", a.address ? plain(a.address) : ""],
          ["Header", a.header ? plain(a.header) : ""],
          ["Project", plain(a.folder)],
          ["Commands", a.run ? "May use the key and can read it" : ""],
          ["The session's note", a.note ? plain(a.note) : ""],
        ],
        no: "Not now",
        once: "Open settings",
      };
    const change = a.use !== "read";
    return {
      title: change ? "Send this request? It can change something." : "Let this session read with your key?",
      about: change
        ? "Chilli sends it with your key. It asks every time for a request like this."
        : "Chilli sends the request. The session gets the answer, not the key.",
      rows: [
        ["Key", list],
        ["Project", plain(a.folder)],
        ["Request", plain(a.method + " " + a.address)],
        ["Content", a.body ? plain(a.body) : ""],
      ],
      once: change ? "Send it" : "Allow this time",
      always: "Always for this project",
      alwaysNote:
        "Always: this project can read everything the key can read. Requests that look like a change still ask.",
    };
  }

  const api = { SERVICES, PROBLEMS, problemText, serviceOf, plain, commandText, openAddress, serverOf, question };
  if (typeof module !== "undefined" && module.exports) module.exports = api;
  else root.VaultCore = api;
})(typeof window !== "undefined" ? window : this);
