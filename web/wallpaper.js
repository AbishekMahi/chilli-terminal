// The background picture, the user's own or one that Chilli draws (web/scenes.js): a layer over the terminals: the text below is drawn as always (no see-through terminal,
// which would make letters thinner). The window keeps the file (app/Wallpaper.cs); how strong it may be so that text stays
// readable is worked out in web/style-data.js from the worst pixel of the picture.
(function () {
  "use strict";
  const MAX_WIDTH = 2560,
    SAMPLE = 96; // pixels a side that are looked at for the brightest and darkest
  let picture = "", // the picture as a data: address, scaled down
    source = null, // the same as a canvas, to blur from
    blurred = { px: 0, url: "" },
    extremes = null,
    shown = 0,
    layer = null,
    have = "", // what is in `picture`: "own" or the name of a scene
    asked = false; // the window was asked for the user's own picture
  const scene = () => (Scenes.title(CFG.scene) ? CFG.scene : "");
  const place = () => (scene() ? "scenery" : "wall");
  const settings = () => {
    const drawn = scene(),
      v = store.get(place(), null) || {};
    const within = (n, min, max, or) => (typeof n === "number" && n >= min && n <= max ? n : or);
    return {
      on: !!drawn || v.on === true,
      scene: drawn,
      strength: within(v.strength, 0.05, 0.6, drawn ? 0.6 : 0.3),
      blur: within(v.blur, 0, 20, 0),
    };
  };
  const hex = channels => "#" + channels.map(n => n.toString(16).padStart(2, "0")).join("");

  // smaller for the screen, and the brightest and darkest of each colour in it
  function take(image, width, height, what) {
    const scale = Math.min(1, MAX_WIDTH / width),
      canvas = scaled(image, width * scale, height * scale);
    have = what;
    picture = canvas.toDataURL("image/jpeg", 0.92);
    source = canvas;
    blurred = { px: 0, url: "" };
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

  const scaled = (from, width, height) => {
    const canvas = document.createElement("canvas");
    canvas.width = Math.max(1, Math.round(width));
    canvas.height = Math.max(1, Math.round(height));
    const g = canvas.getContext("2d");
    g.imageSmoothingQuality = "high";
    g.drawImage(from, 0, 0, canvas.width, canvas.height);
    return canvas;
  };
  // Blurred once, by shrinking and growing in halves: a CSS blur is worked out again for every frame and halves the speed
  // while a lot is printed.
  function soft(px) {
    if (!px) return picture;
    if (blurred.px !== px) {
      const small = source.width / (1 + px * 0.8);
      let c = source;
      while (c.width > 1 && c.width / 2 > small) c = scaled(c, c.width / 2, c.height / 2);
      c = scaled(c, small, (small * source.height) / source.width);
      while (c.width * 2 < source.width / 2) c = scaled(c, c.width * 2, c.height * 2);
      blurred = { px, url: scaled(c, source.width / 2, source.height / 2).toDataURL("image/jpeg", 0.92) };
    }
    return blurred.url;
  }

  function draw() {
    const s = settings();
    if (s.scene && have !== s.scene) {
      const canvas = Scenes.draw(s.scene);
      take(canvas, canvas.width, canvas.height, s.scene);
    } else if (s.on && !s.scene && have !== "own") {
      picture = have = "";
      if (!asked) J({ t: "wallLoad" });
      asked = true;
    }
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
    const image = `url("${soft(s.blur)}")`;
    if (layer.firstChild.style.backgroundImage !== image) layer.firstChild.style.backgroundImage = image;
  }

  function arrived(o) {
    const mine = asked && !o.picked;
    asked = false;
    if (o.error) return toast(o.error, "err");
    if (mine && scene()) return; // another one was chosen meanwhile
    if (!o.data) {
      // the copy is gone or is no picture any more
      store.set("wall", { ...settings(), on: false, kept: false });
      picture = have = "";
      return draw();
    }
    const image = new Image();
    image.onload = () => {
      if (scene()) setScene(""); // the user picked a picture of their own
      take(image, image.naturalWidth, image.naturalHeight, "own");
      store.set("wall", { ...(store.get("wall", null) || {}), on: true, before: !!o.before });
      if (layer) layer.remove();
      layer = null;
      draw();
      window.settingsRefresh && settingsRefresh();
    };
    image.onerror = () => toast("That picture could not be shown. Choose another one.", "err");
    image.src = o.data;
  }

  function setScene(id) {
    const p = prefsStore.get();
    if (id) p.scene = id;
    else delete p.scene;
    prefsStore.set(p);
  }
  // "" = none, "own" = the user's picture, else a scene
  function choose(id) {
    const v = store.get("wall", null) || {};
    if (!Scenes.title(id)) store.set("wall", { ...v, on: id === "own", kept: v.on === true || !!v.kept });
    setScene(Scenes.title(id) ? id : "");
    draw();
  }
  window.Wallpaper = {
    settings,
    choose,
    chosen: () => scene() || (settings().on ? "own" : ""),
    // is there a picture of the user to go back to?
    hasOwn: () => (v => !!v && (v.on === true || !!v.kept))(store.get("wall", null)),
    hasBefore: () => !!(store.get("wall", null) || {}).before,
    back: () => J({ t: "wallBack" }),
    shown: () => shown,
    set(values) {
      const { on, strength, blur } = { ...settings(), ...values };
      store.set(place(), { ...(store.get(place(), null) || {}), strength, blur, ...(scene() ? {} : { on }) });
      draw();
    },
    remove() {
      if (scene()) return choose("");
      store.set("wall", { ...settings(), on: false, kept: false, before: false });
      picture = have = "";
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
  // the sessions come first when Chilli starts
  if (settings().on) setTimeout(draw, scene() ? 200 : 0);
})();
