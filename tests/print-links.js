// prints the links tests/test-links-ui.js clicks: node print-links.js <site> [mouse]   (mouse: also turn mouse reporting on and wait)
const site = process.argv[2],
  E = "\x1b",
  osc = (u, t) => `${E}]8;;${u}${E}\\${t}${E}]8;;${E}\\`;
const L = [
  ["plainweb", "https://example.com/plain?a=1"],
  ["plainlocal", site + "/iframe?mark=PLAIN"],
  ["oscweb", osc("https://example.com/osc?b=2", "Weekly report")],
  ["osclocal", osc(site + "/iframe?mark=OSC", "Dev server")],
  ["oscspoof", osc("https://evil.example/login", "https://bank.example/login")],
  ["oscjs", osc("javascript:alert(1)", "Run it")],
  ["oscuser", osc("http://localhost@evil.example/", "Local site")],
  ["oscmail", osc("mailto:a@example.com", "Write us")],
  ["oscfile", osc("file:///" + __filename.replace(/\\/g, "/"), "this script")],
  ["plainuser", "http://localhost@evil.example/x"],
];
if (process.argv[3] === "mouse") process.stdout.write(E + "[?1000h" + E + "[?1006h");
process.stdout.write(E + "[2J" + E + "[H" + L.map(([k, s]) => `<${k}> ${s}`).join("\r\n") + "\r\nREADY\r\n");
if (process.argv[3] === "mouse") {
  process.stdin.setRawMode && process.stdin.setRawMode(true);
  process.stdin.on("data", d => {
    if (String(d).includes("q")) {
      process.stdout.write(E + "[?1000l" + E + "[?1006l");
      process.exit(0);
    }
  });
}
