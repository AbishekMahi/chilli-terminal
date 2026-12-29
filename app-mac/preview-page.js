// What an agent sees and does in the preview of a Mac. The window (MacPreviewAgent.cs) runs this file in a world of its own
// inside the page, only when an agent that the user allowed asks for something; the page's own code cannot reach it. The calls
// and answers have the names and forms of the Windows web view, so the files in app/ that use them are the same on both systems.
// Clicks and keys are events made here: a page can tell that they are not from a real mouse (isTrusted is false). Only a left
// click in an incognito tab of an agent is a real one (app-mac/MacPreviewInput.cs).
if (!Object.hasOwn(globalThis, "chilliPage"))
  globalThis.chilliPage = (() => {
    "use strict";
    const MAX_NODES = 30000,
      MAX_KEPT = 50000,
      MAX_TEXT = 2000;
    const ALT = 1,
      CTRL = 2,
      META = 4,
      SHIFT = 8;

    // ---- Elements and their numbers ----

    const byNumber = new Map(),
      numbers = new WeakMap();
    let last = 0;
    const numberOf = e => {
      let n = numbers.get(e);
      if (!n) {
        numbers.set(e, (n = ++last));
        byNumber.set(n, e);
      }
      return n;
    };
    const element = a => {
      const e = byNumber.get(a.backendNodeId || a.nodeId);
      if (!e || !e.isConnected) throw new Error("this element is gone");
      return e;
    };
    const forget = () => {
      if (byNumber.size > MAX_KEPT) for (const [n, e] of byNumber) if (!e.isConnected) byNumber.delete(n);
    };
    const win = e => e.ownerDocument.defaultView;
    const inner = e => {
      try {
        return /^I?FRAME$/.test(e.tagName) ? e.contentDocument : null;
      } catch {
        return null;
      }
    };
    const frameOf = doc => {
      try {
        return doc.defaultView.frameElement;
      } catch {
        return null;
      }
    };
    // also out of a shadow tree and out of a frame
    const up = n => n.parentNode || n.host || (n.nodeType === 9 ? frameOf(n) : null);
    const inside = (n, e) => {
      for (; n; n = up(n)) if (n === e) return true;
      return false;
    };
    const parents = n => {
      const all = [];
      for (; n; n = up(n)) if (n.nodeType === 1) all.push(n);
      return all;
    };
    const active = () => {
      let e = document.activeElement;
      while (e) {
        const deeper = (e.shadowRoot && e.shadowRoot.activeElement) || (inner(e) && inner(e).activeElement);
        if (!deeper) break;
        e = deeper;
      }
      return e || document.body || document.documentElement;
    };

    // ---- Places ----

    const quads = e => {
      if (win(e).getComputedStyle(e).visibility !== "visible") return [];
      let dx = 0,
        dy = 0;
      for (let f = frameOf(e.ownerDocument); f; f = frameOf(f.ownerDocument)) {
        const b = f.getBoundingClientRect();
        dx += b.left + f.clientLeft;
        dy += b.top + f.clientTop;
      }
      return [...e.getClientRects()].map(b => {
        const l = b.left + dx,
          t = b.top + dy,
          r = b.right + dx,
          d = b.bottom + dy;
        return [l, t, r, t, r, d, l, d];
      });
    };
    // the deepest element at a place, and the place as its own document counts it
    const hit = (x, y) => {
      let root = document;
      for (;;) {
        const e = root.elementFromPoint(x, y);
        if (!e) return null;
        if (e.shadowRoot && e.shadowRoot !== root && e.shadowRoot.elementFromPoint(x, y) !== e) {
          const deeper = e.shadowRoot.elementFromPoint(x, y);
          if (deeper && e.shadowRoot.contains(deeper)) {
            root = e.shadowRoot;
            continue;
          }
        }
        const doc = inner(e);
        if (!doc) return { e, x, y };
        const b = e.getBoundingClientRect();
        x -= b.left + e.clientLeft;
        y -= b.top + e.clientTop;
        root = doc;
      }
    };
    let lastHit = null;

    // ---- What the page says ----

    const INPUTS = {
      button: "button",
      submit: "button",
      reset: "button",
      image: "button",
      file: "button",
      checkbox: "checkbox",
      radio: "radio",
      range: "slider",
      number: "spinbutton",
      search: "searchbox",
      color: "ColorWell",
      date: "Date",
      month: "Date",
      week: "Date",
      time: "DateTime",
      "datetime-local": "DateTime",
    };
    const TAGS = {
      BUTTON: "button",
      SUMMARY: "DisclosureTriangle",
      OPTION: "option",
      TEXTAREA: "textbox",
      P: "paragraph",
      UL: "list",
      OL: "list",
      LI: "listitem",
      NAV: "navigation",
      MAIN: "main",
      ASIDE: "complementary",
      ARTICLE: "article",
      FORM: "form",
      TABLE: "table",
      TR: "row",
      TD: "cell",
      TH: "columnheader",
      DIALOG: "dialog",
      IFRAME: "Iframe",
      FRAME: "Iframe",
      PROGRESS: "progressbar",
      METER: "meter",
      FIELDSET: "group",
      LABEL: "LabelText",
      VIDEO: "Video",
      AUDIO: "Audio",
      HR: "separator",
      CODE: "code",
      BLOCKQUOTE: "blockquote",
    };
    const NAMED_BY_TEXT =
      /^(button|link|heading|option|tab|menuitem|menuitemcheckbox|menuitemradio|treeitem|checkbox|radio|switch|cell|columnheader|DisclosureTriangle)$/;
    const SKIP = /^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE|HEAD|META|LINK|BR|WBR|SOURCE|TRACK|PARAM)$/i;
    const oneLine = s => (s || "").replace(/\s+/g, " ").trim().slice(0, MAX_TEXT);

    const roleOf = e => {
      const given = (e.getAttribute("role") || "").trim().split(/\s+/)[0];
      if (given) return given === "presentation" ? "none" : given === "img" ? "image" : given;
      const tag = e.tagName.toUpperCase();
      switch (tag) {
        case "A":
        case "AREA":
          return e.hasAttribute("href") ? "link" : "generic";
        case "INPUT":
          return INPUTS[e.type] || (e.hasAttribute("list") ? "combobox" : "textbox");
        case "SELECT":
          return e.multiple || e.size > 1 ? "listbox" : "combobox";
        case "IMG":
          return e.getAttribute("alt") === "" ? "none" : "image";
        case "SVG":
          return e.hasAttribute("aria-label") || e.querySelector(":scope>title") ? "image" : "none";
        case "SECTION":
          return e.hasAttribute("aria-label") || e.hasAttribute("aria-labelledby") ? "region" : "generic";
        case "HEADER":
        case "FOOTER":
          return e.parentElement && e.parentElement.closest("article,aside,main,nav,section")
            ? "generic"
            : tag === "HEADER"
              ? "banner"
              : "contentinfo";
      }
      if (/^H[1-6]$/.test(tag)) return "heading";
      if (TAGS[tag]) return TAGS[tag];
      return e.isContentEditable && !(e.parentElement && e.parentElement.isContentEditable) ? "textbox" : "generic";
    };

    const words = e => {
      const text = oneLine(e.innerText === undefined ? e.textContent : e.innerText);
      if (text) return text;
      const part = e.querySelector && e.querySelector("[aria-label],img[alt],svg>title");
      return part ? oneLine(part.getAttribute("aria-label") || part.getAttribute("alt") || part.textContent) : "";
    };
    // a label without what is chosen or typed in its field
    const labelWords = n =>
      n.nodeType === 3
        ? n.data
        : n.nodeType === 1 && !/^(SELECT|TEXTAREA|INPUT|SCRIPT|STYLE)$/.test(n.tagName)
          ? [...n.childNodes].map(labelWords).join(" ")
          : "";
    const nameOf = (e, role) => {
      const by = e.getAttribute("aria-labelledby");
      if (by) {
        const root = e.getRootNode();
        const text = oneLine(
          by
            .split(/\s+/)
            .map(id => root.getElementById && root.getElementById(id))
            .filter(Boolean)
            .map(x => x.getAttribute("aria-label") || x.textContent)
            .join(" "),
        );
        if (text) return text;
      }
      const label = oneLine(e.getAttribute("aria-label"));
      if (label) return label;
      const tag = e.tagName.toUpperCase();
      if (tag === "INPUT" && /^(button|submit|reset|image)$/.test(e.type))
        return oneLine(
          e.value || e.getAttribute("alt") || e.title || { submit: "Submit", reset: "Reset" }[e.type] || "",
        );
      if (/^(INPUT|SELECT|TEXTAREA|METER|PROGRESS)$/.test(tag)) {
        const from = e.labels && e.labels.length ? oneLine([...e.labels].map(labelWords).join(" ")) : "";
        return from || oneLine(e.getAttribute("title") || e.getAttribute("placeholder"));
      }
      if (tag === "IMG" || tag === "AREA") return oneLine(e.getAttribute("alt") || e.title);
      if (tag === "SVG") return oneLine((e.querySelector(":scope>title") || {}).textContent);
      if (tag === "OPTION") return oneLine(e.label);
      if (tag === "FIELDSET") return oneLine((e.querySelector(":scope>legend") || {}).textContent);
      if (tag === "TABLE") return oneLine((e.querySelector(":scope>caption") || {}).textContent);
      return (NAMED_BY_TEXT.test(role) && words(e)) || oneLine(e.getAttribute("title"));
    };
    const valueOf = (e, role) => {
      const tag = e.tagName.toUpperCase();
      if (tag === "INPUT") {
        if (/^(checkbox|radio|button|submit|reset|image|hidden)$/.test(e.type)) return "";
        if (e.type === "password") return "•".repeat(e.value.length);
        return e.type === "file" ? [...e.files].map(x => x.name).join(", ") : e.value;
      }
      if (tag === "TEXTAREA") return e.value;
      if (tag === "SELECT") return [...e.selectedOptions].map(x => oneLine(x.label)).join(", ");
      if (role === "textbox") return e.innerText || "";
      return e.getAttribute("aria-valuetext") || e.getAttribute("aria-valuenow") || "";
    };
    const statesOf = (e, role) => {
      const all = {},
        aria = k => e.getAttribute("aria-" + k);
      if (/^(checkbox|radio|switch|menuitemcheckbox|menuitemradio)$/.test(role))
        all.checked =
          e.tagName === "INPUT" ? (e.indeterminate ? "mixed" : String(e.checked)) : aria("checked") || "false";
      if (aria("pressed")) all.pressed = aria("pressed");
      if (role === "option") all.selected = e.tagName === "OPTION" ? String(e.selected) : aria("selected") || "false";
      else if (aria("selected")) all.selected = aria("selected");
      if (aria("expanded")) all.expanded = aria("expanded");
      else if (e.tagName === "SUMMARY" && e.parentElement) all.expanded = String(!!e.parentElement.open);
      if (e.matches(":disabled") || aria("disabled") === "true") all.disabled = "true";
      if (e.required || aria("required") === "true") all.required = "true";
      if (aria("invalid") === "true") all.invalid = "true";
      return Object.entries(all).map(([name, value]) => ({ name, value: { value } }));
    };
    const describe = e => {
      const role = roleOf(e);
      return {
        backendDOMNodeId: numberOf(e),
        role: { value: role },
        name: { value: nameOf(e, role) },
        value: { value: valueOf(e, role) },
        properties: statesOf(e, role),
      };
    };

    const tree = a => {
      forget();
      const part = a && a.part ? byNumber.get(a.part) : null;
      const nodes = [];
      let left = MAX_NODES;
      const add = (parent, o) => {
        o.nodeId = String(nodes.length + 1);
        o.childIds = [];
        if (parent) {
          o.parentId = parent.nodeId;
          parent.childIds.push(o.nodeId);
        }
        nodes.push(o);
        return o;
      };
      // told: the words of these texts are the name of the element around them already
      const walk = (n, parent, told, owner) => {
        if (--left < 0) return;
        if (n.nodeType === 3) {
          const text = oneLine(n.data);
          if (!text || told || !owner || win(owner).getComputedStyle(owner).visibility !== "visible") return;
          add(parent, { backendDOMNodeId: numberOf(owner), role: { value: "StaticText" }, name: { value: text } });
          return;
        }
        if (n.nodeType !== 1 || SKIP.test(n.tagName)) return;
        if (n.getAttribute("aria-hidden") === "true" || (n.tagName === "INPUT" && n.type === "hidden")) return;
        const style = win(n).getComputedStyle(n);
        if (style.display === "none") return;
        const role = roleOf(n);
        let me = parent;
        if (role !== "generic" && role !== "none" && style.visibility === "visible") {
          me = add(parent, describe(n));
          told = NAMED_BY_TEXT.test(role) && me.name.value === words(n);
        } else if (n === part) me = add(parent, { backendDOMNodeId: numberOf(n), role: { value: "generic" }, name: { value: "" } });
        if (/^(INPUT|TEXTAREA|SVG)$/i.test(n.tagName) || (role === "textbox" && n.isContentEditable)) return;
        const doc = inner(n);
        if (doc && doc.body) return void walk(doc.body, me, false, doc.body);
        const kids = n.shadowRoot
          ? n.shadowRoot.childNodes
          : n.tagName === "SLOT" && n.assignedNodes().length
            ? n.assignedNodes()
            : n.childNodes;
        for (const k of kids) walk(k, me, told, n);
      };
      const root = add(null, {
        backendDOMNodeId: numberOf(document.documentElement),
        role: { value: "RootWebArea" },
        name: { value: oneLine(document.title) },
      });
      if (document.body) walk(document.body, root, false, document.body);
      return { nodes };
    };

    // ---- Events ----

    const fire = (e, kind, type, more) =>
      e.dispatchEvent(
        new (win(e)[kind])(type, { bubbles: true, cancelable: true, composed: true, view: win(e), ...more }),
      );
    const modKeys = m => ({
      altKey: !!(m & ALT),
      ctrlKey: !!(m & CTRL),
      metaKey: !!(m & META),
      shiftKey: !!(m & SHIFT),
    });

    const typed = new WeakSet(); // fields that were changed here and whose page was not told yet that it is finished
    const finished = e => {
      if (!typed.has(e)) return;
      typed.delete(e);
      fire(e, "Event", "change", { cancelable: false });
    };
    const canFocus = e =>
      !e.matches(":disabled") &&
      (e.tabIndex >= 0 || e.hasAttribute("tabindex") || (e.isContentEditable && roleOf(e) === "textbox"));
    // WebKit tells the page about the focus only while its window is the active one, so the page is told here when it was not.
    // press: a mouse button goes down there, which also works on what cannot have the focus, such as a link without an address
    const focus = (e, press) => {
      const old = active();
      if (old === e) return;
      const heard = new Set(),
        hear = v => heard.add(v.type),
        had = old && old !== old.ownerDocument.body && old !== old.ownerDocument.documentElement;
      if (had) for (const t of ["blur", "change"]) old.addEventListener(t, hear, true);
      if (e) e.addEventListener("focus", hear, true);
      if (e) e.focus({ preventScroll: true });
      else if (had) old.blur();
      if (had) {
        for (const t of ["blur", "change"]) old.removeEventListener(t, hear, true);
        if (heard.has("change")) typed.delete(old);
        finished(old);
        if (!heard.has("blur")) {
          fire(old, "FocusEvent", "blur", { bubbles: false, cancelable: false, relatedTarget: e });
          fire(old, "FocusEvent", "focusout", { cancelable: false, relatedTarget: e });
        }
      }
      if (!e) return;
      e.removeEventListener("focus", hear, true);
      if (active() !== e) {
        if (press) return;
        throw new Error("this element cannot have the focus");
      }
      if (!heard.has("focus")) {
        fire(e, "FocusEvent", "focus", { bubbles: false, cancelable: false });
        fire(e, "FocusEvent", "focusin", { cancelable: false });
      }
    };

    const BUTTONS = { left: 0, middle: 1, right: 2 };
    let over = null,
      down = null, // where the button went down, and what it drags
      drag = null;

    const dragTo = (h, init) => {
      if (drag.over !== h.e) {
        if (drag.over && drag.over.isConnected)
          fire(drag.over, "DragEvent", "dragleave", { ...init, dataTransfer: drag.data });
        drag.over = h.e;
        fire(h.e, "DragEvent", "dragenter", { ...init, dataTransfer: drag.data });
      }
      drag.taken = !fire(h.e, "DragEvent", "dragover", { ...init, dataTransfer: drag.data });
    };
    const dragEnd = (h, init) => {
      const d = drag;
      drag = null;
      if (h && d.taken) fire(h.e, "DragEvent", "drop", { ...init, dataTransfer: d.data });
      if (d.from && d.from.isConnected) fire(d.from, "DragEvent", "dragend", { ...init, dataTransfer: d.data });
    };

    const moveTo = (e, init) => {
      if (over === e) return;
      const before = over && over.isConnected ? parents(over) : [],
        now = parents(e);
      if (before.length) {
        fire(over, "PointerEvent", "pointerout", { ...init, relatedTarget: e });
        fire(over, "MouseEvent", "mouseout", { ...init, relatedTarget: e });
        for (const x of before)
          if (!now.includes(x)) fire(x, "MouseEvent", "mouseleave", { ...init, bubbles: false, relatedTarget: e });
      }
      const from = before.length ? over : null;
      over = e;
      fire(e, "PointerEvent", "pointerover", { ...init, relatedTarget: from });
      fire(e, "MouseEvent", "mouseover", { ...init, relatedTarget: from });
      for (const x of now.reverse())
        if (!before.includes(x)) fire(x, "MouseEvent", "mouseenter", { ...init, bubbles: false, relatedTarget: from });
    };

    const wheel = (h, a, init) => {
      if (!fire(h.e, "WheelEvent", "wheel", { ...init, deltaX: a.deltaX || 0, deltaY: a.deltaY || 0 })) return;
      const by = { left: a.deltaX || 0, top: a.deltaY || 0, behavior: "instant" };
      for (const x of parents(h.e)) {
        const style = win(x).getComputedStyle(x),
          page = x === x.ownerDocument.scrollingElement,
          tall = page || /auto|scroll/.test(style.overflowY),
          wide = page || /auto|scroll/.test(style.overflowX);
        const at = [x.scrollLeft, x.scrollTop];
        if ((by.top && tall && x.scrollHeight > x.clientHeight) || (by.left && wide && x.scrollWidth > x.clientWidth)) {
          x.scrollBy(by);
          if (x.scrollLeft !== at[0] || x.scrollTop !== at[1]) return;
        }
      }
    };

    const mouse = a => {
      const h = a.x < 0 || a.y < 0 ? null : hit(a.x, a.y);
      const init = {
        ...modKeys(a.modifiers | 0),
        clientX: h ? h.x : 0,
        clientY: h ? h.y : 0,
        screenX: a.x,
        screenY: a.y,
        button: BUTTONS[a.button] || 0,
        buttons: a.buttons | 0,
        detail: a.clickCount | 0,
        pointerId: 1,
        pointerType: "mouse",
        isPrimary: true,
      };
      if (!h) {
        if (a.type === "mouseReleased") {
          if (drag) dragEnd(null, init);
          down = null;
        }
        return;
      }
      const e = h.e;
      switch (a.type) {
        case "mouseWheel":
          wheel(h, a, init);
          return;
        case "mouseMoved":
          init.button = a.buttons ? init.button : 0;
          if (down && down.drags && !drag) {
            const data = new (win(e).DataTransfer)();
            data.effectAllowed = "all";
            if (fire(down.drags, "DragEvent", "dragstart", { ...init, dataTransfer: data }))
              drag = { data, from: down.drags };
            else down.drags = null;
          }
          if (drag) return void dragTo(h, init);
          moveTo(e, init);
          fire(e, "PointerEvent", "pointermove", init);
          fire(e, "MouseEvent", "mousemove", init);
          return;
        case "mousePressed": {
          moveTo(e, init);
          const off = e.closest(":disabled");
          fire(e, "PointerEvent", "pointerdown", init);
          const goes = off || fire(e, "MouseEvent", "mousedown", init);
          down = {
            e,
            off,
            drags: a.button === "left" && goes ? parents(e).find(x => x.getAttribute("draggable") === "true") : null,
          };
          if (goes && !off) focus(parents(e).find(canFocus) || null, true);
          if (a.button === "right" && e.isConnected) fire(e, "MouseEvent", "contextmenu", { ...init, detail: 0 });
          return;
        }
        case "mouseReleased": {
          if (drag) {
            dragEnd(h, init);
            down = null;
            return;
          }
          fire(e, "PointerEvent", "pointerup", init);
          const from = down;
          down = null;
          if (e.closest(":disabled")) return;
          fire(e, "MouseEvent", "mouseup", init);
          const both = from && !from.off && e.isConnected && parents(e).find(x => inside(from.e, x));
          if (!both || a.button === "right") return;
          if (a.button === "middle") {
            const link = both.closest("a[href]");
            if (fire(both, "MouseEvent", "auxclick", init) && link) win(link).open(link.href, "_blank", "noopener");
            return;
          }
          // the browser does what a click does, also with one that was made here
          fire(both, "MouseEvent", "click", init);
          if (a.clickCount === 2 && both.isConnected) fire(both, "MouseEvent", "dblclick", init);
        }
      }
    };

    // ---- Keys and text ----

    const WORDS = /^(text|search|url|tel|email|password|number|)$/;
    const isWords = e =>
      e.tagName === "TEXTAREA" ||
      (e.tagName === "INPUT" && WORDS.test(e.type)) ||
      (e.isContentEditable && e.nodeType === 1);
    const changed = e => {
      fire(e, "Event", "input", { cancelable: false });
      fire(e, "Event", "change", { cancelable: false });
    };

    const insert = text => {
      const e = active();
      if (e.matches(":disabled") || e.readOnly) throw new Error("this field cannot be changed");
      if (e.tagName === "INPUT" && !WORDS.test(e.type)) {
        if (/^(checkbox|radio|file|button|submit|reset|image)$/.test(e.type)) throw new Error("this is no text field");
        e.value = text;
        if (text && e.value !== text && !(e.type === "color" && e.value === text.toLowerCase()))
          throw new Error("this field does not take these words");
        changed(e);
        return;
      }
      if (!isWords(e)) throw new Error("no text field has the focus");
      const before = e.isContentEditable ? null : e.value;
      if (!e.ownerDocument.execCommand("insertText", false, text) && before !== null && e.value === before && text) {
        if (e.selectionStart === null) e.value = text;
        else e.setRangeText(text, e.selectionStart, e.selectionEnd, "end");
        fire(e, "InputEvent", "input", { cancelable: false, inputType: "insertText", data: text });
      }
      if (before !== null && e.value !== before) typed.add(e);
    };
    const erase = (e, how) => {
      const before = e.isContentEditable ? null : e.value;
      e.ownerDocument.execCommand(how);
      if (before === null || e.value !== before) return void (before !== null && typed.add(e));
      const from = e.selectionStart,
        to = e.selectionEnd;
      if (from === null || (from === to && (how === "delete" ? from === 0 : to >= before.length))) return;
      e.setRangeText(
        "",
        from === to && how === "delete" ? from - 1 : from,
        from === to && how !== "delete" ? to + 1 : to,
        "end",
      );
      fire(e, "InputEvent", "input", { cancelable: false, inputType: "deleteContentBackward" });
      typed.add(e);
    };
    const selectAll = e => {
      if (e.tagName === "INPUT" || e.tagName === "TEXTAREA") {
        if (e.select) e.select();
      } else
        win(e)
          .getSelection()
          .selectAllChildren(e.isContentEditable ? e : e.ownerDocument.body);
    };
    const pickOption = (e, to, step) => {
      const all = [...e.options],
        off = x => x.disabled || (x.parentElement.tagName === "OPTGROUP" && x.parentElement.disabled);
      while (all[to] && off(all[to])) to += step;
      if (!all[to] || to === e.selectedIndex) return;
      e.selectedIndex = to;
      changed(e);
    };
    const nextField = (e, back) => {
      const all = [
        ...e.ownerDocument.querySelectorAll(
          "a[href],button,input,select,textarea,summary,iframe,[tabindex],[contenteditable]",
        ),
      ].filter(x => x.tabIndex >= 0 && !x.matches(":disabled") && x.getClientRects().length);
      const at = all.indexOf(e);
      return all[at < 0 ? (back ? all.length - 1 : 0) : (at + (back ? all.length - 1 : 1)) % all.length] || null;
    };
    const submit = e => {
      finished(e);
      const form = e.form;
      if (!form) return;
      const buttons = [...form.elements].filter(x => /^(submit|image)$/.test(x.type)),
        fields = [...form.elements].filter(x => x.tagName === "INPUT" && WORDS.test(x.type));
      if (buttons.length) {
        if (!buttons[0].matches(":disabled")) buttons[0].click();
      } else if (fields.length === 1) form.requestSubmit();
    };
    const scrollKey = (e, name) => {
      const page = win(e).innerHeight * 0.875,
        by = {
          ArrowUp: [0, -40],
          ArrowDown: [0, 40],
          ArrowLeft: [-40, 0],
          ArrowRight: [40, 0],
          PageUp: [0, -page],
          PageDown: [0, page],
          Home: [0, -1e7],
          End: [0, 1e7],
        }[name];
      const x = parents(e).find(
        p =>
          p === p.ownerDocument.scrollingElement ||
          (/auto|scroll/.test(win(p).getComputedStyle(p).overflowY) && p.scrollHeight > p.clientHeight),
      );
      (x || document.scrollingElement).scrollBy({ left: by[0], top: by[1], behavior: "instant" });
    };
    const move = (e, name, mods) => {
      const back = /Up|Left|Home/.test(name);
      if (e.tagName === "SELECT") {
        if (name === "Home") pickOption(e, 0, 1);
        else if (name === "End") pickOption(e, e.options.length - 1, -1);
        else pickOption(e, e.selectedIndex + (back ? -1 : 1), back ? -1 : 1);
        return;
      }
      if (e.tagName === "INPUT" && e.type === "radio" && /Arrow/.test(name)) {
        const all = [...e.getRootNode().querySelectorAll("input[type=radio]")].filter(
          x => x.name === e.name && x.form === e.form && !x.matches(":disabled"),
        );
        const to = all[(all.indexOf(e) + (back ? all.length - 1 : 1)) % all.length];
        focus(to);
        to.click();
        return;
      }
      if (e.tagName === "INPUT" && /^(range|number)$/.test(e.type) && /Arrow(Up|Down)|Arrow.*/.test(name)) {
        if (e.type === "range" || /Up|Down/.test(name)) {
          const more = name === "ArrowUp" || name === "ArrowRight";
          if (more) e.stepUp();
          else e.stepDown();
          return void changed(e);
        }
      }
      if (!isWords(e)) return void scrollKey(e, name);
      const by = /Left|Right/.test(name)
        ? mods & (ALT | CTRL)
          ? "word"
          : "character"
        : /Up|Down/.test(name)
          ? "line"
          : "lineboundary";
      win(e)
        .getSelection()
        .modify(mods & SHIFT ? "extend" : "move", back ? "backward" : "forward", by);
    };

    let space = null; // a button that the space bar holds down
    const press = (e, a) => {
      const mods = a.modifiers | 0,
        plain = !(mods & (ALT | CTRL | META));
      if ((a.commands || []).includes("selectAll") || (mods & (CTRL | META) && a.key.toLowerCase() === "a"))
        return void selectAll(e);
      const tag = e.tagName,
        clicks = /^(BUTTON|SUMMARY)$/.test(tag) || (tag === "INPUT" && !!INPUTS[e.type] && !WORDS.test(e.type));
      switch (a.key) {
        case "Enter":
          if (tag === "TEXTAREA") insert("\n");
          else if (e.isContentEditable)
            e.ownerDocument.execCommand(mods & SHIFT ? "insertLineBreak" : "insertParagraph");
          else if (tag === "INPUT" && !/^(button|submit|reset|image|file|color)$/.test(e.type)) submit(e);
          else if (clicks || tag === "A") e.click();
          return;
        case " ":
          if (!plain) return;
          if (isWords(e)) insert(" ");
          else if (clicks) space = e;
          else if (tag !== "SELECT") scrollKey(e, mods & SHIFT ? "PageUp" : "PageDown");
          return;
        case "Tab":
          if (plain) focus(nextField(e, mods & SHIFT));
          return;
        case "Escape": {
          const box = [...document.querySelectorAll("dialog[open]")].pop();
          if (box && fire(box, "Event", "cancel", { bubbles: false })) box.close();
          return;
        }
        case "Backspace":
        case "Delete":
          if (isWords(e) && !e.readOnly) erase(e, a.key === "Delete" ? "forwardDelete" : "delete");
          return;
      }
      if (/^(Arrow|Home$|End$|Page)/.test(a.key)) return void move(e, a.key, mods);
      if (plain && a.text && isWords(e)) insert(a.text);
    };
    const key = a => {
      const e = active(),
        init = {
          ...modKeys(a.modifiers | 0),
          key: a.key,
          code: a.code,
          keyCode: a.windowsVirtualKeyCode,
          which: a.windowsVirtualKeyCode,
        };
      if (a.type === "keyUp") {
        const goes = fire(e, "KeyboardEvent", "keyup", init),
          held = space;
        if (a.key === " ") space = null;
        if (goes && held === e && a.key === " ") e.click();
        return;
      }
      if (!fire(e, "KeyboardEvent", "keydown", init)) return;
      if (a.text) {
        const code = a.text.charCodeAt(0);
        if (!fire(e, "KeyboardEvent", "keypress", { ...init, charCode: code, keyCode: code, which: code })) return;
      }
      if (e.isConnected) press(e, a);
    };

    // ---- A real click (app-mac/MacPreviewInput.cs) ----

    // Not where a real click would open something of macOS over the user's work (a menu, a picker, a window of colours), and not
    // where nobody can look: a frame of another site, or a part that the page has closed.
    const opens = x =>
      /^(SELECT|OPTION|VIDEO|AUDIO)$/.test(x.tagName) ||
      (x.tagName === "INPUT" && (/^(color|date|month|week|time|datetime-local|password)$/.test(x.type) || !!x.list));
    // Only what is surely a control that opens nothing: a page can hide any of the above in a closed part of a div or a span,
    // which nothing can look into. So the element that is hit, or the one around it, is a button, a link or a simple field.
    const control = x =>
      x.tagName === "BUTTON" ||
      x.tagName === "TEXTAREA" ||
      (x.tagName === "A" && x.hasAttribute("href")) ||
      (x.tagName === "INPUT" && /^(text|search|url|tel|email|number|checkbox|radio|button|submit|reset)$/.test(x.type));
    // what may lie inside such a control: these can hold neither a closed part nor another page, as a frame does
    const inert = x =>
      x.namespaceURI === "http://www.w3.org/2000/svg" || /^(IMG|B|I|EM|STRONG|SMALL|CODE|KBD)$/.test(x.tagName);
    let seen = false;
    const heard = new WeakSet();
    const hear = e => {
      if (e.isTrusted) seen = true;
    };
    const realAt = a => {
      const h = hit(a.x, a.y);
      seen = false;
      if (!h || !(control(h.e) || (inert(h.e) && h.e.parentElement && control(h.e.parentElement))))
        return { real: false };
      for (const x of parents(h.e))
        if (opens(x) || (x.tagName === "LABEL" && x.control && opens(x.control))) return { real: false };
      for (const w of [window, win(h.e)])
        if (!heard.has(w)) {
          heard.add(w);
          w.addEventListener("mouseup", hear, true);
        }
      return { real: true };
    };

    // ---- Files and words that are dropped ----

    const bytes = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
    const dropInto = a => {
      const h = hit(a.x, a.y);
      if (!h) throw new Error("there is nothing at this place");
      const init = { clientX: h.x, clientY: h.y, screenX: a.x, screenY: a.y };
      if (a.type === "dragEnter") {
        const data = new (win(h.e).DataTransfer)();
        for (const x of a.data.items || []) data.items.add(x.data, x.mimeType);
        for (const x of a.data.files || [])
          data.items.add(new (win(h.e).File)([bytes(x.data)], x.name, { type: x.type }));
        drag = { data };
      }
      if (!drag) return;
      if (a.type !== "drop") return void dragTo(h, init);
      const taken = drag.taken;
      dragEnd(h, init);
      if (!taken) throw new Error("nothing here takes what is dropped");
    };

    // ---- A frame around an element ----

    let mark = null;
    const unmark = () => {
      if (mark) mark.remove();
      mark = null;
    };
    const highlight = a => {
      unmark();
      const q = quads(element(a))[0];
      if (!q) throw new Error("this element is not visible");
      const colour = c => "rgba(" + [c.r, c.g, c.b, c.a].map(Number).join(",") + ")";
      mark = document.createElement("div");
      mark.style.cssText = "all:initial;position:fixed;inset:0;pointer-events:none;z-index:2147483647";
      const box = document.createElement("div");
      box.style.cssText =
        "position:fixed;box-sizing:border-box;left:" +
        q[0] +
        "px;top:" +
        q[1] +
        "px;width:" +
        (q[2] - q[0]) +
        "px;height:" +
        (q[5] - q[1]) +
        "px;border:2px solid " +
        colour(a.highlightConfig.borderColor) +
        ";background:" +
        colour(a.highlightConfig.contentColor);
      mark.attachShadow({ mode: "closed" }).append(box);
      document.documentElement.append(mark);
    };

    // ---- The calls ----

    const nodeOf = (e, deep) => {
      const o = {
        backendNodeId: numberOf(e),
        nodeName: e.tagName.toUpperCase(),
        attributes: [...e.attributes].flatMap(x => [x.name, x.value]),
      };
      if (deep)
        o.children = [...e.childNodes].flatMap(x =>
          x.nodeType === 3 ? [{ nodeName: "#text", nodeValue: x.data }] : x.nodeType === 1 ? [nodeOf(x, true)] : [],
        );
      return o;
    };
    const calls = {
      "Accessibility.getFullAXTree": tree,
      "Accessibility.getPartialAXTree": a => ({ nodes: [{ nodeId: "1", ...describe(element(a)) }] }),
      "DOM.getDocument": () => ({ root: { nodeId: numberOf(document.documentElement) } }),
      "DOM.querySelectorAll": a => ({
        nodeIds: [...document.querySelectorAll(a.selector)].slice(0, 1000).map(numberOf),
      }),
      "DOM.describeNode": a => {
        const e = element(a),
          node = nodeOf(e, a.depth === -1 && e.tagName === "SELECT");
        // enough for the question whether the last place asked about lies in this element
        if (a.pierce && lastHit && inside(lastHit, e)) node.children = [{ backendNodeId: numberOf(lastHit) }];
        return { node };
      },
      "DOM.scrollIntoViewIfNeeded": a => {
        const e = element(a),
          q = quads(e)[0];
        if (q && q[0] >= 0 && q[1] >= 0 && q[2] <= innerWidth && q[5] <= innerHeight) {
          const h = hit((q[0] + q[2]) / 2, (q[1] + q[5]) / 2);
          if (h && inside(h.e, e)) return;
        }
        e.scrollIntoView({ block: "center", inline: "center", behavior: "instant" });
      },
      "DOM.focus": a => focus(element(a)),
      "DOM.getContentQuads": a => ({ quads: quads(element(a)) }),
      // the place counts from the start of the page
      "DOM.getNodeForLocation": a => {
        const h = hit(a.x - scrollX, a.y - scrollY);
        lastHit = h && h.e;
        return h ? { backendNodeId: numberOf(h.e) } : {};
      },
      "DOM.resolveNode": a => {
        element(a);
        return { object: { objectId: String(a.backendNodeId) } };
      },
      "Page.getLayoutMetrics": () => {
        const d = document.documentElement,
          b = document.body;
        return {
          cssLayoutViewport: {
            pageX: Math.round(scrollX),
            pageY: Math.round(scrollY),
            clientWidth: d.clientWidth || innerWidth,
            clientHeight: innerHeight,
          },
          cssContentSize: {
            width: d.scrollWidth,
            height: Math.max(d.scrollHeight, b ? Math.min(b.scrollHeight, d.scrollHeight) : 0),
          },
        };
      },
      "Input.dispatchMouseEvent": mouse,
      realAt,
      realSeen: () => ({ seen }),
      "Input.dispatchKeyEvent": key,
      "Input.insertText": a => insert(a.text),
      "Input.dispatchDragEvent": dropInto,
      "Overlay.highlightNode": highlight,
      "Overlay.disable": unmark,
      // Chilli's own: the picture for a file window, and the element that a script of the agent gets
      clickFile: a => {
        const e = element(a);
        if (e.tagName !== "INPUT" || e.type !== "file") throw new Error("this is no file field");
        e.click();
      },
      tag: a => element(a).setAttribute("data-chilli", a.value),
    };
    // the address goes back with every answer, so the window sees which page gave it
    return (method, args) =>
      JSON.stringify({ at: location.href, is: (calls[method] || (() => undefined))(args) || {} });
  })();
