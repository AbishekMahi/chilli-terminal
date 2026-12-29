/* Background pictures that Chilli draws itself: nothing to download, nothing to store. Each is the same at every start,
   because its "random" numbers begin with a fixed seed. Loaded with web/wallpaper.js, only while one is in use. */
(function () {
  "use strict";
  const W = 1920,
    H = 1200;
  // small and repeatable (mulberry32)
  const random = seed => () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  const sky = (g, ...stops) => {
    const fill = g.createLinearGradient(0, 0, 0, H);
    stops.forEach(([at, colour]) => fill.addColorStop(at, colour));
    g.fillStyle = fill;
    g.fillRect(0, 0, W, H);
  };
  // rgb is "r,g,b"
  const glow = (g, x, y, r, rgb, strength) => {
    const fill = g.createRadialGradient(x, y, 0, x, y, r);
    fill.addColorStop(0, `rgba(${rgb},${strength})`);
    fill.addColorStop(0.5, `rgba(${rgb},${strength * 0.35})`);
    fill.addColorStop(1, `rgba(${rgb},0)`);
    g.fillStyle = fill;
    g.fillRect(x - r, y - r, r * 2, r * 2);
  };
  const stars = (g, r, count, below, rgb = "214,226,255") => {
    for (let i = 0; i < count; i++) {
      const size = 0.5 + r() ** 6 * 2.2;
      g.fillStyle = `rgba(${rgb},${0.25 + r() * 0.6})`;
      g.beginPath();
      g.arc(r() * W, r() * below, size, 0, 7);
      g.fill();
    }
  };
  // a ridge from several waves of different length
  const ridge = (g, r, base, height, colour, rough = 1) => {
    const waves = [1.3, 2.9, 6.1, 13, 29, 61].map((f, i) => [f, r() * 7, (height * rough ** i) / (i + 1) ** 1.35]);
    g.fillStyle = colour;
    g.beginPath();
    g.moveTo(0, H);
    for (let x = 0; x <= W; x += 4)
      g.lineTo(x, base + waves.reduce((y, [f, at, size]) => y + Math.sin((x / W) * f * 6.28 + at) * size, 0));
    g.lineTo(W, H);
    g.fill();
  };
  const add = (g, paint) => {
    g.save();
    g.globalCompositeOperation = "lighter";
    paint();
    g.restore();
  };

  const SCENES = {
    aurora: {
      name: "Northern lights",
      seed: 11,
      draw(g, r) {
        sky(g, [0, "#030b1c"], [0.7, "#072338"], [1, "#0a2c3c"]);
        stars(g, r, 420, H * 0.8);
        add(g, () => {
          for (const [rgb, base, size] of [
            ["40,210,150", 640, 420],
            ["50,140,220", 520, 380],
            ["150,70,210", 420, 330],
          ]) {
            const a = r() * 7,
              b = r() * 7;
            for (let x = 0; x < W; x += 5) {
              const u = x / W,
                y = base + Math.sin(u * 5 + a) * 90 + Math.sin(u * 13 + b) * 34,
                tall = size * (0.6 + 0.4 * Math.sin(u * 23 + b)),
                power = 0.2 * (0.55 + 0.45 * Math.sin(u * 7 + a)) * (0.8 + 0.2 * Math.sin(u * 160 + a));
              const fill = g.createLinearGradient(0, y - tall, 0, y + 50);
              fill.addColorStop(0, `rgba(${rgb},0)`);
              fill.addColorStop(0.8, `rgba(${rgb},${power * 1.6})`);
              fill.addColorStop(1, `rgba(${rgb},0)`);
              g.fillStyle = fill;
              g.fillRect(x, y - tall, 5, tall + 50);
            }
          }
        });
        ridge(g, r, 990, 70, "#04131f");
        ridge(g, r, 1090, 50, "#020a12");
      },
    },
    nebula: {
      name: "Deep space",
      seed: 5,
      draw(g, r) {
        sky(g, [0, "#07051a"], [1, "#0b0720"]);
        add(g, () => {
          // clouds along a slanted band
          for (let i = 0; i < 150; i++) {
            const u = r(),
              off = (r() + r() + r() - 1.5) * 420;
            const rgb = ["120,50,190", "50,80,200", "200,60,130", "40,130,180"][Math.floor(r() * 4)];
            glow(g, u * W, H * 0.85 - u * H * 0.7 + off, 90 + r() * 260, rgb, 0.045 + r() * 0.06);
          }
        });
        for (let i = 0; i < 45; i++) {
          const u = r();
          glow(g, u * W, H * 0.85 - u * H * 0.7 + (r() - 0.5) * 240, 50 + r() * 130, "6,4,20", 0.32);
        }
        stars(g, r, 900, H);
        add(g, () => {
          for (let i = 0; i < 9; i++) glow(g, r() * W, r() * H, 12 + r() * 22, "190,205,255", 0.7);
        });
      },
    },
    synthwave: {
      name: "Neon sunset",
      seed: 3,
      draw(g, r) {
        const far = H * 0.62;
        sky(g, [0, "#0c0524"], [0.35, "#2c0d52"], [0.62, "#8c1f66"], [0.621, "#0b041c"], [1, "#16062e"]);
        stars(g, r, 260, far * 0.6);
        glow(g, W / 2, far - 120, 620, "255,70,140", 0.4);
        g.save();
        g.beginPath();
        g.arc(W / 2, far - 110, 250, 0, 7);
        g.clip();
        const sun = g.createLinearGradient(0, far - 360, 0, far);
        sun.addColorStop(0, "#f5b04a");
        sun.addColorStop(0.55, "#ee4f7f");
        sun.addColorStop(1, "#a52a9a");
        g.fillStyle = sun;
        g.fillRect(0, 0, W, far);
        g.fillStyle = "#5a1660";
        for (let i = 0; i < 7; i++) g.fillRect(0, far - 170 + i * 26, W, 3 + i * 2);
        g.restore();
        g.save();
        g.beginPath();
        g.rect(0, 0, W, far);
        g.clip();
        ridge(g, r, far - 14, 46, "#1a0836", 1.15);
        g.restore();
        g.fillStyle = "#0e0524";
        g.fillRect(0, far, W, H - far);
        g.strokeStyle = "rgba(225,60,190,.6)";
        g.lineWidth = 2;
        g.beginPath();
        for (let i = -40; i <= 40; i++) {
          g.moveTo(W / 2 + i * 26, far);
          g.lineTo(W / 2 + i * 260, H);
        }
        for (let i = 0; i < 15; i++) {
          const y = far + (H - far) * (i / 14) ** 2.2;
          g.moveTo(0, y);
          g.lineTo(W, y);
        }
        g.stroke();
        glow(g, W / 2, far, 700, "255,80,180", 0.22);
      },
    },
    city: {
      name: "City at night",
      seed: 21,
      draw(g, r) {
        sky(g, [0, "#050a1c"], [0.55, "#14204a"], [0.85, "#3a2a5c"], [1, "#0a0a1c"]);
        stars(g, r, 170, H * 0.45);
        glow(g, W * 0.76, 250, 330, "150,170,230", 0.28);
        g.fillStyle = "#c3cbe6";
        g.beginPath();
        g.arc(W * 0.76, 250, 58, 0, 7);
        g.fill();
        [
          ["#18224a", 620, 260, 0.16],
          ["#0f1734", 740, 280, 0.32],
          ["#070b1c", 900, 220, 0.42],
        ].forEach(([colour, top, spread, lit], row) => {
          for (let x = -30; x < W;) {
            const wide = 60 + Math.floor(r() * 90),
              y = top + r() * spread;
            g.fillStyle = colour;
            g.fillRect(x, y, wide, H - y);
            if (r() < 0.25) g.fillRect(x + wide / 2 - 2, y - 60, 4, 60);
            const step = 11 + row * 3;
            for (let wy = y + 14; wy < H - 10; wy += step * 1.5)
              for (let wx = x + 9; wx < x + wide - 10; wx += step)
                if (r() < lit) {
                  g.fillStyle = `rgba(${["255,196,110", "255,170,90", "130,190,240"][Math.floor(r() ** 1.6 * 3)]},${0.25 + r() * 0.5})`;
                  g.fillRect(wx, wy, step * 0.45, step * 0.62);
                }
            x += wide + (r() < 0.3 ? 10 : 0);
          }
          glow(g, W * r(), H, 800, "120,70,170", 0.12);
        });
      },
    },
    mountains: {
      name: "Misty mountains",
      seed: 8,
      draw(g, r) {
        sky(g, [0, "#0e2233"], [0.45, "#2d5560"], [0.7, "#6d7f70"], [1, "#20383c"]);
        glow(g, W * 0.3, 520, 520, "235,190,130", 0.42);
        [
          [560, 120, "#3d626a"],
          [680, 110, "#2c4e58"],
          [800, 95, "#1e3b46"],
          [920, 80, "#122a34"],
          [1050, 60, "#081a22"],
        ].forEach(([y, size, colour]) => {
          ridge(g, r, y, size, colour);
          const mist = g.createLinearGradient(0, y, 0, y + 200);
          mist.addColorStop(0, "rgba(150,180,175,0)");
          mist.addColorStop(1, "rgba(150,180,175,.13)");
          g.fillStyle = mist;
          g.fillRect(0, y, W, 200);
        });
      },
    },
    ocean: {
      name: "Moon over the sea",
      seed: 14,
      draw(g, r) {
        const far = H * 0.55;
        sky(g, [0, "#04101f"], [0.55, "#12405a"], [0.551, "#08283c"], [1, "#020c16"]);
        stars(g, r, 260, far * 0.8);
        glow(g, W * 0.62, far - 230, 480, "150,205,225", 0.36);
        g.fillStyle = "#cfe0e4";
        g.beginPath();
        g.arc(W * 0.62, far - 230, 74, 0, 7);
        g.fill();
        // the moon in the water: short strokes, wider towards the viewer
        for (let i = 0; i < 900; i++) {
          const u = r(),
            y = far + u ** 1.5 * (H - far),
            wide = 60 + u * 330;
          g.fillStyle = `rgba(165,215,228,${(0.4 - u * 0.28) * r()})`;
          g.fillRect(W * 0.62 + (r() + r() - 1) * wide, y, 14 + u * 70, 1 + u * 3);
        }
        for (let i = 0; i < 500; i++) {
          const u = r();
          g.fillStyle = `rgba(70,140,165,${0.16 * r()})`;
          g.fillRect(r() * W, far + u ** 1.5 * (H - far), 30 + u * 160, 1 + u * 2);
        }
      },
    },
    embers: {
      name: "Glowing embers",
      seed: 17,
      draw(g, r) {
        sky(g, [0, "#0d0504"], [0.6, "#260b06"], [1, "#5a1808"]);
        add(g, () => {
          for (let i = 0; i < 16; i++) glow(g, r() * W, H + 60 - r() * 160, 220 + r() * 300, "230,75,20", 0.13);
          for (let i = 0; i < 260; i++) {
            const up = r() ** 1.7,
              x = r() * W,
              y = H - up * H,
              size = 1 + r() ** 3 * 5;
            glow(g, x, y, size * 6, "255,110,35", 0.4 * (1 - up * 0.6));
            g.fillStyle = `rgba(255,190,110,${0.75 * (1 - up * 0.7)})`;
            g.beginPath();
            g.ellipse(x, y, size * 0.6, size, r() * 3, 0, 7);
            g.fill();
          }
        });
      },
    },
    rain: {
      name: "Rain on the window",
      seed: 29,
      draw(g, r) {
        sky(g, [0, "#08121c"], [0.6, "#122534"], [1, "#0a1620"]);
        add(g, () => {
          // lights of the street, out of focus
          for (let i = 0; i < 60; i++) {
            const size = 26 + r() * 74,
              x = r() * W,
              y = H * 0.35 + r() * H * 0.6;
            const rgb = ["255,150,60", "255,80,70", "80,170,230", "120,220,180"][Math.floor(r() ** 1.5 * 4)];
            g.fillStyle = `rgba(${rgb},${0.05 + r() * 0.12})`;
            g.beginPath();
            g.arc(x, y, size, 0, 7);
            g.fill();
            g.strokeStyle = `rgba(${rgb},.1)`;
            g.stroke();
          }
        });
        for (let i = 0; i < 700; i++) {
          const x = r() * W,
            y = r() * H,
            size = 1 + r() ** 4 * 8;
          g.fillStyle = `rgba(170,205,225,${0.1 + r() * 0.18})`;
          g.beginPath();
          g.ellipse(x, y, size, size * 1.15, 0, 0, 7);
          g.fill();
          if (size > 4.5) {
            const trail = g.createLinearGradient(0, y - 190, 0, y);
            trail.addColorStop(0, "rgba(170,205,225,0)");
            trail.addColorStop(1, "rgba(170,205,225,.14)");
            g.fillStyle = trail;
            g.fillRect(x - size * 0.6, y - 190, size * 1.2, 190);
          }
        }
      },
    },
    dawn: {
      name: "Soft morning",
      light: true,
      seed: 33,
      draw(g, r) {
        sky(g, [0, "#c3d8ec"], [0.45, "#f3dfd6"], [0.75, "#fbe6c8"], [1, "#e8d9cf"]);
        glow(g, W * 0.7, 560, 520, "255,244,214", 0.9);
        [
          [720, 90, "#d8cdd3"],
          [840, 80, "#c5bfcb"],
          [960, 65, "#afb1c1"],
          [1080, 45, "#98a2b4"],
        ].forEach(([y, size, colour]) => ridge(g, r, y, size, colour));
      },
    },
  };

  window.Scenes = {
    names: () => Object.keys(SCENES),
    title: id => (Object.hasOwn(SCENES, id) ? SCENES[id].name : ""),
    // a canvas with the picture, or null for a name that is not known
    draw(id, width = W) {
      if (!Object.hasOwn(SCENES, id)) return null;
      const canvas = document.createElement("canvas");
      canvas.width = width;
      canvas.height = Math.round((width * H) / W);
      const g = canvas.getContext("2d");
      g.scale(width / W, width / W);
      SCENES[id].draw(g, random(SCENES[id].seed));
      return canvas;
    },
  };
})();
