/* The chats with a local model in the list of sessions: one card for each open chat, below the sessions. Always loaded and small.
   Only ids and titles are remembered here; the chats are kept by the window (app/ChatHost.cs) and shown by chat.js. */
(function () {
  "use strict";
  const MOST = 20,
    ID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/;
  const saved = store.get("chatTabs", []);
  let list = (Array.isArray(saved) ? saved : [])
      .filter(c => c && ID.test(c.id))
      .slice(0, MOST)
      .map(c => ({ id: c.id, title: cleanText(String(c.title || "Chat"), 80) })),
    busy = "", // the chat that is being answered
    done = new Set(); // answered while another page was in front
  const page = () => (window.ChatUI && ChatUI.isOpen() ? ChatUI.current() : null); // null = a session is in front
  const save = () => store.set("chatTabs", list);

  // the chat on the screen; without an id it is a new one, which gets its place with the first message
  function shown(id, title) {
    if (id) {
      const old = list.find(c => c.id === id);
      done.delete(id);
      if (old) old.title = title;
      else {
        list.push({ id, title });
        // the page in front is the newest, so the oldest one gives its place away. The chat itself stays
        if (list.length > MOST) list.shift();
      }
      save();
    }
    drawCards();
  }
  // the titles the window knows now; a chat that was deleted loses its card
  function known(chats) {
    const titles = new Map(chats.map(c => [c.id, c.title]));
    const p = page(); // a chat that began just now may be newer than this list
    const next = list
      .filter(c => titles.has(c.id) || (p && p.id === c.id))
      .map(c => ({ id: c.id, title: cleanText(titles.get(c.id) || c.title, 80) }));
    if (JSON.stringify(next) === JSON.stringify(list)) return;
    list = next;
    save();
    drawCards();
  }
  function working(id) {
    if (busy === id) return;
    busy = id;
    drawCards();
  }
  function ended(id) {
    busy = "";
    const p = page();
    if (list.some(c => c.id === id) && !(p && p.id === id)) done.add(id);
    drawCards();
  }
  const show = id => localModels.chat(id ? { id } : {});
  function close(id) {
    const at = list.findIndex(c => c.id === id),
      p = page(),
      front = !!p && p.id === id;
    if (at >= 0) list.splice(at, 1);
    done.delete(id);
    save();
    const next = list[Math.min(Math.max(at, 0), list.length - 1)];
    if (window.ChatUI) ChatUI.forget(id);
    if (front && next) show(next.id);
    else if (front) ChatUI.close();
    drawCards();
  }

  function card(c, front) {
    const d = document.createElement("div"),
      icon = document.createElement("div"),
      text = document.createElement("div"),
      name = document.createElement("div"),
      title = document.createElement("span"),
      state = document.createElement("i"),
      line = document.createElement("div"),
      x = document.createElement("button");
    const works = !!c.id && busy === c.id;
    d.className =
      "card chatcard" + (front ? " on" : "") + (works ? " busy s-work" : done.has(c.id) ? " done s-done" : " s-quiet");
    d.title = c.title;
    d.tabIndex = 0;
    d.setAttribute("role", "button");
    if (front) d.setAttribute("aria-current", "page");
    d.onclick = () => show(c.id);
    d.onkeydown = e => {
      if (e.target !== d || (e.key !== "Enter" && e.key !== " ")) return;
      e.preventDefault();
      show(c.id);
    };
    d.onauxclick = e => e.button === 1 && close(c.id);
    icon.className = "ci";
    icon.innerHTML = svg("chat");
    text.className = "ct";
    name.className = "a";
    title.textContent = c.title;
    state.className = "st";
    line.className = "b";
    line.textContent = works ? "answering…" : done.has(c.id) ? "answered" : "chat, local model";
    name.append(title, state);
    text.append(name, line);
    x.type = "button";
    x.className = "cx chatx";
    x.title = "Close this chat. It stays in your chats.";
    x.setAttribute("aria-label", "Close " + c.title);
    x.innerHTML = svg("close");
    x.onclick = e => {
      e.stopPropagation();
      close(c.id);
    };
    d.append(icon, text, x);
    return d;
  }
  const drawCards0 = window.drawCards;
  window.drawCards = function () {
    const result = drawCards0.apply(this, arguments);
    const box = $("#cards"),
      p = page(),
      q = $("#tq").value.trim().toLowerCase();
    const focused = document.activeElement && document.activeElement.closest(".chatcard");
    const at = focused ? [...$$("#cards .chatcard")].indexOf(focused) : -1;
    for (const old of [...$$("#cards .chatcard,#cards .chathead")]) old.remove(); // the list may have kept its cards for now
    const all = p && !p.id ? [...list, { id: "", title: "New chat" }] : list,
      match = all.filter(c => !q || c.title.toLowerCase().includes(q));
    if (!match.length) return result;
    const note = box.querySelector(".note");
    if (note) note.remove();
    if (p) for (const other of $$("#cards .card.on")) other.classList.remove("on"); // the chat is in front of that session
    const head = document.createElement("div"),
      name = document.createElement("span"),
      count = document.createElement("span");
    head.className = "ghead sec chathead";
    name.className = "gname";
    name.textContent = "Chats";
    count.className = "gn";
    count.textContent = match.length;
    head.append(name, count);
    const cards = match.map(c => card(c, !!p && p.id === c.id));
    const tail = box.querySelector(".gtail"); // the empty space below the list stays the last
    if (tail) tail.before(head, ...cards);
    else box.append(head, ...cards);
    if (at >= 0 && cards[at]) cards[at].focus();
    return result;
  };
  window.ChatTabs = { shown, known, working, ended, close };
  if (list.length) drawCards();
})();
