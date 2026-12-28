// Writes the Homebrew cask and the winget manifests of one release, from its checksum file.
//   node packaging/make-packages.js 1.2.3 path/to/SHA256SUMS.txt [--out dist/packages]
// The downloads that lie beside the checksum file are checked against it. Nothing is published: docs/PACKAGING.md.
"use strict";
const fs = require("fs"),
  path = require("path"),
  crypto = require("crypto");

const REPO = "AbishekMahi/chilli-terminal";
const HOME = `https://github.com/${REPO}`;
const PUBLISHER = "Abishek Mahi"; // as in LICENSE and in the uninstall entry that Setup writes
const NAME = "Chilli Terminal";
const SUMMARY = "Terminal that keeps coding agent sessions running and shows who needs you";
const WINGET_ID = "AbishekMahi.Chilli";
const SCHEMA = "1.28.0";

// the three downloads of a release
const files = version => ({
  mac: `Chilli-${version}-mac-arm64.zip`,
  setup: `Chilli-${version}-Setup.exe`,
  zip: `Chilli-${version}-win-x64.zip`,
});

// the form the updater in Chilli accepts (app/UpdateCore.cs)
function checkVersion(version) {
  if (!/^(0|[1-9]\d{0,4})(\.(0|[1-9]\d{0,4})){2}$/.test(version))
    throw new Error(`"${version}" is not a version like 1.2.3`);
}

// The same files again under names that never change, for download links (release.yml). Never used in a package.
const COPIES = { mac: "Chilli-Mac.zip", setup: "Chilli-Windows-Setup.exe", zip: "Chilli-Windows-portable.zip" };

// One checksum for each download of this version, perhaps one for its copy, and nothing else.
function readSums(version, text) {
  checkVersion(version);
  const wanted = Object.values(files(version)),
    known = [...wanted, ...Object.values(COPIES)],
    sums = new Map();
  for (const line of text.replace(/\r\n/g, "\n").replace(/\n$/, "").split("\n")) {
    const m = /^([0-9a-fA-F]{64}) [ *](\S+)$/.exec(line);
    if (!m) throw new Error(`Not a checksum line: "${line.slice(0, 100)}"`);
    const [, sum, name] = m;
    if (!known.includes(name)) throw new Error(`"${name}" is not a download of version ${version}`);
    if (sums.has(name)) throw new Error(`"${name}" is listed twice`);
    if (/^0+$/.test(sum)) throw new Error(`The checksum of "${name}" is a placeholder`);
    sums.set(name, sum.toLowerCase());
  }
  const missing = wanted.filter(name => !sums.has(name));
  if (missing.length) throw new Error(`No checksum for ${missing.join(", ")}`);
  if (new Set(wanted.map(name => sums.get(name))).size !== wanted.length)
    throw new Error("Two downloads have the same checksum");
  for (const [system, name] of Object.entries(files(version)))
    if (sums.has(COPIES[system]) && sums.get(COPIES[system]) !== sums.get(name))
      throw new Error(`"${COPIES[system]}" is not the same file as "${name}"`);
  return sums;
}

function checkFiles(sums, folder) {
  for (const [name, sum] of sums) {
    const file = path.join(folder, name);
    if (!fs.existsSync(file)) continue;
    const real = crypto.createHash("sha256").update(fs.readFileSync(file)).digest("hex");
    if (real !== sum) throw new Error(`"${name}" does not match its checksum`);
  }
}

// Refused while Chilli runs from the app, and when that cannot be told. -a: also when brew runs inside Chilli.
// In pieces, so that no line of the cask is too long for "brew style".
const REFUSE_WHILE_RUNNING = [
  '/usr/bin/pgrep -a -f "^$1"; [ $? -eq 1 ] && exit 0; ',
  "echo 'Chilli is running. Quit it first (your sessions keep running), ",
  "then run this again in another terminal.' >&2; exit 1",
];

function cask(version, sum) {
  return `cask "chilli-terminal" do
  version "${version}"
  sha256 "${sum}"

  url "${HOME}/releases/download/v#{version}/Chilli-#{version}-mac-arm64.zip"
  name "${NAME}"
  desc "${SUMMARY}"
  homepage "${HOME}"

  livecheck do
    url :url
    strategy :github_latest
  end

  auto_updates true
  depends_on arch: :arm64
  depends_on macos: :ventura

  app "Chilli Terminal.app"

  # an app that is replaced or removed under its open window breaks that window
  uninstall_preflight_steps do
    run "/bin/sh",
        args: [
          "-c",
          ${REFUSE_WHILE_RUNNING.map(part => JSON.stringify(part)).join(" \\\n          ")},
          "sh",
          "{{appdir}}/Chilli Terminal.app/Contents/MacOS/Chilli",
        ]
  end

  zap trash: [
    "~/Library/Application Support/Chilli",
    "~/Library/Caches/io.github.abishekmahi.chilli",
    "~/Library/Preferences/io.github.abishekmahi.chilli.plist",
    "~/Library/WebKit/io.github.abishekmahi.chilli",
  ]

  caveats <<~EOS
    Chilli has no paid Apple signature, so macOS stops it the first time you open it.
    Open it once, then go to System Settings > Privacy & Security and click "Open Anyway".

    Sessions keep running after you quit Chilli. Before you uninstall or zap it,
    choose "Quit and End All Sessions" in Chilli.
  EOS
end
`;
}

function manifest(type, version, lines) {
  return [
    `# yaml-language-server: $schema=https://aka.ms/winget-manifest.${type}.${SCHEMA}.schema.json`,
    "",
    `PackageIdentifier: ${WINGET_ID}`,
    `PackageVersion: ${version}`,
    ...lines,
    `ManifestType: ${type}`,
    `ManifestVersion: ${SCHEMA}`,
    "",
  ].join("\n");
}

function winget(version, sum) {
  // the folder layout of microsoft/winget-pkgs
  const folder = `winget/manifests/a/${WINGET_ID.replace(".", "/")}/${version}/${WINGET_ID}`;
  return {
    [`${folder}.installer.yaml`]: manifest("installer", version, [
      "MinimumOSVersion: 10.0.17763.0",
      "InstallerType: exe",
      "Scope: user",
      "InstallModes:",
      "- interactive",
      "- silent",
      "- silentWithProgress",
      "InstallerSwitches:",
      // the only switch of tools/setup for an install: without it, its window opens
      "  Silent: --quiet",
      "  SilentWithProgress: --quiet",
      "UpgradeBehavior: install",
      // Chilli updates itself: "winget upgrade --all" leaves it alone
      "RequireExplicitUpgrade: true",
      // the name of the uninstall entry that Setup writes
      "ProductCode: Chilli",
      "Installers:",
      "- Architecture: x64",
      `  InstallerUrl: ${HOME}/releases/download/v${version}/${files(version).setup}`,
      `  InstallerSha256: ${sum.toUpperCase()}`,
    ]),
    [`${folder}.locale.en-US.yaml`]: manifest("defaultLocale", version, [
      "PackageLocale: en-US",
      `Publisher: ${PUBLISHER}`,
      `PublisherUrl: https://github.com/AbishekMahi`,
      `PublisherSupportUrl: ${HOME}/issues`,
      `PackageName: ${NAME}`,
      `PackageUrl: ${HOME}`,
      "License: MIT",
      `LicenseUrl: ${HOME}/blob/v${version}/LICENSE`,
      `ShortDescription: ${SUMMARY}`,
      "Moniker: chilli",
      "Tags:",
      "- coding-agent",
      "- terminal",
      `ReleaseNotesUrl: ${HOME}/releases/tag/v${version}`,
    ]),
    [`${folder}.yaml`]: manifest("version", version, ["DefaultLocale: en-US"]),
  };
}

// path below the output folder -> text
function makePackages(version, sumsText) {
  const sums = readSums(version, sumsText),
    names = files(version);
  return {
    "homebrew/Casks/chilli-terminal.rb": cask(version, sums.get(names.mac)),
    ...winget(version, sums.get(names.setup)),
  };
}

function main(args) {
  const at = args.indexOf("--out"),
    out = at < 0 ? "dist/packages" : args.splice(at, 2)[1];
  if (args.length !== 2 || !out)
    throw new Error("Use: node packaging/make-packages.js <version> <SHA256SUMS.txt> [--out <folder>]");
  const [version, sumsFile] = args,
    text = fs.readFileSync(sumsFile, "utf8"),
    made = makePackages(version, text);
  checkFiles(readSums(version, text), path.dirname(sumsFile));
  for (const [name, body] of Object.entries(made)) {
    const file = path.join(out, name);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, body);
    console.log(file);
  }
}

module.exports = { makePackages, readSums };
if (require.main === module)
  try {
    main(process.argv.slice(2));
  } catch (e) {
    console.error(e.message);
    process.exit(1);
  }
