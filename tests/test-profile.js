// The isolated profiles of the window tests and the page port of each. A test drives only the window of its own profile, on
// that port; tests/cdp.js also refuses a port that does not belong to the window of CHILLI_GUARD_EXE.
//   const { profile, port } = require("./test-profile.js")("splits");
//   node tests/test-profile.js splits        prints the port
"use strict";
const PORTS = {
  splits: 9335,
  spliteditor: 9336,
  activity: 9341,
  tabpositions: 9371,
  layoutpanels: 9381,
  help: 9391,
  features: 9401,
  cli: 9402,
  preview: 9411,
  viewerheader: 9421,
  toast: 9439,
  pathlinks: 9441,
  firstmessage: 9444,
  launcheroptions: 9451,
  renamemove: 9461,
  opensplit: 9481,
  agentpipe: 9505,
  agentpipecmd: 9505, // the same test with cmd.exe as the shell, never at the same time
  agentcli: 9511,
  agentmanager: 9541,
  awake: 9561,
  needsyoureal: 9562,
  needsyou: 9563,
  watcherreal: 9564,
  queue: 9571,
  browser: 9581, // links and signing in
  watcher: 9591,
  interface: 9601,
  start: 9621,
  startsetup: 9622,
  ssh: 9651,
  phone: 9671,
  pubshots: 9699, // the README pictures
};

function pick(profile) {
  if (!Object.hasOwn(PORTS, profile)) {
    console.error("refusing: unknown test profile " + JSON.stringify(profile));
    process.exit(2);
  }
  return { profile, port: PORTS[profile] };
}

module.exports = pick;
if (require.main === module) console.log(pick(process.argv[2]).port);
