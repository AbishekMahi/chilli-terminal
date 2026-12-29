// Pictures: P and svg() are the line icons of the whole page (fixed markup of our own), sessIcon() picks the one of a session,
// fileBadge() and folderBadge() draw the coloured marks of the file explorer.
"use strict";
const P = {
  side: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M9 4v16"/>',
  tools: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M15 4v16"/>',
  search: '<circle cx="11" cy="11" r="6.5"/><path d="M20 20l-4.2-4.2"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  min: '<path d="M5 12h14"/>',
  max: '<rect x="6" y="6" width="12" height="12"/>',
  close: '<path d="M6 6l12 12M18 6L6 18"/>',
  file: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/>',
  files: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/>',
  folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/>',
  git: '<circle cx="6" cy="6" r="2"/><circle cx="6" cy="18" r="2"/><circle cx="18" cy="9" r="2"/><path d="M6 8v8M18 11c0 4-6 3-12 5"/>',
  refresh: '<path d="M20 11a8 8 0 1 0-2.3 5.7"/><path d="M20 4v7h-7"/>',
  agent:
    '<path d="M5 4.5h14a1.5 1.5 0 0 1 1.5 1.5v9a1.5 1.5 0 0 1-1.5 1.5h-7L7.5 20v-3.5H5A1.5 1.5 0 0 1 3.5 15V6A1.5 1.5 0 0 1 5 4.5z"/><path d="M8.5 8l2.8 2.5L8.5 13M13.5 13h2.5"/>',
  edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/>',
  gear: '<circle cx="12" cy="12" r="2.8"/><path d="M10.3 5.2L10.6 2.5L13.4 2.5L13.7 5.2L15.6 6L17.8 4.3L19.7 6.2L18 8.4L18.8 10.3L21.5 10.6L21.5 13.4L18.8 13.7L18 15.6L19.7 17.8L17.8 19.7L15.6 18L13.7 18.8L13.4 21.5L10.6 21.5L10.3 18.8L8.4 18L6.2 19.7L4.3 17.8L6 15.6L5.2 13.7L2.5 13.4L2.5 10.6L5.2 10.3L6 8.4L4.3 6.2L6.2 4.3L8.4 6z"/>',
  right: '<path d="M9 6l6 6-6 6"/>',
  down: '<path d="M6 9l6 6 6-6"/>',
  up: '<path d="M6 15l6-6 6 6"/>',
  term: '<path d="M5 8l5 4-5 4M12 17h7"/>',
  machine:
    '<rect x="4" y="4" width="16" height="7" rx="1.5"/><rect x="4" y="13" width="16" height="7" rx="1.5"/><path d="M8 7.5h.01M8 16.5h.01"/>',
  chat: '<path d="M4 5h16v11H10l-5 4v-4H4z"/>',
  bell: '<path d="M6 16v-5a6 6 0 0 1 12 0v5l1.5 2h-15z"/><path d="M10 21h4"/>',
  gauge: '<path d="M4 16a8 8 0 1 1 16 0"/><path d="M12 16l4-5"/>',
  order: '<path d="M8 19V5M4.5 8.5L8 5l3.5 3.5M16 5v14M12.5 15.5L16 19l3.5-3.5"/>',
  roomy: '<rect x="4" y="4.5" width="16" height="6.5" rx="1.5"/><rect x="4" y="13" width="16" height="6.5" rx="1.5"/>',
  slim: '<path d="M4 6h16M4 10h16M4 14h16M4 18h16"/>',
  pulse: '<path d="M3 12h4l3-7 4 14 3-7h4"/>',
  top: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M3 9h18"/>',
  bottom: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M3 15h18"/>',
  eyeOff:
    '<path d="M4 4l16 16M9.5 6a9 9 0 0 1 2.5-.5c6 0 9.500 6.500 9.500 6.500a16 16 0 0 1-2.600 3.300M6 7.500A15.500 15.500 0 0 0 2.500 12S6 18.500 12 18.500a9 9 0 0 0 4-.9"/>',
  pick: '<path d="M4 9V5.500A1.500 1.500 0 0 1 5.500 4H9M15 4h3.500A1.500 1.500 0 0 1 20 5.500V9M9 20H5.500A1.500 1.500 0 0 1 4 18.500V15"/><path d="M11.500 11.500l8.500 3-3.700 1.800L14.500 20z"/>',
  lock: '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
  info: '<circle cx="12" cy="12" r="8.5"/><path d="M12 11.5v4.500M12 8v.01"/>',
  note: '<path d="M4 4h16v10l-6 6H4z"/><path d="M20 14h-6v6"/><path d="M8 9h8M8 13h3"/>',
  pin: '<path d="M9 4h6l-1 6 3 3v2H7v-2l3-3z"/><path d="M12 15v6"/>',
  archive: '<path d="M4 8h16v12H4z"/><path d="M3 4h18v4H3z"/><path d="M10 12h4"/>',
  dot: '<circle cx="12" cy="12" r="6"/>',
  clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7v5l3.5 2"/>',
  globe:
    '<circle cx="12" cy="12" r="8.5"/><path d="M3.5 12h17M12 3.5c2.6 2.500 3.800 5.300 3.800 8.500s-1.200 6-3.800 8.500c-2.600-2.500-3.800-5.300-3.800-8.500s1.200-6 3.800-8.500z"/>',
  phone: '<rect x="7" y="3" width="10" height="18" rx="2"/><path d="M11 18h2"/>',
  mic: '<rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5.5 11.5a6.5 6.5 0 0 0 13 0M12 18v3"/>',
  clip: '<path d="M20 11.5l-8.2 8.2a5 5 0 0 1-7.1-7.1l8.5-8.5a3.4 3.4 0 0 1 4.8 4.8l-8.4 8.4a1.7 1.7 0 0 1-2.4-2.4l7.6-7.6"/>',
  ext: '<path d="M14 4h6v6M20 4l-9 9"/><path d="M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
  more: '<circle cx="5" cy="12" r="1.3"/><circle cx="12" cy="12" r="1.3"/><circle cx="19" cy="12" r="1.3"/>',
  play: '<path d="M8 5l11 7-11 7z"/>',
  copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M15 9V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v7a2 2 0 0 0 2 2h3"/>',
  paste: '<rect x="6" y="5" width="12" height="16" rx="2"/><path d="M9.5 5V3h5v4h-5z"/>',
  trash: '<path d="M4 7h16M9 7V4h6v3M6.5 7l1 13h9l1-13M10 11v5M14 11v5"/>',
  eye: '<path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z"/><circle cx="12" cy="12" r="2.6"/>',
  undo: '<path d="M5 9h9a5 5 0 0 1 0 10H8"/><path d="M9 5L5 9l4 4"/>',
  minus: '<path d="M5 12h14"/>',
  layers: '<path d="M12 3l9 4.5-9 4.5-9-4.5z"/><path d="M3 12l9 4.5 9-4.5M3 16.5L12 21l9-4.5"/>',
  list: '<path d="M9 6h11M9 12h11M9 18h11M4.5 6h.01M4.5 12h.01M4.5 18h.01"/>',
  image:
    '<rect x="3.5" y="5" width="17" height="14" rx="2"/><circle cx="8.5" cy="10" r="1.5"/><path d="M4 17l5-4 3.5 3 3-2.5 5 4"/>',
  splitR: '<rect x="3.5" y="5" width="17" height="14" rx="2"/><path d="M12 5v14"/>',
  splitD: '<rect x="3.5" y="5" width="17" height="14" rx="2"/><path d="M3.5 12h17"/>',
  comb: '<path d="M8 3l4 2.3v4.6L8 12.2 4 9.9V5.3zM16 3l4 2.3v4.6l-4 2.3-4-2.3V5.3zM12 12.2l0-2.3M12 9.9l4 2.3v4.5L12 19l-4-2.3v-4.5z"/>',
  grid: '<rect x="3.5" y="5" width="17" height="14" rx="2"/><path d="M12 5v14M3.5 12h17"/>',
  zoom: '<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/>',
  moveUp: '<path d="M12 20V4M6 10l6-6 6 6"/>',
  moveDown: '<path d="M12 4v16M6 14l6 6 6-6"/>',
  // the makers' own marks, one colour, only to say which program runs in a session (THIRD-PARTY-NOTICES.md)
  claude:
    '<path class="fm" d="m4.7144 15.9555 4.7174-2.6471.079-.2307-.079-.1275h-.2307l-.7893-.0486-2.6956-.0729-2.3375-.0971-2.2646-.1214-.5707-.1215-.5343-.7042.0546-.3522.4797-.3218.686.0608 1.5179.1032 2.2767.1578 1.6514.0972 2.4468.255h.3886l.0546-.1579-.1336-.0971-.1032-.0972L6.973 9.8356l-2.55-1.6879-1.3356-.9714-.7225-.4918-.3643-.4614-.1578-1.0078.6557-.7225.8803.0607.2246.0607.8925.686 1.9064 1.4754 2.4893 1.8336.3643.3035.1457-.1032.0182-.0728-.164-.2733-1.3539-2.4467-1.445-2.4893-.6435-1.032-.17-.6194c-.0607-.255-.1032-.4674-.1032-.7285L6.287.1335 6.6997 0l.9957.1336.419.3642.6192 1.4147 1.0018 2.2282 1.5543 3.0296.4553.8985.2429.8318.091.255h.1579v-.1457l.1275-1.706.2368-2.0947.2307-2.6957.0789-.7589.3764-.9107.7468-.4918.5828.2793.4797.686-.0668.4433-.2853 1.8517-.5586 2.9021-.3643 1.9429h.2125l.2429-.2429.9835-1.3053 1.6514-2.0643.7286-.8196.85-.9046.5464-.4311h1.0321l.759 1.1293-.34 1.1657-1.0625 1.3478-.8804 1.1414-1.2628 1.7-.7893 1.36.0729.1093.1882-.0183 2.8535-.607 1.5421-.2794 1.8396-.3157.8318.3886.091.3946-.3278.8075-1.967.4857-2.3072.4614-3.4364.8136-.0425.0304.0486.0607 1.5482.1457.6618.0364h1.621l3.0175.2247.7892.522.4736.6376-.079.4857-1.2142.6193-1.6393-.3886-3.825-.9107-1.3113-.3279h-.1822v.1093l1.0929 1.0686 2.0035 1.8092 2.5075 2.3314.1275.5768-.3218.4554-.34-.0486-2.2039-1.6575-.85-.7468-1.9246-1.621h-.1275v.17l.4432.6496 2.3436 3.5214.1214 1.0807-.17.3521-.6071.2125-.6679-.1214-1.3721-1.9246L14.38 17.959l-1.1414-1.9428-.1397.079-.674 7.2552-.3156.3703-.7286.2793-.6071-.4614-.3218-.7468.3218-1.4753.3886-1.9246.3157-1.53.2853-1.9004.17-.6314-.0121-.0425-.1397.0182-1.4328 1.9672-2.1796 2.9446-1.7243 1.8456-.4128.164-.7164-.3704.0667-.6618.4008-.5889 2.386-3.0357 1.4389-1.882.929-1.0868-.0062-.1579h-.0546l-6.3385 4.1164-1.1293.1457-.4857-.4554.0608-.7467.2307-.2429 1.9064-1.3114Z"/>',
  codex:
    '<path class="fm" d="M22.2819 9.8211a5.9847 5.9847 0 0 0-.5157-4.9108 6.0462 6.0462 0 0 0-6.5098-2.9A6.0651 6.0651 0 0 0 4.9807 4.1818a5.9847 5.9847 0 0 0-3.9977 2.9 6.0462 6.0462 0 0 0 .7427 7.0966 5.98 5.98 0 0 0 .511 4.9107 6.051 6.051 0 0 0 6.5146 2.9001A5.9847 5.9847 0 0 0 13.2599 24a6.0557 6.0557 0 0 0 5.7718-4.2058 5.9894 5.9894 0 0 0 3.9977-2.9001 6.0557 6.0557 0 0 0-.7475-7.0729zm-9.022 12.6081a4.4755 4.4755 0 0 1-2.8764-1.0408l.1419-.0804 4.7783-2.7582a.7948.7948 0 0 0 .3927-.6813v-6.7369l2.02 1.1686a.071.071 0 0 1 .038.052v5.5826a4.504 4.504 0 0 1-4.4945 4.4944zm-9.6607-4.1254a4.4708 4.4708 0 0 1-.5346-3.0137l.142.0852 4.783 2.7582a.7712.7712 0 0 0 .7806 0l5.8428-3.3685v2.3324a.0804.0804 0 0 1-.0332.0615L9.74 19.9502a4.4992 4.4992 0 0 1-6.1408-1.6464zM2.3408 7.8956a4.485 4.485 0 0 1 2.3655-1.9728V11.6a.7664.7664 0 0 0 .3879.6765l5.8144 3.3543-2.0201 1.1685a.0757.0757 0 0 1-.071 0l-4.8303-2.7865A4.504 4.504 0 0 1 2.3408 7.872zm16.5963 3.8558L13.1038 8.364 15.1192 7.2a.0757.0757 0 0 1 .071 0l4.8303 2.7913a4.4944 4.4944 0 0 1-.6765 8.1042v-5.6772a.79.79 0 0 0-.407-.667zm2.0107-3.0231l-.142-.0852-4.7735-2.7818a.7759.7759 0 0 0-.7854 0L9.409 9.2297V6.8974a.0662.0662 0 0 1 .0284-.0615l4.8303-2.7866a4.4992 4.4992 0 0 1 6.6802 4.66zM8.3065 12.863l-2.02-1.1638a.0804.0804 0 0 1-.038-.0567V6.0742a4.4992 4.4992 0 0 1 7.3757-3.4537l-.142.0805L8.704 5.459a.7948.7948 0 0 0-.3927.6813zm1.0976-2.3654l2.602-1.4998 2.6069 1.4998v2.9994l-2.5974 1.4997-2.6067-1.4997Z"/>',
  opencode: '<path class="fm" d="M22 24H2V0h20zM17 4.8H7v14.4h10z"/>',
};
const svg = n => '<svg viewBox="0 0 24 24">' + (P[n] || "") + "</svg>";
// the icon of a session: a machine, the agent that runs in it, or a plain shell
const sessIcon = t => {
  if (t.machine) return "machine";
  if (t.kind === "claude") return "claude";
  const a = (t.agentExe || "").replace(/\.exe$/i, "").toLowerCase();
  return a === "codex" || a === "opencode" ? a : a ? "agent" : "term";
};
$$("[data-i]").forEach(e => {
  e.innerHTML = svg(e.dataset.i);
});

// file and folder marks: a glyph in the colour of the language with a short label, drawn once per kind and kept
(function () {
  "use strict";
  const E = {
    js: ["JS", "#f1e05a"],
    mjs: ["JS", "#f1e05a"],
    cjs: ["JS", "#f1e05a"],
    jsx: ["JX", "#61dafb"],
    ts: ["TS", "#3b82d6"],
    mts: ["TS", "#3b82d6"],
    tsx: ["TX", "#3b82d6"],
    json: ["{}", "#cbcb41"],
    jsonl: ["{}", "#cbcb41"],
    md: ["MD", "#519aba"],
    markdown: ["MD", "#519aba"],
    mdx: ["MX", "#519aba"],
    html: ["<>", "#e44d26"],
    htm: ["<>", "#e44d26"],
    css: ["#", "#7b5cd6"],
    scss: ["SC", "#c6538c"],
    less: ["LS", "#1d365d"],
    py: ["PY", "#4b8bbe"],
    cs: ["C#", "#3aa655"],
    java: ["JV", "#d9822b"],
    go: ["GO", "#00add8"],
    rs: ["RS", "#dea584"],
    rb: ["RB", "#cc342d"],
    php: ["PH", "#8993be"],
    c: ["C", "#6a9fd8"],
    h: ["H", "#6a9fd8"],
    cpp: ["C+", "#6a9fd8"],
    sql: ["SQ", "#e38c00"],
    sh: [">_", "#89e051"],
    bash: [">_", "#89e051"],
    zsh: [">_", "#89e051"],
    ps1: [">_", "#4e9be0"],
    bat: [">_", "#89e051"],
    cmd: [">_", "#89e051"],
    yml: ["YM", "#e5484d"],
    yaml: ["YM", "#e5484d"],
    toml: ["TM", "#9c6b3f"],
    xml: ["XM", "#2f80c8"],
    ini: ["IN", "#9aa0a6"],
    env: ["EV", "#e6c229"],
    cfg: ["CF", "#9aa0a6"],
    conf: ["CF", "#9aa0a6"],
    txt: ["TXT", "#9aa0a6"],
    log: ["LOG", "#9aa0a6"],
    csv: ["CSV", "#3fa56a"],
    tsv: ["TSV", "#3fa56a"],
    pdf: ["PDF", "#e2574c"],
    zip: ["ZIP", "#c8b04a"],
    "7z": ["7Z", "#c8b04a"],
    rar: ["RAR", "#c8b04a"],
    gz: ["GZ", "#c8b04a"],
    lnk: ["LNK", "#9aa0a6"],
    exe: ["EXE", "#8a8fd8"],
    dll: ["DLL", "#8a8fd8"],
    msi: ["MSI", "#8a8fd8"],
    lock: ["LK", "#9aa0a6"],
    map: ["MAP", "#9aa0a6"],
    woff: ["Aa", "#9aa0a6"],
    woff2: ["Aa", "#9aa0a6"],
    ttf: ["Aa", "#9aa0a6"],
    otf: ["Aa", "#9aa0a6"],
    mp4: ["▶", "#c678dd"],
    mov: ["▶", "#c678dd"],
    webm: ["▶", "#c678dd"],
    mp3: ["♪", "#c678dd"],
    wav: ["♪", "#c678dd"],
  };
  const IMG = new Set(["png", "jpg", "jpeg", "gif", "webp", "bmp", "ico", "svg", "avif"]);
  const N = {
    "package.json": ["NP", "#e5484d"],
    "package-lock.json": ["LK", "#9aa0a6"],
    "pnpm-lock.yaml": ["LK", "#f2a93b"],
    "yarn.lock": ["LK", "#2c8ebb"],
    "tsconfig.json": ["TS", "#3b82d6"],
    "turbo.json": ["TB", "#ef4a81"],
    ".gitignore": ["GI", "#f05033"],
    ".gitattributes": ["GI", "#f05033"],
    ".env": ["EV", "#e6c229"],
    ".env.local": ["EV", "#e6c229"],
    ".env.example": ["EV", "#e6c229"],
    dockerfile: ["DK", "#2496ed"],
    "docker-compose.yml": ["DK", "#2496ed"],
    "readme.md": ["i", "#4fa3e0"],
    license: ["LI", "#e6c229"],
    "claude.md": ["CL", "#ff9a55"],
    ".eslintrc.json": ["ES", "#8080f2"],
    "eslint.config.js": ["ES", "#8080f2"],
    ".prettierrc": ["PR", "#56b3b4"],
    "next.config.js": ["NX", "#9aa0a6"],
    "next.config.mjs": ["NX", "#9aa0a6"],
    "tailwind.config.js": ["TW", "#38bdf8"],
    "playwright.config.ts": ["PW", "#45ba4b"],
  };
  const FOLDER = {
    node_modules: "#7aa63a",
    ".git": "#f05033",
    ".github": "#9aa0a6",
    src: "#4caf6a",
    app: "#4caf6a",
    apps: "#26a69a",
    packages: "#26a69a",
    lib: "#4caf6a",
    docs: "#42a5f5",
    doc: "#42a5f5",
    public: "#ab67d8",
    assets: "#ab67d8",
    images: "#ab67d8",
    img: "#ab67d8",
    scripts: "#e6c229",
    test: "#ef5a5a",
    tests: "#ef5a5a",
    __tests__: "#ef5a5a",
    e2e: "#ef5a5a",
    dist: "#8a8a8a",
    build: "#8a8a8a",
    ".next": "#8a8a8a",
    out: "#8a8a8a",
    ".vscode": "#3b9de8",
    ".claude": "#ff9a55",
    config: "#9aa0a6",
    components: "#e08a3c",
    styles: "#7b5cd6",
    api: "#4ba3c7",
    prisma: "#5a67d8",
  };
  const cache = {};
  const svgOf = (body, cls) => {
    const s = '<svg viewBox="0 0 16 16" class="' + cls + '">' + body + "</svg>";
    return s;
  };
  function fileSvg(label, color) {
    const k = "f" + label + color;
    if (cache[k]) return cache[k];
    const sz = label.length > 2 ? 4.6 : label.length > 1 ? 5.6 : 7;
    return (cache[k] = svgOf(
      '<path d="M3.2 1.4h6.1l3.5 3.5v9.7H3.2z" fill="' +
        color +
        '" fill-opacity=".16" stroke="' +
        color +
        '" stroke-width="1.1" stroke-linejoin="round"/><path d="M9.3 1.4v3.5h3.5" fill="none" stroke="' +
        color +
        '" stroke-width="1.1" stroke-linejoin="round"/><text x="8" y="12.3" text-anchor="middle" font-family="JetBrains Mono,monospace" font-weight="700" font-size="' +
        sz +
        '" fill="' +
        color +
        '" stroke="none">' +
        label.replace(/&/g, "&amp;").replace(/</g, "&lt;") +
        "</text>",
      "fic2",
    ));
  }
  function imgSvg() {
    const c = "#a074c4";
    return (
      cache.img ||
      (cache.img = svgOf(
        '<rect x="2" y="2.6" width="12" height="10.8" rx="1.6" fill="' +
          c +
          '" fill-opacity=".16" stroke="' +
          c +
          '" stroke-width="1.1"/><circle cx="5.7" cy="6" r="1.2" fill="' +
          c +
          '" stroke="none"/><path d="M2.6 12l3.4-3.6 2.4 2.4 2-2L13.4 12" fill="none" stroke="' +
          c +
          '" stroke-width="1.1" stroke-linejoin="round"/>',
        "fic2",
      ))
    );
  }
  function folderSvg(color, open) {
    const k = "d" + color + open;
    if (cache[k]) return cache[k];
    return (cache[k] = svgOf(
      open
        ? '<path d="M1.8 4.2c0-.6.5-1.1 1.1-1.1h3l1.3 1.5h5.9c.6 0 1.1.5 1.1 1.1v.9H3.6L1.8 12.6z" fill="' +
            color +
            '" fill-opacity=".28" stroke="' +
            color +
            '" stroke-width="1.1" stroke-linejoin="round"/><path d="M3.6 7.2h11.1l-2 5.8H1.8z" fill="' +
            color +
            '" fill-opacity=".5" stroke="' +
            color +
            '" stroke-width="1.1" stroke-linejoin="round"/>'
        : '<path d="M1.8 4.2c0-.6.5-1.1 1.1-1.1h3l1.3 1.5h5.9c.6 0 1.1.5 1.1 1.1v6.2c0 .6-.5 1.1-1.1 1.1H2.9c-.6 0-1.1-.5-1.1-1.1z" fill="' +
            color +
            '" fill-opacity=".3" stroke="' +
            color +
            '" stroke-width="1.1" stroke-linejoin="round"/>',
      "fic2",
    ));
  }
  function put(r, html) {
    const s = document.createElement("span");
    s.className = "fico";
    s.innerHTML = html;
    r.appendChild(s);
  }
  window.fileBadge = function (r, name) {
    const n = (name || "").toLowerCase(),
      ext = n.includes(".") ? n.split(".").pop() : "";
    if (N[n]) return put(r, fileSvg(N[n][0], N[n][1]));
    if (IMG.has(ext)) return put(r, imgSvg());
    if (E[ext]) return put(r, fileSvg(E[ext][0], E[ext][1]));
    if (n.startsWith(".env")) return put(r, fileSvg("EV", "#e6c229"));
    put(r, fileSvg(ext ? ext.slice(0, 3).toUpperCase() : "•", "#9aa0a6"));
  };
  window.folderBadge = function (r, name, open) {
    const c = FOLDER[(name || "").toLowerCase()] || "#6f9ccf";
    put(r, folderSvg(c, open));
  };
})();
