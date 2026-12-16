// Screens around the editor: welcome, new project, reading, and the editor's toolbar, details panel size and bottom drawer.
const $ = id => document.getElementById(id);
const screens = ["welcome", "setup", "progress", "editor"];
const showScreen = s => { for (const k of screens) $(k).hidden = k !== s; };

const Shell = {
  env: null, project: null, read: null, drawerTab: "summary", report: null,
  changed() {
    const n = Editor.unbuilt().length;
    $("drawerbtn").textContent = n ? `Changes (${n})` : "Changes";
    $("buildbtn").textContent = n ? `Build (${n})` : "Build";
    const w = Editor.checks().length;
    $("chktab").textContent = w ? `Warnings (${w})` : "Warnings";
    if (!$("drawer").hidden && Shell.drawerTab !== "summary") drawer();
  },
};

// ---- welcome ----
async function welcome(err) {
  showScreen("welcome");
  $("welcomeerr").textContent = err || "";
  let env;
  try { env = Shell.env = await host.call("env"); }
  catch (e) { $("welcomeerr").textContent = e.message; return; }
  $("version").textContent = "Version " + env.version;
  const found = $("found");
  found.classList.toggle("bad", !!env.problem);
  found.textContent = env.problem || `RimWorld found in ${env.gameDir}. ${env.workshop} Workshop mods installed, ${env.active} mods in the active list.`;
  $("newbtn").disabled = $("openbtn").disabled = !!env.problem;
  const box = $("recent");
  if (!env.recent.length) box.replaceChildren(el("p", "muted", "No projects yet."));
  else {
    const list = el("div", "recent");
    for (const r of env.recent) {
      const b = el("button", r.exists ? null : "gone");
      b.type = "button";
      b.append(el("b", null, r.name + (r.exists ? "" : " (not found)")), el("small", null, r.path));
      b.disabled = !r.exists || !!env.problem;
      b.onclick = () => openProject(() => host.call("open", { path: r.path }));
      list.append(b);
    }
    box.replaceChildren(list);
  }
  applySettings(env.settings);
  if (env.start) openProject(() => host.call("open", { path: env.start }));
}
$("newbtn").onclick = () => setup();

// ---- updates: checked once at start, downloaded in the background, applied on request ----
let update = null;
async function checkUpdate() {
  try { update = await host.call("checkUpdate"); } catch (_) { update = null; }
  if (!update) return;
  $("updatetext").textContent = `Research Architect ${update.version} is ready.`;
  $("updatebar").hidden = false;
  document.body.classList.add("update");
  if (S.ready) fitScroll();
}
function notesNodes(md) {
  const out = [];
  let list = null;
  for (const line of md.split(/\r?\n/)) {
    const t = line.trim();
    if (t.startsWith("- ")) { if (!list) out.push(list = el("ul")); list.append(el("li", null, t.slice(2))); continue; }
    list = null;
    if (t.startsWith("### ")) out.push(el("h4", null, t.slice(4)));
    else if (t && !t.startsWith("## ")) out.push(el("p", null, t));
  }
  return out;
}
$("updatenotes").onclick = () => {
  const dlg = $("dlg"), body = el("div", "notes"), close = el("button", "btn", "Close");
  close.type = "button"; close.onclick = () => dlg.close();
  body.append(...notesNodes(update.notes || ""));
  if (!body.childNodes.length) body.append(el("p", "muted", "No notes for this version."));
  const actions = el("div", "actions"); actions.append(close);
  dlg.replaceChildren(el("h2", null, `What's new in ${update.version}`), body, actions);
  dlg.showModal();
};
$("updatebtn").onclick = async () => {
  $("updatebtn").disabled = true;
  try { await host.call("applyUpdate"); } catch (e) { $("updatebtn").disabled = false; say(e.message, true); }
};
$("openbtn").onclick = () => openProject(() => host.call("pickProject"));

async function openProject(how) {
  $("welcomeerr").textContent = "";
  let p;
  try { p = await how(); } catch (e) { $("welcomeerr").textContent = e.message; return; }
  if (!p) return;
  Shell.project = p;
  await readMods(false);
}

// ---- new project ----
const setupState = { list: null, mod: null };
function setup() {
  showScreen("setup");
  $("setuperr").textContent = "";
  $("activecount").textContent = Shell.env ? `(${Shell.env.active} mods)` : "";
  setupState.list = null; setupState.mod = null;
  $("savedname").textContent = ""; $("existingname").textContent = "";
  for (const id of ["modname", "author", "packageid", "prefix"]) $(id).value = "";
  document.querySelector('input[name=list][value=active]').checked = true;
  document.querySelector('input[name=mod][value=new]').checked = true;
  suggest();
}
let touchedId = false, touchedPrefix = false;
function suggest() {
  const name = $("modname").value.trim(), author = $("author").value.trim();
  const mod = document.querySelector('input[name=mod]:checked').value;
  const n = mod === "existing" && setupState.mod ? setupState.mod.name : name;
  if (!touchedId) $("packageid").value = name ? `${words(author).join("").toLowerCase() || "yourname"}.${words(name).join("").toLowerCase()}` : "";
  if (!touchedPrefix) {
    const w = words(n);
    $("prefix").value = !w.length ? "" : w.length > 1 ? w.map(x => x[0].toUpperCase()).join("") : cap(w[0]).slice(0, 4);
  }
  const pf = $("prefix").value.trim() || "MRM";
  $("prefixhint").textContent = `Every project you create is named with it, such as ${pf}_Smelting.`;
  $("newfolder").textContent = mod === "new" && name && Shell.env ? `Made in ${Shell.env.modsDir}\\${name.replace(/[<>:"/\\|?*]/g, "")}` : "";
}
for (const id of ["modname", "author"]) $(id).addEventListener("input", suggest);
$("packageid").addEventListener("input", () => { touchedId = true; });
$("prefix").addEventListener("input", () => { touchedPrefix = true; suggest(); });
for (const r of document.querySelectorAll("input[name=mod]")) r.addEventListener("change", suggest);
$("picklist").onclick = async () => {
  try {
    const l = await host.call("pickModList"); if (!l) return;
    setupState.list = l; $("savedname").textContent = `${l.name} (${l.count} mods)`;
    document.querySelector('input[name=list][value=saved]').checked = true;
  } catch (e) { $("setuperr").textContent = e.message; }
};
$("pickmod").onclick = async () => {
  try {
    const m = await host.call("pickModFolder"); if (!m) return;
    setupState.mod = m; $("existingname").textContent = `${m.name} (${m.packageId})`;
    document.querySelector('input[name=mod][value=existing]').checked = true;
    suggest();
  } catch (e) { $("setuperr").textContent = e.message; }
};
$("cancelbtn").onclick = () => { touchedId = touchedPrefix = false; welcome(); };
$("createbtn").onclick = async () => {
  const list = document.querySelector("input[name=list]:checked").value, mod = document.querySelector("input[name=mod]:checked").value;
  if (list === "saved" && !setupState.list) { $("setuperr").textContent = "Choose the saved list first."; return; }
  if (mod === "existing" && !setupState.mod) { $("setuperr").textContent = "Choose your mod's folder first."; return; }
  const args = {
    list: list === "saved" ? { source: "saved", path: setupState.list.path } : { source: "active" },
    mod: mod === "existing" ? { kind: "existing", dir: setupState.mod.dir } : { kind: "new", name: $("modname").value, author: $("author").value, packageId: $("packageid").value },
    prefix: $("prefix").value,
  };
  $("createbtn").disabled = true;
  try { Shell.project = await host.call("create", args); touchedId = touchedPrefix = false; await readMods(false); }
  catch (e) { $("setuperr").textContent = e.message; }
  finally { $("createbtn").disabled = false; }
};

// ---- reading ----
let readStart = 0, readTimer = 0;
host.on("progress", line => { $("readline").textContent = line; });
async function readMods(refresh) {
  showScreen("progress");
  $("readtitle").textContent = refresh ? "Reading your mods again…" : "Reading your mods…";
  $("readline").textContent = "";
  readStart = Date.now();
  clearInterval(readTimer);
  readTimer = setInterval(() => { $("readtime").textContent = `${Math.floor((Date.now() - readStart) / 1000)} s`; }, 500);
  let r;
  try { r = await host.call("read"); }
  catch (e) {
    clearInterval(readTimer);
    if (refresh) { showScreen("editor"); say(e.message, true); } else welcome(e.message);
    return;
  }
  clearInterval(readTimer);
  Shell.read = r;
  Shell.project.lastRead = r.lastRead;
  if (!refresh) { Editor.reset(); Shell.report = null; }
  Editor.load(JSON.parse(r.tree), Shell.project.edits, Shell.project.built, (r.mods || []).map(m => ({ id: m.id, name: m.name })));
  showScreen("editor");
  toolbar();
  say("");
  render();
  openDrawer("summary");
}

function toolbar() {
  const p = Shell.project, m = S.meta;
  $("projname").textContent = p.modName;
  const when = p.lastRead ? new Date(p.lastRead).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) : "";
  $("projinfo").textContent = `${m.mods} mods${p.list ? " (" + p.list + ")" : ""} · read ${when}`;
}
$("refreshbtn").onclick = () => readMods(true);

// ---- build ----
async function build(approveAbout) {
  const errors = Editor.checks().filter(c => c.error);
  if (errors.length) { openDrawer("checks"); say(`Fix ${errors.length === 1 ? "the problem" : `the ${errors.length} problems`} marked "must fix" first: nothing was built.`, true); return; }
  showScreen("progress");
  $("readtitle").textContent = "Building…";
  $("readline").textContent = "";
  readStart = Date.now();
  clearInterval(readTimer);
  readTimer = setInterval(() => { $("readtime").textContent = `${Math.floor((Date.now() - readStart) / 1000)} s`; }, 500);
  let r;
  try { r = await host.call("build", { emptied: Editor.emptied(), approveAbout }); }
  catch (e) { clearInterval(readTimer); showScreen("editor"); say(e.message, true); return; }
  clearInterval(readTimer);
  showScreen("editor");
  if (r.askAbout) { askAbout(r.askAbout); return; }
  if (r.problems) { Shell.report = { problems: r.problems }; openDrawer("build"); say("Nothing was built: see the Build tab.", true); return; }
  Shell.report = r;
  Shell.project.lastBuilt = r.lastBuilt;
  Editor.built();
  Shell.changed();
  openDrawer("build");
  say(r.check.length ? `Built, but ${r.check.length} change${r.check.length > 1 ? "s" : ""} didn't take: see the Build tab.` : "Built.", r.check.length > 0);
}
function askAbout(a) {
  const dlg = $("dlg");
  const list = (title, items) => { if (!items.length) return []; const u = el("ul"); for (const t of items) u.append(el("li", null, t)); return [el("p", null, title), u]; };
  const yes = el("button", "btn primary", "Change About.xml"), no = el("button", "btn", "Build without it"), cancel = el("button", "btn", "Cancel");
  for (const b of [yes, no, cancel]) b.type = "button";
  yes.onclick = () => { dlg.close(); build(true); };
  no.onclick = () => { dlg.close(); build(false); };
  cancel.onclick = () => dlg.close();
  const actions = el("div", "actions"); actions.append(yes, no, cancel);
  const body = el("div", "dbody");
  body.append(el("p", null, "Your mod patches these mods, so it should load after them. Build can set that in your About.xml (loadAfter)."),
    ...list("Add:", a.add), ...list("No longer needed:", a.remove));
  dlg.replaceChildren(el("h2", null, "Change your About.xml?"), body, actions);
  dlg.showModal();
}
$("buildbtn").onclick = () => build(null);

$("closebtn").onclick = async () => { await host.call("close"); Shell.project = null; Shell.report = null; Editor.reset(); closeDrawer(); welcome(); };

// ---- details panel: width and shown or hidden ----
let settings = { panelWidth: 460, panelHidden: false };
function applySettings(s) {
  if (!s) return;
  settings = { ...settings, ...s };
  setPanelWidth(settings.panelWidth, false);
  setPanelHidden(settings.panelHidden, false);
}
const saveSettings = () => host.call("settings", settings).catch(() => {});
function setPanelWidth(w, save) {
  w = Math.round(Math.max(320, Math.min(w, window.innerWidth / 2)));
  document.documentElement.style.setProperty("--panel-w", w + "px");
  settings.panelWidth = w;
  if (save) saveSettings();
}
function setPanelHidden(hide, save) {
  $("layout").classList.toggle("wide", hide);
  $("sidebtn").textContent = hide ? "Show details" : "Hide details";
  $("sidebtn").setAttribute("aria-pressed", String(!hide));
  settings.panelHidden = hide;
  if (S.ready) fitScroll();
  if (save) saveSettings();
}
$("sidebtn").onclick = () => setPanelHidden(!settings.panelHidden, true);
document.addEventListener("keydown", e => {
  if (e.ctrlKey && !e.shiftKey && !e.altKey && e.key.toLowerCase() === "b" && !$("editor").hidden) { e.preventDefault(); setPanelHidden(!settings.panelHidden, true); }
});
(() => {
  const h = $("handle");
  let drag = null;
  h.addEventListener("pointerdown", e => { drag = { id: e.pointerId }; h.setPointerCapture(e.pointerId); h.classList.add("on"); e.preventDefault(); });
  h.addEventListener("pointermove", e => { if (drag && e.pointerId === drag.id) setPanelWidth(window.innerWidth - e.clientX, false); });
  const end = e => { if (!drag || e.pointerId !== drag.id) return; drag = null; h.classList.remove("on"); setPanelWidth(settings.panelWidth, true); if (S.ready) fitScroll(); };
  h.addEventListener("pointerup", end); h.addEventListener("pointercancel", end);
  h.addEventListener("keydown", e => {
    if (e.key === "ArrowLeft") setPanelWidth(settings.panelWidth + 20, true);
    else if (e.key === "ArrowRight") setPanelWidth(settings.panelWidth - 20, true);
  });
})();
window.addEventListener("resize", () => setPanelWidth(settings.panelWidth, false));

// ---- bottom drawer: the first-read summary and the change list ----
function openDrawer(tab) {
  Shell.drawerTab = tab;
  $("drawer").hidden = false;
  $("drawerbtn").setAttribute("aria-pressed", "true");
  drawer();
  if (S.ready) fitScroll();
}
function closeDrawer() {
  $("drawer").hidden = true;
  $("drawerbtn").setAttribute("aria-pressed", "false");
  if (S.ready) fitScroll();
}
$("drawerbtn").onclick = () => $("drawer").hidden || Shell.drawerTab !== "changes" ? openDrawer("changes") : closeDrawer();
$("drawerclose").onclick = closeDrawer;
$("sumtab").onclick = () => openDrawer("summary");
$("chgtab").onclick = () => openDrawer("changes");
$("chktab").onclick = () => openDrawer("checks");
$("bldtab").onclick = () => openDrawer("build");

const modName = m => m.name ? `${m.name} (${m.id})` : m.id + (m.workshop ? ` (Workshop ${m.workshop})` : "");
function drawer() {
  $("sumtab").setAttribute("aria-selected", String(Shell.drawerTab === "summary"));
  $("chgtab").setAttribute("aria-selected", String(Shell.drawerTab === "changes"));
  $("chktab").setAttribute("aria-selected", String(Shell.drawerTab === "checks"));
  $("bldtab").setAttribute("aria-selected", String(Shell.drawerTab === "build"));
  $("bldtab").hidden = !Shell.report;
  const body = $("drawerbody");
  if (Shell.drawerTab === "build") { body.replaceChildren(report()); return; }
  if (Shell.drawerTab === "changes") {
    let filter = body.querySelector("#chgfilter");
    const had = filter && document.activeElement === filter, at = filter ? filter.selectionStart : 0;
    if (!filter) {
      filter = el("input"); filter.type = "search"; filter.id = "chgfilter"; filter.placeholder = "Filter changes"; filter.setAttribute("aria-label", "Filter changes");
      filter.oninput = () => drawer();
    }
    const rows = Editor.changeRows(filter.value);
    const list = el("div", "items");
    if (!rows.length) list.append(el("div", "item", filter.value ? "No changes match." : "No changes yet."));
    else list.append(...rows);
    body.replaceChildren(filter, list);
    if (had) { filter.focus(); filter.setSelectionRange(at, at); }
    return;
  }
  if (Shell.drawerTab === "checks") {
    const list = el("div", "items"), checks = Editor.checks();
    if (!checks.length) list.append(el("div", "item", "No problems found."));
    for (const c of checks) {
      const row = el("div", "item"); row.append(el("div", null, c.text));
      if (c.error) row.prepend(el("span", "badge special", "must fix"));
      if (c.d) { const b = el("button", "btn", "Show"); b.type = "button"; b.onclick = () => Editor.select(c.d); row.append(b); }
      list.append(row);
    }
    body.replaceChildren(list);
    return;
  }
  const r = Shell.read || {}, m = S.meta;
  const sections = [];
  const sec = (title, ...nodes) => { const s = el("section"); s.append(el("h4", null, title), ...nodes); sections.push(s); };
  const ul = (items, more) => { const u = el("ul"); for (const t of items.slice(0, 12)) u.append(el("li", null, t)); if (items.length > 12) u.append(el("li", "muted", `and ${items.length - 12} more`)); return u; };
  const projects = real().length, tabs = new Set(real().map(p => tabOf(p.d))).size;
  sec("Found", el("div", "big", `${projects} projects`), el("div", "muted", `on ${tabs} tabs, from ${m.mods} mods`));
  const changes = Editor.unbuilt().length;
  sec("Your changes", el("div", "big", changes ? String(changes) : "None yet"), el("div", "muted", changes ? "not built yet" : "Drag a card or pick a project to start."));
  if (r.added && (r.added.length || r.removed.length)) {
    const s = [];
    if (r.added.length) s.push(...r.added.map(x => "Added: " + modName(x)));
    if (r.removed.length) s.push(...r.removed.map(x => "Removed: " + modName(x)));
    sec("Mod list changes since the last read", ul(s));
  }
  if (r.missing && r.missing.length) sec(`Not installed (${r.missing.length})`, el("div", "muted", "On the list but not found in the Mods or Workshop folder, so not read."), ul(r.missing.map(modName)));
  const md = real().filter(p => p.md);
  if (md.length) {
    const by = {};
    for (const p of md) for (const w of p.md) (by[w] = by[w] || []).push(label(p.d));
    sec(`May differ in game (${md.length})`, el("div", "muted", "Mod settings or code can change these, so the game may not match what you see here."),
      ul(Object.entries(by).sort((a, b) => b[1].length - a[1].length).map(([w, ps]) => `${w}: ${ps.length} project${ps.length > 1 ? "s" : ""}`)));
  }
  const orphans = Editor.orphans();
  if (orphans.length) {
    const box = el("div", "items");
    for (const [c, id, text] of orphans) {
      const row = el("div", "item"); row.append(el("div", null, text));
      const b = el("button", "btn", "Drop"); b.type = "button";
      b.onclick = () => { Editor.drop(c, id); drawer(); };
      row.append(b); box.append(row);
    }
    sec(`No longer applies (${orphans.length})`, el("div", "muted", "These name a project the mod list no longer has. Kept changes come back if it returns."), box);
  }
  const grid = el("div", "summary"); grid.append(...sections);
  body.replaceChildren(grid);
}

function report() {
  const r = Shell.report, grid = el("div", "summary");
  const sec = (title, ...nodes) => { const s = el("section"); s.append(el("h4", null, title), ...nodes); grid.append(s); };
  const ul = items => { const u = el("ul"); for (const t of items) u.append(el("li", null, t)); return u; };
  if (r.problems) { sec(`Not built: ${r.problems.length} problem${r.problems.length > 1 ? "s" : ""}`, ul(r.problems)); return grid; }
  const when = new Date(r.lastBuilt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
  sec("Built", el("div", "big", `${r.written.length} file${r.written.length === 1 ? "" : "s"}`), el("div", "muted", `at ${when}`), ul(r.written.concat(r.deleted.map(f => "Removed: " + f))));
  const counts = Object.entries(r.counts);
  sec("Changes", counts.length ? ul(counts.map(([k, n]) => `${n} ${k}`)) : el("div", "muted", "None: the mod changes nothing."));
  sec(r.check.length ? `Didn't take (${r.check.length})` : "Check", r.check.length ? ul(r.check) : el("div", "muted", "Every change shows when the mods are read with your mod."));
  if (r.skipped.length) sec(`Applies to nothing now (${r.skipped.length})`, el("div", "muted", "These name something the mod list no longer has, so they weren't built."), ul(r.skipped));
  if (r.later.length) sec(`Loading after yours (${r.later.length})`, el("div", "muted", "These mods change the same defs and load later, so their changes win where they overlap."),
    ul(r.later.map(l => `${l.mod}: ${l.defs.slice(0, 6).join(", ")}${l.defs.length > 6 ? ` and ${l.defs.length - 6} more` : ""}`)));
  const ab = [...r.about.add.map(m => "Load after " + m), ...r.about.remove.map(m => "No longer after " + m)];
  if (ab.length) sec(r.about.applied ? "About.xml changed" : "About.xml not changed", r.about.applied ? ul(ab) : el("div", "muted", "Your mod should load after: " + r.about.add.join(", ")));
  if (r.notes.length) sec("Notes", ul(r.notes));
  return grid;
}

welcome();
checkUpdate();
