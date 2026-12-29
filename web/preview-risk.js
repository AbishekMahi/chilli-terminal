// What would a click or Enter do here? The words of the button at a place of the page or, for Enter, of the button that sends
// the form. It only reads, in a script world of its own (app/PreviewRisk.cs).
(() => {
  "use strict";
  if (globalThis.chilliRisk) return;
  const BUTTON =
    "button, a[href], summary, label, input, select, [role=button], [role=link], [role=menuitem], [onclick]";
  const deep = e => {
    while (e && e.shadowRoot && e.shadowRoot.activeElement) e = e.shadowRoot.activeElement;
    return e;
  };
  const hit = at => {
    let e = document.elementFromPoint(at[0], at[1]);
    for (let i = 0; e && e.shadowRoot && i < 20; i++) {
      const in_ = e.shadowRoot.elementFromPoint(at[0], at[1]);
      if (!in_ || in_ === e) break;
      e = in_;
    }
    return e;
  };
  const words = e =>
    (
      e.getAttribute("aria-label") ||
      (/^(submit|button|reset)$/.test(e.type || "") && e.value) ||
      e.innerText ||
      e.title ||
      e.alt ||
      ""
    ).slice(0, 300);
  const TYPED = "input:not([type=submit], [type=button], [type=image], [type=reset], [type=checkbox], [type=radio])";
  // key: "enter" or "space" for the keyboard, else a click at this place
  globalThis.chilliRisk = (at, key) => {
    const found = o => JSON.stringify({ good: true, ...o });
    let e = at ? hit(at) : deep(document.activeElement);
    if (!e) return found({});
    if (/^(IFRAME|FRAME|OBJECT|EMBED)$/.test(e.tagName)) return found({ frame: true });
    const button = e.closest(BUTTON);
    // a plain part of the page can be made into a button, then its words are few
    if (!button) return found({ label: key || (e.innerText || "").length > 60 ? "" : words(e) });
    e = button;
    if (e.tagName === "LABEL" && e.control) e = e.control;
    const sends = x => /^(submit|image)$/.test(x.type || "") && !!x.form;
    if (key && (e.isContentEditable || e.matches("textarea, select"))) return found({});
    if (e.matches(TYPED)) {
      if (key !== "enter" || !e.form) return found({});
      e = [...e.form.elements].find(sends) || e.form.querySelector("input[type=image]");
      if (!e) return found({});
    }
    const tick =
        /^(checkbox|radio)$/.test(e.type || "") || /^(checkbox|radio|switch)$/.test(e.getAttribute("role") || ""),
      form = e.form || e.closest("form");
    return found({
      label: words(e) || (e.labels && e.labels[0] ? words(e.labels[0]) : ""),
      link: e.tagName === "A" && !form,
      tick,
      card: sends(e) && !!form.querySelector("[autocomplete^=cc-], [name*=cardnumber i], [name*=cvc i], [name*=cvv i]"),
    });
  };
})();
