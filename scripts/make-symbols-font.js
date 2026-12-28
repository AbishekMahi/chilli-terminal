// Packs a TrueType font as WOFF2 with Node's own Brotli, so no font tool and no package is needed. No table is changed
// (WOFF2's "null transform"): the font that is read back is the one that went in.
// web/lib/ui/nerd-symbols.woff2 was made with it from SymbolsNerdFontMono-Regular.ttf (see THIRD-PARTY-NOTICES.md):
//   node scripts/make-symbols-font.js <SymbolsNerdFontMono-Regular.ttf> web/lib/ui/nerd-symbols.woff2
"use strict";
const fs = require("fs"),
  zlib = require("zlib");

const [from, to] = process.argv.slice(2);
if (!from || !to) {
  console.log("use: node scripts/make-symbols-font.js <in.ttf> <out.woff2>");
  process.exit(2);
}
const font = fs.readFileSync(from);
const tables = [];
for (let i = 0; i < font.readUInt16BE(4); i++) {
  const at = 12 + i * 16,
    start = font.readUInt32BE(at + 8);
  tables.push({ tag: font.subarray(at, at + 4), data: font.subarray(start, start + font.readUInt32BE(at + 12)) });
}
// a number as WOFF2 writes it: seven bits in each byte, the highest one says that more follows
const base128 = n => {
  const bytes = [n & 127];
  while ((n >>>= 7)) bytes.unshift((n & 127) | 128);
  return bytes;
};
const directory = Buffer.concat(
  tables.map(t => {
    const tag = t.tag.toString("latin1");
    // 63 = the tag follows; glyf and loca need "version 3" to say that they are stored as they are
    const flags = 63 | (tag === "glyf" || tag === "loca" ? 0xc0 : 0);
    return Buffer.concat([Buffer.from([flags]), t.tag, Buffer.from(base128(t.data.length))]);
  }),
);
const all = Buffer.concat(tables.map(t => t.data));
const packed = zlib.brotliCompressSync(all, {
  params: {
    [zlib.constants.BROTLI_PARAM_MODE]: zlib.constants.BROTLI_MODE_FONT,
    [zlib.constants.BROTLI_PARAM_QUALITY]: zlib.constants.BROTLI_MAX_QUALITY,
    [zlib.constants.BROTLI_PARAM_SIZE_HINT]: all.length,
  },
});
const head = Buffer.alloc(48),
  length = (head.length + directory.length + packed.length + 3) & ~3;
head.write("wOF2", 0, "latin1");
font.copy(head, 4, 0, 4); // the kind of font
head.writeUInt32BE(length, 8);
head.writeUInt16BE(tables.length, 12);
head.writeUInt32BE(
  tables.reduce((n, t) => n + ((t.data.length + 3) & ~3), 12 + 16 * tables.length),
  16,
);
head.writeUInt32BE(packed.length, 20);
head.writeUInt16BE(1, 24);
const out = Buffer.alloc(length);
Buffer.concat([head, directory, packed]).copy(out);
fs.writeFileSync(to, out);
console.log(to + ": " + font.length + " -> " + out.length + " bytes");
