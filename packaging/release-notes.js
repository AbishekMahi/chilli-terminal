// Checks that a release fits together and prints its notes, the section of CHANGELOG.md for this version.
//   node packaging/release-notes.js            the version of app/Chilli.csproj
//   node packaging/release-notes.js v1.2.3     stops when the tag and the version of a project differ
"use strict";
const fs = require("fs"), path = require("path");
const read = file => fs.readFileSync(path.join(__dirname, "..", file), "utf8").replace(/\r\n/g, "\n");
const fail = message => { console.error(message); process.exit(1); };

const PROJECTS = ["app/Chilli.csproj", "app-mac/Chilli.Mac.csproj", "tools/chilli-cli/chilli-cli.csproj", "tools/setup/Setup.csproj"];
const versions = PROJECTS.flatMap(file => [...read(file).matchAll(/<(Version|ApplicationDisplayVersion)>([^<]*)</g)].map(m => ({ file, name: m[1], value: m[2] })));
const version = process.argv[2] ? process.argv[2].replace(/^v/, "") : versions[0].value;

// the updater in Chilli (app/UpdateCore.cs) skips every other form of version
if (!/^(0|[1-9]\d{0,4})(\.(0|[1-9]\d{0,4})){2}$/.test(version)) fail(`"${version}" is not a version like 1.2.3`);
const wrong = versions.filter(v => v.value !== version);
if (wrong.length) fail(wrong.map(v => `${v.file}: ${v.name} is ${v.value}, expected ${version}`).join("\n"));

const section = read("CHANGELOG.md").split(/^## /m).slice(1).find(s => s.split(/\s/, 1)[0] === version);
if (!section) fail(`CHANGELOG.md has no section "## ${version}"`);
const notes = section.slice(section.indexOf("\n") + 1).trim();
if (!notes) fail(`The section ${version} in CHANGELOG.md is empty`);
console.log(notes);
