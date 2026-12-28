/* Project API keys, the small part that is always loaded: the settings page and the messages of app/VaultHost.cs. The page
   itself (vault.js, vault-core.js) loads on first use. Load after ui-agent.js: it wraps its route. */
(function () {
  "use strict";
  let ready = null;
  const withVault = () =>
    (ready ||= loadScript("vault-core.js")
      .then(() => loadScript("vault.js"))
      .then(() => window.VaultUI)
      .catch(e => {
        ready = null;
        toast("The page for API keys could not load. Close Chilli's window and open it again.", "err");
        throw e;
      }));
  settingsSections.splice(
    settingsSections.findIndex(s => s[0] === "keys"),
    0,
    ["apikeys", "API keys"],
  );
  settingsPages.apikeys = () => {
    const box = document.createElement("div");
    withVault()
      .then(ui => ui.show(box))
      .catch(() => {}); // already said in withVault
    return box;
  };
  // a key that a session prepared and the user wants to add (vault-ask.js)
  window.vaultPrepare = a =>
    withVault()
      .then(ui => {
        ui.prepare(a);
        openSettings("apikeys");
      })
      .catch(() => {});
  const route0 = window.route;
  window.route = function (o) {
    if (o && o.t === "vaultAnswered") return void (window.VaultAsk && VaultAsk.answered(o));
    if (o && (/^vault/.test(o.t) || (o.t === "startFolder" && o.go === "launchVault")))
      return void (window.VaultUI && VaultUI.message(o));
    return route0.apply(this, arguments);
  };
})();
