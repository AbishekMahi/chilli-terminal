// The user's background picture, a layer over the terminals: the text below is drawn as always (no see-through terminal,
// which would make letters thinner). The window keeps the file (app/Wallpaper.cs); how strong it may be so that text stays
// readable is worked out in web/style-data.js from the worst pixel of the picture.
(function () {
  "use strict";
  const MAX_WIDTH = 2560,
    SAMPLE = 96; // pixels a side that are looked at for the brightest and darkest
  let picture = "", // the picture as a data: address, scaled down
    extremes = null,
    shown = 0,
    layer = null;
  const settings = () => {
    const v = store.get("wall", null) || {};
    const within = (n, min, max, or) => (typeof n === "number" && n >= min && n <= max ? n : or);
    return { on: v.on === true, strength: within(v.strength, 0.05, 0.6, 0.3), blur: within(v.blur, 0, 20, 0) };
  };
  const hex = channels => "#" + channels.map(n => n.toString(16).padStart(2, "0")).join("");

  // smaller for the screen, and the brightest and darkest of each colour in it
  function take(image) {
    const scale = Math.min(1, MAX_WIDTH / image.naturalWidth),
      canvas = document.createElement("canvas");
    canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
    canvas.getContext("2d").drawImage(image, 0, 0, canvas.width, canvas.height);
    picture = canvas.toDataURL("image/jpeg", 0.92);
    const small = document.createElement("canvas");
    small.width = small.height = SAMPLE;
    const g = small.getContext("2d", { willReadFrequently: true });
    g.drawImage(canvas, 0, 0, SAMPLE, SAMPLE);
    const data = g.getImageData(0, 0, SAMPLE, SAMPLE).data,
      high = [0, 0, 0],
      low = [255, 255, 255];
    for (let i = 0; i < data.length; i += 4)
      for (let c = 0; c < 3; c++) {
        high[c] = Math.max(high[c], data[i + c]);
        low[c] = Math.min(low[c], data[i + c]);
      }
    extremes = { bright: hex(high), dark: hex(low) };
  }

  function draw() {
    const s = settings();
    if (!s.on || !picture) {
      if (layer) layer.remove();
      layer = null;
      shown = 0;
      return;
    }
    if (!layer) {
      layer = document.createElement("div");
      layer.id = "wall";
      layer.setAttribute("aria-hidden", "true");
      layer.append(document.createElement("div"));
      layer.firstChild.style.backgroundImage = `url("${picture}")`;
      termsEl.append(layer);
    }
    const light = document.body.classList.contains("light"),
      pixel = light ? extremes.dark : extremes.bright;
    // the weakest wins among the theme in use and those of folders and launchers on screen
    const themes = [theme(), ...tabs.filter(t => t.look).map(t => t.term.options.theme)];
    shown = Math.min(
      ...themes.map(t => StyleData.pictureStrength(StyleData.completeTheme(t) || theme(), pixel, !light, s.strength)),
    );
    layer.style.opacity = String(shown);
    layer.style.mixBlendMode = light ? "multiply" : "screen";
    layer.firstChild.style.filter = s.blur ? `blur(${s.blur}px)` : "";
    layer.firstChild.style.inset = -2 * s.blur + "px";
  }

  function arrived(o) {
    if (o.error) return toast(o.error, "err");
    if (!o.data) {
      // the copy is gone or is no picture any more
      store.set("wall", { ...settings(), on: false });
      picture = "";
      return draw();
    }
    const image = new Image();
    image.onload = () => {
      take(image);
      store.set("wall", { ...settings(), on: true });
      if (layer) layer.remove();
      layer = null;
      draw();
      window.settingsRefresh && settingsRefresh();
    };
    image.onerror = () => toast("That picture could not be shown. Choose another one.", "err");
    image.src = o.data;
  }

  window.Wallpaper = {
    settings,
    shown: () => shown,
    set(values) {
      store.set("wall", { ...settings(), ...values });
      draw();
    },
    remove() {
      store.set("wall", { ...settings(), on: false });
      picture = "";
      draw();
      J({ t: "wallDrop" });
    },
  };

  const style = document.createElement("style");
  style.textContent =
    "#wall{position:absolute;inset:0;overflow:hidden;pointer-events:none;z-index:2}" +
    "#wall>div{position:absolute;inset:0;background-position:center;background-size:cover}";
  document.head.append(style);
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "wall") return arrived(o);
    return route0.apply(this, arguments);
  };
  const apply0 = window.applyConfig;
  window.applyConfig = function () {
    const r = apply0.apply(this, arguments);
    draw();
    return r;
  };
  if (settings().on) J({ t: "wallLoad" });
})();
