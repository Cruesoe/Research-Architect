// The research tree editor: cards, prerequisites, unlocks and the details panel. Changes are kept as the project file stores them (S.docs);
// each edit is one step of changes, saved through the app and replayed by undo and redo.
// vanilla draws 190 px per column unit and 100 px per row unit, with 140 x 50 cards; the grid is whole columns and rows every 0.7
const UX = 190, UY = 100, PAD = 30, CW = 140, CH = 50, ROW = 0.7, TAB_ROWS = 14;
const KINDS = { building: "Building", item: "Item", plant: "Plant", creature: "Creature", floor: "Floor", surgery: "Surgery", ritual: "Ritual", vehicle: "Vehicle",
  other: "Other", work: "Work type", worktag: "Work", designator: "Order" };
const COLLS = ["items", "prereqs", "costs", "cards", "tech", "text", "bench", "projects", "tabs"];
const ERAS = ["Animal", "Neolithic", "Medieval", "Industrial", "Spacer", "Ultra", "Archotech"];
// special rules the game gives some projects; the first three can't be deleted
const PROTECTED = ["knowledge", "grav", "hideWhen"];
const specialText = s => {
  const k = s.split(":")[0], v = s.slice(s.indexOf(":") + 1);
  return k === "knowledge" ? `Anomaly knowledge project (${v}): researched by studying entities, not at a bench.`
    : k === "grav" ? "Gravship project: needs the grav engine inspected first."
    : k === "hideWhen" ? "Hidden when some difficulty settings are on."
    : k === "mechanitor" ? "Needs a mechanitor in the colony."
    : k === "analyzed" ? `Needs ${v} analyzed first.` : s;
};

const S = { read: [], readTabs: {}, readBase: {}, meta: {}, mods: [], docs: null, builtDocs: null, edits: null, built: null,
  all: [], allByD: {}, projects: [], byD: {}, base: {}, tabs: {}, deleted: new Set(), stuck: [], checks: [],
  tab: "Main", gone: new Set(), emptied: new Map(), sel: null, multi: new Set(), checked: new Set(),
  zoom: 0.8, q: "", hit: -1, ready: false, hideGone: false, undo: [], redo: [], tribals: false };
try { S.hideGone = localStorage.getItem("hideGone") === "1"; } catch (_) {}

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const docId = s => s.replace(/[^A-Za-z0-9_]/g, c => "-" + c.charCodeAt(0).toString(16) + "-");
const cap = s => s ? s[0].toUpperCase() + s.slice(1) : s;
const say = (t, bad) => { const s = document.getElementById("status"); s.textContent = t || ""; s.classList.toggle("bad", !!bad); };
const fmt = v => Math.round(v).toLocaleString("en-US");
const words = s => s.split(/[^A-Za-z0-9]+/).filter(Boolean);
const pascal = s => words(s).map(w => w[0].toUpperCase() + w.slice(1)).join("");
const uniq = a => [...new Set(a)];
// JSON with sorted keys, to compare changes
const canon = v => JSON.stringify(v ?? null, (k, x) => x && typeof x === "object" && !Array.isArray(x) ? Object.fromEntries(Object.keys(x).sort().map(q => [q, x[q]])) : x);
const same = (a, b) => a.length === b.length && a.every(x => b.includes(x));

const P = d => S.allByD[d];
const isStart = d => !!(S.byD[d] && S.byD[d].start);
const real = () => S.projects.filter(p => !p.start);
const isTribal = p => !!(p && (p.wk || p.tribal));
const textOf = d => S.edits.text[d] || {};
const label = d => P(d)?.start ? "Start" : P(d) ? cap(textOf(d).label ?? P(d).l ?? d) || d : d;
const description = d => textOf(d).description ?? P(d)?.ds ?? "";
const tabName = t => cap(S.tabs[t] || t);
const benchName = b => (S.meta.benches || {})[b]?.l || (S.meta.facilities || {})[b] || b;
const facName = f => (S.meta.facilities || {})[f] || f;
const codeName = a => { const n = a.replace(/\.dll$/i, ""); return n === "Assembly-CSharp" ? "RimWorld" : n; };
const shortType = t => t.split(".").pop().replace(/Def$/, "");

// ---- the changes ----
function fromDocs(docs) {
  const out = { items: {}, prereqs: {}, costs: {}, cards: {}, tech: {}, text: {}, bench: {}, newP: {}, deleted: new Set(), tabs: {} };
  for (const c of COLLS) for (const [id, v] of Object.entries((docs && docs[c]) || {})) {
    if (!v) continue;
    if (c === "items") out.items[id] = v;
    else if (c === "costs") { if (v.d && v.cost > 0) out.costs[v.d] = v.cost; }
    else if (c === "tech") { if (v.d && v.tl) out.tech[v.d] = v.tl; }
    else if (c === "cards") { if (v.d && v.t) out.cards[v.d] = { x: +v.x, y: +v.y, t: v.t }; }
    else if (c === "prereqs") { if (v.d) out.prereqs[v.d] = { list: v.list || [], hidden: v.hidden || [] }; }
    else if (c === "text") { if (v.d) out.text[v.d] = v; }
    else if (c === "bench") { if (v.d) out.bench[v.d] = { building: v.building || "", facilities: v.facilities || [] }; }
    else if (c === "projects") { if (v.d && v.deleted) out.deleted.add(v.d); else if (v.d && v.new) out.newP[v.d] = v; }
    else if (c === "tabs") { if (v.t) out.tabs[v.t] = v; }
  }
  return out;
}

// a project the modder created, as the reader would give it
const synth = v => ({ d: v.d, l: v.label, ds: v.description || "", c: String(v.cost), rc: String(v.cost), tl: v.tl, t: v.tab, x: v.x, y: v.y,
  pr: v.prereqs || [], hd: v.hidden || [], u: [], uk: [], ud: [], ur: [], s: "Your project", pk: "", rb: v.building || "", rf: v.facilities || [],
  isNew: true, tribal: !!v.tribal, onlyWith: v.onlyWith || [] });

// items, buildings and the like (by their def), other unlocks (a def field naming the project) and VFE Tribals' work unlocks
function baseUnlocks(p) {
  const none = { refs: [], at: [], atRefs: [], atDefs: [], pks: [] };
  const out = p.u.map((l, i) => {
    const rs = (p.ur || [])[i] || [], at = rs.filter(r => r[6]);
    // made only at benches that need research: [.., bench defName, bench label] on the ref
    return { key: p.ud[i], l, k: p.uk[i], pks: uniq(rs.map(r => r[3]).filter(Boolean)), refs: rs.map(r => r.slice(0, 3).join("|")),
      at: at.map(r => r[7] || r[6]), atDefs: at.map(r => r[6]), atRefs: at.map(r => r.slice(0, 3).join("|")) };
  });
  for (const r of p.ou || [])
    out.push({ ...none, key: "ou:" + r[0] + "|" + r[1] + "|" + r[2], l: r[4] && !r[4].includes("{") ? r[4] : r[1], k: "other", detail: `${shortType(r[0])} ${r[1]}, ${r[2]}`, other: true, pks: r[3] ? [r[3]] : [] });
  if (p.wk) {
    for (const w of p.wk.types) out.push({ ...none, key: "wk:types|" + w, l: (S.meta.work || {})[w] || w, k: "work", work: true });
    for (const w of p.wk.tags) out.push({ ...none, key: "wk:tags|" + w, l: w, k: "worktag", work: true });
    for (const w of p.wk.designators) out.push({ ...none, key: "wk:designators|" + w, l: w.split(".").pop(), k: "designator", work: true });
  }
  return out;
}

const preCache = new Map();
function rebuild() {
  S.edits = fromDocs(S.docs);
  S.built = fromDocs(S.builtDocs);
  S.tabs = { ...S.readTabs };
  for (const [t, v] of Object.entries(S.edits.tabs)) S.tabs[t] = v.label;
  const news = Object.values(S.edits.newP).map(synth);
  S.all = S.read.concat(news);
  S.allByD = Object.fromEntries(S.all.map(p => [p.d, p]));
  S.deleted = new Set([...S.edits.deleted].filter(d => S.allByD[d]));
  S.projects = S.all.filter(p => !S.deleted.has(p.d));
  S.byD = Object.fromEntries(S.projects.map(p => [p.d, p]));
  S.base = { ...S.readBase };
  for (const p of news) S.base[p.d] = [];
  preCache.clear();
}

// prerequisites as edited; a deleted project's dependents take its prerequisites in its place
const rawPre = d => S.edits.prereqs[d] ? S.edits.prereqs[d].list : P(d)?.pr || [];
const rawHid = d => S.edits.prereqs[d] ? S.edits.prereqs[d].hidden : P(d)?.hd || [];
function prereqsOf(d) {
  if (preCache.has(d)) return preCache.get(d);
  const v = [], h = [], seen = new Set([d]);
  const walk = (list, hidden) => {
    for (const x of list) {
      if (seen.has(x)) continue;
      seen.add(x);
      if (S.deleted.has(x)) { walk(rawPre(x), hidden); walk(rawHid(x), true); }
      else if (S.byD[x]) (hidden ? h : v).push(x);
    }
  };
  walk(rawPre(d), false); walk(rawHid(d), true);
  const r = { v, h };
  preCache.set(d, r);
  return r;
}
const pre = d => prereqsOf(d).v;
const hid = d => prereqsOf(d).h;
const baseCost = d => +(P(d).rc ?? P(d).c) || 0;
const raw = d => S.edits.costs[d] || baseCost(d);
const cost = raw;
const tech = d => S.edits.tech[d] || P(d)?.tl || "";
// the game charges a faction below the project's tech level (capped at Industrial) half the cost again per level; a tribal start is Neolithic
const tribalFactor = d => { const t = ERAS.indexOf(tech(d)); return t < 0 ? 1 : 1 + Math.max(0, Math.min(t, 3) - 1) * 0.5; };
const benchOf = d => S.edits.bench[d] || { building: P(d).rb || "", facilities: P(d).rf || [] };
// positions: saved over the mod's own
const authored = d => ({ x: P(d).x, y: P(d).y, t: P(d).t });
const kept = q => q && (!q.t || q.t in S.tabs) ? q : null;
const pos = d => kept(S.edits.cards[d]) || authored(d);
const tabOf = d => pos(d).t;
const samePos = (a, b) => Math.abs(a.x - b.x) < 0.001 && Math.abs(a.y - b.y) < 0.001 && a.t === b.t;
const rnd = v => Math.round(v * 100) / 100;
const slotOf = q => ({ c: Math.max(0, Math.round(q.x)), r: Math.max(0, Math.round(q.y / ROW)) });
const slotPos = s => ({ x: s.c, y: rnd(s.r * ROW) });
const sameSlot = (a, b) => a.c === b.c && a.r === b.r;
const slotText = q => { const s = slotOf(q); return `column ${s.c}, row ${s.r}`; };

let ancCache = new Map(), descCache = null;
function ancestors(d) {
  if (ancCache.has(d)) return ancCache.get(d);
  const s = new Set();
  ancCache.set(d, s);
  const walk = q => { if (!S.byD[q]) return; for (const r of pre(q).concat(hid(q))) if (!s.has(r)) { s.add(r); walk(r); } };
  walk(d);
  return s;
}
function descendants(d) {
  if (!descCache) {
    descCache = {};
    for (const p of S.projects) for (const r of pre(p.d).concat(hid(p.d))) (descCache[r] = descCache[r] || []).push(p.d);
  }
  const s = new Set(), walk = q => { for (const c of descCache[q] || []) if (!s.has(c)) { s.add(c); walk(c); } };
  walk(d);
  return s;
}

// one step: changes [{ c, id, value }] applied at once; value null removes the change
let queue = Promise.resolve();
function apply(changes, note) {
  const step = [];
  for (const { c, id, value } of changes) {
    const before = S.docs[c][id] || null, after = value || null;
    if (canon(before) !== canon(after) && !step.some(s => s.c === c && s.id === id)) step.push({ c, id, before, after });
  }
  say(note || "");
  if (!step.length) { render(); return false; }
  run(step, "after");
  S.undo.push(step); S.redo = [];
  return true;
}
function run(step, which) {
  const other = which === "after" ? "before" : "after";
  const put = w => { for (const s of step) { if (s[w]) S.docs[s.c][s.id] = s[w]; else delete S.docs[s.c][s.id]; } };
  put(which);
  rebuild(); render();
  const changes = step.map(s => ({ coll: s.c, id: s.id, value: s[which] }));
  queue = queue.then(() => host.call("apply", { changes })).catch(e => {
    put(other);
    S.undo = S.undo.filter(x => x !== step); S.redo = S.redo.filter(x => x !== step);
    rebuild(); render(); say(e.message, true);
  });
}
function undo() { const step = S.undo.pop(); if (!step) return; run(step, "before"); S.redo.push(step); say(`Undone: ${stepText(step)}.`); }
function redo() { const step = S.redo.pop(); if (!step) return; run(step, "after"); S.undo.push(step); say(`Redone: ${stepText(step)}.`); }
const stepText = step => { const s = step[0]; return (describe(s.c, s.after || s.before) || "a change") + (step.length > 1 ? ` and ${step.length - 1} more` : ""); };

// ---- what each project unlocks now ----
function itemsNow() {
  const out = {};
  S.stuck = [];
  for (const p of S.projects) out[p.d] = [];
  const moveOf = (d, it) => { const mv = S.edits.items[docId(d + "|" + it.key)]; return mv && S.byD[mv.to] && mv.to !== d ? mv.to : null; };
  // a bench-made item that moves gets research of its own, so it leaves every bench's project listing it by the same recipe
  const left = new Set();
  for (const p of S.all) for (const it of S.base[p.d]) if (it.atRefs.length && moveOf(p.d, it)) it.atRefs.forEach(r => left.add(it.key + "|" + r));
  for (const p of S.all) for (const it of S.base[p.d]) {
    const to = moveOf(p.d, it) || p.d;
    if (!out[to]) { S.stuck.push({ ...it, from: p.d }); continue; }
    if (to === p.d && it.atRefs.length && it.atRefs.some(r => left.has(it.key + "|" + r))) continue;
    if (isStart(to) && it.k === "surgery") continue;
    out[to].push({ ...it, from: p.d, moved: to !== p.d });
  }
  for (const d in out) { const seen = new Set(); out[d] = out[d].filter(i => !seen.has(i.key) && seen.add(i.key)).sort((a, b) => a.l.localeCompare(b.l)); }
  return out;
}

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

// an item whose def field names several projects unlocks once all are done: it shows only under the one finished last (one that needs
// the others, else the later era, the one with more projects before it, the one further right on the same tab, the dearest),
// with the others it still needs; an item unlocked by more than one project then shows once, under the first of them
function unlocked(items) {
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

// changes not yet built, compared as the project file stores them
function unbuilt() {
  const out = [];
  for (const c of COLLS) for (const id of new Set([...Object.keys(S.docs[c]), ...Object.keys(S.builtDocs[c])])) {
    const now = S.docs[c][id] || null, was = S.builtDocs[c][id] || null;
    if (canon(now) !== canon(was)) out.push({ c, id, now, was });
  }
  return out;
}
function pending() {
  const s = new Set();
  for (const u of unbuilt()) for (const v of [u.now, u.was]) if (v) for (const k of ["d", "from", "to"]) if (v[k]) s.add(v[k]);
  return s;
}

// ---- checks ----
function runChecks(all) {
  const out = [], add = (d, text, error) => out.push({ d, text, error: !!error });
  const color = {}, stack = [], inLoop = new Set();
  const dfs = d => {
    color[d] = 1; stack.push(d);
    for (const q of pre(d).concat(hid(d))) {
      if (!S.byD[q]) continue;
      if (color[q] === 1) for (let i = stack.indexOf(q); i < stack.length; i++) inLoop.add(stack[i]);
      else if (!color[q]) dfs(q);
    }
    stack.pop(); color[d] = 2;
  };
  for (const p of real()) if (!color[p.d]) dfs(p.d);
  for (const d of inLoop) add(d, `${label(d)} is in a prerequisite loop, so it can never be researched.`, true);
  const blocked = new Set(inLoop);
  for (const p of real()) {
    const d = p.d;
    for (const q of rawPre(d).concat(rawHid(d))) if (!S.allByD[q]) { blocked.add(d); add(d, `${label(d)} needs ${q}, which isn't in the mod list, so it can never be researched.`, true); }
  }
  const after = real().filter(p => !blocked.has(p.d) && [...ancestors(p.d)].some(q => blocked.has(q))).map(p => p.d);
  if (after.length) add(after[0], `${after.length} project${after.length > 1 ? "s need" : " needs"} a project that can never be researched, so can't be researched either: ${after.slice(0, 5).map(label).join(", ")}${after.length > 5 ? " and more" : ""}.`);
  for (const p of real()) {
    const d = p.d;
    const e = ERAS.indexOf(tech(d));
    if (e >= 0) for (const q of pre(d).concat(hid(d))) if (ERAS.indexOf(tech(q)) > e) add(d, `${label(d)} (${tech(d)}) needs ${label(q)} (${tech(q)}), a later tech level.`);
  }
  const holder = {};
  for (const d in all) for (const i of all[d]) holder[i.key] = holder[i.key] || d;
  for (const d in all) for (const i of all[d]) if (i.moved) for (const b of uniq(i.atDefs)) {
    const bp = holder[b];
    if (bp && bp !== d && !isStart(bp) && !ancestors(d).has(bp))
      add(d, `${cap(i.l)} is made at the ${benchName(b)}, which needs ${label(bp)}, but ${label(d)} doesn't need ${label(bp)} first.`);
  }
  // cards drawn on top of each other
  const byTab = {};
  for (const p of real()) if (!S.gone.has(p.d)) (byTab[tabOf(p.d)] = byTab[tabOf(p.d)] || []).push(p.d);
  for (const [t, ds] of Object.entries(byTab)) for (let i = 0; i < ds.length; i++) for (let j = i + 1; j < ds.length; j++) {
    const a = pos(ds[i]), b = pos(ds[j]);
    if (Math.abs(a.x - b.x) * UX < CW && Math.abs(a.y - b.y) * UY < CH) add(ds[i], `${label(ds[i])} and ${label(ds[j])} are on the same square (${tabName(t)}, ${slotText(a)}).`);
  }
  for (const p of real()) if (p.isNew && !all[p.d].length) add(p.d, `${label(p.d)} unlocks nothing yet.`);
  for (const [t, v] of Object.entries(S.edits.tabs)) if (v.new && !real().some(p => tabOf(p.d) === t)) add(null, `The ${v.label} tab has no projects.`);
  for (const [d, g] of S.emptied) if (!g.to) add(d, `${label(d)} has nothing left to unlock and no single project to take its place.`, true);
  for (const i of S.stuck) add(null, `${cap(i.l)} was unlocked by ${label(i.from)}, which is deleted: move it to a project.`, true);
  return out;
}

// ---- drawing ----
let lastItems = null;
function render() {
  if (!S.ready) return;
  ancCache = new Map(); descCache = null;
  const all = itemsNow();
  S.emptied = emptiedAll(all);
  S.gone = new Set(S.emptied.keys());
  const items = lastItems = unlocked(all);
  S.checks = runChecks(all);
  if (!(S.tab in S.tabs)) S.tab = "Main" in S.tabs ? "Main" : Object.keys(S.tabs)[0];
  const pick = document.getElementById("tabpick");
  const tabKeys = Object.keys(S.tabs).filter(t => t === S.tab || S.edits.tabs[t]?.new || S.projects.some(p => tabOf(p.d) === t))
    .sort((a, b) => a === "Main" ? -1 : b === "Main" ? 1 : tabName(a).localeCompare(tabName(b)));
  pick.replaceChildren(...tabKeys.map(t => new Option(`${tabName(t)} (${real().filter(p => tabOf(p.d) === t).length})`, t)));
  pick.value = S.tab;
  document.getElementById("undobtn").disabled = !S.undo.length;
  document.getElementById("redobtn").disabled = !S.redo.length;
  tree(items);
  panel(items);
  if (typeof Shell !== "undefined") Shell.changed();
}

function matches(p, items) {
  const q = S.q.trim().toLowerCase();
  if (!q) return null;
  return label(p.d).toLowerCase().includes(q) || p.d.toLowerCase().includes(q) || (items[p.d] || []).some(i => i.l.toLowerCase().includes(q) || i.key.toLowerCase().includes(q));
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
  // the selected project's chain: everything it needs and everything after it
  const chain = S.sel && S.byD[S.sel] ? new Set([S.sel, ...ancestors(S.sel), ...descendants(S.sel)]) : null;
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
  for (const p of list) for (const d of pre(p.d)) if (shown.has(d)) line(d, p.d, chain && chain.has(d) && chain.has(p.d) ? "hot" : "");
  if (S.sel && shown.has(S.sel)) for (const d of hid(S.sel)) if (shown.has(d)) line(d, S.sel, "hidden");
  const nodes = [svg];
  for (const p of list) {
    const [x, y] = at(p.d);
    const m = matches(p, items);
    const gone = emptied(p.d), stuck = gone && !gone.to;
    const cls = ["card", touched.has(p.d) && "changed", stuck && "bad", (S.sel === p.d || S.multi.has(p.d)) && "sel", chain && chain.has(p.d) && S.sel !== p.d && "chain",
      m === false && "dim", gone && "gone", p.start && "start"].filter(Boolean).join(" ");
    const c = el("button", cls);
    c.type = "button";
    c.style.left = x + "px"; c.style.top = y + "px"; c.style.width = CW + "px"; c.style.height = CH + "px";
    c.dataset.d = p.d;
    c.title = p.start ? "Start: not a research project; what needs no research at game start"
      : `${label(p.d)} (${p.s}${tech(p.d) ? ", " + tech(p.d) : ""})` + (stuck ? ": nothing left to unlock and no single project to take its place" : gone ? `: nothing left to unlock (replaced by ${label(gone.to)})` : "");
    c.append(el("span", "t", p.start ? "Start" : label(p.d)));
    if (!p.start) c.append(el("span", "m", cost(p.d) ? fmt(cost(p.d)) : ""));
    c.onclick = e => { if (dragEnded) { dragEnded = false; return; } if (e.ctrlKey || e.metaKey) toggleMulti(p.d); else select(p.d); };
    if (!p.start) c.addEventListener("pointerdown", cardDown);
    nodes.push(c);
  }
  canvas.replaceChildren(...nodes);
  fitScroll();
}

// the project on that square of a tab, other than those in `except`; emptied projects never take one
function occupant(tab, s, except) {
  const ex = except instanceof Set ? except : new Set([except]);
  for (const p of S.projects) if (!ex.has(p.d) && !p.start && !S.gone.has(p.d) && tabOf(p.d) === tab && sameSlot(slotOf(pos(p.d)), s)) return p.d;
  return null;
}
function firstFree(tab) {
  for (let c = 0; ; c++) for (let r = 0; r < TAB_ROWS; r++) if (!occupant(tab, { c, r }, null)) return slotPos({ c, r });
}

// moves cards in one step; a card back at the mod's own position has no saved change
function setCards(moves, note) {
  apply(moves.map(({ d, x, y, t }) => {
    const q = { x: rnd(x), y: rnd(y), t };
    return { c: "cards", id: docId(d), value: samePos(q, authored(d)) ? null : { d, ...q } };
  }), note);
}

// moves a card to a square on its tab, swapping with the card already there
function place(d, s) {
  const tab = tabOf(d), from = pos(d), target = slotPos(s);
  if (sameSlot(slotOf(from), s) && samePos(from, { ...target, t: tab })) { render(); return; }
  const other = occupant(tab, s, d);
  const moves = [{ d, x: target.x, y: target.y, t: tab }];
  if (other) moves.push({ d: other, x: from.x, y: from.y, t: tab });
  setCards(moves, other ? `Swapped with ${label(other)}.` : "");
}

// moves a card to another tab: back on its mod's tab it takes its mod's own square when free; elsewhere it keeps its square when free,
// else takes the first free one down that column, then in the columns to its right
function toTab(d, t) {
  if (t === tabOf(d)) return;
  const own = authored(d);
  let q = own;
  if (t !== own.t || occupant(t, slotOf(own), d)) {
    let s = slotOf(pos(d));
    while (occupant(t, s, d)) s = s.r + 1 < TAB_ROWS ? { c: s.c, r: s.r + 1 } : { c: s.c + 1, r: 0 };
    q = slotPos(s);
  }
  S.sel = d; S.tab = t;
  setCards([{ d, x: q.x, y: q.y, t }], `${label(d)} moved to the ${tabName(t)} tab, ${slotText(q)}.`);
}

// dragging a card drops it on a square, swapping with the card there; dragging one of several selected cards moves them all, keeping their spacing
let dragEnded = false;
function cardDown(e) {
  if (e.button !== 0 || e.ctrlKey || e.metaKey) return;
  const c = e.currentTarget, d = c.dataset.d;
  const group = S.multi.has(d) && S.multi.size > 1 ? [...S.multi].filter(x => S.byD[x] && tabOf(x) === S.tab && !isStart(x)) : [d];
  const canvas = c.parentNode;
  const cards = group.map(g => canvas.querySelector(`.card[data-d="${CSS.escape(g)}"]`)).filter(Boolean);
  const starts = cards.map(k => ({ left: parseFloat(k.style.left), top: parseFloat(k.style.top) }));
  const origin = { x: e.clientX, y: e.clientY }, members = new Set(group);
  let moving = false, ghosts = [], delta = null;
  const move = ev => {
    const dx = (ev.clientX - origin.x) / S.zoom, dy = (ev.clientY - origin.y) / S.zoom;
    if (!moving && Math.hypot(dx, dy) < 5) return;
    if (!moving) {
      try { c.setPointerCapture(ev.pointerId); } catch (_) {}
      ghosts = cards.map(k => { const g = el("div", "ghost"); g.style.width = CW + "px"; g.style.height = CH + "px"; canvas.insertBefore(g, k); return g; });
      cards.forEach(k => k.classList.add("dragging"));
      moving = true;
    }
    cards.forEach((k, i) => { k.style.left = starts[i].left + dx + "px"; k.style.top = starts[i].top + dy + "px"; });
    const i0 = cards.indexOf(c), s0 = slotOf(pos(d));
    delta = { c: Math.round((starts[i0].left + dx - PAD) / UX - S.xo) - s0.c, r: Math.round((starts[i0].top + dy - PAD) / (ROW * UY)) - s0.r };
    cards.forEach((k, i) => {
      const s = slotOf(pos(k.dataset.d)), n = { c: s.c + delta.c, r: s.r + delta.r }, q = group.length > 1 ? shifted(k.dataset.d, delta) : slotPos(n);
      ghosts[i].style.left = PAD + (q.x + S.xo) * UX + "px"; ghosts[i].style.top = PAD + q.y * UY + "px";
      const who = n.c >= 0 && n.r >= 0 ? occupant(S.tab, n, members) : null;
      ghosts[i].classList.toggle("swap", !!who && group.length === 1);
      ghosts[i].classList.toggle("no", n.c < 0 || n.r < 0 || (!!who && group.length > 1));
    });
  };
  const up = ev => {
    c.removeEventListener("pointermove", move); c.removeEventListener("pointerup", up); c.removeEventListener("pointercancel", up);
    if (!moving) return;
    dragEnded = true;
    setTimeout(() => { dragEnded = false; }, 0);
    ghosts.forEach(g => g.remove());
    cards.forEach(k => k.classList.remove("dragging"));
    if (ev.type === "pointercancel" || !delta) { render(); return; }
    if (group.length === 1) {
      S.sel = d;
      const s = slotOf(pos(d)), n = { c: s.c + delta.c, r: s.r + delta.r };
      if (n.c < 0 || n.r < 0) { render(); say("That's outside the tree."); return; }
      place(d, n);
      return;
    }
    const moves = [];
    for (const g of group) {
      const s = slotOf(pos(g)), n = { c: s.c + delta.c, r: s.r + delta.r };
      if (n.c < 0 || n.r < 0) { render(); say("That would move some of them outside the tree."); return; }
      const who = occupant(S.tab, n, members);
      if (who) { render(); say(`That would put ${label(g)} on ${label(who)}.`); return; }
      const q = shifted(g, delta);
      moves.push({ d: g, x: q.x, y: q.y, t: S.tab });
    }
    if (delta.c || delta.r) setCards(moves, `Moved ${group.length} projects.`); else render();
  };
  c.addEventListener("pointermove", move); c.addEventListener("pointerup", up); c.addEventListener("pointercancel", up);
}

// a group keeps its exact spacing: each card moves by whole columns and rows
const shifted = (d, delta) => ({ x: rnd(pos(d).x + delta.c), y: rnd(pos(d).y + delta.r * ROW) });

// no vertical scroll bar when only the bottom padding would overflow
function fitScroll() {
  const view = document.getElementById("view");
  view.style.overflowY = "auto";
  if (view.scrollHeight - view.clientHeight <= PAD * S.zoom + 1) view.style.overflowY = "hidden";
}

function select(d, scroll) {
  const was = S.sel;
  S.sel = S.sel === d && !scroll && !S.multi.size ? null : d;
  S.multi.clear();
  if (S.sel !== was) S.checked.clear();
  if (scroll && d && S.byD[d]) S.tab = tabOf(d);
  const view = document.getElementById("view"), vx = view.scrollLeft, vy = view.scrollTop;
  render();
  view.scrollLeft = vx; view.scrollTop = vy;
  const c = d && document.querySelector(`.card[data-d="${CSS.escape(d)}"]`);
  if (c) { c.focus({ preventScroll: true }); if (scroll) c.scrollIntoView({ block: "center", inline: "center" }); }
}
function toggleMulti(d) {
  if (!S.multi.size && S.sel && S.sel !== d && S.byD[S.sel] && tabOf(S.sel) === S.tab) S.multi.add(S.sel);
  if (S.multi.has(d)) S.multi.delete(d); else S.multi.add(d);
  S.sel = S.multi.has(d) ? d : [...S.multi].pop() || null;
  if (S.multi.size === 1) { S.sel = [...S.multi][0]; S.multi.clear(); }
  S.checked.clear();
  render();
}

// ---- edits ----
function setTech(d, t) {
  apply([{ c: "tech", id: docId(d), value: !t || t === (P(d).tl || "") ? null : { d, tl: t } }]);
}
function setCost(d, v) {
  apply([{ c: "costs", id: docId(d), value: !v || v === baseCost(d) ? null : { d, cost: v } }]);
}
function preChange(d, list, hidden) {
  const p = P(d);
  return { c: "prereqs", id: docId(d), value: same(list, p.pr || []) && same(hidden, p.hd || []) ? null : { d, list, hidden } };
}
const setPre = (d, list, hidden = hid(d)) => apply([preChange(d, list, hidden)]);
function setText(d, field, val) {
  const p = P(d), cur = { ...textOf(d) };
  delete cur.d;
  val = val.trim();
  if (!val || val === ((field === "label" ? p.l : p.ds) || "")) delete cur[field]; else cur[field] = val;
  apply([{ c: "text", id: docId(d), value: Object.keys(cur).length ? { d, ...cur } : null }]);
}
function setBench(d, building, facilities) {
  const p = P(d);
  const base = same(facilities, p.rf || []) && building === (p.rb || "");
  apply([{ c: "bench", id: docId(d), value: base ? null : { d, building, facilities } }]);
}
function setNewField(d, field, value) {
  const doc = S.docs.projects[docId(d)];
  apply([{ c: "projects", id: docId(d), value: { ...doc, [field]: value } }]);
}

function reaches(from, target, seen = new Set()) {
  if (from === target) return true;
  if (seen.has(from) || !S.byD[from]) return false;
  seen.add(from);
  return pre(from).concat(hid(from)).some(d => reaches(d, target, seen));
}

// why an unlock can't go to that project, or null
function cannotMove(it, to) {
  if (to === it.from) return null;
  if (isStart(to)) return it.work || it.other ? "this kind of unlock can't go to Start" : it.at.length ? "only a bench that needs research makes it" : null;
  if (it.work && !isTribal(S.byD[to])) return "work types and orders only move between VFE Tribals projects";
  return null;
}
const startRule = it => it.work || it.other ? "this kind of unlock" : it.at.length ? "only a bench that needs research makes it" : true;

// moves unlocks in one step, each with every item sharing a def field with it in its original project
function moveItems(list, to) {
  const changes = [], skipped = [], seen = new Set();
  for (const it of list) {
    const why = cannotMove(it, to);
    if (why) { skipped.push(`${cap(it.l)}: ${why}`); continue; }
    const base = S.base[it.from] || [], src = base.find(i => i.key === it.key);
    if (!src) continue;
    const group = src.refs.length ? base.filter(i => i.refs.some(r => src.refs.includes(r))) : [src];
    for (const g of group) {
      const id = docId(it.from + "|" + g.key);
      if (seen.has(id)) continue;
      seen.add(id);
      changes.push({ c: "items", id, value: to === it.from ? null : { key: g.key, from: it.from, to, label: g.l } });
    }
  }
  // projects named in code keep at least one unlock
  const before = new Set(S.emptied.keys()), saved = changes.map(ch => [ch, S.docs.items[ch.id]]);
  for (const ch of changes) { if (ch.value) S.docs.items[ch.id] = ch.value; else delete S.docs.items[ch.id]; }
  rebuild();
  const nowEmpty = [...emptiedAll(itemsNow()).keys()].filter(d => !before.has(d) && P(d).code);
  for (const [ch, v] of saved) { if (v) S.docs.items[ch.id] = v; else delete S.docs.items[ch.id]; }
  rebuild();
  if (nowEmpty.length) { render(); say(`${nowEmpty.map(label).join(", ")} must keep something to unlock: ${uniq(nowEmpty.flatMap(d => P(d).code).map(codeName)).join(", ")} uses it in code.`, true); return; }
  S.checked.clear();
  apply(changes, skipped.length ? `Not moved: ${skipped.join("; ")}.` : changes.length > list.length ? `Moved ${changes.length} unlocks together: some come from the same def.` : "");
}

// item moves list the Start card first, greyed out with a reason when start is a string; prerequisite lists never show it
function projectOptions(sel, exclude, placeholder, opt = {}) {
  sel.append(new Option(placeholder, ""));
  if (opt.start != null) for (const p of S.projects.filter(p => p.start && !exclude.has(p.d))) {
    const o = new Option(opt.start === true ? "Start (no research)" : `Start: not for ${opt.start}`, p.d);
    o.disabled = opt.start !== true;
    sel.append(o);
  }
  for (const p of real().filter(p => !exclude.has(p.d) && (!opt.tribal || isTribal(p))).sort((a, b) => label(a.d).localeCompare(label(b.d))))
    sel.append(new Option(label(p.d), p.d));
}

// ---- dialogs ----
function dialog(title, fill, okText, ok) {
  const dlg = document.getElementById("dlg");
  const body = el("div", "dbody"), err = el("p", "formerr");
  const okb = el("button", "btn primary", okText); okb.type = "button";
  const cancel = el("button", "btn", "Cancel"); cancel.type = "button"; cancel.onclick = () => dlg.close();
  okb.onclick = () => { const e = ok(); if (e) err.textContent = e; else dlg.close(); };
  const actions = el("div", "actions"); actions.append(okb, cancel);
  dlg.replaceChildren(el("h2", null, title), body, err, actions);
  fill(body);
  dlg.showModal();
}
const field = (body, name, node) => { body.append(el("label", null, name), node); return node; };
function chips(values, nameOf, options, onChange, placeholder) {
  const box = el("div", "pre");
  const draw = () => {
    box.replaceChildren();
    for (const v of values) {
      const s = el("span", null, nameOf(v)), x = el("button", null, "×"); x.type = "button"; x.setAttribute("aria-label", "Remove " + nameOf(v));
      x.onclick = () => { values.splice(values.indexOf(v), 1); onChange(values); draw(); };
      s.append(x); box.append(s);
    }
    const add = document.createElement("select");
    add.setAttribute("aria-label", placeholder);
    add.append(new Option(placeholder, ""));
    for (const [v, n] of options()) if (!values.includes(v)) add.append(new Option(n, v));
    add.onchange = () => { if (add.value) { values.push(add.value); onChange(values); draw(); } };
    box.append(add);
  };
  draw();
  return box;
}
// the research bench a project needs and the facilities linked to it, from the benches the mod list has
function benchControls(building, facilities, onChange) {
  const benches = S.meta.benches || {};
  const wrap = el("div", "benchbox");
  const bs = document.createElement("select");
  bs.setAttribute("aria-label", "Research bench");
  bs.append(new Option("Any research bench", ""));
  for (const [b, v] of Object.entries(benches).sort((a, b) => a[1].l.localeCompare(b[1].l))) bs.append(new Option(cap(v.l), b));
  if (building && !(building in benches)) bs.append(new Option(benchName(building), building));
  bs.value = building;
  bs.onchange = () => { const links = (benches[bs.value] || {}).f || []; onChange(bs.value, bs.value ? facilities.filter(f => links.includes(f)) : []); };
  wrap.append(bs);
  const links = building ? uniq([...((benches[building] || {}).f || []), ...facilities]) : [];
  if (links.length) {
    const facs = el("div", "facs");
    for (const f of links) {
      const l = el("label", "check"), cb = document.createElement("input"); cb.type = "checkbox"; cb.checked = facilities.includes(f);
      cb.onchange = () => onChange(building, cb.checked ? uniq(facilities.concat(f)) : facilities.filter(x => x !== f));
      l.append(cb, document.createTextNode(" " + cap(facName(f)))); facs.append(l);
    }
    wrap.append(facs);
  }
  return wrap;
}

// ---- new projects, deleting, tabs ----
function newProject() {
  const prefix = Shell.project.prefix, from = S.sel && S.byD[S.sel] && !isStart(S.sel) ? S.sel : null;
  const f = { label: "", description: "", cost: 1000, tl: from ? tech(from) || "Industrial" : "Industrial", tab: S.tab,
    prereqs: from ? [from] : [], building: "", facilities: [], onlyWith: [], tribal: false };
  dialog("New project", body => {
    body.classList.add("form2");
    const li = field(body, "Label", el("input")); li.type = "text"; li.placeholder = "steel smelting";
    const hint = el("div", "hint2");
    body.append(el("span"), hint);
    li.oninput = () => { f.label = li.value; hint.textContent = pascal(f.label) ? `Named ${prefix}_${pascal(f.label)}` : ""; };
    const ds = field(body, "Description", el("textarea")); ds.rows = 3; ds.oninput = () => { f.description = ds.value; };
    const cs = field(body, "Cost", el("input", "cost")); cs.type = "text"; cs.inputMode = "numeric"; cs.value = f.cost; cs.oninput = () => { f.cost = Math.round(+cs.value); };
    const ts = field(body, "Tech", document.createElement("select")); for (const e of ERAS) ts.append(new Option(e, e)); ts.value = f.tl; ts.onchange = () => { f.tl = ts.value; };
    const tb = field(body, "Tab", document.createElement("select")); for (const t of Object.keys(S.tabs)) tb.append(new Option(tabName(t), t)); tb.value = f.tab; tb.onchange = () => { f.tab = tb.value; };
    field(body, "Needs", chips(f.prereqs, label, () => real().sort((a, b) => label(a.d).localeCompare(label(b.d))).map(p => [p.d, label(p.d)]), v => { f.prereqs = v; }, "Add a prerequisite…"));
    const bwrap = el("div");
    const drawBench = () => bwrap.replaceChildren(benchControls(f.building, f.facilities, (b, fs) => { f.building = b; f.facilities = fs; drawBench(); }));
    drawBench();
    field(body, "Bench", bwrap);
    field(body, "Only with", chips(f.onlyWith, id => S.mods.find(m => m.id === id)?.name || id, () => S.mods.map(m => [m.id, m.name || m.id]), v => { f.onlyWith = v; }, "Any mod list"));
    body.append(el("span"), el("div", "hint2", "With mods chosen here, the project exists only when all of them are loaded."));
    if (S.tribals) {
      const l = el("label", "check"), cb = document.createElement("input"); cb.type = "checkbox"; cb.onchange = () => { f.tribal = cb.checked; };
      l.append(cb, document.createTextNode(" A VFE Tribals project, which can unlock work types"));
      body.append(el("span"), l);
    }
    setTimeout(() => li.focus(), 0);
  }, "Create", () => {
    const lab = f.label.trim();
    if (!pascal(lab)) return "Give it a label with at least one letter or number.";
    const d = `${prefix}_${pascal(lab)}`;
    if (S.allByD[d] || S.docs.projects[docId(d)]) return `There's already a project named ${d}.`;
    if (!(f.cost > 0)) return "A cost is a whole number above 0.";
    const q = firstFree(f.tab);
    const doc = { d, new: true, label: lab, description: f.description.trim(), cost: f.cost, tl: f.tl, tab: f.tab, x: q.x, y: q.y,
      prereqs: f.prereqs.slice(), hidden: [], building: f.building, facilities: f.facilities.slice(), onlyWith: f.onlyWith.slice() };
    if (f.tribal) doc.tribal = true;
    S.multi.clear();
    apply([{ c: "projects", id: docId(d), value: doc }], `Created ${cap(lab)} (${d}) at ${slotText(q)}.`);
    select(d, true);
  });
}

// projects that list d among their prerequisites, as edited
const dependents = d => S.projects.filter(q => rawPre(q.d).includes(d) || rawHid(q.d).includes(d)).map(q => q.d);
function deleteBlock(d) {
  const p = P(d);
  if (p.start) return "Start isn't a project.";
  if (p.code) return `It can't be deleted: ${p.code.map(codeName).join(", ")} uses it in code.`;
  const sp = (p.sp || []).find(s => PROTECTED.includes(s.split(":")[0]));
  return sp ? `It can't be deleted. ${specialText(sp)}` : null;
}

function deleteProject(d) {
  const block = deleteBlock(d);
  if (block) { say(block, true); return; }
  const p = P(d), deps = dependents(d), mine = !!p.isNew, items = itemsNow()[d] || [];
  // a dependent's prerequisites with d replaced by d's own
  const inherit = q => {
    const v = [], h = [];
    for (const x of pre(q)) if (x === d) v.push(...pre(d)); else v.push(x);
    for (const x of hid(q)) if (x === d) h.push(...pre(d), ...hid(d)); else h.push(x);
    if (pre(q).includes(d)) h.push(...hid(d));
    const vv = uniq(v).filter(x => x !== q);
    return { v: vv, h: uniq(h).filter(x => x !== q && !vv.includes(x)) };
  };
  const depList = body => {
    if (!deps.length) return;
    body.append(el("h4", null, "Projects that need it"));
    const u = el("ul");
    for (const q of deps) u.append(el("li", null, `${label(q)} will need ${inherit(q).v.map(label).join(", ") || "nothing"} instead`));
    body.append(u);
  };
  if (mine) {
    dialog(`Delete ${label(d)}?`, body => {
      const back = items.filter(i => i.moved);
      if (back.length) { body.append(el("h4", null, "Unlocks that go back")); const u = el("ul"); for (const i of back) u.append(el("li", null, `${cap(i.l)} to ${label(i.from)}`)); body.append(u); }
      depList(body);
      body.append(el("p", "muted", "You can undo this."));
    }, "Delete", () => {
      const changes = [];
      for (const c of ["prereqs", "costs", "tech", "cards", "text", "bench", "projects"]) if (S.docs[c][docId(d)]) changes.push({ c, id: docId(d), value: null });
      for (const [id, v] of Object.entries(S.docs.items)) if (v.to === d) changes.push({ c: "items", id, value: null });
      for (const q of deps) { const r = inherit(q); changes.push(preChange(q, r.v, r.h)); }
      if (S.sel === d) S.sel = null;
      apply(changes, `Deleted ${label(d)}.`);
    });
    return;
  }
  const target = { mode: "one", to: pre(d)[0] || "", per: {} };
  dialog(`Delete ${label(d)}?`, body => {
    body.append(el("p", "muted", `${p.s}'s project is removed when you build. Choose where what it unlocks goes.`));
    if (items.length) {
      const choose = el("div", "choices"), area = el("div");
      const draw = () => {
        area.replaceChildren();
        if (target.mode === "one") {
          const s = document.createElement("select"); s.setAttribute("aria-label", "Where its unlocks go");
          projectOptions(s, new Set([d]), "Choose a project…"); s.value = target.to; s.onchange = () => { target.to = s.value; }; area.append(s);
        } else if (target.mode === "each") {
          const list = el("div", "items");
          for (const i of items) {
            const s = document.createElement("select"); s.setAttribute("aria-label", "Where " + i.l + " goes");
            projectOptions(s, new Set([d]), "Choose…", { start: startRule(i), tribal: i.work });
            const def = pre(d)[0] && !cannotMove({ ...i, from: d }, pre(d)[0]) ? pre(d)[0] : "";
            s.value = target.per[i.key] ?? def; target.per[i.key] = s.value; s.onchange = () => { target.per[i.key] = s.value; };
            const row = el("div", "item"); row.append(el("div", null, cap(i.l)), s); list.append(row);
          }
          area.append(list);
        }
      };
      const radio = (value, text) => {
        const l = el("label", "check"), r = document.createElement("input"); r.type = "radio"; r.name = "dest"; r.checked = target.mode === value;
        r.onchange = () => { target.mode = value; draw(); };
        l.append(r, document.createTextNode(" " + text)); choose.append(l);
      };
      radio("one", "All to one project"); radio("start", "All to Start (no research)"); radio("each", "Choose for each");
      body.append(el("h4", null, `What it unlocks (${items.length})`), choose, area);
      draw();
    }
    depList(body);
    body.append(el("p", "muted", "You can undo this."));
  }, "Delete", () => {
    const start = S.projects.find(q => q.start)?.d;
    const dest = i => target.mode === "one" ? target.to : target.mode === "start" ? start : target.per[i.key];
    const bad = [];
    for (const i of items) { const to = dest(i); if (!to) bad.push(`${cap(i.l)}: choose where it goes`); else { const why = cannotMove({ ...i, from: d }, to); if (why) bad.push(`${cap(i.l)}: ${why}`); } }
    if (bad.length) return bad.slice(0, 4).join("; ") + (bad.length > 4 ? ` and ${bad.length - 4} more` : "") + ".";
    const changes = items.map(i => { const to = dest(i); return { c: "items", id: docId(i.from + "|" + i.key), value: to === i.from ? null : { key: i.key, from: i.from, to, label: i.l } }; });
    changes.push({ c: "projects", id: docId(d), value: { d, deleted: true } });
    if (S.sel === d) S.sel = null;
    apply(changes, `Deleted ${label(d)}.`);
  });
}

function restoreProject(d) {
  const changes = [{ c: "projects", id: docId(d), value: null }];
  for (const [id, v] of Object.entries(S.docs.items)) if (v.from === d) changes.push({ c: "items", id, value: null });
  apply(changes, `Restored ${label(d)} and its unlocks.`);
}

function tabsDialog() {
  const prefix = Shell.project.prefix;
  dialog("Tabs", body => {
    const list = el("div", "items");
    const draw = () => {
      list.replaceChildren();
      for (const t of Object.keys(S.tabs).sort((a, b) => tabName(a).localeCompare(tabName(b)))) {
        const n = real().filter(p => tabOf(p.d) === t).length, doc = S.edits.tabs[t];
        const row = el("div", "item tabrow");
        const inp = el("input"); inp.type = "text"; inp.value = S.tabs[t] || t; inp.setAttribute("aria-label", "Label of the " + tabName(t) + " tab");
        inp.onchange = () => {
          const v = inp.value.trim();
          if (!v) { inp.value = S.tabs[t]; return; }
          apply([{ c: "tabs", id: docId(t), value: doc?.new ? { ...doc, label: v } : v === S.readTabs[t] ? null : { t, label: v } }], `Tab renamed ${v}.`);
          draw();
        };
        row.append(inp, el("span", "k", `${n} project${n === 1 ? "" : "s"}` + (doc?.new ? ", yours" : "")));
        if (doc?.new) {
          const del = el("button", "btn", "Delete"); del.type = "button"; del.disabled = n > 0; del.title = n ? "Move its projects to other tabs first." : "";
          del.onclick = () => { apply([{ c: "tabs", id: docId(t), value: null }], `Deleted the ${S.tabs[t]} tab.`); draw(); };
          row.append(del);
        }
        list.append(row);
      }
    };
    draw();
    const addRow = el("div", "item tabrow");
    const inp = el("input"); inp.type = "text"; inp.placeholder = "New tab's label"; inp.setAttribute("aria-label", "New tab's label");
    const add = el("button", "btn", "Add tab"); add.type = "button";
    const err = el("span", "err");
    add.onclick = () => {
      const v = inp.value.trim(), t = `${prefix}_${pascal(v)}`;
      if (!pascal(v)) { err.textContent = "Give it a label."; return; }
      if (t in S.tabs) { err.textContent = `There's already a tab named ${t}.`; return; }
      apply([{ c: "tabs", id: docId(t), value: { t, label: v, new: true } }], `Added the ${v} tab.`);
      inp.value = ""; err.textContent = ""; draw();
    };
    addRow.append(inp, add, err);
    body.append(list, el("h4", null, "New tab"), addRow);
  }, "Done", () => null);
}

// ---- the details panel ----
function panel(items) {
  const box = document.getElementById("panel");
  if (S.multi.size > 1) { multiPanel(box); return; }
  const p = S.byD[S.sel];
  if (!p) {
    if (S.sel && S.deleted.has(S.sel)) {
      const d = S.sel, b = el("button", "btn", "Restore"); b.type = "button"; b.onclick = () => restoreProject(d);
      box.replaceChildren(el("h3", null, label(d)), el("p", "note", "Deleted: removed when you build."), b);
    } else box.replaceChildren(el("p", "empty", "Select a project to see its details. Ctrl+click selects several."));
    delete box.dataset.d;
    return;
  }
  const head = el("div", "head");
  const back = el("button", "btn", "← Close"); back.type = "button"; back.onclick = () => select(p.d);
  head.append(back);
  if (!p.start) {
    const del = el("button", "btn", "Delete…"); del.type = "button";
    const block = deleteBlock(p.d);
    if (block) { del.disabled = true; del.title = block; }
    del.onclick = () => deleteProject(p.d);
    head.append(del);
  }
  const parts = [head, el("h3", null, label(p.d))];
  if (p.start) {
    parts.push(el("div", "sub", "Not a research project"));
    parts.push(el("p", "desc", "What needs no research at game start. Move an item to a project to make it need that research; move one here to remove its research."));
  } else {
    parts.push(el("div", "sub", `${p.d} · ${p.s} · ${tabName(tabOf(p.d))}, ${slotText(pos(p.d))}`));
    const badges = el("div", "badges");
    const badge = (cls, text, title) => { const b = el("span", "badge " + cls, text); if (title) b.title = title; badges.append(b); };
    if (p.isNew) badge("new", "Your project" + (p.tribal ? " (VFE Tribals)" : ""));
    else if (p.wk) badge("new", "VFE Tribals project");
    if (p.code) badge("code", "Used by code", `${p.code.map(codeName).join(", ")} names it in code, so it can't be deleted or emptied.`);
    else if (p.codeStr) badge("maybe", "Maybe used by code", `${p.codeStr.map(codeName).join(", ")} holds the text "${p.d}", which may be this project or another def.`);
    if (p.md) badge("maybe", "May differ in game", "Patches the app can't fully read may change it: " + p.md.join("; "));
    for (const s of p.sp || []) badge("special", specialText(s).replace(/\.$/, ""));
    if (badges.childNodes.length) parts.push(badges);
    const gone = emptied(p.d);
    if (gone && gone.to) parts.push(el("p", "note", `Nothing left to unlock: it will be removed, and anything that needs it will need ${label(gone.to)} instead.`));
    else if (gone && gone.tied.length) parts.push(el("p", "note", `Nothing left to unlock, but its items went equally to ${gone.tied.map(label).join(" and ")}: move one more item so one has more.`));
    else if (gone) parts.push(el("p", "note", "Nothing left to unlock, its items all went to Start and it has no prerequisite to take its place. Give it a prerequisite or an item."));

    // label beside its control, to keep the panel short
    const props = el("div", "props");
    const prop = (name, node) => props.append(el("span", "pl", name), node);
    parts.push(props);
    const li = el("input"); li.type = "text"; li.value = label(p.d); li.setAttribute("aria-label", "Label");
    li.onchange = () => { if (!li.value.trim()) { li.value = label(p.d); say("A project needs a label.", true); return; } setText(p.d, "label", li.value); };
    prop("Label", li);
    const ds = el("textarea"); ds.rows = 3; ds.value = description(p.d); ds.setAttribute("aria-label", "Description");
    ds.onchange = () => setText(p.d, "description", ds.value);
    prop("About", ds);

    const ts = document.createElement("select");
    ts.setAttribute("aria-label", "Tech level");
    for (const e of ERAS) ts.append(new Option(e + (e === p.tl && !p.isNew ? " (the mod's)" : ""), e));
    if (!ERAS.includes(tech(p.d))) ts.prepend(new Option(tech(p.d) || "None", tech(p.d)));
    ts.value = tech(p.d);
    ts.onchange = () => setTech(p.d, ts.value);
    prop("Tech", ts);

    const tb = document.createElement("select");
    tb.setAttribute("aria-label", "Tab");
    for (const t of Object.keys(S.tabs)) tb.append(new Option(tabName(t) + (t === p.t && !p.isNew ? " (the mod's)" : ""), t));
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
    const tf = tribalFactor(p.d);
    if (tf !== 1) f.append(el("span", "k", `${fmt(raw(p.d) * tf)} for a tribal start`));
    if (raw(p.d) !== baseCost(p.d)) f.append(el("span", "k", `(${p.isNew ? "created at" : "the mods set"} ${fmt(baseCost(p.d))})`));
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

    const b = benchOf(p.d);
    prop("Bench", benchControls(b.building, b.facilities, (bb, fs) => setBench(p.d, bb, fs)));
    if (p.isNew)
      prop("Only with", chips(p.onlyWith.slice(), id => S.mods.find(m => m.id === id)?.name || id, () => S.mods.map(m => [m.id, m.name || m.id]), v => setNewField(p.d, "onlyWith", v.slice()), "Any mod list"));
  }

  const list = items[p.d] || [];
  parts.push(el("h4", null, `Unlocks (${list.length})`));
  if (S.checked.size) {
    const bulk = el("div", "bulk");
    const picked = list.filter(i => S.checked.has(i.from + "|" + i.key));
    const s = document.createElement("select");
    s.setAttribute("aria-label", "Move the selected unlocks to");
    projectOptions(s, new Set([p.d]), `Move ${picked.length} selected to…`, { start: picked.every(i => startRule(i) === true) ? true : "some of these" });
    s.onchange = () => { if (s.value) moveItems(picked, s.value); };
    const clear = el("button", "btn", "Clear"); clear.type = "button"; clear.onclick = () => { S.checked.clear(); render(); };
    bulk.append(s, clear);
    parts.push(bulk);
  }
  const ib = el("div", "items");
  if (!list.length) ib.append(el("div", "item", "Nothing."));
  for (const it of list) {
    const row = el("div", "item u" + (it.moved ? " in" : ""));
    const key = it.from + "|" + it.key;
    const cb = document.createElement("input"); cb.type = "checkbox"; cb.checked = S.checked.has(key);
    cb.setAttribute("aria-label", "Select " + it.l);
    cb.onchange = () => { if (cb.checked) S.checked.add(key); else S.checked.delete(key); render(); };
    const name = el("div");
    name.append(el("span", null, cap(it.l)), el("span", "k", KINDS[it.k] || it.k));
    if (it.detail) name.append(el("span", "k", it.detail));
    if (it.at.length && !it.moved) name.append(el("span", "k", "made at " + uniq(it.at).join(", ")));
    if (it.moved) name.append(el("span", "k", "from " + label(it.from)));
    if (it.also) name.append(el("span", "k", "also needs " + it.also.map(label).join(", ")));
    const sel = document.createElement("select");
    sel.setAttribute("aria-label", "Move " + it.l + " to");
    // a bench that needs research can't make something at game start
    projectOptions(sel, new Set([p.d]), it.moved ? "Move to… (or back)" : "Move to…", { start: startRule(it), tribal: it.work });
    sel.onchange = () => { if (sel.value) moveItems([it], sel.value); };
    row.append(cb, name, sel);
    ib.append(row);
  }
  parts.push(ib);

  if (!p.start) {
    const ro = [];
    if (p.tp > 0) ro.push(`Needs ${p.tp} techprint${p.tp > 1 ? "s" : ""}.`);
    if (p.ro?.unlockTexts) ro.push(...p.ro.unlockTexts.map(t => `Unlock text: ${t}`));
    if (p.ro?.tags) ro.push(`Tags: ${p.ro.tags.join(", ")}`);
    if (p.ro?.heldBy) ro.push(`Techprints held by: ${p.ro.heldBy.join(", ")}`);
    if (ro.length) { parts.push(el("h4", null, "Also (not edited here)")); const u = el("ul", "ro"); for (const t of ro) u.append(el("li", null, t)); parts.push(u); }
  }
  const keep = box.dataset.d === p.d ? box.scrollTop : 0;
  box.replaceChildren(...parts);
  box.dataset.d = p.d;
  box.scrollTop = keep;
}

function multiPanel(box) {
  const ds = [...S.multi].filter(d => S.byD[d]);
  const head = el("div", "head");
  const clear = el("button", "btn", "Clear selection"); clear.type = "button"; clear.onclick = () => { S.multi.clear(); S.sel = null; render(); };
  head.append(clear);
  const u = el("ul");
  for (const d of ds.sort((a, b) => label(a).localeCompare(label(b)))) u.append(el("li", null, label(d)));
  box.replaceChildren(head, el("h3", null, `${ds.length} projects selected`), el("p", "desc", "Drag any of them to move them together. Ctrl+click adds or removes one."), u);
  delete box.dataset.d;
}

// ---- the change list ----
function describe(c, v) {
  if (!v) return "";
  switch (c) {
    case "items": return `${cap(v.label || v.key)}: ${label(v.from)} → ${label(v.to)}`;
    case "prereqs": return `${label(v.d)} needs ${v.list.length ? v.list.map(label).join(", ") : "nothing"}` + ((v.hidden || []).length ? `; hidden: ${v.hidden.map(label).join(", ")}` : "");
    case "costs": return `${label(v.d)}: ${fmt(v.cost)} points` + (P(v.d) ? ` (was ${fmt(baseCost(v.d))})` : "");
    case "tech": return `${label(v.d)}: ${v.tl}` + (P(v.d) ? ` (was ${P(v.d).tl || "none"})` : "");
    case "cards": return `Moved ${label(v.d)} to ${tabName(v.t)}, ${slotText(v)}`;
    case "text": return `${label(v.d)}: ` + [v.label != null && `label "${v.label}"`, v.description != null && "new description"].filter(Boolean).join(", ");
    case "bench": return `${label(v.d)}: ${v.building ? benchName(v.building) : "any bench"}` + ((v.facilities || []).length ? ` with ${v.facilities.map(facName).join(", ")}` : "");
    case "projects": return v.deleted ? `Deleted ${label(v.d)}` : `New project ${cap(v.label)} (${v.d})`;
    case "tabs": return v.new ? `New tab ${v.label}` : `Tab ${S.readTabs[v.t] || v.t} renamed ${v.label}`;
  }
  return c;
}
function revertChange(c, id) {
  const v = S.docs[c][id];
  if (c === "projects" && v?.new) { deleteProject(v.d); return; }
  if (c === "projects" && v?.deleted) { restoreProject(v.d); return; }
  if (c === "tabs" && v?.new && real().some(p => tabOf(p.d) === v.t)) { say(`Move the projects off the ${v.label} tab first.`, true); return; }
  apply([{ c, id, value: null }], "Reverted.");
}
function changeRows(filter) {
  const q = (filter || "").trim().toLowerCase(), rows = [];
  const fresh = new Set(unbuilt().map(u => u.c + "|" + u.id));
  for (const c of COLLS) {
    const entries = [];
    for (const [id, v] of Object.entries(S.docs[c])) entries.push([id, describe(c, v), fresh.has(c + "|" + id), true]);
    for (const [id, v] of Object.entries(S.builtDocs[c])) if (!S.docs[c][id]) entries.push([id, `Back to the mod's own: ${describe(c, v)}`, true, false]);
    for (const [id, text, unbuiltNow, live] of entries.sort((a, b) => a[1].localeCompare(b[1]))) {
      if (q && !text.toLowerCase().includes(q)) continue;
      const r = el("div", "item");
      const t = el("div", null, text);
      if (unbuiltNow) t.append(el("span", "badge maybe", "not built"));
      r.append(t);
      if (live) { const b = el("button", "btn", "Revert"); b.type = "button"; b.onclick = () => revertChange(c, id); r.append(b); }
      rows.push(r);
    }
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
document.getElementById("search").addEventListener("input", e => { S.q = e.target.value; S.hit = -1; render(); });
// Enter jumps to the next project that matches, by name or by something it unlocks
document.getElementById("search").addEventListener("keydown", e => {
  if (e.key !== "Enter" || !lastItems) return;
  const hits = real().filter(p => matches(p, lastItems)).sort((a, b) => tabName(tabOf(a.d)).localeCompare(tabName(tabOf(b.d))) || pos(a.d).x - pos(b.d).x || pos(a.d).y - pos(b.d).y);
  if (!hits.length) { say("Nothing matches."); return; }
  S.hit = (S.hit + 1) % hits.length;
  select(hits[S.hit].d, true);
  say(`${S.hit + 1} of ${hits.length}: ${label(hits[S.hit].d)}`);
});
document.getElementById("tabpick").onchange = e => { S.tab = e.target.value; S.multi.clear(); render(); };
document.getElementById("zoomin").onclick = () => zoomBy(0.1);
document.getElementById("zoomout").onclick = () => zoomBy(-0.1);
document.getElementById("undobtn").onclick = undo;
document.getElementById("redobtn").onclick = redo;
document.getElementById("newprojbtn").onclick = () => newProject();
document.getElementById("tabsbtn").onclick = () => tabsDialog();
document.addEventListener("keydown", e => {
  if (document.getElementById("editor").hidden || document.getElementById("dlg").open) return;
  const typing = /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement?.tagName);
  const k = e.key.toLowerCase();
  if (e.ctrlKey && !e.altKey && !typing && (k === "z" || k === "y")) { e.preventDefault(); if (k === "y" || e.shiftKey) redo(); else undo(); }
  else if (e.key === "Escape" && !typing && (S.sel || S.multi.size)) { S.sel = null; S.multi.clear(); render(); }
});
const goneBtn = document.getElementById("gonebtn");
const goneLabel = () => { goneBtn.textContent = S.hideGone ? "Show emptied projects" : "Hide emptied projects"; goneBtn.setAttribute("aria-pressed", String(!!S.hideGone)); };
goneLabel();
goneBtn.onclick = () => { S.hideGone = !S.hideGone; try { localStorage.setItem("hideGone", S.hideGone ? "1" : "0"); } catch (_) {} goneLabel(); render(); };
window.addEventListener("resize", () => { if (S.ready) fitScroll(); });

const Editor = {
  // docs and built are the project file's own collections, changed in place as edits are made
  load(data, docs, built, mods) {
    S.read = data.projects.filter(p => !p.na);
    S.readTabs = data.tabs || {};
    S.meta = data.meta || {};
    S.mods = mods || [];
    for (const set of [docs, built]) for (const c of COLLS) if (!set[c]) set[c] = {};
    S.docs = docs; S.builtDocs = built;
    S.readBase = {};
    for (const p of S.read) S.readBase[p.d] = baseUnlocks(p);
    S.tribals = S.read.some(p => p.wk);
    rebuild();
    if (!(S.tab in S.tabs) || !S.projects.some(p => tabOf(p.d) === S.tab)) S.tab = "Main" in S.tabs ? "Main" : Object.keys(S.tabs)[0];
    if (S.sel && !S.allByD[S.sel]) S.sel = null;
    S.multi.clear(); S.checked.clear();
    S.ready = true;
  },
  reset() { S.undo = []; S.redo = []; S.sel = null; S.multi.clear(); S.checked.clear(); S.ready = false; },
  render: () => render(),
  unbuilt: () => unbuilt(),
  // emptied projects with the project taking each one's place
  emptied() { const o = {}; for (const [d, g] of S.emptied) if (g.to) o[d] = g.to; return o; },
  // the edits as built become the comparison for "not built"
  built() { for (const c of COLLS) S.builtDocs[c] = JSON.parse(JSON.stringify(S.docs[c])); rebuild(); render(); },
  checks: () => S.checks,
  changeRows,
  select: d => select(d, true),
  // changes naming a project the tree no longer has: [collection, id, text]
  orphans() {
    const out = [];
    for (const c of COLLS) for (const [id, v] of Object.entries(S.docs[c])) {
      const names = c === "items" ? [v.from, v.to] : c === "tabs" ? [] : [v.d];
      if (names.some(n => n && !S.allByD[n])) out.push([c, id, describe(c, v)]);
    }
    return out;
  },
  drop(c, id) { apply([{ c, id, value: null }], "Dropped."); },
};
