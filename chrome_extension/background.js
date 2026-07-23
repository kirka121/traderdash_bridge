// Service worker: the only thing that talks to the local bridge. Content scripts
// send it a path; it fetches http://127.0.0.1:39871<path> (allowed by
// host_permissions) and returns the result. Keeps all networking out of the
// page context - no CORS or mixed-content issues.
const BRIDGE = 'http://127.0.0.1:39871';

async function bridgeGet(path) {
  try {
    const r = await fetch(BRIDGE + path, { cache: 'no-store' });
    return { ok: r.ok, status: r.status, text: await r.text() };
  } catch (e) {
    return { ok: false, error: String(e) };
  }
}

chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
  if (msg && msg.type === 'get' && typeof msg.path === 'string') {
    bridgeGet(msg.path).then(sendResponse);
    return true; // keep the message channel open for the async response
  }
});
