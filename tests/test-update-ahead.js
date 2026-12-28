// The page side of updates downloaded ahead of time (web/updates.js): when it asks, what it says, and what one click does.
"use strict";
const fs = require("fs"),
  path = require("path"),
  vm = require("vm");
let bad = 0,
  count = 0;
function ok(name, good, more) {
  count++;
  if (!good) bad++;
  console.log((good ? "PASS " : "FAIL ") + name + (good || more === undefined ? "" : "  " + JSON.stringify(more)));
}

// just enough of a page: the chip, the settings, what is stored, sent and said
function load(updates, stored) {
  const sent = [],
    said = [],
    asked = [],
    timers = [],
    keep = { ...stored };
  let chip = null;
  const element = () => ({
    append() {},
    setAttribute() {},
    classList: { toggle() {} },
    after(e) {
      chip = e;
      e.remove = () => (chip = null);
    },
  });
  const page = {
    DEFAULTS: {},
    CFG: { updates },
    Date,
    String,
    Array,
    Number,
    store: { get: (k, d) => (k in keep ? keep[k] : d), set: (k, v) => (keep[k] = v) },
    J: m => sent.push(m),
    toast: t => said.push(t),
    choose: t => asked.push(t),
    openSettings() {},
    setPrefExt() {},
    settingsSections: [["keys", ""]],
    settingsPages: {},
    document: { createElement: element },
    $: q => (q === "#cUpdate" ? chip : element()),
    route() {},
    setTimeout: f => timers.push(f),
    setInterval() {},
  };
  page.window = page;
  vm.createContext(page);
  vm.runInContext(fs.readFileSync(path.join(__dirname, "../web/updates.js"), "utf8"), page);
  page.route({ t: "config" });
  timers[0]();
  return { page, sent, said, asked, keep, chip: () => chip };
}
const list = (...versions) => ({
  t: "updateList",
  ok: true,
  version: "1.6.0",
  list: versions.map(version => ({ version, setup: true })),
});

let p = load({ check: true }, {});
ok("the daily check asks for the download ahead of time", p.sent[0]?.op === "list" && p.sent[0].ahead === true, p.sent);
p.page.route(list("1.7.0", "1.6.0"));
ok("nothing is said before the version is downloaded", p.said.length === 0, p.said);
p.page.route({ t: "updateReady", version: "1.7.0" });
ok("then the chip asks for a restart", p.chip()?.textContent === "Restart to update to 1.7.0", p.chip()?.textContent);
ok("it is said once", p.said.length === 1 && p.sent.length === 1, p.said);
p.page.route({ t: "updateReady", version: "1.7.0" });
p.page.route(list("1.7.0"));
ok("and not again, and nothing restarts by itself", p.said.length === 1 && !p.sent.some(m => m.op === "install"));
p.chip().onclick();
ok(
  "one click installs that version, without another question",
  p.sent.at(-1).op === "install" && p.sent.at(-1).version === "1.7.0" && p.asked.length === 0,
  p.sent,
);

p = load({ check: true }, { updCheck: Date.now(), updReady: "1.7.0" });
ok("a version that waits is checked again at the next start", p.sent[0]?.op === "list" && p.sent[0].ahead === true);
p = load({ check: true }, { updCheck: Date.now() });
ok("without one, the daily check is not asked twice", p.sent.length === 0, p.sent);

p = load({ check: true }, { updSaid: "1.7.0" });
p.page.route(list("1.7.0"));
p.page.route({ t: "updateReady", version: "1.7.0" });
ok("later is respected on the next start: the chip only", p.said.length === 0 && !!p.chip());
p.page.route(list("1.8.0", "1.7.0"));
ok("a newer release takes the old one's place", p.chip().textContent === "Update to 1.8.0", p.chip().textContent);

p = load({ check: true }, {});
p.page.route(list("1.6.0", "1.5.0"));
p.page.route({ t: "updateReady", version: "1.5.0" });
ok("an older version is never offered by itself", !p.chip());

p = load({ check: true, ahead: false }, { updReady: "1.7.0", updCheck: Date.now() });
ok("switched off: nothing is asked for a version that waited", p.sent.length === 0, p.sent);
p.page.Updates.check(true);
p.page.route(list("1.7.0"));
ok("switched off: nothing is downloaded", p.sent[0].ahead === false);
p.page.route({ t: "updateReady", version: "1.7.0" });
ok("switched off: as before", p.chip().textContent === "Update to 1.7.0");
p.chip().onclick();
ok("and the click asks first", p.asked.length === 1 && !p.sent.some(m => m.op === "install"));

p = load({ check: false }, { updReady: "1.7.0" });
ok("daily check off: nothing is asked", p.sent.length === 0, p.sent);
p.page.Updates.check(true);
ok("and Check now downloads nothing", p.sent[0].ahead === false);

p = load({ check: true }, {});
p.page.route({ ...list("1.7.0"), blocked: "Scoop looks after this copy.", command: "scoop update chilli" });
p.page.route({ t: "updateReady", version: "" });
ok("not possible here: the chip leads to the settings", p.chip().textContent === "Update to 1.7.0");
p.chip().onclick();
ok("and installs nothing", !p.sent.some(m => m.op === "install") && p.asked.length === 0);

console.log(`${count - bad}/${count} passed`);
process.exit(bad ? 1 : 0);
