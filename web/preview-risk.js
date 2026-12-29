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
  // up from an element, also out of a part of the page that is a component of its own
  const up = (e, css) => {
    for (; e; e = e.getRootNode().host) {
      const x = e.closest(css);
      if (x) return x;
    }
    return null;
  };
  // the words between <x-button> and </x-button> are shown inside its button, but do not belong to it
  const slotted = e =>
    [...(e.querySelectorAll ? e.querySelectorAll("slot") : [])]
      .slice(0, 20)
      .flatMap(s => s.assignedNodes({ flatten: true }))
      .map(n => n.textContent)
      .join(" ")
      .trim();
  const words = e =>
    (
      e.getAttribute("aria-label") ||
      (/^(submit|button|reset)$/.test(e.type || "") && e.value) ||
      (e.innerText || "").trim() ||
      slotted(e) ||
      e.title ||
      e.alt ||
      ""
    ).slice(0, 300);
  const TYPED = "input:not([type=submit], [type=button], [type=image], [type=reset], [type=checkbox], [type=radio])";
  // Enter in a box for messages sends them: there is a Send button near it, or the box says so
  const SENDS =
      /^\W*(send|post|publish|tweet|submit|reply|comment|senden|absenden|enviar|publicar|envoyer|publier)(?![\p{L}])/iu,
    BOX = /message|reply|comment|chat|nachricht|antwort|mensaje|r[ée]pon/i,
    SEARCH = /^\W*(search|find|filter|suche|busca|cherche)/i;
  const sender = (e, far) => {
    const all = ["aria-label", "placeholder", "data-placeholder", "aria-placeholder", "title"].map(
        a => e.getAttribute(a) || "",
      ),
      says = all.join(" ");
    if (e.type === "search" || all.some(x => SEARCH.test(x))) return null;
    for (let x = e.parentElement, i = 0; x && i < far; x = x.parentElement || x.getRootNode().host, i++)
      for (const b of [...x.querySelectorAll("button, [role=button], input[type=submit]")].slice(0, 100))
        if (b.getClientRects().length && SENDS.test(words(b))) return words(b);
    return BOX.test(says) ? "Send" : null;
  };
  // the last step of an order often only says "Finish"
  const LAST =
      /^\W*(finish|confirm|complete|submit|accept|agree|done|bestätigen|abschließen|confirmar|finalizar|confirmer|terminer|valider)(?![\p{L}])/iu,
    ORDER =
      /check-?out|payment|billing|purchase|\border\b|\bcart\b|basket|kasse|warenkorb|zahlung|pago|carrito|paiement|panier/i;
  const orders = text =>
    LAST.test(text) &&
    ORDER.test(
      [
        location.pathname,
        document.title,
        ...[...document.querySelectorAll("h1, h2, [class*=title i]")]
          .slice(0, 8)
          .map(x => (x.textContent || "").slice(0, 80)),
      ].join(" "),
    );
  const ids = new WeakMap();
  let lastId = 0;
  // only a link to another page is harmless; one that runs something is a button
  const leads = e =>
    e.tagName === "A" &&
    /^https?:$/.test(e.protocol) &&
    e.href.split("#")[0] !== location.href.split("#")[0] &&
    e.getAttribute("role") !== "button" &&
    !e.hasAttribute("onclick");
  // key: "enter" (also with "ctrl-" or "shift-") or "space" for the keyboard, else a click at this place
  globalThis.chilliRisk = (at, key) => {
    let e = at ? hit(at) : deep(document.activeElement);
    if (e && !ids.has(e)) ids.set(e, ++lastId);
    const found = o => JSON.stringify({ good: true, id: ids.get(e0) || 0, ...o }),
      e0 = e;
    if (!e) return found({});
    if (/^(IFRAME|FRAME|OBJECT|EMBED)$/.test(e.tagName)) return found({ frame: true });
    if (key && (e.isContentEditable || e.matches("textarea") || (e.matches(TYPED) && !e.form))) {
      const send = /^(ctrl-)?enter$/.test(key) ? sender(e, key === "enter" ? 6 : 30) : null;
      return found(send ? { label: send, sends: true } : {});
    }
    const button = up(e, BUTTON);
    // a plain part of the page can be made into a button, then its words are few
    if (!button) return found({ label: key || (e.innerText || "").length > 60 ? "" : words(e) });
    e = button;
    if (e.tagName === "LABEL" && e.control) e = e.control;
    const sends = x => /^(submit|image)$/.test(x.type || "") && !!x.form;
    if (key && e.matches("select")) return found({});
    if (e.matches(TYPED)) {
      if (!/enter$/.test(key || "") || !e.form) return found({});
      e = [...e.form.elements].find(sends) || e.form.querySelector("input[type=image]");
      if (!e) return found({});
    }
    const tick =
        /^(checkbox|radio)$/.test(e.type || "") || /^(checkbox|radio|switch)$/.test(e.getAttribute("role") || ""),
      form = e.form || e.closest("form");
    const text = words(e) || (e.labels && e.labels[0] ? words(e.labels[0]) : "");
    return found({
      label: text,
      pays: !tick && orders(text),
      link: leads(e) && !form,
      tick,
      card: sends(e) && !!form.querySelector("[autocomplete^=cc-], [name*=cardnumber i], [name*=cvc i], [name*=cvv i]"),
    });
  };
})();
