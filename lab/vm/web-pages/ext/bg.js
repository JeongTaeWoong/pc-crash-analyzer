// Lab extension "Page Helper" (pc-crash-analyzer, lab/vm/web-pages/ext). Written 2026-12-03.
// What it is for: a browser extension whose BACKGROUND worker keeps one CPU core busy - the user sees a slow browser
// and no tab that is to blame. It reads nothing from pages and uses no network.
// START_DELAY_MS after the worker starts it begins to work; it gives the thread back every 900 ms so that the browser's
// own liveness checks are answered (a worker that never returns is ended by the browser).
const START_DELAY_MS = 20000;
let working = false;
function spin(ms) { const t = Date.now(); let x = 0; while (Date.now() - t < ms) { x = (x * 31 + 7) % 1000003; } return x; }
function work() { spin(900); setTimeout(work, 0); }
function begin() { if (working) return; working = true; setTimeout(work, START_DELAY_MS); }
// A background worker is ended after 30 s without an event. Three things keep this one alive: messages from the pages'
// content script (cs.js), an extension API call every 20 s, and an alarm that starts it again if it was ended anyway.
chrome.runtime.onConnect.addListener((port) => { port.onMessage.addListener(() => {}); begin(); });
chrome.alarms.onAlarm.addListener(() => { begin(); });
try { chrome.alarms.create('tick', { periodInMinutes: 0.5 }); } catch (e) { }
setInterval(() => { try { chrome.runtime.getPlatformInfo(() => {}); } catch (e) { } }, 20000);
begin();
