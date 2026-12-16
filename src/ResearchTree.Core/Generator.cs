using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace ResearchTree;

public sealed class BuildInput {
  // the tree as the reader wrote it, read without the mod's own output
  public JsonObject Tree;
  // the project file's change collections
  public JsonObject Edits;
  // projects left with nothing to unlock, each with the project that takes its place, as the editor shows them
  public Dictionary<string, string> Emptied = new();
  public string PackageId;
  // installed mods: lower-case package ID -> (package ID, name)
  public Dictionary<string, (string Id, string Name)> Mods = new();
}

public sealed class BuildResult {
  // path inside the mod, with /, -> file text
  public SortedDictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase);
  // gated load folders: folder -> (IfModActive or IfModActiveAll, package IDs)
  public SortedDictionary<string, (string Attr, List<string> Mods)> Folders = new(StringComparer.OrdinalIgnoreCase);
  public SortedSet<string> LoadAfter = new(StringComparer.OrdinalIgnoreCase);
  public List<string> Problems = new(), Skipped = new();
  public SortedDictionary<string, int> Counts = new();
  // defs the build patches or removes, as "type|defName"
  public SortedSet<string> Patched = new(StringComparer.Ordinal);
  // what a read with the built mod should show: each project's fields (null when removed), and items by their new project
  public SortedDictionary<string, Dictionary<string, object>> Expect = new(StringComparer.Ordinal);
  public List<(string Key, string Label, string From, string To)> Moves = new();
  // VFE Tribals work unlocks as they should read: (project, types | tags | designators, values)
  public List<(string Project, string Field, List<string> Values)> Work = new();
}

// Writes the patches and defs that turn the read tree into the edited one. Every change is gated on the mods it touches.
public static class Generator {
  const string Start = "_Start";
  static readonly string[] Eras = { "Animal", "Neolithic", "Medieval", "Industrial", "Spacer", "Ultra", "Archotech" };
  const string TribalClass = "VFETribals.TribalResearchProjectDef";

  sealed class Pending { public string Sort; public XElement Xml; public SortedSet<string> Needs; }

  public static BuildResult Build(BuildInput input) {
    var res = new BuildResult();
    var self = input.PackageId.ToLowerInvariant();
    var tree = input.Tree;
    var projects = new Dictionary<string, JsonObject>();
    foreach (var n in tree["projects"].AsArray()) { var p = n.AsObject(); if (p["na"] == null) projects[S(p["d"])] = p; }
    var tabs = tree["tabs"]?.AsObject() ?? new JsonObject();
    var meta = tree["meta"].AsObject();
    var tabMods = meta["tabMods"]?.AsObject() ?? new JsonObject();
    var defPk = meta["defPk"]?.AsObject() ?? new JsonObject();
    JsonObject Coll(string c) => input.Edits[c]?.AsObject() ?? new JsonObject();
    IEnumerable<JsonObject> Docs(string c) => Coll(c).Select(kv => kv.Value).OfType<JsonObject>();
    JsonObject DocFor(string c, string d) => Docs(c).FirstOrDefault(v => S(v["d"]) == d);

    var news = Docs("projects").Where(v => v["new"]?.GetValue<bool>() == true && S(v["d"]) != "").ToDictionary(v => S(v["d"]));
    var deleted = Docs("projects").Where(v => v["deleted"]?.GetValue<bool>() == true && projects.ContainsKey(S(v["d"]))).Select(v => S(v["d"])).ToHashSet();
    var newTabs = Docs("tabs").Where(v => v["new"]?.GetValue<bool>() == true).ToDictionary(v => S(v["t"]));
    bool Exists(string d) => d == Start ? projects.ContainsKey(Start) : (projects.ContainsKey(d) && !deleted.Contains(d)) || news.ContainsKey(d);
    var emptied = new Dictionary<string, string>();
    foreach (var (d, to) in input.Emptied) {
      if (!projects.ContainsKey(d) || deleted.Contains(d)) continue;
      if (string.IsNullOrEmpty(to) || !Exists(to)) { res.Problems.Add($"{Label(d)} has nothing left to unlock and no single project to take its place."); continue; }
      emptied[d] = to;
    }
    var removed = new HashSet<string>(deleted.Concat(emptied.Keys));
    foreach (var d in removed) {
      if (projects[d]["code"] != null) res.Problems.Add($"{Label(d)} is used by code, so it can't be removed.");
      if (Strings(projects[d]["sp"]).Any(s => s.StartsWith("knowledge") || s == "grav" || s == "hideWhen")) res.Problems.Add($"{Label(d)} is a special project, so it can't be removed.");
    }

    string Label(string d) => news.TryGetValue(d, out var v) ? S(v["label"]) : projects.TryGetValue(d, out var p) && S(p["l"]) != "" ? S(p["l"]) : d;
    string Pk(string d) => news.ContainsKey(d) ? "" : projects.TryGetValue(d, out var p) ? S(p["pk"]).ToLowerInvariant() : "";
    // the mods a project needs to exist, beyond the game and this mod
    SortedSet<string> Needs(string d) {
      var s = new SortedSet<string>(StringComparer.Ordinal);
      if (news.TryGetValue(d, out var v)) foreach (var m in Strings(v["onlyWith"])) s.Add(m.ToLowerInvariant());
      else Add(s, Pk(d));
      return s;
    }
    void Add(SortedSet<string> s, string pk) { pk = (pk ?? "").ToLowerInvariant(); if (pk != "" && pk != "ludeon.rimworld" && pk != self) s.Add(pk); }
    string MayRequire(SortedSet<string> needs) => string.Join(",", needs.Select(m => input.Mods.TryGetValue(m, out var x) ? x.Id : m));
    string ProjectAttr(string d) => MayRequire(Needs(d));
    string DefAttr(string defName) { var s = new SortedSet<string>(StringComparer.Ordinal); Add(s, S(defPk[defName])); return MayRequire(s); }
    var ops = new List<Pending>();
    void Emit(string sort, XElement xml, SortedSet<string> needs, string patchedType, string patchedDef, string defPkg) {
      ops.Add(new Pending { Sort = sort, Xml = xml, Needs = needs });
      res.Patched.Add(patchedType + "|" + patchedDef);
      var pkg = (defPkg ?? "").ToLowerInvariant();
      if (pkg != "" && !pkg.StartsWith("ludeon.") && pkg != self) res.LoadAfter.Add(input.Mods.TryGetValue(pkg, out var m) ? m.Id : defPkg);
    }
    void Count(string k) => res.Counts[k] = res.Counts.GetValueOrDefault(k) + 1;
    string Tag(string d) => S(projects[d]["tag"]) is var t && t != "" ? t : "ResearchProjectDef";

    // ---- prerequisites as built: a deleted project's dependents take its prerequisites, an emptied one's take its replacement ----
    List<string> RawPre(string d, bool hidden) {
      var doc = DocFor("prereqs", d);
      if (doc != null) return Strings(doc[hidden ? "hidden" : "list"]);
      if (news.TryGetValue(d, out var v)) return Strings(v[hidden ? "hidden" : "prereqs"]);
      return projects.TryGetValue(d, out var p) ? Strings(p[hidden ? "hd" : "pr"]) : new();
    }
    (List<string> v, List<string> h) Final(string d) {
      var v = new List<string>(); var h = new List<string>(); var seen = new HashSet<string> { d };
      void Walk(IEnumerable<string> list, bool hidden) {
        foreach (var x in list) {
          if (!seen.Add(x)) continue;
          if (deleted.Contains(x)) { Walk(RawPre(x, false), hidden); Walk(RawPre(x, true), true); }
          else if (emptied.TryGetValue(x, out var to)) Walk(new[] { to }, hidden);
          else if (Exists(x) && x != Start) (hidden ? h : v).Add(x);
        }
      }
      Walk(RawPre(d, false), false); Walk(RawPre(d, true), true);
      return (v, h.Where(x => !v.Contains(x)).ToList());
    }

    // ---- item moves: every def field tying an item to its project ----
    var fields = new SortedDictionary<string, (string tag, string dn, string field, string pkg, List<string> old, List<string> cur)>(StringComparer.Ordinal);
    var work = new SortedDictionary<string, (string project, string field, List<string> old, List<string> cur)>(StringComparer.Ordinal);
    var newWork = new Dictionary<string, Dictionary<string, List<string>>>();
    var other = new List<(string tag, string dn, string path, string pkg, string from, string to)>();
    foreach (var m in Docs("items")) {
      string key = S(m["key"]), from = S(m["from"]), to = S(m["to"]);
      if (!projects.TryGetValue(from, out var src) || !Exists(to) || to == from) { res.Skipped.Add($"{(S(m["label"]) is var ml && ml != "" ? ml : key)} from {Label(from)} to {Label(to)}"); continue; }
      if (key.StartsWith("ou:")) {
        var r = key[3..].Split('|');
        var row = Rows(src["ou"]).FirstOrDefault(x => x[0] == r[0] && x[1] == r[1] && x[2] == r[2]);
        if (row == null || to == Start) { res.Skipped.Add($"{S(m["label"])} from {Label(from)}"); continue; }
        other.Add((r[0], r[1], r[2], row[3], from, to)); Count("other unlocks moved");
        continue;
      }
      if (key.StartsWith("wk:")) {
        var (f, value) = (key[3..].Split('|')[0], key[(key.IndexOf('|') + 1)..]);
        var name = f switch { "types" => "unlocksWorkTypes", "tags" => "unlocksWorkTags", _ => "unlocksDesignators" };
        var wk = src["wk"]?.AsObject();
        if (wk == null || !Strings(wk[f]).Contains(value)) { res.Skipped.Add($"{value} from {Label(from)}"); continue; }
        bool tribal(string d) => news.TryGetValue(d, out var nv) ? nv["tribal"]?.GetValue<bool>() == true : projects.TryGetValue(d, out var tp) && tp["wk"] != null;
        if (!tribal(to)) { res.Problems.Add($"{value} can only move to a VFE Tribals project, not {Label(to)}."); continue; }
        void Change(string d, Func<List<string>, List<string>> how) {
          if (news.ContainsKey(d)) { if (!newWork.TryGetValue(d, out var nw)) newWork[d] = nw = new(); nw[name] = how(nw.GetValueOrDefault(name) ?? new()); return; }
          var k = d + "|" + name;
          if (!work.TryGetValue(k, out var w)) { var o = Strings(projects[d]["wk"]?[f]); w = (d, name, o, o.ToList()); }
          work[k] = (w.project, w.field, w.old, how(w.cur));
        }
        Change(from, l => l.Where(x => x != value).ToList());
        Change(to, l => l.Contains(value) ? l : l.Append(value).ToList());
        Count("work unlocks moved");
        continue;
      }
      var ud = Strings(src["ud"]); var idx = ud.IndexOf(key);
      if (idx < 0) { res.Skipped.Add($"{(S(m["label"]) is var ml && ml != "" ? ml : key)} from {Label(from)}"); continue; }
      Count("items moved");
      res.Moves.Add((key, S(m["label"]) is var il && il != "" ? il : key, from, to));
      foreach (var refRow in Rows(src["ur"]?[idx])) {
        string tag = refRow[0], dn = refRow[1], field = refRow[2], pkg = refRow[3];
        var via = refRow.Length > 6 ? refRow[6] : "";
        var k = tag + "|" + dn + "|" + field;
        if (!fields.TryGetValue(k, out var fv)) { var o = refRow[4] == "" ? new List<string>() : refRow[4].Split('|').ToList(); fv = (tag, dn, field, pkg, o, o.ToList()); }
        var cur = fv.cur;
        if (via != "") {
          // made only at a bench that needs research: the recipe gets the project it moves to as its own research
          if (to == Start) { res.Problems.Add($"{Cap(S(m["label"]))} is made at the {(refRow.Length > 7 ? refRow[7] : via)}, which needs research, so it can't move to Start."); continue; }
          cur = new() { to };
        } else if (from == Start) cur = cur.Append(to).ToList();
        else if (to == Start) cur = cur.Where(r => r != from).ToList();
        else cur = cur.Select(r => r == from ? to : r).ToList();
        fields[k] = (fv.tag, fv.dn, fv.field, fv.pkg, fv.old, cur.Distinct().ToList());
      }
    }
    foreach (var (k, f) in fields) {
      if (f.old.SequenceEqual(f.cur)) continue;
      var x = DefX(f.tag, f.dn);
      var single = !f.field.EndsWith("s");
      if (single && f.cur.Count > 1) { res.Problems.Add($"{f.dn}'s {f.field} would need {string.Join(" and ", f.cur.Select(Label))}: move the items made by it to one project."); continue; }
      var needs = new SortedSet<string>(StringComparer.Ordinal); Add(needs, f.pkg);
      foreach (var r in f.cur.Except(f.old)) needs.UnionWith(Needs(r));
      Emit("1|" + k, Change(x, f.field, f.old, f.cur, single, ProjectAttr), needs, f.tag, f.dn, f.pkg);
    }
    foreach (var o in other) {
      var x = DefX(o.tag, o.dn) + "/" + string.Join("//", o.path.Split('/'));
      var sel = $"{x}/text()[normalize-space(.)={Lit(o.from)}] | {x}/li/text()[normalize-space(.)={Lit(o.from)}]";
      var needs = new SortedSet<string>(StringComparer.Ordinal); Add(needs, o.pkg); needs.UnionWith(Needs(o.to));
      Emit($"2|{o.tag}|{o.dn}|{o.path}|{o.from}", Cond(sel, Replace(sel, new XText(o.to)), null), needs, o.tag, o.dn, o.pkg);
    }
    static string WorkKey(string f) => f switch { "unlocksWorkTypes" => "types", "unlocksWorkTags" => "tags", _ => "designators" };
    foreach (var (d, nw) in newWork) foreach (var (f, vals) in nw) res.Work.Add((d, WorkKey(f), vals));
    foreach (var (k, w) in work) {
      if (w.old.SequenceEqual(w.cur) || removed.Contains(w.project)) continue;
      res.Work.Add((w.project, WorkKey(w.field), w.cur));
      var x = DefX(Tag(w.project), w.project);
      var xml = w.field == "unlocksWorkTags"
        ? (w.cur.Count == 0 ? RemoveOwn(x, w.field) : Set(x, w.field, new() { string.Join(", ", w.cur) }, true, null))
        : Change(x, w.field, w.old, w.cur, false, null);
      Emit("3|" + k, xml, Needs(w.project), Tag(w.project), w.project, Pk(w.project));
    }

    // ---- projects: removals, then each kept project's fields ----
    foreach (var d in removed.OrderBy(d => d, StringComparer.Ordinal)) {
      res.Expect[d] = null;
      Emit("4|" + d, Cond(DefX(Tag(d), d), Op("PatchOperationRemove", DefX(Tag(d), d)), null), Needs(d), Tag(d), d, Pk(d));
      Count(deleted.Contains(d) ? "projects removed" : "emptied projects removed");
    }
    string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    foreach (var (d, p) in projects.OrderBy(kv => kv.Key, StringComparer.Ordinal)) {
      if (d == Start || removed.Contains(d)) continue;
      var x = DefX(Tag(d), d); var tag = Tag(d); var pk = Pk(d);
      var exp = res.Expect[d] = new() { ["x"] = N(p["x"]), ["y"] = N(p["y"]), ["t"] = S(p["t"]), ["tl"] = S(p["tl"]), ["rc"] = N(p["rc"]), ["l"] = S(p["l"]), ["ds"] = S(p["ds"]) };
      void One(string sort, XElement xml, SortedSet<string> needs, string count) { Emit($"5|{d}|{sort}", xml, needs, tag, d, pk); Count(count); }
      var (fv, fh) = Final(d);
      List<string> pr = Strings(p["pr"]), hd = Strings(p["hd"]);
      exp["pr"] = fv; exp["hd"] = fh;
      if (!SameSet(fv, pr) || !SameSet(fh, hd)) {
        var needs = Needs(d);
        foreach (var r in fv.Concat(fh).Except(pr).Except(hd)) needs.UnionWith(Needs(r));
        var parts = new List<XElement>();
        if (!SameSet(fv, pr)) parts.Add(Change(x, "prerequisites", pr, fv, false, ProjectAttr));
        if (!SameSet(fh, hd)) parts.Add(Change(x, "hiddenPrerequisites", hd, fh, false, ProjectAttr));
        One("prereqs", parts.Count == 1 ? parts[0] : Seq(parts), needs, "prerequisite lists");
      }
      var card = DocFor("cards", d);
      if (card != null) {
        var parts = new List<XElement>();
        double cx = N(card["x"]), cy = N(card["y"]); var ct = S(card["t"]);
        exp["x"] = cx; exp["y"] = cy; if (ct != "") exp["t"] = ct;
        if (Math.Abs(cx - N(p["x"])) > 0.001) parts.Add(Set(x, "researchViewX", new() { Num(cx) }, true, null));
        if (Math.Abs(cy - N(p["y"])) > 0.001) parts.Add(Set(x, "researchViewY", new() { Num(cy) }, true, null));
        var needs = Needs(d);
        if (ct != "" && ct != S(p["t"])) {
          if (!tabs.ContainsKey(ct) && !newTabs.ContainsKey(ct)) res.Skipped.Add($"{Label(d)}'s tab {ct}");
          else { parts.Add(Set(x, "tab", new() { ct }, true, null)); if (!newTabs.ContainsKey(ct)) Add(needs, S(tabMods[ct])); }
        }
        if (parts.Count > 0) One("card", parts.Count == 1 ? parts[0] : Seq(parts), needs, "positions");
      }
      var cost = DocFor("costs", d);
      if (cost != null && N(cost["cost"]) is var c && c != N(p["rc"])) {
        if (c <= 0 || c != Math.Floor(c)) res.Problems.Add($"{Label(d)}'s cost must be a whole number above 0.");
        else exp["rc"] = c;
        if (c > 0 && c == Math.Floor(c)) One("cost", Set(x, Strings(p["sp"]).Any(s => s.StartsWith("knowledge:")) ? "knowledgeCost" : "baseCost", new() { Num(c) }, true, null), Needs(d), "costs");
      }
      var tech = DocFor("tech", d);
      if (tech != null && S(tech["tl"]) != S(p["tl"])) {
        if (!Eras.Contains(S(tech["tl"]))) res.Problems.Add($"{Label(d)}'s tech level {S(tech["tl"])} isn't one.");
        else exp["tl"] = S(tech["tl"]);
        if (Eras.Contains(S(tech["tl"]))) One("tech", Set(x, "techLevel", new() { S(tech["tl"]) }, true, null), Needs(d), "tech levels");
      }
      var text = DocFor("text", d);
      if (text != null) {
        if (text["label"] != null) exp["l"] = S(text["label"]);
        if (text["description"] != null) exp["ds"] = S(text["description"]);
        if (text["label"] != null && S(text["label"]) != S(p["l"])) One("label", Set(x, "label", new() { S(text["label"]) }, true, null), Needs(d), "labels");
        if (text["description"] != null && S(text["description"]) != S(p["ds"])) One("description", Set(x, "description", new() { S(text["description"]) }, true, null), Needs(d), "descriptions");
      }
      var bench = DocFor("bench", d);
      if (bench != null) {
        var parts = new List<XElement>(); var needs = Needs(d);
        string b = S(bench["building"]), ob = S(p["rb"]);
        if (b != ob) { parts.Add(b == "" ? RemoveOwn(x, "requiredResearchBuilding") : Set(x, "requiredResearchBuilding", new() { b }, true, null)); Add(needs, S(defPk[b])); }
        List<string> f = Strings(bench["facilities"]), of = Strings(p["rf"]);
        if (!SameSet(f, of)) { parts.Add(Change(x, "requiredResearchFacilities", of, f, false, DefAttr)); foreach (var q in f.Except(of)) Add(needs, S(defPk[q])); }
        if (parts.Count > 0) One("bench", parts.Count == 1 ? parts[0] : Seq(parts), needs, "benches");
      }
    }
    foreach (var t in Docs("tabs").Where(v => v["new"] == null && tabs.ContainsKey(S(v["t"])))) {
      var tn = S(t["t"]); var needs = new SortedSet<string>(StringComparer.Ordinal); Add(needs, S(tabMods[tn]));
      Emit("6|" + tn, Set(DefX("ResearchTabDef", tn), "label", new() { S(t["label"]) }, true, null), needs, "ResearchTabDef", tn, S(tabMods[tn]));
      Count("tabs renamed");
    }

    // ---- new projects and tabs as defs ----
    var defs = new Dictionary<string, List<XElement>>();
    void Def(SortedSet<string> needs, XElement e) { var k = string.Join(",", needs); if (!defs.TryGetValue(k, out var l)) defs[k] = l = new(); l.Add(e); }
    foreach (var t in newTabs.Values.OrderBy(v => S(v["t"]), StringComparer.Ordinal)) {
      Def(new(StringComparer.Ordinal), new XElement("ResearchTabDef", new XElement("defName", S(t["t"])), new XElement("label", S(t["label"]))));
      Count("tabs added");
    }
    foreach (var (d, v) in news.OrderBy(kv => kv.Key, StringComparer.Ordinal)) {
      var text = DocFor("text", d); var cost = DocFor("costs", d); var tech = DocFor("tech", d); var card = DocFor("cards", d); var bench = DocFor("bench", d);
      var tab = S(card?["t"] ?? v["tab"]);
      var e = new XElement(v["tribal"]?.GetValue<bool>() == true ? TribalClass : "ResearchProjectDef",
        new XElement("defName", d),
        new XElement("label", S(text?["label"] ?? v["label"])));
      var desc = S(text?["description"] ?? v["description"]);
      if (desc != "") e.Add(new XElement("description", desc));
      e.Add(new XElement("baseCost", Num(N(cost?["cost"] ?? v["cost"]))), new XElement("techLevel", S(tech?["tl"] ?? v["tl"])));
      if (tab != "" && tab != "Main") {
        e.Add(new XElement("tab", tab));
        if (tabs.ContainsKey(tab) && !newTabs.ContainsKey(tab) && S(tabMods[tab]) is var tm && tm != "" && !tm.StartsWith("ludeon.rimworld", StringComparison.OrdinalIgnoreCase) && !Needs(d).Contains(tm.ToLowerInvariant()))
          res.Problems.Add($"{Label(d)} is on a tab from {ModName(tm)}: choose that mod under \"Only with\", or another tab.");
      }
      e.Add(new XElement("researchViewX", Num(N(card?["x"] ?? v["x"]))), new XElement("researchViewY", Num(N(card?["y"] ?? v["y"]))));
      var (fv, fh) = Final(d);
      if (fv.Count > 0) e.Add(List("prerequisites", fv, ProjectAttr));
      if (fh.Count > 0) e.Add(List("hiddenPrerequisites", fh, ProjectAttr));
      var b = S(bench?["building"] ?? v["building"]);
      if (b != "") e.Add(Attr(new XElement("requiredResearchBuilding", b), DefAttr(b)));
      var fac = Strings(bench?["facilities"] ?? v["facilities"]);
      if (fac.Count > 0) e.Add(List("requiredResearchFacilities", fac, DefAttr));
      if (newWork.TryGetValue(d, out var nw))
        foreach (var (f, vals) in nw.OrderBy(kv => kv.Key, StringComparer.Ordinal).Where(kv => kv.Value.Count > 0))
          e.Add(f == "unlocksWorkTags" ? new XElement(f, string.Join(", ", vals)) : List(f, vals, null));
      Def(Needs(d), e);
      Count("projects added");
      res.Expect[d] = new() { ["x"] = N(card?["x"] ?? v["x"]), ["y"] = N(card?["y"] ?? v["y"]), ["t"] = tab == "" ? "Main" : tab, ["tl"] = S(tech?["tl"] ?? v["tl"]),
        ["rc"] = N(cost?["cost"] ?? v["cost"]), ["l"] = S(text?["label"] ?? v["label"]), ["ds"] = desc, ["pr"] = fv, ["hd"] = fh };
    }

    if (res.Problems.Count > 0) return res;

    // ---- files: changes for the game and this mod alone in Common, the rest in a load folder gated on their mods ----
    string Folder(string key) {
      if (key == "") return "Common";
      var ids = key.Split(',');
      var names = new List<string>();
      foreach (var id in ids) {
        if (!input.Mods.TryGetValue(id, out var m)) { res.Problems.Add($"{id} isn't installed, so changes needing it can't be given a load folder."); return null; }
        var n = System.Text.RegularExpressions.Regex.Replace(m.Name, @"\[[^\]]*\]|\([^)]*\)", " ");
        names.Add(string.Concat(System.Text.RegularExpressions.Regex.Matches(n, "[A-Za-z0-9]+").Select(w => char.ToUpperInvariant(w.Value[0]) + w.Value[1..])) is var s && s != "" ? s : id.Replace(".", ""));
      }
      var folder = "Common/Mods/" + string.Join("And", names);
      res.Folders[folder] = (ids.Length == 1 ? "IfModActive" : "IfModActiveAll", ids.Select(i => input.Mods[i].Id).ToList());
      return folder;
    }
    string FileName(string folder) => folder == "Common" ? "Research_Core.xml" : "Research_" + folder[(folder.LastIndexOf('/') + 1)..] + ".xml";
    foreach (var g in ops.GroupBy(o => string.Join(",", o.Needs)).OrderBy(g => g.Key, StringComparer.Ordinal)) {
      var folder = Folder(g.Key); if (folder == null) continue;
      var root = new XElement("Patch");
      foreach (var o in g.OrderBy(o => o.Sort, StringComparer.Ordinal)) { var op = new XElement(o.Xml); op.Name = "Operation"; root.Add(op); }
      res.Files[folder + "/Patches/" + FileName(folder)] = Write(root);
    }
    foreach (var (key, list) in defs.OrderBy(kv => kv.Key, StringComparer.Ordinal)) {
      var folder = Folder(key); if (folder == null) continue;
      var tabDefs = list.Where(e => e.Name == "ResearchTabDef").ToList(); var projectDefs = list.Except(tabDefs).ToList();
      if (tabDefs.Count > 0) res.Files[folder + "/Defs/ResearchTabDefs/" + FileName(folder)] = Write(new XElement("Defs", tabDefs));
      if (projectDefs.Count > 0) res.Files[folder + "/Defs/ResearchProjectDefs/" + FileName(folder)] = Write(new XElement("Defs", projectDefs));
    }
    return res;

    string ModName(string id) => input.Mods.TryGetValue(id.ToLowerInvariant(), out var m) ? m.Name : id;
  }

  // what a read with the built mod shows that differs from what the build should give
  public static List<string> Check(BuildResult res, JsonObject after) {
    var got = new Dictionary<string, JsonObject>();
    foreach (var n in after["projects"].AsArray()) { var p = n.AsObject(); if (p["na"] == null) got[S(p["d"])] = p; }
    var bad = new List<string>();
    string Name(string d) => res.Expect.GetValueOrDefault(d) is { } e ? (string)e["l"] : got.TryGetValue(d, out var p) ? S(p["l"]) : d;
    foreach (var (d, e) in res.Expect) {
      if (e == null) { if (got.ContainsKey(d)) bad.Add($"{Name(d)} is still there."); continue; }
      if (!got.TryGetValue(d, out var p)) { bad.Add($"{Name(d)} isn't loaded."); continue; }
      var w = new List<string>();
      if (Math.Abs(N(p["x"]) - (double)e["x"]) > 0.001 || Math.Abs(N(p["y"]) - (double)e["y"]) > 0.001) w.Add("position");
      if (S(p["t"]) != (string)e["t"]) w.Add("tab");
      if (S(p["tl"]) != (string)e["tl"]) w.Add("tech level");
      if (Math.Abs(N(p["rc"]) - (double)e["rc"]) > 0.001) w.Add("cost");
      if (S(p["l"]) != (string)e["l"]) w.Add("label");
      if (S(p["ds"]) != (string)e["ds"]) w.Add("description");
      if (!SameSet(Strings(p["pr"]), (List<string>)e["pr"])) w.Add("prerequisites");
      if (!SameSet(Strings(p["hd"]), (List<string>)e["hd"])) w.Add("hidden prerequisites");
      if (w.Count > 0) bad.Add($"{Name(d)}: {string.Join(", ", w)} not as built.");
    }
    foreach (var (d, f, vals) in res.Work)
      if (got.TryGetValue(d, out var p) && !SameSet(Strings(p["wk"]?[f]), vals)) bad.Add($"{Name(d)}: work unlocks not as built.");
    foreach (var (key, label, from, to) in res.Moves) {
      if (to != Start) { if (!got.TryGetValue(to, out var p) || !Strings(p["ud"]).Contains(key)) bad.Add($"{Cap(label)} isn't unlocked by {Name(to)}."); }
      else if (got.TryGetValue(from, out var p) && Strings(p["ud"]).Contains(key)) bad.Add($"{Cap(label)} still needs {Name(from)}.");
    }
    return bad;
  }

  // ---- patch operations ----
  static string DefX(string tag, string dn) => $"/Defs/{tag}[defName={Lit(dn)}]";
  static string Lit(string s) => !s.Contains('"') ? $"\"{s}\"" : !s.Contains('\'') ? $"'{s}'" : "concat(\"" + s.Replace("\"", "\",'\"',\"") + "\")";
  static XElement Op(string cls, string xpath, params object[] content) => new("li", new XAttribute("Class", cls), new XElement("xpath", xpath), content);
  static XElement Value(params object[] content) => new("value", content);
  static XElement Replace(string xpath, params object[] value) => Op("PatchOperationReplace", xpath, Value(value));
  static XElement AddOp(string xpath, params object[] value) => Op("PatchOperationAdd", xpath, Value(value));
  static XElement Seq(IEnumerable<XElement> ops) => new("li", new XAttribute("Class", "PatchOperationSequence"), new XElement("operations", ops));
  static XElement Cond(string xpath, XElement match, XElement nomatch) {
    var e = new XElement("li", new XAttribute("Class", "PatchOperationConditional"), new XElement("xpath", xpath));
    if (match != null) e.Add(Rename(match, "match"));
    if (nomatch != null) e.Add(Rename(nomatch, "nomatch"));
    return e;
  }
  static XElement Rename(XElement e, string name) { var c = new XElement(e); c.Name = name; return c; }
  static XElement Attr(XElement e, string mayRequire) { if (!string.IsNullOrEmpty(mayRequire)) e.SetAttributeValue("MayRequire", mayRequire); return e; }
  static XElement Leaf(string name, List<string> values, bool single, Func<string, string> attr) =>
    single ? Attr(new XElement(name, values[0]), attr?.Invoke(values[0]))
    : new XElement(name, new XAttribute("Inherit", "False"), values.Select(v => Attr(new XElement("li", v), attr?.Invoke(v))));
  static XElement List(string name, List<string> values, Func<string, string> attr) => new(name, values.Select(v => Attr(new XElement("li", v), attr?.Invoke(v))));

  // sets def/path to the values whether or not the def, or a node on the way, already has it; a list is set whole, ignoring its parent's entries
  static XElement Set(string def, string path, List<string> values, bool single, Func<string, string> attr) {
    var segs = path.Split('/'); var here = def + "/" + segs[0];
    if (segs.Length == 1) {
      var node = Leaf(segs[0], values, single, attr);
      return Cond(here, Replace(here, node), AddOp(def, node));
    }
    XElement wrapped = Leaf(segs[^1], values, single, attr);
    for (int i = segs.Length - 2; i >= 0; i--) wrapped = new XElement(segs[i], wrapped);
    return Cond(here, Seq(new[] { Set(here, string.Join("/", segs[1..]), values, single, attr) }), AddOp(def, wrapped));
  }

  // adds list entries to def/path, which merge with any the def inherits
  static XElement AddEntries(string def, string path, List<string> values) {
    var segs = path.Split('/'); var here = def + "/" + segs[0];
    if (segs.Length == 1) return Cond(here, AddOp(here, values.Select(v => new XElement("li", v))), AddOp(def, new XElement(segs[0], values.Select(v => new XElement("li", v)))));
    XElement wrapped = new(segs[^1], values.Select(v => new XElement("li", v)));
    for (int i = segs.Length - 2; i >= 0; i--) wrapped = new XElement(segs[i], wrapped);
    return Cond(here, Seq(new[] { AddEntries(here, string.Join("/", segs[1..]), values) }), AddOp(def, wrapped));
  }

  static XElement RemoveOwn(string def, string path) => Cond(def + "/" + path, Op("PatchOperationRemove", def + "/" + path), null);

  // one entry at a time where the def holds the entries itself; otherwise (inherited entries) the whole list is set
  static XElement Change(string def, string path, List<string> old, List<string> cur, bool single, Func<string, string> attr) {
    if (single) return cur.Count == 0 ? RemoveOwn(def, path) : Set(def, path, cur, true, attr);
    var gone = old.Except(cur).ToList(); var added = cur.Except(old).ToList();
    if (gone.Count == 0) return AddEntries(def, path, added);
    var x = def + "/" + path;
    var own = x + string.Concat(gone.Select(g => $"[li[normalize-space(.)={Lit(g)}]]"));
    var steps = gone.Select(g => Op("PatchOperationRemove", $"{x}/li[normalize-space(.)={Lit(g)}]")).ToList();
    if (added.Count > 0) steps.Add(AddOp(x, added.Select(v => new XElement("li", v))));
    return Cond(own, steps.Count == 1 ? steps[0] : Seq(steps), Set(def, path, cur, false, attr));
  }

  static string Write(XElement root) {
    var sb = new StringBuilder();
    using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\n", OmitXmlDeclaration = true }))
      root.WriteTo(w);
    return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + sb + "\n";
  }

  // ---- JSON ----
  static string S(JsonNode n) => n == null ? "" : n.GetValueKind() == System.Text.Json.JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();
  static double N(JsonNode n) => n == null ? 0 : n.GetValueKind() == System.Text.Json.JsonValueKind.Number ? n.GetValue<double>()
    : double.TryParse(S(n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
  static List<string> Strings(JsonNode n) => n is JsonArray a ? a.Select(x => S(x)).ToList() : new();
  static List<string[]> Rows(JsonNode n) => n is JsonArray a ? a.Select(r => Strings(r).ToArray()).ToList() : new();
  static bool SameSet(List<string> a, List<string> b) => a.Count == b.Count && !a.Except(b).Any();
  static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
