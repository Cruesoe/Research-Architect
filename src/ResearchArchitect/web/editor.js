// The research tree editor: cards, prerequisites, unlocks and the details panel. Changes are saved to the project file as they're made.
// vanilla draws 190 px per column unit and 100 px per row unit, with 140 x 50 cards; the grid is whole columns and rows every 0.7
const UX = 190, UY = 100, PAD = 30, CW = 140, CH = 50, ROW = 0.7;
const KINDS = { building: "Building", item: "Item", plant: "Plant", creature: "Creature", floor: "Floor", surgery: "Surgery", ritual: "Ritual", vehicle: "Vehicle" };
const COLLS = ["items", "prereqs", "costs", "cards", "tech"];
const blank = () => ({ items: {}, prereqs: {}, costs: {}, cards: {}, tech: {} });
const S = { projects: [], byD: {}, base: {}, edits: blank(), built: blank(), tabs: {}, meta: {},
  tab: "Main", gone: new Set(), emptied: new Map(), sel: null, zoom: 0.8, q: "", ready: false, hideGone: false };
try { S.hideGone = localStorage.getItem("hideGone") === "1"; } catch (_) {}

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const docId = s => s.replace(/[^A-Za-z0-9_]/g, c => "-" + c.charCodeAt(0).toString(16) + "-");
const cap = s => s ? s[0].toUpperCase() + s.slice(1) : s;
const say = (t, bad) => { const s = document.getElementById("status"); s.textContent = t || ""; s.classList.toggle("bad", !!bad); };
const label = d => S.byD[d] ? cap(S.byD[d].l || d) : d;
// the Start card at column -1: not a project, what needs no research at game start
const isStart = d => !!(S.byD[d] && S.byD[d].start);
const real = () => S.projects.filter(p => !p.start);
const fmt = v => Math.round(v).toLocaleString("en-US");

// current state: saved changes over the tree as read
const pre = d => S.edits.prereqs[d] ? S.edits.prereqs[d].list : S.byD[d].pr;
const hid = d => (S.edits.prereqs[d] && S.edits.prereqs[d].hidden) || S.byD[d].hd || [];
const baseCost = d => +(S.byD[d].rc ?? S.byD[d].c) || 0;
const raw = d => S.edits.costs[d] || baseCost(d);
const cost = raw;
const tech = d => S.edits.tech[d] || S.byD[d].tl || "";
const ERAS = ["Animal", "Neolithic", "Medieval", "Industrial", "Spacer", "Ultra", "Archotech"];
// as last built
const bPre = d => S.built.prereqs[d] ? S.built.prereqs[d].list : S.byD[d].pr;
const bHid = d => (S.built.prereqs[d] && S.built.prereqs[d].hidden) || S.byD[d].hd || [];
const bRaw = d => S.built.costs[d] || baseCost(d);
const bTech = d => S.built.tech[d] || S.byD[d].tl || "";
const bItemTo = (from, key) => { const m = S.built.items[docId(from + "|" + key)]; return m ? m.to : from; };
const same = (a, b) => a.length === b.length && a.every(x => b.includes(x));
// positions: saved over the mod's own
const authored = d => ({ x: S.byD[d].x, y: S.byD[d].y, t: S.byD[d].t });
const kept = q => q && (!q.t || q.t in S.tabs) ? q : null;
const pos = d => kept(S.edits.cards[d]) || authored(d);
const bPos = d => kept(S.built.cards[d]) || authored(d);
const tabOf = d => pos(d).t;
const samePos = (a, b) => Math.abs(a.x - b.x) < 0.001 && Math.abs(a.y - b.y) < 0.001 && a.t === b.t;
const rnd = v => Math.round(v * 100) / 100;
const slotOf = q => ({ c: Math.max(0, Math.round(q.x)), r: Math.max(0, Math.round(q.y / ROW)) });
const slotPos = s => ({ x: s.c, y: rnd(s.r * ROW) });
const sameSlot = (a, b) => a.c === b.c && a.r === b.r;
const slotText = q => { const s = slotOf(q); return `column ${s.c}, row ${s.r}`; };

// saved changes are kept as the project file stores them: one entry per change, keyed by id
function fromDocs(docs) {
  const out = blank();
  for (const c of COLLS) for (const [id, v] of Object.entries((docs && docs[c]) || {})) {
    if (!v) continue;
    if (c === "items") out.items[id] = v;
    else if (c === "costs") { if (v.d && v.cost > 0) out.costs[v.d] = v.cost; }
    else if (c === "tech") { if (v.d && v.tl) out.tech[v.d] = v.tl; }
    else if (c === "cards") { if (v.d && v.t) out.cards[v.d] = { x: +v.x, y: +v.y, t: v.t }; }
    else if (v.d) out.prereqs[v.d] = { list: v.list || [], hidden: v.hidden };
  }
  return out;
}

const Editor = {
  load(data, edits, built) {
    S.projects = data.projects.filter(p => !p.na);
    S.base = {}; S.sel = null;
    S.byD = Object.fromEntries(S.projects.map(p => [p.d, p]));
    S.tabs = data.tabs || {};
    S.meta = data.meta || {};
    if (!(S.tab in S.tabs) || !S.projects.some(p => p.t === S.tab)) S.tab = "Main" in S.tabs ? "Main" : Object.keys(S.tabs)[0];
    for (const p of S.projects)
      S.base[p.d] = p.u.map((l, i) => {
        const rs = p.ur[i] || [], at = rs.filter(r => r[6]);
        // made only at benches that need research: [.., bench defName, bench label] on the ref
        return { key: p.ud[i], l, k: p.uk[i], pks: [...new Set(rs.map(r => r[3]).filter(Boolean))], refs: rs.map(r => r.slice(0, 3).join("|")), at: at.map(r => r[7] || r[6]), atRefs: at.map(r => r.slice(0, 3).join("|")) };
      });
    S.edits = fromDocs(edits);
    S.built = fromDocs(built);
    S.ready = true;
  },
  render: () => render(),
  unbuilt: () => unbuilt(),
  // changes naming a project the tree no longer has: [collection, id, text]
  orphans() {
    const out = [];
    for (const [id, m] of Object.entries(S.edits.items)) if (!S.byD[m.from] || !S.byD[m.to]) out.push(["items", id, `${cap(m.label || m.key)} moved to ${m.to}`]);
    for (const c of ["prereqs", "costs", "tech", "cards"]) for (const d of Object.keys(S.edits[c])) if (!S.byD[d]) out.push([c, docId(d), `${d}: ${c === "prereqs" ? "prerequisites" : c === "cards" ? "position" : c === "costs" ? "cost" : "tech level"}`]);
    return out;
  },
  forget(c, id) { delete S.edits[c][id]; for (const d of Object.keys(S.edits[c])) if (docId(d) === id) delete S.edits[c][d]; },
};

// null while a project still unlocks something; once emptied, { to }: the project most of its items went to (its first prerequisite
// when everything went to Start), or to null when the build can't pick one (a tie, or all to Start with no prerequisite)
function emptiedAll(items) {
  const went = {};
  for (const q in items) if (!isStart(q)) for (const i of items[q]) if (i.from !== q) { const c = went[i.from] || (went[i.from] = {}); c[q] = (c[q] || 0) + 1; }
  const out = new Map();
  for (const p of S.projects) {
    const d = p.d;
    if (isStart(d) || !S.base[d].length || items[d].length) continue;
    const counts = went[d] || {};
    const top = Math.max(0, ...Object.values(counts)), best = Object.keys(counts).filter(q => counts[q] === top);
    out.set(d, !best.length ? { to: pre(d)[0] || null, tied: [] } : best.length === 1 ? { to: best[0], tied: [] } : { to: null, tied: best });
  }
  return out;
}
const emptied = d => S.emptied.get(d) || null;

function itemsNow() {
  const out = {};
  for (const p of S.projects) out[p.d] = [];
  const moveOf = (d, it) => { const mv = S.edits.items[docId(d + "|" + it.key)]; return mv && S.byD[mv.to] && mv.to !== d ? mv.to : null; };
  // a bench-made item that moves gets research of its own, so it leaves every bench's project listing it by the same recipe
  const left = new Set();
  for (const p of S.projects) for (const it of S.base[p.d]) if (it.atRefs.length && moveOf(p.d, it)) it.atRefs.forEach(r => left.add(it.key + "|" + r));
  for (const p of S.projects) for (const it of S.base[p.d]) {
    const to = moveOf(p.d, it) || p.d;
    if (to === p.d && it.atRefs.length && it.atRefs.some(r => left.has(it.key + "|" + r))) continue;
    if (isStart(to) && it.k === "surgery") continue;
    out[to].push({ ...it, from: p.d, moved: to !== p.d });
  }
  for (const d in out) { const seen = new Set(); out[d] = out[d].filter(i => !seen.has(i.key) && seen.add(i.key)).sort((a, b) => a.l.localeCompare(b.l)); }
  return out;
}

// an item whose def field names several projects unlocks once all are done: it shows only under the one finished last (one that needs
// the others, else the later era, the one with more projects before it, the one further right on the same tab, the dearest),
// with the others it still needs; an item unlocked by more than one project then shows once, under the first of them
function unlocked(items) {
  const anc = {};
  const ancestors = d => {
    if (anc[d]) return anc[d];
    const s = anc[d] = new Set();
    const walk = q => { if (!S.byD[q]) return; for (const r of pre(q).concat(hid(q))) if (!s.has(r)) { s.add(r); walk(r); } };
    walk(d);
    return s;
  };
  const after = (q, d) => {
    if (isStart(d)) return !isStart(q);
    if (isStart(q) || ancestors(d).has(q)) return false;
    if (ancestors(q).has(d)) return true;
    const eq = ERAS.indexOf(tech(q)), ed = ERAS.indexOf(tech(d));
    if (eq !== ed) return eq > ed;
    const nq = ancestors(q).size, nd = ancestors(d).size;
    if (nq !== nd) return nq > nd;
    if (tabOf(q) === tabOf(d) && pos(q).x !== pos(d).x) return pos(q).x > pos(d).x;
    return cost(q) > cost(d);
  };
  const and = i => i.refs.filter(r => !i.atRefs.includes(r));
  const by = {};
  for (const d in items) for (const i of items[d]) for (const r of and(i)) (by[i.key + "#" + r] = by[i.key + "#" + r] || new Set()).add(d);
  const out = {};
  for (const d in items) out[d] = items[d].flatMap(i => {
    const rs = and(i);
    if (!rs.length) return [i];
    const others = rs.map(r => [...by[i.key + "#" + r]].filter(q => q !== d));
    const open = others.filter(o => !o.some(q => after(q, d)));
    if (!open.length) return [];
    const also = open.map(o => o.filter(q => !ancestors(d).has(q))).sort((a, b) => a.length - b.length)[0];
    return [also.length ? { ...i, also } : i];
  });
  const first = {};
  for (const d in out) for (const i of out[d]) if (!(i.key in first) || after(first[i.key], d)) first[i.key] = d;
  for (const d in out) out[d] = out[d].filter(i => first[i.key] === d);
  return out;
}

// changes not yet built: [kind, project or item id]; items mark the project they leave and the one they join
function unbuilt() {
  const out = [];
  for (const id of new Set([...Object.keys(S.edits.items), ...Object.keys(S.built.items)])) {
    const m = S.edits.items[id] || S.built.items[id];
    const to = S.edits.items[id] ? S.edits.items[id].to : m.from, was = bItemTo(m.from, m.key);
    if (S.byD[m.from] && to !== was) out.push({ kind: "item", m, to, was });
  }
  for (const d of new Set([...Object.keys(S.edits.prereqs), ...Object.keys(S.built.prereqs)]))
    if (S.byD[d] && !(same(pre(d), bPre(d)) && same(hid(d), bHid(d)))) out.push({ kind: "prereqs", d });
  for (const d of new Set([...Object.keys(S.edits.costs), ...Object.keys(S.built.costs)]))
    if (S.byD[d] && raw(d) !== bRaw(d)) out.push({ kind: "cost", d });
  for (const d of new Set([...Object.keys(S.edits.tech), ...Object.keys(S.built.tech)]))
    if (S.byD[d] && tech(d) !== bTech(d)) out.push({ kind: "tech", d });
  for (const d of new Set([...Object.keys(S.edits.cards), ...Object.keys(S.built.cards)]))
    if (S.byD[d] && !samePos(pos(d), bPos(d))) out.push({ kind: "card", d });
  return out;
}
function pending() {
  const s = new Set();
  for (const c of unbuilt()) { if (c.kind === "item") { s.add(c.to); s.add(c.was); } else s.add(c.d); }
  return s;
}

let lastItems = null;
function render() {
  if (!S.ready) return;
  const all = itemsNow();
  S.emptied = emptiedAll(all);
  const items = lastItems = unlocked(all);
  S.gone = new Set(S.emptied.keys());
  const pick = document.getElementById("tabpick");
  const tabKeys = Object.keys(S.tabs).filter(t => t === S.tab || S.projects.some(p => tabOf(p.d) === t))
    .sort((a, b) => a === "Main" ? -1 : b === "Main" ? 1 : cap(S.tabs[a] || a).localeCompare(cap(S.tabs[b] || b)));
  pick.replaceChildren(...tabKeys.map(t => new Option(`${cap(S.tabs[t] || t)} (${real().filter(p => tabOf(p.d) === t).length})`, t)));
  pick.value = S.tab;
  tree(items);
  panel(items);
  if (typeof Shell !== "undefined") Shell.changed();
}

function matches(p, items) {
  const q = S.q.trim().toLowerCase();
  if (!q) return null;
  return (p.l || "").toLowerCase().includes(q) || p.d.toLowerCase().includes(q) || items[p.d].some(i => i.l.toLowerCase().includes(q) || i.key.toLowerCase().includes(q));
}

function tree(items) {
  const NS = "http://www.w3.org/2000/svg";
  const list = S.projects.filter(p => tabOf(p.d) === S.tab && !(S.hideGone && S.gone.has(p.d)));
  const shown = new Set(list.map(p => p.d));
  // the Start card sits a column left of the leftmost project (column -1 unless a mod places projects there); the tree starts at it
  const minX = Math.min(0, ...list.filter(p => !p.start).map(p => pos(p.d).x));
  const startX = Math.min(-1, Math.floor(minX) - 1);
  S.xo = -(list.some(p => p.start) ? startX : Math.floor(minX));
  const at = d => { const q = isStart(d) ? { x: startX, y: pos(d).y } : pos(d); return [PAD + (q.x + S.xo) * UX, PAD + q.y * UY]; };
  let cols = 0, rows = 0;
  for (const p of list) { const s = slotOf(pos(p.d)); cols = Math.max(cols, s.c); rows = Math.max(rows, s.r); }
  cols += 2 + S.xo; rows += 1;
  const w = PAD * 2 + (cols - 1) * UX + CW, h = PAD * 2 + (rows - 1) * ROW * UY + CH;
  const sizer = document.getElementById("sizer"), canvas = document.getElementById("canvas");
  sizer.style.width = w * S.zoom + "px"; sizer.style.height = h * S.zoom + "px";
  canvas.style.width = w + "px"; canvas.style.height = h + "px";
  canvas.style.transform = `scale(${S.zoom})`;
  const touched = pending();
  const svg = document.createElementNS(NS, "svg");
  svg.setAttribute("width", w); svg.setAttribute("height", h);
  for (let c = 0; c < cols; c++) {
    const t = document.createElementNS(NS, "text"); t.setAttribute("class", "axis"); t.setAttribute("x", PAD + c * UX + 2); t.setAttribute("y", PAD - 10); t.textContent = c - S.xo; svg.append(t);
    for (let r = 0; r < rows; r++) {
      const s = document.createElementNS(NS, "rect");
      s.setAttribute("class", "slot"); s.setAttribute("x", PAD + c * UX); s.setAttribute("y", PAD + r * ROW * UY);
      s.setAttribute("width", CW); s.setAttribute("height", CH); s.setAttribute("rx", 6);
      svg.append(s);
    }
  }
  for (let r = 0; r < rows; r++) { const t = document.createElementNS(NS, "text"); t.setAttribute("class", "axis"); t.setAttribute("x", 4); t.setAttribute("y", PAD + r * ROW * UY + CH / 2 + 4); t.textContent = r; svg.append(t); }
  const line = (from, to, cls) => {
    const [x1, y1] = at(from), [x2, y2] = at(to);
    const a = [x1 + CW, y1 + CH / 2], b = [x2, y2 + CH / 2], mx = (a[0] + b[0]) / 2;
    const path = document.createElementNS(NS, "path");
    path.setAttribute("d", `M${a[0]},${a[1]} C${mx},${a[1]} ${mx},${b[1]} ${b[0]},${b[1]}`);
    if (cls) path.setAttribute("class", cls);
    svg.append(path);
  };
  for (const p of list) for (const d of pre(p.d)) if (shown.has(d)) line(d, p.d, S.sel === p.d || S.sel === d ? "hot" : "");
  if (S.sel && shown.has(S.sel)) for (const d of hid(S.sel)) if (shown.has(d)) line(d, S.sel, "hidden");
  const nodes = [svg];
  for (const p of list) {
    const [x, y] = at(p.d);
    const m = matches(p, items);
    const gone = emptied(p.d), stuck = gone && !gone.to;
    const c = el("button", "card" + (touched.has(p.d) ? " changed" : "") + (stuck ? " bad" : "") + (S.sel === p.d ? " sel" : "") + (m === false ? " dim" : "") + (gone ? " gone" : "") + (p.start ? " start" : ""));
    c.type = "button";
    c.style.left = x + "px"; c.style.top = y + "px"; c.style.width = CW + "px"; c.style.height = CH + "px";
    c.dataset.d = p.d;
    c.title = p.start ? "Start: not a research project; what needs no research at game start"
      : `${cap(p.l || p.d)} (${p.s}${tech(p.d) ? ", " + tech(p.d) : ""})` + (stuck ? ": nothing left to unlock and no single project to take its place" : gone ? `: nothing left to unlock (replaced by ${label(gone.to)})` : "");
    c.append(el("span", "t", p.start ? "Start" : cap(p.l || p.d)));
    if (!p.start) c.append(el("span", "m", cost(p.d) ? fmt(cost(p.d)) : ""));
    c.onclick = () => { if (dragEnded) { dragEnded = false; return; } select(p.d); };
    if (!p.start) c.addEventListener("pointerdown", cardDown);
    nodes.push(c);
  }
  canvas.replaceChildren(...nodes);
  fitScroll();
}

// the project on that square of a tab, other than `except`; emptied projects never take one
function occupant(tab, s, except) {
  for (const p of S.projects) if (p.d !== except && !p.start && !S.gone.has(p.d) && tabOf(p.d) === tab && sameSlot(slotOf(pos(p.d)), s)) return p.d;
  return null;
}

// moves a card to a square on its tab, swapping with the card already there
function place(d, s) {
  const tab = tabOf(d), from = pos(d), target = slotPos(s);
  if (sameSlot(slotOf(from), s) && samePos(from, { ...target, t: tab })) { render(); return; }
  const other = occupant(tab, s, d);
  const moves = [{ d, x: target.x, y: target.y, t: tab }];
  if (other) moves.push({ d: other, x: from.x, y: from.y, t: tab });
  setCards(moves);
  say(other ? `Swapped with ${label(other)}.` : "");
}

// moves a card to another tab: back on its mod's tab it takes its mod's own square when free; elsewhere it keeps its square when free,
// else takes the first free one down that column, then in the columns to its right
const TAB_ROWS = 14;
function toTab(d, t) {
  if (t === tabOf(d)) return;
  const own = authored(d);
  let q = own;
  if (t !== own.t || occupant(t, slotOf(own), d)) {
    let s = slotOf(pos(d));
    while (occupant(t, s, d)) s = s.r + 1 < TAB_ROWS ? { c: s.c, r: s.r + 1 } : { c: s.c + 1, r: 0 };
    q = slotPos(s);
  }
  setCards([{ d, x: q.x, y: q.y, t }]);
  select(d, true);
  say(`${label(d)} moved to the ${cap(S.tabs[t] || t)} tab, ${slotText(q)}.`);
}

let dragEnded = false;
function cardDown(e) {
  if (e.button !== 0) return;
  const c = e.currentTarget, d = c.dataset.d;
  const start = { x: e.clientX, y: e.clientY, left: parseFloat(c.style.left), top: parseFloat(c.style.top) };
  let moving = false, ghost = null, target = null;
  const move = ev => {
    const dx = (ev.clientX - start.x) / S.zoom, dy = (ev.clientY - start.y) / S.zoom;
    if (!moving && Math.hypot(dx, dy) < 5) return;
    if (!moving) {
      try { c.setPointerCapture(ev.pointerId); } catch (_) {}
      ghost = el("div", "ghost"); ghost.style.width = CW + "px"; ghost.style.height = CH + "px";
      c.parentNode.insertBefore(ghost, c);
      c.classList.add("dragging");
      moving = true;
    }
    const left = start.left + dx, top = start.top + dy;
    c.style.left = left + "px"; c.style.top = top + "px";
    target = slotOf({ x: (left - PAD) / UX - S.xo, y: (top - PAD) / UY });
    const q = slotPos(target);
    ghost.style.left = PAD + (q.x + S.xo) * UX + "px"; ghost.style.top = PAD + q.y * UY + "px";
    ghost.classList.toggle("swap", !!occupant(S.tab, target, d));
  };
  const up = ev => {
    c.removeEventListener("pointermove", move); c.removeEventListener("pointerup", up); c.removeEventListener("pointercancel", up);
    if (!moving) return;
    dragEnded = true;
    setTimeout(() => { dragEnded = false; }, 0);
    if (ghost) ghost.remove();
    c.classList.remove("dragging");
    S.sel = d;
    if (ev.type === "pointercancel" || !target) { render(); return; }
    place(d, target);
  };
  c.addEventListener("pointermove", move); c.addEventListener("pointerup", up); c.addEventListener("pointercancel", up);
}

// one change at a time to the project file, in order; a failed save puts the change back
let queue = Promise.resolve();
function persist(writes, revert) {
  queue = queue.then(async () => {
    try { for (const [c, id, val] of writes) await host.call("set", { coll: c, id, value: val }); }
    catch (e) { revert(); render(); say(e.message, true); }
  });
  return queue;
}

// several moves at once: one redraw, then one write per card; a card back at the mod's own position has no saved change
function setCards(moves) {
  const prev = {}, writes = [];
  for (const { d, x, y, t } of moves) {
    prev[d] = S.edits.cards[d];
    const q = { x: rnd(x), y: rnd(y), t };
    const base = samePos(q, authored(d));
    if (base) delete S.edits.cards[d]; else S.edits.cards[d] = q;
    writes.push(["cards", docId(d), base ? null : { d, ...q }]);
  }
  render();
  persist(writes, () => { for (const d in prev) { if (prev[d]) S.edits.cards[d] = prev[d]; else delete S.edits.cards[d]; } });
}

// no vertical scroll bar when only the bottom padding would overflow
function fitScroll() {
  const view = document.getElementById("view");
  view.style.overflowY = "auto";
  if (view.scrollHeight - view.clientHeight <= PAD * S.zoom + 1) view.style.overflowY = "hidden";
}

function select(d, scroll) {
  S.sel = S.sel === d && !scroll ? null : d;
  if (scroll && d) S.tab = tabOf(d);
  const view = document.getElementById("view"), vx = view.scrollLeft, vy = view.scrollTop;
  render();
  view.scrollLeft = vx; view.scrollTop = vy;
  const c = d && document.querySelector(`.card[data-d="${CSS.escape(d)}"]`);
  if (c) { c.focus({ preventScroll: true }); if (scroll) c.scrollIntoView({ block: "center", inline: "center" }); }
}

function write(name, id, val, revert) {
  render();
  persist([[name, id, val]], revert);
}

function setTech(d, t) {
  const prev = S.edits.tech[d];
  if (!t || t === (S.byD[d].tl || "")) { t = ""; delete S.edits.tech[d]; } else S.edits.tech[d] = t;
  write("tech", docId(d), t ? { d, tl: t } : null, () => { if (prev) S.edits.tech[d] = prev; else delete S.edits.tech[d]; });
}

function setCost(d, c) {
  const prev = S.edits.costs[d];
  if (!c || c === baseCost(d)) { c = 0; delete S.edits.costs[d]; } else S.edits.costs[d] = c;
  write("costs", docId(d), c ? { d, cost: c } : null, () => { if (prev) S.edits.costs[d] = prev; else delete S.edits.costs[d]; });
}

function reaches(from, target, seen = new Set()) {
  if (from === target) return true;
  if (seen.has(from) || !S.byD[from]) return false;
  seen.add(from);
  return pre(from).concat(hid(from)).some(d => reaches(d, target, seen));
}

function setPre(d, list, hidden = hid(d)) {
  const p = S.byD[d], prev = S.edits.prereqs[d];
  const base = same(list, p.pr) && same(hidden, p.hd || []);
  if (base) delete S.edits.prereqs[d]; else S.edits.prereqs[d] = { list, hidden };
  write("prereqs", docId(d), base ? null : { d, list, hidden }, () => { if (prev) S.edits.prereqs[d] = prev; else delete S.edits.prereqs[d]; });
}

// moves an item, with every item that shares a def field with it in its original project
function moveItem(from, key, to) {
  const it = S.base[from] && S.base[from].find(i => i.key === key);
  if (!it) return;
  const group = S.base[from].filter(i => i.refs.some(r => it.refs.includes(r)));
  const prev = {}, writes = [];
  for (const g of group) {
    const id = docId(from + "|" + g.key);
    prev[id] = S.edits.items[id];
    if (to === from) delete S.edits.items[id]; else S.edits.items[id] = { key: g.key, from, to, label: g.l };
    writes.push(["items", id, S.edits.items[id] || null]);
  }
  render();
  say(group.length > 1 ? `Moved ${group.length} items together: they come from the same def.` : "");
  persist(writes, () => { for (const id in prev) { if (prev[id]) S.edits.items[id] = prev[id]; else delete S.edits.items[id]; } });
}

// item moves list the Start card first, greyed out when withStart is false; prerequisite lists leave withStart out and never show it
function projectOptions(sel, exclude, placeholder, withStart) {
  sel.append(new Option(placeholder, ""));
  for (const p of S.projects.filter(p => p.start && withStart !== undefined && !exclude.has(p.d))) {
    const o = new Option(withStart ? "Start (no research)" : "Start: not while only a bench that needs research makes it", p.d);
    o.disabled = !withStart;
    sel.append(o);
  }
  for (const p of real().filter(p => !exclude.has(p.d)).sort((a, b) => (a.l || "").localeCompare(b.l || "")))
    sel.append(new Option(cap(p.l || p.d), p.d));
}

function panel(items) {
  const box = document.getElementById("panel");
  const p = S.byD[S.sel];
  if (!p) { box.replaceChildren(el("p", "empty", "Select a project to see its details.")); delete box.dataset.d; return; }
  const head = el("div", "head");
  const back = el("button", "btn", "← Close"); back.type = "button"; back.onclick = () => select(p.d);
  head.append(back);
  const parts = [head, el("h3", null, p.start ? "Start" : cap(p.l || p.d))];
  if (p.start) {
    parts.push(el("div", "sub", "Not a research project"));
    parts.push(el("p", "desc", "What needs no research at game start. Move an item to a project to make it need that research; move one here to remove its research."));
  } else {
    parts.push(el("div", "sub", `${p.d} · ${p.s} · ${slotText(pos(p.d))}`));
    const gone = emptied(p.d);
    if (gone && gone.to) parts.push(el("p", "note", `Nothing left to unlock: it will be removed, and anything that needs it will need ${label(gone.to)} instead.`));
    else if (gone && gone.tied.length) parts.push(el("p", "note", `Nothing left to unlock, but its items went equally to ${gone.tied.map(label).join(" and ")}: move one more item so one has more.`));
    else if (gone) parts.push(el("p", "note", "Nothing left to unlock, its items all went to Start and it has no prerequisite to take its place. Give it a prerequisite or an item."));
    if (p.ds) parts.push(el("p", "desc", p.ds));

    // label beside its control, to keep the panel short
    const props = el("div", "props");
    const prop = (name, node) => props.append(el("span", "pl", name), node);
    parts.push(props);
    const ts = document.createElement("select");
    ts.setAttribute("aria-label", "Tech level");
    for (const e of ERAS) ts.append(new Option(e + (e === p.tl ? " (the mod's)" : ""), e));
    if (!ERAS.includes(tech(p.d))) ts.prepend(new Option(tech(p.d) || "None", tech(p.d)));
    ts.value = tech(p.d);
    ts.onchange = () => setTech(p.d, ts.value);
    prop("Tech", ts);

    const tb = document.createElement("select");
    tb.setAttribute("aria-label", "Tab");
    for (const t of Object.keys(S.tabs)) tb.append(new Option(cap(S.tabs[t] || t) + (t === p.t ? " (the mod's)" : ""), t));
    tb.value = tabOf(p.d);
    tb.onchange = () => toTab(p.d, tb.value);
    prop("Tab", tb);

    const f = el("div", "fields");
    const inp = el("input", "cost");
    inp.type = "text"; inp.inputMode = "numeric"; inp.value = String(raw(p.d));
    inp.setAttribute("aria-label", "Cost");
    inp.onchange = () => {
      const v = Math.round(+inp.value);
      if (!inp.isConnected || v === raw(p.d)) return;
      if (!(v > 0)) { say("A cost is a whole number above 0.", true); inp.value = String(raw(p.d)); return; }
      setCost(p.d, v);
    };
    f.append(inp, el("span", "k", "points"));
    if (raw(p.d) !== baseCost(p.d)) f.append(el("span", "k", `(the mods set ${fmt(baseCost(p.d))})`));
    prop("Cost", f);

    const box2 = el("div", "pre");
    const cur = pre(p.d), hd = hid(p.d);
    const chip = (d, hidden) => {
      const s = el("span", hidden ? "h" : null, label(d) + (hidden ? " (hidden)" : ""));
      const t = el("button", null, hidden ? "◉" : "◌"); t.type = "button";
      t.title = hidden ? "Make it a normal prerequisite" : "Make it a hidden prerequisite: still needed, but no line is drawn"; t.setAttribute("aria-label", t.title + ": " + label(d));
      t.onclick = () => hidden ? setPre(p.d, cur.concat(d), hd.filter(c => c !== d)) : setPre(p.d, cur.filter(c => c !== d), hd.concat(d));
      const x = el("button", null, "×"); x.type = "button"; x.setAttribute("aria-label", "Remove " + label(d));
      x.onclick = () => hidden ? setPre(p.d, cur, hd.filter(c => c !== d)) : setPre(p.d, cur.filter(c => c !== d), hd);
      s.append(t, x); box2.append(s);
    };
    for (const d of cur) chip(d, false);
    for (const d of hd) chip(d, true);
    if (!cur.length && !hd.length) box2.append(el("span", "h", "None"));
    const add = document.createElement("select");
    add.setAttribute("aria-label", "Add a prerequisite");
    projectOptions(add, new Set([p.d, ...cur, ...hd]), "Add a prerequisite…");
    add.onchange = () => {
      const d = add.value; if (!d) return;
      if (reaches(d, p.d)) { say(`${label(d)} already needs ${label(p.d)}, so that would make a loop.`, true); add.value = ""; return; }
      setPre(p.d, cur.concat(d), hd);
    };
    box2.append(add);
    prop("Needs", box2);
  }

  const list = items[p.d];
  parts.push(el("h4", null, `Unlocks (${list.length})`));
  const ib = el("div", "items");
  if (!list.length) ib.append(el("div", "item", "Nothing."));
  for (const it of list) {
    const row = el("div", "item" + (it.moved ? " in" : ""));
    const name = el("div");
    name.append(el("span", null, cap(it.l)), el("span", "k", KINDS[it.k] || it.k));
    if (it.at.length && !it.moved) name.append(el("span", "k", "made at " + [...new Set(it.at)].join(", ")));
    if (it.moved) name.append(el("span", "k", "from " + label(it.from)));
    if (it.also) name.append(el("span", "k", "also needs " + it.also.map(label).join(", ")));
    row.append(name);
    const sel = document.createElement("select");
    sel.setAttribute("aria-label", "Move " + it.l + " to");
    // a bench that needs research can't make something at game start
    projectOptions(sel, new Set([p.d]), it.moved ? "Move to… (or back)" : "Move to…", !it.at.length);
    sel.onchange = () => { if (sel.value) moveItem(it.from, it.key, sel.value); };
    row.append(sel);
    ib.append(row);
  }
  parts.push(ib);
  const keep = box.dataset.d === p.d ? box.scrollTop : 0;
  box.replaceChildren(...parts);
  box.dataset.d = p.d;
  box.scrollTop = keep;
}

// every unbuilt change, each with a button putting it back as last built
function changeRows() {
  const rows = [];
  const row = (text, revert) => {
    const r = el("div", "item"); r.append(el("div", null, text));
    const b = el("button", "btn", "Revert"); b.type = "button"; b.onclick = revert; r.append(b);
    rows.push(r);
  };
  const itemRows = [];
  for (const id of new Set([...Object.keys(S.edits.items), ...Object.keys(S.built.items)])) {
    const m = S.edits.items[id] || S.built.items[id];
    if (!S.byD[m.from]) continue;
    const to = S.edits.items[id] ? S.edits.items[id].to : m.from, was = bItemTo(m.from, m.key);
    if (to !== was) itemRows.push([m, to, was]);
  }
  for (const [m, to, was] of itemRows.sort((a, b) => (a[0].label || a[0].key).localeCompare(b[0].label || b[0].key)))
    row(`${cap(m.label || m.key)}: ${label(was)} → ${label(to)}`, () => moveItem(m.from, m.key, was));
  for (const d of new Set([...Object.keys(S.edits.prereqs), ...Object.keys(S.built.prereqs)])) {
    if (!S.byD[d]) continue;
    const list = pre(d), h = hid(d), bl = bPre(d), bh = bHid(d);
    if (same(list, bl) && same(h, bh)) continue;
    row(`${label(d)} needs ${list.length ? list.map(label).join(", ") : "nothing"}` + (h.length ? `, hidden: ${h.map(label).join(", ")}` : ""), () => setPre(d, bl.slice(), bh.slice()));
  }
  for (const d of new Set([...Object.keys(S.edits.costs), ...Object.keys(S.built.costs)])) {
    if (!S.byD[d] || raw(d) === bRaw(d)) continue;
    const was = bRaw(d);
    row(`${label(d)}: ${fmt(was)} → ${fmt(raw(d))} points`, () => setCost(d, was));
  }
  for (const d of new Set([...Object.keys(S.edits.tech), ...Object.keys(S.built.tech)])) {
    if (!S.byD[d] || tech(d) === bTech(d)) continue;
    const was = bTech(d);
    row(`${label(d)}: ${was || "no tech level"} → ${tech(d) || "no tech level"}`, () => setTech(d, was));
  }
  const moved = [...new Set([...Object.keys(S.edits.cards), ...Object.keys(S.built.cards)])].filter(d => S.byD[d] && !samePos(pos(d), bPos(d)));
  for (const d of moved.sort((a, b) => label(a).localeCompare(label(b)))) {
    const q = pos(d), b = bPos(d);
    row(`Moved ${label(d)} to ` + (q.t !== b.t ? `the ${cap(S.tabs[q.t] || q.t)} tab, ` : "") + slotText(q) + (q.t === b.t ? ` (${cap(S.tabs[q.t] || q.t)})` : ""), () => setCards([{ d, ...b }]));
  }
  return rows;
}

// drag empty space to pan the tree; the wheel scrolls sideways, or vertically with Shift; Ctrl+wheel zooms
(() => {
  const view = document.getElementById("view");
  let pan = null;
  view.addEventListener("pointerdown", e => {
    if (e.button !== 0 || e.pointerType === "touch" || e.target.closest(".card")) return;
    pan = { id: e.pointerId, x: e.clientX, y: e.clientY, l: view.scrollLeft, t: view.scrollTop };
    view.setPointerCapture(e.pointerId);
    view.classList.add("panning");
    e.preventDefault();
  });
  view.addEventListener("pointermove", e => {
    if (!pan || e.pointerId !== pan.id) return;
    view.scrollLeft = pan.l - (e.clientX - pan.x);
    view.scrollTop = pan.t - (e.clientY - pan.y);
  });
  const end = e => { if (pan && e.pointerId === pan.id) { pan = null; view.classList.remove("panning"); } };
  view.addEventListener("wheel", e => {
    if (e.ctrlKey) { e.preventDefault(); zoomBy(e.deltaY < 0 ? 0.1 : -0.1); return; }
    if (e.deltaX) return;
    const d = e.deltaMode === 1 ? e.deltaY * 40 : e.deltaY;
    if (e.shiftKey) view.scrollTop += d; else view.scrollLeft += d;
    e.preventDefault();
  }, { passive: false });
  view.addEventListener("pointerup", end);
  view.addEventListener("pointercancel", end);
})();

function zoomBy(step) { S.zoom = Math.min(1.4, Math.max(0.2, +(S.zoom + step).toFixed(1))); render(); }
document.getElementById("search").addEventListener("input", e => { S.q = e.target.value; render(); });
document.getElementById("search").addEventListener("keydown", e => {
  if (e.key !== "Enter" || !lastItems) return;
  const hit = S.projects.find(p => matches(p, lastItems));
  if (hit) select(hit.d, true);
});
document.getElementById("tabpick").onchange = e => { S.tab = e.target.value; render(); };
document.getElementById("zoomin").onclick = () => zoomBy(0.1);
document.getElementById("zoomout").onclick = () => zoomBy(-0.1);
const goneBtn = document.getElementById("gonebtn");
const goneLabel = () => { goneBtn.textContent = S.hideGone ? "Show emptied projects" : "Hide emptied projects"; goneBtn.setAttribute("aria-pressed", String(!!S.hideGone)); };
goneLabel();
goneBtn.onclick = () => { S.hideGone = !S.hideGone; try { localStorage.setItem("hideGone", S.hideGone ? "1" : "0"); } catch (_) {} goneLabel(); render(); };
window.addEventListener("resize", () => { if (S.ready) fitScroll(); });
