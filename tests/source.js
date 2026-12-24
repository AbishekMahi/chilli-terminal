// Reads the source for tests that check rules in the code itself. Text comes back without comments and formatting, so a check does
// not depend on how a formatter lays the code out. declaration() cuts one function or constant out of a file so a test can run it.
"use strict";
const fs = require("fs");
const path = require("path");
const vm = require("vm");
const ROOT = path.join(__dirname, "..");

const raw = file => fs.readFileSync(path.join(ROOT, file), "utf8").replace(/\r\n/g, "\n");

const WORD = /[\w$\u0080-\uffff]/;
// after one of these words a slash starts a regular expression, not a division
const BEFORE_REGEX = /^(?:return|typeof|case|in|of|do|else|void|delete|throw|new|await|yield)$/;

// the end of a quoted text that starts at `start`; a template may hold code with templates of its own
function endOfQuoted(text, start) {
  const quote = text[start];
  for (let i = start + 1; i < text.length; i++) {
    if (text[i] === "\\") i++;
    else if (text[i] === quote) return i + 1;
    else if (quote === "`" && text.startsWith("${", i)) i = endOfTemplateCode(text, i + 2) - 1;
  }
  return text.length;
}

function endOfTemplateCode(text, start) {
  let depth = 1;
  for (const piece of pieces(text, start)) {
    if (piece.text === "{") depth++;
    if (piece.text === "}" && !--depth) return piece.end;
  }
  return text.length;
}

function endOfRegex(text, start) {
  let inClass = false;
  let i = start + 1;
  for (; i < text.length && (inClass || text[i] !== "/"); i++) {
    if (text[i] === "\\") i++;
    else if (text[i] === "[") inClass = true;
    else if (text[i] === "]") inClass = false;
  }
  for (i++; /[a-z]/.test(text[i] || "");) i++;
  return i;
}

// The parts of a script in order: strings, templates and regular expressions in one piece, words, single signs. Comments and spaces
// are left out; `gap` says that there was something between this piece and the one before.
function* pieces(text, start = 0) {
  let last = "";
  let gap = false;
  for (let i = start, end; i < text.length; i = end) {
    const sign = text[i];
    let kind = "sign";
    end = i + 1;
    if (/\s/.test(sign) || text.startsWith("//", i) || text.startsWith("/*", i)) {
      if (sign === "/") end = text[i + 1] === "/" ? text.indexOf("\n", i) : text.indexOf("*/", i + 2) + 2;
      if (end < i + 1) end = text.length;
      gap = true;
      continue;
    }
    if (/["'`]/.test(sign)) [kind, end] = ["string", endOfQuoted(text, i)];
    else if (sign === "/" && (!/[\w$)\]}"'`]/.test(last.slice(-1)) || BEFORE_REGEX.test(last)))
      [kind, end] = ["regex", endOfRegex(text, i)];
    else if (WORD.test(sign)) {
      kind = "word";
      while (end < text.length && WORD.test(text[end])) end++;
    }
    last = text.slice(i, end);
    yield { kind, text: last, start: i, end, gap };
    gap = false;
  }
}

// JavaScript without comments and formatting: no spaces, line breaks, trailing commas or last semicolons, double quotes where possible
function dense(text) {
  const out = [];
  let last = "";
  for (const { kind, text: piece, gap } of pieces(text)) {
    let part = piece;
    if (kind === "string" && part[0] === "'" && !part.includes('"'))
      part = '"' + part.slice(1, -1).replace(/\\'/g, "'") + '"';
    if (last === "," && /^[\])}]$/.test(part)) out.pop();
    if (last === ";" && part === "}") out.pop();
    const wordsMeet = WORD.test(part[0]) && WORD.test(last.slice(-1));
    const signsMeet = /^[-+]$/.test(part) && last === part;
    out.push(gap && (wordsMeet || signsMeet) ? " " + part : part);
    last = part;
  }
  return out.join("");
}

const CS_PIECE =
  /"""[\s\S]*?"""|\$?@\$?"(?:""|[^"])*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+'|\/\/[^\n]*|\/\*[\s\S]*?\*\//g;

// C# without comments, with every run of spaces and line breaks as one space, and none beside brackets
const flat = text =>
  text
    .replace(CS_PIECE, piece => (piece[0] === "/" ? " " : piece))
    .replace(/\s+/g, " ")
    .replace(/([([]) /g, "$1")
    .replace(/ ([)\]])/g, "$1")
    .replace(/ \./g, ".");

const read = file => (/\.js$/.test(file) ? dense(raw(file)) : /\.cs$/.test(file) ? flat(raw(file)) : raw(file));

// The scripts that make up the core of the page, in the order the page loads them. They share their global names, so a check looks for
// a function in all of them, not in one file. Files that do not exist are left out; app.js must be there.
const CORE = [
  "base.js",
  "icons.js",
  "themes.js",
  "config.js",
  "dialog.js",
  "notify.js",
  "attention.js",
  "output.js",
  "path-links.js",
  "images.js",
  "usage.js",
  "input.js",
  "layout.js",
  "explorer.js",
  "viewer.js",
  "keys.js",
  "palette.js",
  "app.js",
];

// The parts of the window class. UiAgent*.cs, UiDrive*.cs and UiFence.cs are features of their own and are read by name.
const WINDOW = [
  "Ui.cs",
  "UiClipboard.cs",
  "UiCommand.cs",
  "UiConfig.cs",
  "UiExplorer.cs",
  "UiFrame.cs",
  "UiLaunch.cs",
  "UiMemory.cs",
  "UiMessages.cs",
  "UiOpen.cs",
  "UiPictures.cs",
  "UiSessions.cs",
  "UiShell.cs",
  "UiTabs.cs",
  "UiTranscript.cs",
  "UiTray.cs",
  "UiViewer.cs",
  "UiWebView.cs",
];

// all files of a list that exist, as one text; an error when the main one is missing or empty, so no check passes on nothing
function joined(folder, names, main) {
  if (!raw(folder + "/" + main).trim()) throw new Error(folder + "/" + main + " is empty");
  return names
    .filter(name => fs.existsSync(path.join(ROOT, folder, name)))
    .map(name => raw(folder + "/" + name))
    .join("\n");
}

const coreRaw = () => joined("web", CORE, "app.js");
const core = () => dense(coreRaw());
const uiRaw = () => joined("app", WINDOW, "Ui.cs");
const ui = () => flat(uiRaw());

// One function, class or constant of a script as it stands in the file, ready to run ("const a = 1, b = 2" gives "const b = 2;" for b).
// The first one with that name counts. Throws when there is none, so a renamed function cannot make a test pass without testing.
function declaration(text, name) {
  const list = [...pieces(text)];
  for (let i = 0; i < list.length; i++) {
    const word = list[i].text;
    if (word === "function" || word === "class") {
      if (list[i + 1].text !== name) continue;
      const from = list[i - 1] && list[i - 1].text === "async" ? i - 1 : i;
      return text.slice(list[from].start, endOfBody(list, i));
    }
    if (!/^(?:const|let|var)$/.test(word)) continue;
    const found = declarator(list, i, name);
    if (found) return word + " " + text.slice(found.start, found.end) + ";";
  }
  throw new Error("not found in the source: " + name);
}

const OPEN = /^[([{]$/;
const CLOSE = /^[)\]}]$/;

function endOfBody(list, from) {
  let depth = 0;
  let round = 0;
  for (let i = from; i < list.length; i++) {
    const { kind, text, end } = list[i];
    if (kind !== "sign") continue;
    if (text === "(") round++;
    if (text === ")") round--;
    if (round) continue; // braces in the list of arguments belong to default values
    if (text === "{") depth++;
    if (text === "}" && !--depth) return end;
  }
  throw new Error("no end of the function");
}

// the part "name = value" of a declaration that starts at list[from]
function declarator(list, from, name) {
  let depth = 0;
  for (let i = from + 1, start = i; i < list.length; i++) {
    const { kind, text } = list[i];
    if (kind === "sign" && OPEN.test(text)) depth++;
    else if (kind === "sign" && CLOSE.test(text)) depth--;
    const over = depth < 0 || (!depth && text === ";");
    if (!over && (depth || text !== ",")) continue;
    if (list[start].text === name) return { start: list[start].start, end: list[i - 1].end };
    if (over) return null;
    start = i + 1;
  }
  return null;
}

// The statement of a script that begins with this text (written without formatting, as in "window.go="), without its semicolon
function statement(text, begin) {
  const code = dense(text);
  const from = code.indexOf(begin);
  if (from < 0) throw new Error("not found in the source: " + begin);
  let depth = 0;
  for (const { kind, text: sign, start } of pieces(code, from)) {
    if (kind !== "sign") continue;
    if (!depth && (sign === ";" || CLOSE.test(sign))) return code.slice(from, start);
    if (OPEN.test(sign)) depth++;
    if (CLOSE.test(sign)) depth--;
  }
  return code.slice(from);
}

// [start, end] of every call "name(...)" in a text without formatting
function calls(code, name) {
  const found = [];
  for (let from = 0; (from = code.indexOf(name + "(", from)) >= 0; from += name.length) {
    let depth = 0;
    for (const { kind, text: sign, end } of pieces(code, from + name.length)) {
      if (kind !== "sign") continue;
      if (OPEN.test(sign)) depth++;
      if (CLOSE.test(sign) && !--depth) {
        found.push([from, end]);
        break;
      }
    }
  }
  return found;
}

// the text of every string in a script, templates as they are written
function strings(text) {
  const found = [...pieces(text)].filter(piece => piece.kind === "string").map(piece => piece.text);
  const quoted = found.filter(piece => piece[0] !== "`");
  return [...vm.runInNewContext("[" + quoted.join() + "]"), ...found.filter(piece => piece[0] === "`")];
}

// the value of a constant that holds plain data
const value = (text, name) =>
  vm.runInNewContext(
    "(" +
      declaration(text, name)
        .replace(/^\w+\s+[\w$]+\s*=/, "")
        .replace(/;$/, "") +
      ")",
  );

module.exports = {
  ROOT,
  CORE,
  WINDOW,
  raw,
  read,
  core,
  coreRaw,
  ui,
  uiRaw,
  dense,
  flat,
  declaration,
  statement,
  calls,
  strings,
  value,
};
