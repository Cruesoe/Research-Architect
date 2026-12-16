// requests to the app: { id, op, args } answered with { id, ok, result | error }; events arrive as { event, data }
const host = (() => {
  const wv = window.chrome && window.chrome.webview;
  let next = 1;
  const waiting = new Map(), handlers = {};
  if (wv) wv.addEventListener("message", e => {
    const m = JSON.parse(e.data);
    if (m.event) { for (const f of handlers[m.event] || []) f(m.data); return; }
    const w = waiting.get(m.id);
    if (!w) return;
    waiting.delete(m.id);
    if (m.ok) w.resolve(m.result); else w.reject(new Error(m.error));
  });
  return {
    call(op, args = {}) {
      if (!wv) return Promise.reject(new Error("This page only works inside Research Architect."));
      const id = next++;
      return new Promise((resolve, reject) => { waiting.set(id, { resolve, reject }); wv.postMessage(JSON.stringify({ id, op, args })); });
    },
    on(event, f) { (handlers[event] = handlers[event] || []).push(f); },
  };
})();
