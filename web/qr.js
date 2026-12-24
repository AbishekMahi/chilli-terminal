// A small QR Code encoder (byte mode, error correction level M, versions 1 to 10, up to 213 bytes) for the phone's address.
// It follows ISO/IEC 18004; the structure (function patterns, block interleave, Reed-Solomon over GF(256)/0x11D, mask penalty)
// follows Project Nayuki's QR Code generator (MIT licence, see THIRD-PARTY-NOTICES.md).
// ChilliQR.encode(text) -> {size, dark(x,y)}; ChilliQR.draw(canvas, text, scale).
(function () {
  "use strict";
  const VERSION_MAX = 10;
  const QUIET_ZONE = 4; // white modules around the code, required by the standard
  // level M, by version: error correction codewords per block, and number of blocks
  const ECC = [-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26],
    BLOCKS = [-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5];
  const rawModules = v => {
    let r = (16 * v + 128) * v + 64;
    if (v >= 2) {
      const n = Math.floor(v / 7) + 2;
      r -= (25 * n - 10) * n - 55;
      if (v >= 7) r -= 36;
    }
    return r;
  };
  const dataCodewords = v => Math.floor(rawModules(v) / 8) - ECC[v] * BLOCKS[v];
  const mul = (x, y) => {
    let z = 0;
    for (let i = 7; i >= 0; i--) {
      z = (z << 1) ^ ((z >>> 7) * 0x11d);
      z ^= ((y >>> i) & 1) * x;
    }
    return z & 255;
  };
  function divisor(d) {
    const r = new Array(d).fill(0);
    r[d - 1] = 1;
    let root = 1;
    for (let i = 0; i < d; i++) {
      for (let j = 0; j < d; j++) {
        r[j] = mul(r[j], root);
        if (j + 1 < d) r[j] ^= r[j + 1];
      }
      root = mul(root, 2);
    }
    return r;
  }
  function remainder(data, div) {
    const r = new Array(div.length).fill(0);
    for (const b of data) {
      const f = b ^ r.shift();
      r.push(0);
      for (let i = 0; i < div.length; i++) r[i] ^= mul(div[i], f);
    }
    return r;
  }
  function align(v, size) {
    if (v === 1) return [];
    const n = Math.floor(v / 7) + 2,
      step = Math.ceil((v * 4 + 4) / (n * 2 - 2)) * 2;
    const r = [6];
    for (let p = size - 7; r.length < n; p -= step) r.splice(1, 0, p);
    return r;
  }
  function encode(text) {
    const bytes = Array.from(new TextEncoder().encode(String(text)));
    let v = 1;
    for (; v <= VERSION_MAX; v++) if (4 + (v < 10 ? 8 : 16) + bytes.length * 8 <= dataCodewords(v) * 8) break;
    if (v > VERSION_MAX) throw new Error("too long for a small QR code");
    const bits = [];
    const put = (val, n) => {
      for (let i = n - 1; i >= 0; i--) bits.push((val >>> i) & 1);
    };
    put(4, 4);
    put(bytes.length, v < 10 ? 8 : 16);
    for (const b of bytes) put(b, 8);
    const cap = dataCodewords(v) * 8;
    put(0, Math.min(4, cap - bits.length));
    put(0, (8 - (bits.length % 8)) % 8);
    for (let p = 0xec; bits.length < cap; p ^= 0xec ^ 0x11) put(p, 8);
    const data = [];
    for (let i = 0; i < bits.length; i += 8) {
      let b = 0;
      for (let j = 0; j < 8; j++) b = (b << 1) | bits[i + j];
      data.push(b);
    }
    // blocks + interleave
    const nb = BLOCKS[v],
      ec = ECC[v],
      raw = Math.floor(rawModules(v) / 8),
      nShort = nb - (raw % nb),
      shortLen = Math.floor(raw / nb),
      div = divisor(ec);
    const blocks = [];
    for (let i = 0, k = 0; i < nb; i++) {
      const dat = data.slice(k, k + shortLen - ec + (i < nShort ? 0 : 1));
      k += dat.length;
      const e = remainder(dat, div);
      if (i < nShort) dat.push(0);
      blocks.push(dat.concat(e));
    }
    const all = [];
    for (let i = 0; i < blocks[0].length; i++)
      blocks.forEach((b, j) => {
        if (i !== shortLen - ec || j >= nShort) all.push(b[i]);
      });
    // modules
    const size = v * 4 + 17,
      m = [],
      fn = [];
    for (let y = 0; y < size; y++) {
      m.push(new Array(size).fill(false));
      fn.push(new Array(size).fill(false));
    }
    const set = (x, y, d) => {
      m[y][x] = d;
      fn[y][x] = true;
    };
    for (let i = 0; i < size; i++) {
      set(6, i, i % 2 === 0);
      set(i, 6, i % 2 === 0);
    }
    for (const [cx, cy] of [
      [3, 3],
      [size - 4, 3],
      [3, size - 4],
    ])
      for (let dy = -4; dy <= 4; dy++)
        for (let dx = -4; dx <= 4; dx++) {
          const d = Math.max(Math.abs(dx), Math.abs(dy)),
            x = cx + dx,
            y = cy + dy;
          if (x >= 0 && x < size && y >= 0 && y < size) set(x, y, d !== 2 && d !== 4);
        }
    const ap = align(v, size);
    for (let i = 0; i < ap.length; i++)
      for (let j = 0; j < ap.length; j++) {
        if ((i === 0 && j === 0) || (i === 0 && j === ap.length - 1) || (i === ap.length - 1 && j === 0)) continue;
        for (let dy = -2; dy <= 2; dy++)
          for (let dx = -2; dx <= 2; dx++) set(ap[i] + dx, ap[j] + dy, Math.max(Math.abs(dx), Math.abs(dy)) !== 1);
      }
    const format = mask => {
      const d = mask; // level M is 0 in the two bits above the mask
      let r = d;
      for (let i = 0; i < 10; i++) r = (r << 1) ^ ((r >>> 9) * 0x537);
      const b = ((d << 10) | r) ^ 0x5412,
        g = i => ((b >>> i) & 1) === 1;
      for (let i = 0; i <= 5; i++) set(8, i, g(i));
      set(8, 7, g(6));
      set(8, 8, g(7));
      set(7, 8, g(8));
      for (let i = 9; i < 15; i++) set(14 - i, 8, g(i));
      for (let i = 0; i < 8; i++) set(size - 1 - i, 8, g(i));
      for (let i = 8; i < 15; i++) set(8, size - 15 + i, g(i));
      set(8, size - 8, true);
    };
    format(0);
    if (v >= 7) {
      let r = v;
      for (let i = 0; i < 12; i++) r = (r << 1) ^ ((r >>> 11) * 0x1f25);
      const b = (v << 12) | r;
      for (let i = 0; i < 18; i++) {
        const d = ((b >>> i) & 1) === 1,
          a = size - 11 + (i % 3),
          c = Math.floor(i / 3);
        set(a, c, d);
        set(c, a, d);
      }
    }
    let i = 0;
    for (let right = size - 1; right >= 1; right -= 2) {
      if (right === 6) right = 5;
      for (let vert = 0; vert < size; vert++)
        for (let j = 0; j < 2; j++) {
          const x = right - j,
            up = ((right + 1) & 2) === 0,
            y = up ? size - 1 - vert : vert;
          if (!fn[y][x] && i < all.length * 8) {
            m[y][x] = ((all[i >>> 3] >>> (7 - (i & 7))) & 1) === 1;
            i++;
          }
        }
    }
    const cond = [
      (x, y) => (x + y) % 2 === 0,
      (x, y) => y % 2 === 0,
      (x, y) => x % 3 === 0,
      (x, y) => (x + y) % 3 === 0,
      (x, y) => (Math.floor(x / 3) + Math.floor(y / 2)) % 2 === 0,
      (x, y) => ((x * y) % 2) + ((x * y) % 3) === 0,
      (x, y) => (((x * y) % 2) + ((x * y) % 3)) % 2 === 0,
      (x, y) => (((x + y) % 2) + ((x * y) % 3)) % 2 === 0,
    ];
    const apply = k => {
      for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) if (!fn[y][x] && cond[k](x, y)) m[y][x] = !m[y][x];
    };
    const penalty = () => {
      let p = 0,
        dark = 0;
      for (let a = 0; a < 2; a++)
        for (let y = 0; y < size; y++) {
          let run = 1;
          for (let x = 1; x <= size; x++) {
            const c = x < size && (a ? m[x][y] : m[y][x]) === (a ? m[x - 1][y] : m[y][x - 1]);
            if (c) run++;
            else {
              if (run >= 5) p += run - 2;
              run = 1;
            }
          }
        }
      for (let y = 0; y + 1 < size; y++)
        for (let x = 0; x + 1 < size; x++) {
          const c = m[y][x];
          if (c === m[y][x + 1] && c === m[y + 1][x] && c === m[y + 1][x + 1]) p += 3;
        }
      for (const r of m) for (const c of r) if (c) dark++;
      p += 10 * (Math.ceil(Math.abs(dark * 20 - size * size * 10) / (size * size)) - 1);
      return p;
    };
    let best = 0,
      bp = Infinity;
    for (let k = 0; k < 8; k++) {
      apply(k);
      format(k);
      const p = penalty();
      if (p < bp) {
        bp = p;
        best = k;
      }
      apply(k);
    }
    apply(best);
    format(best);
    return { size, version: v, mask: best, dark: (x, y) => x >= 0 && y >= 0 && x < size && y < size && m[y][x] };
  }
  function draw(canvas, text, scale) {
    const q = encode(text),
      s = scale || 4;
    canvas.width = canvas.height = (q.size + QUIET_ZONE * 2) * s;
    const g = canvas.getContext("2d");
    g.fillStyle = "#fff";
    g.fillRect(0, 0, canvas.width, canvas.height);
    g.fillStyle = "#000";
    for (let y = 0; y < q.size; y++)
      for (let x = 0; x < q.size; x++) if (q.dark(x, y)) g.fillRect((x + QUIET_ZONE) * s, (y + QUIET_ZONE) * s, s, s);
    return q;
  }
  window.ChilliQR = { encode, draw };
})();
