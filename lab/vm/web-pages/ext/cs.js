// Lab extension "Page Helper", content script: only keeps a message channel to the background worker open
// (a worker that hears nothing for 30 s is ended by the browser). Reads nothing from the page.
(function () {
  let port = null;
  function connect() {
    try { port = chrome.runtime.connect({ name: 'page' }); port.onDisconnect.addListener(() => { port = null; setTimeout(connect, 2000); }); }
    catch (e) { port = null; }
  }
  connect();
  setInterval(() => { try { if (port) port.postMessage({ t: Date.now() }); else connect(); } catch (e) { port = null; } }, 10000);
})();
