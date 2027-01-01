using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace ResearchTree;

public sealed class TreeOptions {
  public string GameDir, WorkshopDir, ModsConfigPath, OutPath;
  public Dictionary<string, string> Options = new();
  public Action<string> Log;
  public Func<OrganizeContext, LayoutResult> Organize;
  // XML read with DTDs ignored and no external resolution
  public bool SafeXml;
  // files left out of the load, as full paths: the editor's own output in the mod it builds into
  public HashSet<string> SkipFiles;
  // the active mods in load order, read instead of ModsConfigPath
  public List<string> ModIds;
}

public sealed class OrganizeContext {
  public Dictionary<string, string> Options;
  public List<Mod> Active;
  public Dictionary<string, Dictionary<string, object>> Projects;
  public Dictionary<string, string> Tabs;
  public XmlElement Root;
  public Stopwatch Stopwatch;
  public Func<XmlNode, bool> MayRequireOk;
  public Func<XmlElement, List<XmlElement>> Chain;
  public Func<List<XmlElement>, string, string> Field;
  public Func<List<XmlElement>, string, List<string>> ListField, RefList;
}

public sealed class LayoutResult {
  public List<string> TabOrder;
  public Dictionary<string, object> Card;
  public int MaxPerColumn;
}

public sealed class TreeResult {
  public Dictionary<string, Dictionary<string, object>> Projects;
  public Dictionary<string, string> Tabs;
  public Dictionary<string, object> Meta;
  public XmlDocument Doc;
  public string ToJson() => JsonSerializer.Serialize(new { projects = Projects.Values, tabs = Tabs, meta = Meta }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}

public record Mod(string Id, string Name, string Dir);

public static class TreeBuilder {
  static string ForkName(string n) => Regex.Replace(n, @"^ProgressionLESS[:\s-]*", "").Trim();

  public static TreeResult Build(TreeOptions o) {
    var rw = o.GameDir; var ws = o.WorkshopDir; var cfg = o.ModsConfigPath;
    var log = o.Log ?? (_ => { });
    var opts = o.Options;
    var outPath = o.OutPath ?? "tree.json";
    var gameVersion = new Version(1, 7);
    var sw = Stopwatch.StartNew();
    void Load(XmlDocument d, string path) {
      if (!o.SafeXml) { d.Load(path); return; }
      d.XmlResolver = null;
      using var r = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
      d.Load(r);
    }

    // ---- mods: installed, then active in load order ----
    var installed = new Dictionary<string, Mod>();
    foreach (var (dir, id) in new[] { ("Core", "ludeon.rimworld"), ("Royalty", "ludeon.rimworld.royalty"), ("Ideology", "ludeon.rimworld.ideology"), ("Biotech", "ludeon.rimworld.biotech"), ("Anomaly", "ludeon.rimworld.anomaly"), ("Odyssey", "ludeon.rimworld.odyssey") })
      if (Directory.Exists(Path.Combine(rw, "Data", dir))) installed[id] = new Mod(id, dir, Path.Combine(rw, "Data", dir));
    // --local <dir;dir>: mod folders that replace any other copy of the same package ID (local builds)
    foreach (var d in opts.TryGetValue("local", out var localDirs) ? localDirs.Split(';', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>()) {
      var about = Path.Combine(d, "About", "About.xml"); if (!File.Exists(about)) throw new FileNotFoundException("--local folder has no About.xml", about);
      var x = new XmlDocument(); Load(x, about);
      var id = x.DocumentElement["packageId"]?.InnerText.Trim().ToLowerInvariant();
      if (!string.IsNullOrEmpty(id)) installed[id] = new Mod(id, x.DocumentElement["name"]?.InnerText.Trim() ?? id, d);
    }
    var roots = (opts.TryGetValue("roots", out var extraRoots) ? extraRoots.Split(';', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>()).Concat(new[] { Path.Combine(rw, "Mods"), ws });
    foreach (var root in roots.Where(Directory.Exists))
      foreach (var d in Directory.GetDirectories(root)) {
        var about = Path.Combine(d, "About", "About.xml"); if (!File.Exists(about)) continue;
        try {
          var x = new XmlDocument(); Load(x, about);
          var id = x.DocumentElement["packageId"]?.InnerText.Trim().ToLowerInvariant(); if (string.IsNullOrEmpty(id)) continue;
          installed.TryAdd(id, new Mod(id, x.DocumentElement["name"]?.InnerText.Trim() ?? id, d));
        } catch { }
      }
    var active = new List<Mod>(); var missing = new List<string>();
    List<string> order;
    if (o.ModIds != null) order = o.ModIds.Select(i => i.Trim().ToLowerInvariant()).Where(i => i != "").Distinct().ToList();
    else {
      var cfgDoc = new XmlDocument(); Load(cfgDoc, cfg);
      order = cfgDoc.SelectNodes("/ModsConfigData/activeMods/li").Cast<XmlNode>().Select(li => li.InnerText.Trim().ToLowerInvariant()).ToList();
    }
    if (opts.TryGetValue("mods", out var listFile)) {
      var want = File.ReadAllLines(listFile).Select(l => l.Trim().ToLowerInvariant()).Where(l => l != "" && !l.StartsWith("#")).ToList();
      var dlc = new[] { "ludeon.rimworld", "ludeon.rimworld.royalty", "ludeon.rimworld.ideology", "ludeon.rimworld.biotech", "ludeon.rimworld.anomaly", "ludeon.rimworld.odyssey" };
      order = dlc.Concat(want.Where(w => !dlc.Contains(w))).Distinct().ToList();
    }
    foreach (var id in order) {
      if (installed.TryGetValue(id, out var m)) active.Add(m); else missing.Add(id);
    }
    var activeIds = new HashSet<string>(active.Select(m => NoSuffix(m.Id)));
    var activeNames = new HashSet<string>(active.Select(m => m.Name));
    static string NoSuffix(string id) { id = id.Trim().ToLowerInvariant(); foreach (var s in new[] { "_steam", "_copy" }) if (id.EndsWith(s)) id = id[..^s.Length]; return id; }
    bool AnyActive(IEnumerable<string> ids) => ids.Any(i => activeIds.Contains(NoSuffix(i)));
    bool AllActive(IEnumerable<string> ids) => ids.All(i => activeIds.Contains(NoSuffix(i)));
    bool MayRequireOk(XmlNode n) {
      var a = n.Attributes?["MayRequire"]?.Value; if (!string.IsNullOrEmpty(a) && !AllActive(a.Split(','))) return false;
      var b = n.Attributes?["MayRequireAnyOf"]?.Value; if (!string.IsNullOrEmpty(b) && !AnyActive(b.Split(','))) return false;
      return true;
    }

    // ---- load folders (Verse.ModContentPack.InitLoadFolders), descending order ----
    List<string> LoadFolders(Mod m) {
      var res = new List<string>();
      var lf = Path.Combine(m.Dir, "LoadFolders.xml");
      if (File.Exists(lf)) {
        var x = new XmlDocument(); Load(x, lf);
        var versions = new Dictionary<string, XmlNode>();
        foreach (XmlNode c in x.DocumentElement.ChildNodes) { if (c is not XmlElement) continue; var k = c.Name.ToLowerInvariant(); if (k.StartsWith("v")) k = k[1..]; versions.TryAdd(k, c); }
        XmlNode pick = versions.GetValueOrDefault("1.7");
        if (pick == null || !pick.ChildNodes.OfType<XmlElement>().Any()) {
          var best = versions.Keys.Where(k => k.Contains('.') && Version.TryParse(k, out var v) && v <= gameVersion).OrderByDescending(k => k, StringComparer.Ordinal).FirstOrDefault();
          pick = best != null ? versions[best] : versions.GetValueOrDefault("default");
        }
        if (pick != null) {
          var lis = pick.ChildNodes.OfType<XmlElement>().ToList();
          for (int i = lis.Count - 1; i >= 0; i--) {
            var li = lis[i];
            var any = li.Attributes["IfModActive"]?.Value.Split(',').Select(s => s.Trim()).ToList();
            var all = li.Attributes["IfModActiveAll"]?.Value.Split(',').Select(s => s.Trim()).ToList();
            var not = li.Attributes["IfModNotActive"]?.Value.Split(',').Select(s => s.Trim()).ToList();
            bool ok = (any == null || any.Count == 0 || AnyActive(any)) && (all == null || all.Count == 0 || AllActive(all)) && (not == null || not.Count == 0 || !AnyActive(not));
            if (!ok) continue;
            var t = li.InnerText; res.Add(t == "/" || t == "\\" ? m.Dir : Path.Combine(m.Dir, t.Replace('/', '\\')));
          }
          if (res.Count > 0) return res;
        }
      }
      var vdir = Path.Combine(m.Dir, "1.7");
      if (Directory.Exists(vdir)) res.Add(vdir);
      else {
        var best = Directory.GetDirectories(m.Dir).Select(Path.GetFileName).Where(n => Version.TryParse(n, out var v) && v <= gameVersion).OrderByDescending(n => Version.Parse(n)).FirstOrDefault();
        if (best != null) res.Add(Path.Combine(m.Dir, best));
      }
      if (Directory.Exists(Path.Combine(m.Dir, "Common"))) res.Add(Path.Combine(m.Dir, "Common"));
      res.Add(m.Dir);
      return res;
    }
    // files in a content folder (Verse.DirectXmlLoader.XmlAssetsInModFolder): first folder wins per relative path
    List<(string full, string rel)> Assets(Mod mod, List<string> folders, string sub) {
      var d = new Dictionary<string, (string, string)>(); var order = new List<string>();
      foreach (var f in folders) {
        var dir = Path.Combine(f, sub); if (!Directory.Exists(dir)) continue;
        foreach (var file in new DirectoryInfo(dir).GetFiles("*.xml", SearchOption.AllDirectories)) {
          if (file.Name.StartsWith(".") || o.SkipFiles?.Contains(file.FullName) == true) continue;
          var key = file.FullName[(f.Length + 1)..];
          if (d.TryAdd(key, (file.FullName, file.FullName[mod.Dir.Length..].TrimStart('\\')))) order.Add(key);
        }
      }
      return order.Select(k => d[k]).ToList();
    }

    // ---- unified XML ----
    var doc = new XmlDocument(); var rootEl = doc.CreateElement("Defs"); doc.AppendChild(rootEl);
    var origin = new Dictionary<XmlNode, (Mod mod, string file)>();
    int parseErrors = 0;
    var modFolders = active.ToDictionary(m => m, LoadFolders);
    foreach (var m in active)
      foreach (var (full, rel) in Assets(m, modFolders[m], "Defs")) {
        var x = new XmlDocument();
        try { Load(x, full); } catch { parseErrors++; continue; }
        if (x.DocumentElement == null) continue;
        foreach (XmlNode c in x.DocumentElement.ChildNodes) { var n = doc.ImportNode(c, true); origin[n] = (m, rel); rootEl.AppendChild(n); }
      }
    log($"{active.Count} active mods, {rootEl.ChildNodes.Count} def nodes, {parseErrors} unreadable files ({sw.Elapsed.TotalSeconds:F0}s)");

    // defName index for the common Defs/Type[defName="X"]... xpath shape
    var index = new Dictionary<string, List<XmlNode>>();
    void IndexNode(XmlNode n) { if (n is XmlElement e && e["defName"] is XmlElement dn) { if (!index.TryGetValue(dn.InnerText, out var l)) index[dn.InnerText] = l = new(); l.Add(n); } }
    foreach (XmlNode n in rootEl.ChildNodes) IndexNode(n);
    var fast = new Regex(@"^/?Defs/([A-Za-z0-9_.]+|\*)\[\s*defName\s*=\s*([""'])([^""']*)\2\s*\](.*)$", RegexOptions.Compiled);
    List<XmlNode> Select(string xpath) {
      var m = fast.Match(xpath);
      if (m.Success && !m.Groups[4].Value.Contains('|') && !m.Groups[4].Value.StartsWith("//")) {
        var rest = m.Groups[4].Value; var res = new List<XmlNode>();
        if (!index.TryGetValue(m.Groups[3].Value, out var cands)) return res;
        foreach (var c in cands.ToArray()) {
          if (c.ParentNode != rootEl || (m.Groups[1].Value != "*" && c.Name != m.Groups[1].Value)) continue;
          if (rest == "") res.Add(c);
          else foreach (XmlNode r in c.SelectNodes(rest.StartsWith("/") ? rest[1..] : "self::*" + rest)) res.Add(r);
        }
        return res;
      }
      return doc.SelectNodes(xpath).Cast<XmlNode>().ToList();
    }

    // ---- patches (Verse.PatchOperation*) ----
    var touchedBy = new Dictionary<XmlNode, HashSet<string>>();
    var defTouchedBy = new Dictionary<XmlNode, HashSet<string>>();
    var unknown = new Dictionary<string, HashSet<string>>(); int patchErrors = 0, opsRun = 0;
    Mod curMod = null;
    bool IsFork(Mod m) => m.Id.StartsWith("cruesoe.progressionless");
    // --patched-by <package ID>: for each def that mod patches, every mod patching it, in load order
    var patchedBy = opts.ContainsKey("patched-by") ? new Dictionary<XmlNode, List<string>>() : null;
    void Touch(XmlNode n) {
      if (curMod == null) return;
      while (n != null && n.ParentNode != rootEl) n = n.ParentNode;
      if (n == null) return;
      if (patchedBy != null) { if (!patchedBy.TryGetValue(n, out var pl)) patchedBy[n] = pl = new(); if (!pl.Contains(curMod.Id)) pl.Add(curMod.Id); }
      if (!IsFork(curMod)) return;
      if (!defTouchedBy.TryGetValue(n, out var dt)) defTouchedBy[n] = dt = new();
      dt.Add(curMod.Id);
      if (!n.Name.Contains("ResearchProjectDef")) return;
      if (!touchedBy.TryGetValue(n, out var s)) touchedBy[n] = s = new();
      s.Add(curMod.Name);
    }
    void Added(XmlNode parent, XmlNode n) { if (parent == rootEl) { origin[n] = (curMod, "(added by patch)"); IndexNode(n); } else Touch(n); }
    // false when the op's doesRequire or conditional says skip; an unknown conditional counts as unhandled
    bool RrRuns(XmlElement op, string cls) {
      var req = op["doesRequire"]?.InnerText;
      if (!string.IsNullOrWhiteSpace(req) && !AllActive(req.Split(','))) return false;
      var cond = op["conditionalType"]?.InnerText.Trim(); var param = (op["conditionalParam"]?.InnerText ?? "").Split(',');
      if (string.IsNullOrEmpty(cond)) return true;
      if (cond.EndsWith(".Cond_ModsLoaded")) return AllActive(param);
      if (cond.EndsWith(".Cond_ModsNotLoaded")) return !AnyActive(param);
      if (!unknown.TryGetValue(cls + " " + cond, out var mods)) unknown[cls + " " + cond] = mods = new();
      mods.Add(curMod.Name); return false;
    }
    // Stepping Stones' DefNameSubstitutor: its own projects give way to VFE - Tribals' when that is active
    string RrSub(string d) {
      if (!AnyActive(new[] { "oskarpotocki.vfe.tribals" })) return d;
      return d switch { "RR_Fire" => "VFET_Fire", "RR_Trapping" => "VFET_Hunting", "RR_BasicMeleeWeapons" => "VFET_Weapons", "RR_BasicRangedWeapons" => "VFET_Bow",
        "RR_BasicStructures" => "VFET_Construction", "RR_BasicFurniture" => "VFET_Furniture", "RR_Agriculture" => "VFET_Agriculture", "RR_BasicHerbLore" => "VFET_Medicine", _ => d };
    }
    // both without attributes, or the same attributes with the same values, as its SharedUtils.ContainsNode matches
    static bool SameAttributes(XmlNode a, XmlNode b) {
      var x = b.Attributes; var y = a.Attributes;
      if (x == null || y == null) return x == null && y == null;
      return x.Count == y.Count && x.OfType<XmlAttribute>().All(at => y.GetNamedItem(at.Name)?.Value == at.Value);
    }
    bool ceOn = AnyActive(new[] { "ceteam.combatextended" });
    // Combat Extended's defaults (its Settings.cs) for the settings its patches test; null for any other
    static bool? CeSetting(XmlElement op) => op["settingName"]?.InnerText.Trim() switch { "realWeaponNames" => true, "genericAmmo" or "vanillaCombatPower" => false, _ => null };
    XmlElement Child(XmlNode n, string name) => n.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.Name == name) ?? (XmlElement)n.AppendChild(doc.CreateElement(name));
    void Fill(XmlElement to, XmlElement from, bool replace = false) {
      foreach (XmlNode c in from.ChildNodes) {
        if (c is XmlComment) continue;
        if (replace) foreach (var old in to.ChildNodes.OfType<XmlElement>().Where(x => x.Name == c.Name).ToList()) to.RemoveChild(old);
        to.AppendChild(doc.ImportNode(c, true));
      }
    }
    // Combat Extended's PatchOperationMakeGunCECompatible on one def
    void MakeGun(XmlElement op, XmlElement gun) {
      XmlElement Given(string f) => op[f] is { HasChildNodes: true } e ? e : null;
      void Li(string list, XmlElement from, string cls) { var li = doc.CreateElement("li"); li.SetAttribute("Class", "CombatExtended." + cls); Fill(li, from); Child(gun, list).AppendChild(li); }
      var links = Given("attachmentLinks"); var parts = Given("defaultGraphicParts");
      if ((links != null || parts != null || op["isWeaponPlatform"]?.InnerText.Trim().ToLowerInvariant() == "true") && !gun.Name.Contains("WeaponPlatformDef")) {
        gun.SetAttribute("Class", "CombatExtended.WeaponPlatformDef");
        var tc = Child(gun, "thingClass"); if (!tc.InnerText.StartsWith("CombatExtended")) tc.InnerText = "CombatExtended.WeaponPlatform";
        Child(gun, "drawerType").InnerText = "RealtimeOnly";
      }
      if (op["texPath"] is XmlElement tex) { var g = Child(gun, "graphicData"); Child(g, "texPath").InnerText = tex.InnerText; Child(g, "graphicClass").InnerText = "Graphic_Single"; }
      if (links != null) Fill(Child(gun, "attachmentLinks"), links);
      if (parts != null) Fill(Child(gun, "defaultGraphicParts"), parts);
      if (Given("statBases") is { } stats) {
        var sb = Child(gun, "statBases");
        foreach (var old in sb.ChildNodes.OfType<XmlElement>().Where(x => x.Name is "AccuracyTouch" or "AccuracyShort" or "AccuracyMedium" or "AccuracyLong").ToList()) sb.RemoveChild(old);
        Fill(sb, stats, true);
      }
      if (Given("costList") is { } cost) { var cl = Child(gun, "costList"); if (cl.HasChildNodes) cl.RemoveAll(); Fill(cl, cost); }
      if (Given("Properties") is { } verb) {
        var verbs = Child(gun, "verbs");
        foreach (var old in verbs.SelectNodes("li[verbClass='Verb_Shoot' or verbClass='Verb_ShootOneUse' or verbClass='Verb_LaunchProjectile']").Cast<XmlNode>().ToList()) verbs.RemoveChild(old);
        Li("verbs", verb, "VerbPropertiesCE");
      }
      if (op["AmmoUser"] is XmlElement ammo) Li("comps", ammo, "CompProperties_AmmoUser");
      if (op["FireModes"] is XmlElement modes) Li("comps", modes, "CompProperties_FireModes");
      foreach (var f in new[] { "weaponClasses", "weaponTags" }) if (Given(f) is { } list) Fill(Child(gun, f), list);
      if (op["researchPrerequisite"] is XmlElement research) {
        var rm = Child(gun, "recipeMaker"); var c = doc.ImportNode(research, true);
        if (rm["researchPrerequisite"] is XmlElement old) rm.ReplaceChild(c, old); else rm.AppendChild(c);
      }
    }
    // projects an unhandled operation may change: research defs its xpaths reach, and the projects named in research fields it reaches; text-only hits don't count
    var mayDiffer = new Dictionary<string, SortedSet<string>>();
    void MayDiffer(XmlElement op, string cls) {
      void Flag(string d) { d = d.Trim(); if (d == "") return; if (!mayDiffer.TryGetValue(d, out var s)) mayDiffer[d] = s = new(); s.Add($"{curMod.Name} ({cls})"); }
      foreach (var xe in op.SelectNodes("descendant-or-self::xpath").OfType<XmlElement>()) {
        var xp = xe.InnerText.Trim(); if (xp == "") continue;
        List<XmlNode> hit; try { hit = Select(xp); } catch { continue; }
        foreach (var n in hit) {
          if (n.SelectSingleNode("ancestor-or-self::*[self::label or self::description]") != null) continue;
          var top = n; while (top.ParentNode != null && top.ParentNode != rootEl) top = top.ParentNode;
          if (top.ParentNode != rootEl || top is not XmlElement def) continue;
          if (def.Name.Contains("ResearchProjectDef")) Flag(def["defName"]?.InnerText ?? "");
          else if (xp.Contains("research", StringComparison.OrdinalIgnoreCase))
            foreach (var f in def.SelectNodes(".//*[contains(translate(local-name(), 'R', 'r'), 'research')]").OfType<XmlElement>())
              if (f.ChildNodes.OfType<XmlElement>().Any()) foreach (var li in f.ChildNodes.OfType<XmlElement>()) Flag(li.InnerText); else Flag(f.InnerText);
        }
      }
    }
    bool Apply(XmlElement op) {
      if (op == null) return false;
      if (!MayRequireOk(op)) return true;
      opsRun++;
      var cls = op.GetAttribute("Class"); var shortCls = cls.StartsWith("Verse.") ? cls[6..] : cls;
      var xp = op["xpath"]?.InnerText.Trim();
      var val = op["value"];
      bool r;
      try {
        switch (shortCls) {
          case "PatchOperationSequence":
            r = true;
            foreach (var li in op["operations"]?.ChildNodes.OfType<XmlElement>() ?? Enumerable.Empty<XmlElement>()) if (!Apply(li)) { r = false; break; }
            break;
          case "PatchOperationConditional": {
            var match = op["match"]; var nomatch = op["nomatch"];
            if (doc.SelectSingleNode(xp) != null) { if (match != null) { r = Apply(match); break; } }
            else if (nomatch != null) { r = Apply(nomatch); break; }
            r = match == null ? nomatch != null : true; break; }
          case "PatchOperationFindMod": {
            var match = op["match"]; var nomatch = op["nomatch"];
            bool found = op["mods"]?.ChildNodes.OfType<XmlElement>().Any(li => activeNames.Contains(li.InnerText)) ?? false;
            if (found) { if (match != null) { r = Apply(match); break; } }
            else if (nomatch != null) { r = Apply(nomatch); break; }
            r = true; break; }
          case "PatchOperationAdd": {
            var nodes = Select(xp); r = nodes.Count > 0; bool prepend = op["order"]?.InnerText.Trim() == "Prepend";
            foreach (var n in nodes) {
              if (prepend) for (int i = val.ChildNodes.Count - 1; i >= 0; i--) { var c = n.PrependChild(doc.ImportNode(val.ChildNodes[i], true)); Added(n, c); }
              else foreach (XmlNode ch in val.ChildNodes) { var c = n.AppendChild(doc.ImportNode(ch, true)); Added(n, c); }
              Touch(n);
            }
            break; }
          case "PatchOperationInsert": {
            var nodes = Select(xp); r = nodes.Count > 0; bool append = op["order"]?.InnerText.Trim() == "Append";
            foreach (var n in nodes) {
              var p = n.ParentNode;
              if (append) foreach (XmlNode ch in val.ChildNodes) { var c = p.InsertAfter(doc.ImportNode(ch, true), n); Added(p, c); }
              else for (int i = val.ChildNodes.Count - 1; i >= 0; i--) { var c = p.InsertBefore(doc.ImportNode(val.ChildNodes[i], true), n); Added(p, c); }
              if (n.NodeType == XmlNodeType.Text) p.Normalize();
            }
            break; }
          case "PatchOperationReplace": {
            var nodes = Select(xp); r = nodes.Count > 0;
            foreach (var n in nodes) {
              var p = n.ParentNode; Touch(n);
              foreach (XmlNode ch in val.ChildNodes) { var c = p.InsertBefore(doc.ImportNode(ch, true), n); Added(p, c); }
              p.RemoveChild(n);
              if (n.Name == "defName" && p.ParentNode == rootEl) IndexNode(p);
            }
            break; }
          case "PatchOperationRemove": {
            var nodes = Select(xp); r = nodes.Count > 0;
            foreach (var n in nodes) { Touch(n.ParentNode); n.ParentNode?.RemoveChild(n); }
            break; }
          case "PatchOperationAttributeSet": case "PatchOperationAttributeAdd": case "PatchOperationAttributeRemove": {
            var attr = op["attribute"]?.InnerText.Trim(); var v = val?.InnerText ?? "";
            var nodes = Select(xp); r = false;
            foreach (var n in nodes) {
              if (n.Attributes == null) continue;
              var a = n.Attributes[attr];
              if (shortCls == "PatchOperationAttributeRemove") { if (a != null) { n.Attributes.Remove(a); r = true; } continue; }
              if (shortCls == "PatchOperationAttributeAdd" && a != null) continue;
              if (a != null) a.Value = v; else { a = doc.CreateAttribute(attr); a.Value = v; n.Attributes.Append(a); }
              r = true;
            }
            break; }
          case "PatchOperationAddModExtension": {
            var nodes = Select(xp); r = nodes.Count > 0;
            foreach (var n in nodes) { var me = n["modExtensions"] ?? (XmlElement)n.AppendChild(doc.CreateElement("modExtensions")); foreach (XmlNode ch in val.ChildNodes) me.AppendChild(doc.ImportNode(ch, true)); }
            break; }
          case "PatchOperationSetName": {
            var nodes = Select(xp); r = nodes.Count > 0; var name = op["name"]?.InnerText.Trim();
            foreach (var n in nodes) { var e = doc.CreateElement(name); e.InnerXml = n.InnerXml; n.ParentNode.InsertBefore(e, n); n.ParentNode.RemoveChild(n); }
            break; }
          case "PatchOperationTest": r = doc.SelectSingleNode(xp) != null; break;
          // Research Reinvented: Stepping Stones' layout ops, skipped as its PatchOperationCustomBase.Skip() does
          case "RR.PatchOperationReplaceResearchCoords" when RrRuns(op, cls):
          case "RR.PatchOperationCompactResearchCoords" when RrRuns(op, cls): {
            var nodes = Select(xp); r = nodes.Count > 0;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var n in nodes) {
              foreach (var (f, src) in new[] { ("researchViewX", "X"), ("researchViewY", "Y") }) {
                var e = n[f];
                if (shortCls.EndsWith("ReplaceResearchCoords")) {
                  var v = op[f]?.InnerText; if (v == null) continue;
                  if (e == null) e = (XmlElement)n.AppendChild(doc.CreateElement(f));
                  e.InnerText = v;
                } else if (e != null && float.TryParse(op["divider" + src]?.InnerText, System.Globalization.NumberStyles.Float, inv, out var div)
                           && float.TryParse(e.InnerText, System.Globalization.NumberStyles.Float, inv, out var cur))
                  e.InnerText = (cur / div).ToString("F2", inv);
              }
              Touch(n);
            }
            break; }
          case "RR.PatchOperationResearchPrereg" when RrRuns(op, cls): {
            var nodes = Select(xp); r = nodes.Count > 0;
            var target = op["target"]?.InnerText.Trim(); bool clear = op["clearFirst"]?.InnerText.Trim().ToLowerInvariant() != "false";
            var names = op["defNames"]?.ChildNodes.OfType<XmlElement>().Select(li => RrSub(li.InnerText.Trim())).ToList() ?? new();
            foreach (var n in nodes) {
              var t = n.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.Name == target) ?? (XmlElement)n.AppendChild(doc.CreateElement(target));
              if (clear) t.RemoveAll();
              foreach (var name in names) {
                if (!clear && t.ChildNodes.OfType<XmlNode>().Any(c => c.InnerText == name)) continue;
                t.AppendChild(doc.CreateElement("li")).InnerText = name;
              }
              Touch(n);
            }
            break; }
          case "RR.PatchOperationAddOrReplace" when RrRuns(op, cls): {
            var nodes = Select(xp); r = nodes.Count > 0;
            bool anyAttrs = op["ignoreAttributesWhenMatching"]?.InnerText.Trim().ToLowerInvariant() == "true";
            foreach (var n in nodes) {
              foreach (XmlNode ch in val.ChildNodes) {
                var found = n.ChildNodes.OfType<XmlNode>().FirstOrDefault(c => c.Name == ch.Name && (anyAttrs || SameAttributes(c, ch)));
                var c2 = doc.ImportNode(ch, true);
                if (found == null) n.AppendChild(c2); else { n.InsertAfter(c2, found); n.RemoveChild(found); }
                Added(n, c2);
              }
              Touch(n);
            }
            break; }
          case "RR.PatchOperationReplaceResearchCoords": case "RR.PatchOperationCompactResearchCoords":
          case "RR.PatchOperationResearchPrereg": case "RR.PatchOperationAddOrReplace": r = true; break;
          case "CombatExtended.PatchOperationMakeGunCECompatible" when ceOn: {
            var nodes = Select($"Defs/ThingDef[defName=\"{op["defName"]?.InnerText}\"]"); r = nodes.Count > 0;
            foreach (var n in nodes.OfType<XmlElement>()) { MakeGun(op, n); Touch(n); }
            break; }
          case "CombatExtended.PatchOperationSettingsConditional" when ceOn && CeSetting(op) is bool on: {
            var match = op["match"]; var nomatch = op["nomatch"];
            if (opts.ContainsKey("scan")) MayDiffer(op, cls);
            if (on) { if (match != null) { r = Apply(match); break; } }
            else if (nomatch != null) { r = Apply(nomatch); break; }
            r = match == null ? nomatch != null : true; break; }
          default:
            if (!unknown.TryGetValue(cls, out var mods)) unknown[cls] = mods = new();
            mods.Add(curMod.Name); r = false;
            if (opts.ContainsKey("scan")) MayDiffer(op, cls);
            break;
        }
      } catch { patchErrors++; r = false; }
      var success = op["success"]?.InnerText.Trim();
      return success switch { "Always" => true, "Never" => false, "Invert" => !r, _ => r };
    }
    foreach (var m in active) {
      curMod = m;
      foreach (var (full, _) in Assets(m, modFolders[m], "Patches")) {
        var x = new XmlDocument();
        try { Load(x, full); } catch { parseErrors++; continue; }
        if (x.DocumentElement?.Name != "Patch") continue;
        foreach (var op in x.DocumentElement.ChildNodes.OfType<XmlElement>()) if (op.Name == "Operation") Apply(op);
      }
    }
    log($"{opsRun} patch operations run, {patchErrors} errors ({sw.Elapsed.TotalSeconds:F0}s)");
    if (opts.TryGetValue("dump", out var dumpPath)) doc.Save(dumpPath);

    // ---- inheritance and extraction ----
    var named = new Dictionary<string, List<XmlElement>>();
    foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) { var nm = e.GetAttribute("Name"); if (nm != "") { if (!named.TryGetValue(nm, out var l)) named[nm] = l = new(); l.Add(e); } }
    List<XmlElement> Chain(XmlElement e) {
      var chain = new List<XmlElement>(); var seen = new HashSet<XmlElement>();
      while (e != null && seen.Add(e)) {
        chain.Add(e);
        var pn = e.GetAttribute("ParentName"); if (pn == "" || !named.TryGetValue(pn, out var cands)) break;
        var own = origin.GetValueOrDefault(e).mod;
        e = cands.LastOrDefault(c => origin.GetValueOrDefault(c).mod == own) ?? cands.Last();
      }
      return chain;
    }
    // ThingDef and its subclasses that name no ThingDef in their type: VFE Pirates' warcasket parts
    bool IsThingDef(XmlElement e) => e.Name.Contains("ThingDef") || e.Name.EndsWith(".WarcasketDef");
    // a field written twice (a patch adding a copy) loads from its last copy, as the game reads it
    XmlElement Last(XmlElement e, string f) => e?.ChildNodes.OfType<XmlElement>().LastOrDefault(c => c.Name == f);
    string Field(List<XmlElement> ch, string f) { foreach (var e in ch) if (Last(e, f) is XmlElement v) return v.InnerText.Trim(); return ""; }
    // as XmlInheritance resolves it: from the root parent down, each copy of the list merges into one in order (Inherit="False" replaces it); a def with no parent keeps only its last copy
    List<string> ListField(List<XmlElement> ch, string f, bool all = false) {
      var res = new List<string>();
      for (int i = ch.Count - 1; i >= 0; i--) {
        var copies = ch[i].ChildNodes.OfType<XmlElement>().Where(c => c.Name == f).ToList();
        if (copies.Count == 0) continue;
        if (ch.Count == 1) copies = copies.Skip(copies.Count - 1).ToList();
        else if (i == ch.Count - 1) copies = copies.Take(1).ToList();
        foreach (var l in copies) {
          if (l.GetAttribute("Inherit").Equals("false", StringComparison.OrdinalIgnoreCase)) res.Clear();
          res.AddRange(l.ChildNodes.OfType<XmlElement>().Where(li => all || MayRequireOk(li)).Select(li => li.InnerText.Trim()));
        }
      }
      return res;
    }
    // ---- Research: Unified: ProjectRedirects.Apply, every reference to a replaced project points at its replacement and the replaced project is removed ----
    {
      var projectNames = rootEl.ChildNodes.OfType<XmlElement>()
        .Where(e => e.Name.Contains("ResearchProjectDef") && !e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) && MayRequireOk(e))
        .Select(e => e["defName"]?.InnerText.Trim() ?? "").ToHashSet();
      var redirect = new Dictionary<string, string>();
      foreach (var def in rootEl.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "ResearchUnified.ReplacedProjectsDef" && MayRequireOk(e)))
        foreach (var li in def["replacements"]?.ChildNodes.OfType<XmlElement>() ?? Enumerable.Empty<XmlElement>()) {
          var from = li["from"]?.InnerText.Trim() ?? ""; var to = li["to"]?.InnerText.Trim() ?? "";
          if (projectNames.Contains(from) && projectNames.Contains(to)) redirect[from] = to;
        }
      if (redirect.Count > 0) {
        foreach (var x in rootEl.SelectNodes("//*[not(*)]").OfType<XmlElement>().ToList()) {
          if (x.Name == "defName" || !redirect.TryGetValue(x.InnerText.Trim(), out var to)) continue;
          var parent = x.ParentNode;
          if (x.Name == "li" && parent.ChildNodes.OfType<XmlElement>().Any(s => s != x && s.InnerText.Trim() == to)) parent.RemoveChild(x);
          else x.InnerText = to;
        }
        foreach (var e in rootEl.ChildNodes.OfType<XmlElement>().Where(e => e.Name.Contains("ResearchProjectDef") && redirect.ContainsKey(e["defName"]?.InnerText.Trim() ?? "")).ToList())
          rootEl.RemoveChild(e);
        log($"Replaced projects: {string.Join(", ", redirect.Select(r => r.Key + " -> " + r.Value))}");
      }
      // then our own projects, and those listed as removed when unused, that only other projects name: their dependents take their prerequisites
      var projectEls = rootEl.ChildNodes.OfType<XmlElement>()
        .Where(e => e.Name.Contains("ResearchProjectDef") && !e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) && MayRequireOk(e))
        .GroupBy(e => e["defName"]?.InnerText.Trim() ?? "").ToDictionary(g => g.Key, g => g.Last());
      var unifiedDefs = rootEl.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "ResearchUnified.ReplacedProjectsDef" && MayRequireOk(e)).ToList();
      var listed = unifiedDefs
        .SelectMany(d => d["removedWhenUnused"]?.ChildNodes.OfType<XmlElement>() ?? Enumerable.Empty<XmlElement>()).Select(li => li.InnerText.Trim()).ToHashSet();
      var unused = projectEls.Keys.Where(d => unifiedDefs.Count > 0 && !opts.ContainsKey("keep-unused") && (d.StartsWith("Cruesoe_") || listed.Contains(d))).ToHashSet();
      foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
        if (e.Name.Contains("ResearchProjectDef") || e.Name == "ResearchUnified.ReplacedProjectsDef" || !MayRequireOk(e)) continue;
        foreach (var x in e.SelectNodes(".//*[not(*)]").OfType<XmlElement>())
          if (x.Name != "defName" && (x.Name != "li" || MayRequireOk(x))) unused.Remove(x.InnerText.Trim());
      }
      if (unused.Count > 0) {
        List<string> Prereqs(string d) => new[] { "prerequisites", "hiddenPrerequisites" }
          .SelectMany(f => projectEls[d][f]?.ChildNodes.OfType<XmlElement>() ?? Enumerable.Empty<XmlElement>())
          .Where(MayRequireOk).Select(li => li.InnerText.Trim()).Where(projectEls.ContainsKey).ToList();
        List<string> Inherited(string d, HashSet<string> path) {
          var res = new List<string>();
          if (!path.Add(d)) return res;
          foreach (var p in Prereqs(d))
            foreach (var q in unused.Contains(p) ? Inherited(p, path) : new List<string> { p })
              if (!res.Contains(q)) res.Add(q);
          return res;
        }
        var inherit = unused.ToDictionary(d => d, d => Inherited(d, new HashSet<string>()));
        foreach (var (d, e) in projectEls) {
          if (unused.Contains(d)) continue;
          foreach (var f in new[] { "prerequisites", "hiddenPrerequisites" }) {
            if (e[f] is not XmlElement list) continue;
            foreach (var li in list.ChildNodes.OfType<XmlElement>().ToList()) {
              if (!inherit.TryGetValue(li.InnerText.Trim(), out var to)) continue;
              foreach (var p in to)
                if (!list.ChildNodes.OfType<XmlElement>().Any(s => s.InnerText.Trim() == p)) {
                  var n = rootEl.OwnerDocument.CreateElement("li"); n.InnerText = p; list.InsertBefore(n, li);
                }
              list.RemoveChild(li);
            }
          }
        }
        foreach (var e in rootEl.ChildNodes.OfType<XmlElement>().Where(e => e.Name.Contains("ResearchProjectDef") && unused.Contains(e["defName"]?.InnerText.Trim() ?? "")).ToList())
          rootEl.RemoveChild(e);
        log($"Removed unused projects: {string.Join(", ", unused.OrderBy(d => d))}");
      }
    }
    // lists of research references keep an entry whatever its MayRequire says when the project exists: the game's cross-reference
    // loader (DirectXmlCrossRefLoader.WantedRefForList.TryResolve) uses MayRequire only to silence a missing def
    var researchNames = rootEl.ChildNodes.OfType<XmlElement>()
      .Where(e => e.Name.Contains("ResearchProjectDef") && !e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) && MayRequireOk(e))
      .Select(e => e["defName"]?.InnerText.Trim() ?? "").ToHashSet();
    List<string> RefList(List<XmlElement> ch, string f) => ListField(ch, f, true).Where(researchNames.Contains).ToList();
    List<string> RefLis(XmlElement l) => l?.ChildNodes.OfType<XmlElement>().Select(li => li.InnerText.Trim()).Where(researchNames.Contains).ToList() ?? new();
    // what each project unlocks, as the game's ResearchProjectDef.UnlockedDefs lists it (1.7): products of recipes that need it
    // (including the recipes ThingDef recipeMakers imply), things and floors that need it, plants sown with it, surgeries and psychic rituals
    var unlocks = new Dictionary<string, Dictionary<string, (string label, string kind)>>();
    var things = new Dictionary<string, (string label, string kind)>();
    string Kind(List<XmlElement> ch) => Field(ch, "category") switch { "Building" => "building", "Plant" => "plant", "Pawn" => "creature", _ => "item" };
    string Label(List<XmlElement> ch) => Field(ch, "label") is var l && l != "" ? l : Field(ch, "defName");
    foreach (var e in rootEl.ChildNodes.OfType<XmlElement>())
      if (IsThingDef(e) && !e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) && MayRequireOk(e)) {
        var ch = Chain(e); var dn = Field(ch, "defName"); if (dn != "") things[dn] = (Label(ch), Kind(ch));
      }
    // --refs: per project and unlock, the defs whose field names that project: [def type, defName, field, packageId, full value, forks that patched the def]
    var unlockRefs = new Dictionary<string, Dictionary<string, List<string[]>>>();
    XmlElement refDef = null; string refField = ""; List<string> refList = new();
    // set while listing what a bench makes: [.., bench defName, bench label] on the ref
    string via = "", viaLabel = "";
    void Unlock(string research, string key, (string label, string kind) what) {
      if (research == "" || what.label == "") return;
      if (!unlocks.TryGetValue(research, out var m)) unlocks[research] = m = new();
      m.TryAdd(key, what);
      if (refDef == null) return;
      if (!unlockRefs.TryGetValue(research, out var r)) unlockRefs[research] = r = new();
      if (!r.TryGetValue(key, out var l)) r[key] = l = new();
      var src = new[] { refDef.Name, refDef["defName"]?.InnerText.Trim() ?? "", refField, origin.GetValueOrDefault(refDef).mod?.Id ?? "", string.Join("|", refList),
        defTouchedBy.TryGetValue(refDef, out var forks) ? string.Join("|", forks) : "" };
      if (via != "") src = src.Concat(new[] { via, viaLabel }).ToArray();
      if (!l.Any(x => x.SequenceEqual(src))) l.Add(src);
    }
    foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
      if (e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !MayRequireOk(e)) continue;
      var ch = Chain(e); var dn = Field(ch, "defName"); if (dn == "") continue;
      if (e.Name.Contains("ResearchProjectDef")) continue;
      refDef = e;
      if (IsThingDef(e)) {
        var me = (Label(ch), Kind(ch));
        refField = "researchPrerequisites"; refList = RefList(ch, "researchPrerequisites");
        foreach (var r in refList) Unlock(r, dn, me);
        var plant = ch.Select(c => Last(c, "plant")).FirstOrDefault(p => Last(p, "sowResearchPrerequisites") != null);
        refField = "plant/sowResearchPrerequisites";
        refList = RefLis(Last(plant, "sowResearchPrerequisites"));
        foreach (var r in refList) Unlock(r, dn, (me.Item1, "plant"));
        // a recipeMaker implies a recipe whose product is this thing
        if (Last(e, "recipeMaker")?.GetAttribute("IsNull").Equals("true", StringComparison.OrdinalIgnoreCase) != true) {
          var rm = ch.Select(c => Last(c, "recipeMaker")).Where(x => x != null).ToList();
          var single = rm.Select(x => Last(x, "researchPrerequisite")?.InnerText.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
          refField = "recipeMaker/researchPrerequisite"; refList = single != null ? new() { single } : new();
          if (single != null) Unlock(single, dn, me);
          var listEl = rm.Select(x => Last(x, "researchPrerequisites")).FirstOrDefault(x => x != null);
          refField = "recipeMaker/researchPrerequisites";
          refList = RefLis(listEl);
          foreach (var r in refList) Unlock(r, dn, me);
        }
      } else if (e.Name.EndsWith("VehicleBuildDef")) {
        // Vehicle Framework blueprints: the vehicle is built from them
        refField = "researchPrerequisites"; refList = RefList(ch, "researchPrerequisites");
        foreach (var r in refList) Unlock(r, dn, (Label(ch), "vehicle"));
      } else if (e.Name.Contains("TerrainDef")) {
        refField = "researchPrerequisites"; refList = RefList(ch, "researchPrerequisites");
        foreach (var r in refList) Unlock(r, dn, (Label(ch), "floor"));
      } else if (e.Name.Contains("RecipeDef")) {
        var products = ch.Select(c => Last(c, "products")).FirstOrDefault(x => x != null)?.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).Select(x => x.Name).ToList() ?? new();
        // surgeries (no products, a worker class) are listed themselves
        bool surgery = products.Count == 0 && Field(ch, "workerClass") != "";
        refField = "researchPrerequisite"; refList = Field(ch, "researchPrerequisite") is var one && one != "" ?new() { one } : new();
        foreach (var r in refList) foreach (var p in products) if (things.TryGetValue(p, out var t)) Unlock(r, p, t);
        if (surgery) foreach (var r in refList) Unlock(r, "recipe:" + dn, (Label(ch), "surgery"));
        refField = "researchPrerequisites"; refList = RefList(ch, "researchPrerequisites");
        foreach (var r in refList) foreach (var p in products) if (things.TryGetValue(p, out var t)) Unlock(r, p, t);
        if (surgery) foreach (var r in refList) Unlock(r, "recipe:" + dn, (Label(ch), "surgery"));
      } else if (e.Name.Contains("PsychicRitualDef")) {
        refField = "researchPrerequisite"; refList = Field(ch, "researchPrerequisite") is var rp && rp != "" ? new() { rp } : new();
        foreach (var r in refList) Unlock(r, "ritual:" + dn, (Label(ch), "ritual"));
      }
    }
    // a recipe is done at a bench listing it in its recipes or named in its recipeUsers (ThingDef.AllRecipes)
    var defs = rootEl.ChildNodes.OfType<XmlElement>()
      .Where(e => !e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) && MayRequireOk(e))
      .Select(e => (e, ch: Chain(e))).Select(x => (x.e, x.ch, dn: Field(x.ch, "defName"))).Where(x => x.dn != "").ToList();
    var thingCh = new Dictionary<string, List<XmlElement>>(); var listedAt = new Dictionary<string, List<string>>();
    foreach (var (e, ch, dn) in defs.Where(x => IsThingDef(x.e))) {
      thingCh[dn] = ch;
      foreach (var r in ListField(ch, "recipes")) { if (!listedAt.TryGetValue(r, out var l)) listedAt[r] = l = new(); l.Add(dn); }
    }
    // not the player's: never buildable, placeable only in god mode, or in Vanilla Gravship Expanded's designer category, which it shows only in god mode
    bool Buildable(List<XmlElement> ch) =>
      Field(ch, "designationCategory") is var dc && dc != "" && dc != "VGE_Designer"
      && !ch.Any(c => c["building"]?["neverBuildable"]?.InnerText.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true)
      && !ListField(ch, "placeWorkers", true).Any(w => w.Contains("GodMode"));
    // usable at game start: a bench that needs no research, or a pawn (surgeries, administering)
    bool FreeUser(string u) => thingCh.TryGetValue(u, out var c) && (c.Any(x => x["race"] != null) || (Buildable(c) && RefList(c, "researchPrerequisites").Count == 0));
    List<string> UsersOf(string recipe, IEnumerable<string> users) => users.Concat(listedAt.GetValueOrDefault(recipe) ?? new()).Distinct().ToList();
    bool DoableAtStart(string recipe, IEnumerable<string> users) => UsersOf(recipe, users).Any(FreeUser);
    List<string> MakerUsers(List<XmlElement> ch) => ch.Select(c => Last(Last(c, "recipeMaker"), "recipeUsers")).FirstOrDefault(x => x != null)?.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).Select(li => li.InnerText.Trim()).ToList() ?? new();
    // a recipe with no research of its own, made only at benches that need research, is listed under each bench's projects as made there
    foreach (var (e, ch, dn) in defs) {
      string recipe; List<string> users, products;
      if (IsThingDef(e) && Last(e, "recipeMaker")?.GetAttribute("IsNull").Equals("true", StringComparison.OrdinalIgnoreCase) != true) {
        var rm = ch.Select(c => Last(c, "recipeMaker")).Where(x => x != null).ToList();
        if (rm.Count == 0 || rm.Any(x => !string.IsNullOrEmpty(Last(x, "researchPrerequisite")?.InnerText.Trim()))
            || RefLis(rm.Select(x => Last(x, "researchPrerequisites")).FirstOrDefault(x => x != null)).Count > 0) continue;
        recipe = "Make_" + dn; users = MakerUsers(ch); products = new() { dn }; refField = "recipeMaker/researchPrerequisite";
      } else if (e.Name.Contains("RecipeDef")) {
        if (Field(ch, "researchPrerequisite") != "" || RefList(ch, "researchPrerequisites").Count > 0) continue;
        recipe = dn; users = ListField(ch, "recipeUsers"); refField = "researchPrerequisite";
        products = ch.Select(c => Last(c, "products")).FirstOrDefault(x => x != null)?.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).Select(x => x.Name).ToList() ?? new();
      } else continue;
      var at = UsersOf(recipe, users);
      if (at.Count == 0 || at.Any(FreeUser)) continue;
      refDef = e; refList = new();
      foreach (var u in at) {
        if (!thingCh.TryGetValue(u, out var uc)) continue;
        via = u; viaLabel = Label(uc);
        foreach (var r in RefList(uc, "researchPrerequisites")) foreach (var p in products) if (things.TryGetValue(p, out var t)) Unlock(r, p, t);
      }
    }
    via = ""; viaLabel = "";
    refDef = null;
    var projects = new Dictionary<string, Dictionary<string, object>>();
    var tabs = new Dictionary<string, string>();
    var tabMods = new Dictionary<string, string>();
    Dictionary<string, object> Project(XmlElement e, List<XmlElement> ch, string defName, bool all) {
      var (mod, file) = origin.GetValueOrDefault(e);
      string kind = mod == null ? "mod" : mod.Id.StartsWith("ludeon.") ? "vanilla" : IsFork(mod) ? "fork" : "mod";
      string src = mod == null ? "?" : kind == "fork" ? ForkName(mod.Name) : mod.Name;
      double.TryParse(Field(ch, "researchViewX"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var vx);
      double.TryParse(Field(ch, "researchViewY"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var vy);
      var by = touchedBy.TryGetValue(e, out var tb) && kind != "fork" ? string.Join(", ", tb.Select(ForkName)) : "";
      int lv = 0, lvs = 0; // Research: Unified's level, set by the level pass below
      int.TryParse(Field(ch, "techprintCount"), out var techprints);
      var analyzed = ListField(ch, "requiredAnalyzed").Count;
      // --knowledge-cost 1: the cost the game uses (ResearchProjectDef.Cost), knowledgeCost when baseCost isn't above 0
      var cost = Field(ch, "baseCost");
      if (opts.ContainsKey("knowledge-cost") && !(float.TryParse(cost, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var bc) && bc > 0f)
          && Field(ch, "knowledgeCost") is var kc && kc != "") cost = kc;
      return new() {
        ["lv"] = lv, ["lvs"] = lvs, ["tp"] = techprints, ["an"] = analyzed,
        ["d"] = defName, ["l"] = Field(ch, "label"), ["x"] = vx, ["y"] = vy, ["t"] = Field(ch, "tab") is var t && t != "" ? t : "Main",
        ["tl"] = Field(ch, "techLevel"), ["c"] = cost, ["rc"] = cost, ["ds"] = Field(ch, "description"),
        ["p"] = ListField(ch, "prerequisites", all).Concat(ListField(ch, "hiddenPrerequisites", all)).Distinct().ToList(),
        ["s"] = src, ["k"] = kind, ["f"] = file ?? "", ["mr"] = e.GetAttribute("MayRequire"), ["by"] = by };
    }
    foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
      if (e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !MayRequireOk(e)) continue;
      var ch = Chain(e); var defName = Field(ch, "defName"); if (defName == "") continue;
      if (e.Name.EndsWith("ResearchTabDef")) { tabs[defName] = Field(ch, "label"); tabMods[defName] = origin.GetValueOrDefault(e).mod?.Id ?? ""; continue; }
      if (!e.Name.Contains("ResearchProjectDef")) continue;
      projects[defName] = Project(e, ch, defName, false);
      var ul = unlocks.TryGetValue(defName, out var u) ? u.OrderBy(v => v.Value.label, StringComparer.OrdinalIgnoreCase).ToList() : new();
      projects[defName]["u"] = ul.Select(v => v.Value.label).ToList();
      projects[defName]["uk"] = ul.Select(v => v.Value.kind).ToList(); // building, vehicle, item, plant, creature, floor, surgery, ritual
      if (opts.ContainsKey("refs")) {
        projects[defName]["ud"] = ul.Select(v => v.Key).ToList();
        projects[defName]["ur"] = ul.Select(v => unlockRefs.GetValueOrDefault(defName)?.GetValueOrDefault(v.Key) ?? new()).ToList();
        projects[defName]["pk"] = origin.GetValueOrDefault(e).mod?.Id ?? "";
        projects[defName]["pr"] = RefList(ch, "prerequisites").Distinct().ToList();
        projects[defName]["hd"] = RefList(ch, "hiddenPrerequisites").Distinct().ToList();
        projects[defName]["tag"] = e.Name;
        projects[defName]["bf"] = defTouchedBy.TryGetValue(e, out var pf) ? pf.ToList() : new List<string>();
      }
    }
    int loaded = projects.Count;
    // --scan 1: other unlocks (ou) from fields typed as research projects; assemblies binding each project with [DefOf] (code) or holding its defName as a string (codeStr); projects an unhandled patch operation may change (md)
    Dictionary<string, object> scanMeta = null;
    if (opts.ContainsKey("scan")) {
      var dlls = new List<string> { Path.Combine(rw, "Assembly-CSharp.dll") };
      foreach (var m in active) foreach (var f in modFolders[m]) {
        var ad = Path.Combine(f, "Assemblies");
        if (Directory.Exists(ad)) dlls.AddRange(Directory.GetFiles(ad, "*.dll").OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
      }
      var scan = RefScan.Run(dlls.Distinct(StringComparer.OrdinalIgnoreCase), rootEl, Chain, MayRequireOk, n => origin.GetValueOrDefault(n).mod?.Id, researchNames);
      foreach (var (d, rows) in scan.Other) if (projects.TryGetValue(d, out var p)) p["ou"] = rows;
      foreach (var (d, asms) in scan.Code) if (projects.TryGetValue(d, out var p)) p["code"] = asms.ToList();
      foreach (var (d, asms) in scan.Strings) if (projects.TryGetValue(d, out var p)) p["codeStr"] = asms.ToList();
      foreach (var (d, why) in mayDiffer) if (projects.TryGetValue(d, out var p)) p["md"] = why.ToList();
      scanMeta = new() { ["types"] = scan.Types, ["assemblies"] = scan.Assemblies, ["unreadable"] = scan.Unreadable };
      log($"Reference scan: {scan.Assemblies} assemblies, {scan.Types} types, {scan.Other.Values.Sum(l => l.Count)} other unlocks on {scan.Other.Count} projects, {scan.Code.Count} projects bound in code, {scan.Strings.Count} named in code strings, {mayDiffer.Keys.Count(projects.ContainsKey)} may differ ({sw.Elapsed.TotalSeconds:F0}s)");
    }

    // --details 1: bench (rb), facilities (rf), VFE Tribals' work unlocks (wk), special rules (sp), read-only fields (ro);
    // in meta, research benches with the facilities each can link (benches), facility labels (facilities) and work type labels (work)
    // and the mod defining each bench and facility (defPk)
    Dictionary<string, object> benches = null, facilities = null, work = null, defPk = null;
    if (opts.ContainsKey("details")) {
      var thingEls = new Dictionary<string, XmlElement>();
      work = new();
      foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
        if (e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !MayRequireOk(e)) continue;
        if (IsThingDef(e) || e.Name == "WorkTypeDef") {
          var ch = Chain(e); var dn = Field(ch, "defName"); if (dn == "") continue;
          if (e.Name == "WorkTypeDef") work[dn] = Field(ch, "labelShort") is var ls && ls != "" ? ls : Label(ch);
          else thingEls[dn] = e;
        }
      }
      string ThingLabel(string d) => thingEls.TryGetValue(d, out var t) ? Label(Chain(t)) : d;
      bool True(string v) => v.Equals("true", StringComparison.OrdinalIgnoreCase);
      var usedBenches = new HashSet<string>(); var usedFacilities = new HashSet<string>();
      foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
        if (!e.Name.Contains("ResearchProjectDef") || e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !MayRequireOk(e)) continue;
        var ch = Chain(e); var dn = Field(ch, "defName");
        if (!projects.TryGetValue(dn, out var p) || p.ContainsKey("na")) continue;
        var rb = Field(ch, "requiredResearchBuilding"); var rf = ListField(ch, "requiredResearchFacilities");
        p["rb"] = rb; p["rf"] = rf;
        if (rb != "") usedBenches.Add(rb);
        usedFacilities.UnionWith(rf);
        if (e.Name.EndsWith("TribalResearchProjectDef"))
          p["wk"] = new Dictionary<string, object> {
            ["types"] = ListField(ch, "unlocksWorkTypes"),
            ["tags"] = Field(ch, "unlocksWorkTags").Split(',').Select(s => s.Trim()).Where(s => s != "" && s != "None").ToList(),
            ["designators"] = ListField(ch, "unlocksDesignators") };
        var sp = new List<string>();
        if (Field(ch, "knowledgeCategory") is var kc && kc != "") sp.Add("knowledge:" + kc);
        if (True(Field(ch, "requireGravEngineInspected"))) sp.Add("grav");
        if (ch.Select(c => Last(c, "hideWhen")).FirstOrDefault(h => h != null) is XmlElement hw && hw.ChildNodes.OfType<XmlElement>().Any(c => True(c.InnerText.Trim()))) sp.Add("hideWhen");
        if (True(Field(ch, "requiresMechanitor"))) sp.Add("mechanitor");
        var analyzed = ListField(ch, "requiredAnalyzed");
        if (analyzed.Count > 0) sp.Add("analyzed:" + string.Join(", ", analyzed.Select(ThingLabel)));
        if (sp.Count > 0) p["sp"] = sp;
        var ro = new Dictionary<string, object>();
        if (ListField(ch, "customUnlockTexts") is { Count: > 0 } cut) ro["unlockTexts"] = cut;
        if (ListField(ch, "tags") is { Count: > 0 } tg) ro["tags"] = tg;
        if (ListField(ch, "heldByFactionCategoryTags") is { Count: > 0 } held) ro["heldBy"] = held;
        if (ro.Count > 0) p["ro"] = ro;
      }
      benches = new(); facilities = new();
      foreach (var (dn, e) in thingEls) {
        var ch = Chain(e);
        if (!usedBenches.Contains(dn) && !Field(ch, "thingClass").EndsWith("ResearchBench")) continue;
        var links = ch.SelectMany(c => c.ChildNodes.OfType<XmlElement>().Where(x => x.Name == "comps"))
          .SelectMany(c => c.ChildNodes.OfType<XmlElement>()).Where(li => li.GetAttribute("Class").EndsWith("CompProperties_AffectedByFacilities"))
          .SelectMany(li => li.ChildNodes.OfType<XmlElement>().Where(x => x.Name == "linkableFacilities"))
          .SelectMany(l => l.ChildNodes.OfType<XmlElement>().Where(MayRequireOk)).Select(li => li.InnerText.Trim()).Distinct().ToList();
        benches[dn] = new Dictionary<string, object> { ["l"] = Label(ch), ["f"] = links };
        usedFacilities.UnionWith(links);
      }
      foreach (var f in usedFacilities.OrderBy(f => f, StringComparer.Ordinal)) facilities[f] = ThingLabel(f);
      defPk = new();
      foreach (var d in benches.Keys.Concat(facilities.Keys).Distinct()) if (thingEls.TryGetValue(d, out var t)) defPk[d] = origin.GetValueOrDefault(t).mod?.Id ?? "";
    }

    // ---- Research: Unified: ResearchLevelAssigner.AssignAll, run after defs resolve and before Research: Organized ----
    {
      var inv = System.Globalization.CultureInfo.InvariantCulture;
      var levelsDef = rootEl.ChildNodes.OfType<XmlElement>().LastOrDefault(e => e.Name == "ResearchUnified.ResearchLevelsDef" && MayRequireOk(e) && e["defName"]?.InnerText.Trim() == "Cruesoe_ResearchLevels");
      if (levelsDef != null) {
        List<string> Items(string f) => levelsDef[f]?.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).Select(li => li.InnerText.Trim()).ToList() ?? new();
        var costs = Items("costs").Select(c => float.Parse(c, inv)).ToList();
        string[] techLevels = { "Undefined", "Animal", "Neolithic", "Medieval", "Industrial", "Spacer", "Ultra", "Archotech" };
        int Tech(string t) => Math.Max(0, Array.IndexOf(techLevels, t));
        int reference = Tech(levelsDef["referenceTechLevel"]?.InnerText.Trim() ?? "Neolithic");
        // ReferenceCostFactor: +50% per tech level above the reference, with no cap
        float Factor(string t) { int p = Tech(t); return t == "" || p == 0 || reference >= p ? 1f : 1f + (p - reference) * 0.5f; }
        var excludedTech = Items("excludedTechLevels").ToHashSet();
        var kept = Items("keptProjects").ToHashSet(); var excludedTabs = Items("excludedTabs").ToHashSet();
        // gravtech tabs: those carrying an extension named GravtechResearchExtension
        foreach (var e in rootEl.ChildNodes.OfType<XmlElement>().Where(e => e.Name.EndsWith("ResearchTabDef") && MayRequireOk(e))) {
          var ch = Chain(e); var dn = Field(ch, "defName");
          if (ch.Any(c => c["modExtensions"]?.ChildNodes.OfType<XmlElement>().Any(li => li.GetAttribute("Class").Split('.').Last() == "GravtechResearchExtension") == true)) excludedTabs.Add(dn);
        }
        // the last def of each defName, as the game keeps it
        var lastDef = new Dictionary<string, List<XmlElement>>();
        foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
          if (!e.Name.Contains("ResearchProjectDef") || e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !MayRequireOk(e)) continue;
          var ch = Chain(e); var dn = Field(ch, "defName"); if (dn != "") lastDef[dn] = ch;
        }
        int assigned = 0;
        foreach (var (dn, ch) in lastDef) {
          if (!projects.TryGetValue(dn, out var pj) || costs.Count == 0) continue;
          float.TryParse(Field(ch, "baseCost"), System.Globalization.NumberStyles.Float, inv, out var cost);
          var tl = Field(ch, "techLevel");
          if (cost <= 0f || kept.Contains(dn) || excludedTech.Contains(tl) || excludedTabs.Contains((string)pj["t"])) continue;
          int level = 1; float measured = cost * Factor(tl);
          while (level < costs.Count && measured >= (costs[level - 1] + costs[level]) / 2f) level++;
          pj["lv"] = level; pj["lvs"] = costs.Count; pj["c"] = costs[level - 1].ToString(inv); assigned++;
        }
        log($"Research levels: {assigned} projects given a level");
      }
    }

    // ---- --organize: a layout pass supplied by the caller ----
    List<string> orgTabs = null; Dictionary<string, object> cardMeta = null; int maxPerColumn = 0;
    if (opts.ContainsKey("organize") && o.Organize != null) {
      var lr = o.Organize(new OrganizeContext { Options = opts, Active = active, Projects = projects, Tabs = tabs, Root = rootEl, Stopwatch = sw,
        MayRequireOk = MayRequireOk, Chain = Chain, Field = Field, ListField = (ch, f) => ListField(ch, f), RefList = RefList });
      orgTabs = lr.TabOrder; cardMeta = lr.Card; maxPerColumn = lr.MaxPerColumn;
    }

    // ---- --items <file>: crafting and weapon stats of every def a project unlocks ----
    if (opts.TryGetValue("items", out var itemsPath)) {
      string At(List<XmlElement> ch, string xp) { foreach (var c in ch) if (c.SelectSingleNode(xp) is XmlElement v) return v.InnerText.Trim(); return ""; }
      Dictionary<string, string> Pairs(List<XmlElement> ch, string xp) {
        foreach (var c in ch) if (c.SelectSingleNode(xp) is XmlElement l) return l.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.Last().InnerText.Trim());
        return new();
      }
      List<string> Lis(List<XmlElement> ch, string xp) {
        foreach (var c in ch) if (c.SelectSingleNode(xp) is XmlElement l) return l.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).Select(x => x.InnerText.Trim()).ToList();
        return new();
      }
      var items = new List<Dictionary<string, object>>();
      foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
        if (e.Name.Contains("ResearchProjectDef") || e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !MayRequireOk(e)) continue;
        if (Last(e, "recipeMaker")?.GetAttribute("IsNull").Equals("true", StringComparison.OrdinalIgnoreCase) == true) continue;
        var ch = Chain(e); var defName = Field(ch, "defName"); if (defName == "") continue;
        List<string> refs = null;
        foreach (var c in ch) {
          refs = c.SelectNodes(".//researchPrerequisite | .//researchPrerequisites/li").OfType<XmlElement>().Where(r => r.Name == "researchPrerequisite" ? MayRequireOk(r) : true).Select(r => r.InnerText.Trim()).Where(r => r != "" && researchNames.Contains(r)).ToList();
          if (refs.Count > 0) break;
        }
        if (refs == null || refs.Count == 0) continue;
        var recipe = e.Name.EndsWith("RecipeDef");
        items.Add(new() {
          ["d"] = defName, ["l"] = Field(ch, "label"), ["type"] = e.Name, ["mod"] = origin.GetValueOrDefault(e).mod?.Name ?? "?", ["research"] = refs.Distinct().ToList(),
          ["tech"] = Field(ch, "techLevel"),
          ["cost"] = recipe ? new Dictionary<string, string>() : Pairs(ch, "costList"),
          ["ingredients"] = recipe ? string.Join("; ", ch.Select(c => c["ingredients"]).FirstOrDefault(x => x != null)?.ChildNodes.OfType<XmlElement>().Select(li => $"{li.SelectSingleNode("count")?.InnerText.Trim()} {string.Join("/", li.SelectNodes("filter/thingDefs/li | filter/categories/li").OfType<XmlElement>().Select(x => x.InnerText.Trim()))}") ?? Enumerable.Empty<string>()) : "",
          ["products"] = recipe ? Pairs(ch, "products") : new(),
          ["stuff"] = Lis(ch, "stuffCategories"), ["stuffCount"] = At(ch, "costStuffCount"),
          ["work"] = recipe ? At(ch, "workAmount") : At(ch, "recipeMaker/workAmount") is var w && w != "" ? w : At(ch, "statBases/WorkToMake") is var w2 && w2 != "" ? w2 : At(ch, "statBases/WorkToBuild"),
          ["skill"] = Pairs(ch, recipe ? "skillRequirements" : "recipeMaker/skillRequirements"),
          ["bench"] = Lis(ch, recipe ? "recipeUsers" : "recipeMaker/recipeUsers"),
          ["market"] = At(ch, "statBases/MarketValue"), ["mass"] = At(ch, "statBases/Mass"),
          ["range"] = At(ch, "verbs/li/range"), ["warmup"] = At(ch, "verbs/li/warmupTime"), ["burst"] = At(ch, "verbs/li/burstShotCount"),
          ["projectile"] = At(ch, "verbs/li/defaultProjectile"), ["cooldown"] = At(ch, "statBases/RangedWeapon_Cooldown"),
          ["melee"] = string.Join("; ", ch.Select(c => c["tools"]).FirstOrDefault(x => x != null)?.ChildNodes.OfType<XmlElement>().Select(li => $"{li["label"]?.InnerText.Trim()} {li["power"]?.InnerText.Trim()}/{li["cooldownTime"]?.InnerText.Trim()}") ?? Enumerable.Empty<string>()),
          ["armor"] = At(ch, "statBases/ArmorRating_Sharp"), ["hp"] = At(ch, "statBases/MaxHitPoints"),
        });
      }
      // projectile damage, for weapons that name one
      var proj = new Dictionary<string, string>();
      foreach (var e in rootEl.ChildNodes.OfType<XmlElement>()) {
        if (e["projectile"] == null && !(e.GetAttribute("ParentName").Contains("Bullet"))) continue;
        var ch = Chain(e); var dn = Field(ch, "defName"); if (dn == "") continue;
        proj[dn] = $"{At(ch, "projectile/damageDef")} {At(ch, "projectile/damageAmountBase")} ap{At(ch, "projectile/armorPenetrationBase")} r{At(ch, "projectile/explosionRadius")}";
      }
      foreach (var i in items) if (i["projectile"] is string p && p != "" && proj.TryGetValue(p, out var pd)) i["damage"] = pd;
      File.WriteAllText(itemsPath, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = false }));
      log($"{items.Count} unlockable defs written to {itemsPath}");
    }

    // ---- ProgressionLESS projects that don't load in this game: every fork's load folders and patch branches, whatever their conditions ----
    var modHint = new Dictionary<string, string>();
    string ModName(string id) {
      var k = NoSuffix(id);
      return installed.Values.FirstOrDefault(m => NoSuffix(m.Id) == k)?.Name ?? modHint.GetValueOrDefault(k) ?? id.Trim();
    }
    List<(string dir, List<string> needs, bool ok)> AllFolders(Mod m) {
      var res = new List<(string, List<string>, bool)>();
      var lf = Path.Combine(m.Dir, "LoadFolders.xml");
      if (File.Exists(lf)) {
        var x = new XmlDocument(); Load(x, lf);
        var versions = new Dictionary<string, XmlNode>();
        foreach (XmlNode c in x.DocumentElement.ChildNodes) { if (c is not XmlElement) continue; var k = c.Name.ToLowerInvariant(); if (k.StartsWith("v")) k = k[1..]; versions.TryAdd(k, c); }
        XmlNode pick = versions.GetValueOrDefault("1.7");
        if (pick == null || !pick.ChildNodes.OfType<XmlElement>().Any()) {
          var best = versions.Keys.Where(k => k.Contains('.') && Version.TryParse(k, out var v) && v <= gameVersion).OrderByDescending(k => k, StringComparer.Ordinal).FirstOrDefault();
          pick = best != null ? versions[best] : versions.GetValueOrDefault("default");
        }
        var lis = pick?.ChildNodes.OfType<XmlElement>().ToList() ?? new();
        List<string> Ids(XmlElement li, string a) => li.Attributes[a]?.Value.Split(',').Select(s => s.Trim()).Where(s => s != "").ToList() ?? new();
        foreach (var li in lis) {
          var any = Ids(li, "IfModActive"); var seg = li.InnerText.Replace('\\', '/').Split('/');
          var i = Array.FindIndex(seg, s => s is "Mods" or "Mods and Shit");
          if (i >= 0 && i + 1 < seg.Length && seg[i + 1] == "Conditional") i++;
          if (any.Count == 1 && i >= 0 && i + 1 < seg.Length) modHint.TryAdd(NoSuffix(any[0]), Regex.Replace(seg[i + 1], @" without .*$", ""));
        }
        for (int i = lis.Count - 1; i >= 0; i--) {
          var li = lis[i]; var any = Ids(li, "IfModActive"); var all = Ids(li, "IfModActiveAll"); var not = Ids(li, "IfModNotActive");
          var needs = new List<string>();
          if (any.Count > 0) needs.Add(string.Join(" or ", any.Select(ModName)));
          needs.AddRange(all.Select(ModName));
          needs.AddRange(not.Select(n => "without " + ModName(n)));
          bool ok = (any.Count == 0 || AnyActive(any)) && (all.Count == 0 || AllActive(all)) && (not.Count == 0 || !AnyActive(not));
          var t = li.InnerText; res.Add((t == "/" || t == "\\" ? m.Dir : Path.Combine(m.Dir, t.Replace('/', '\\')), needs, ok));
        }
        if (res.Count > 0) return res;
      }
      return LoadFolders(m).Select(d => (d, new List<string>(), true)).ToList();
    }
    var cands = new List<(XmlElement e, List<string> needs, bool ok)>();
    void Candidate(XmlNode src, Mod m, string rel, List<string> needs, bool ok) {
      if (src is not XmlElement s || !s.Name.Contains("ResearchProjectDef")) return;
      var e = (XmlElement)doc.ImportNode(s, true); origin[e] = (m, rel);
      var nm = e.GetAttribute("Name"); if (nm != "") { if (!named.TryGetValue(nm, out var l)) named[nm] = l = new(); l.Add(e); }
      var mr = e.GetAttribute("MayRequire"); var mra = e.GetAttribute("MayRequireAnyOf");
      var n = new List<string>(needs); if (mr != "") n.AddRange(mr.Split(',').Select(ModName)); if (mra != "") n.Add(string.Join(" or ", mra.Split(',').Select(ModName)));
      cands.Add((e, n, ok && MayRequireOk(e)));
    }
    void Walk(XmlElement op, Mod m, string rel, List<string> needs, bool ok) {
      if (op == null) return;
      var mr = op.GetAttribute("MayRequire"); if (mr != "") { needs = needs.Concat(mr.Split(',').Select(ModName)).ToList(); ok &= MayRequireOk(op); }
      var cls = op.GetAttribute("Class"); cls = cls.StartsWith("Verse.") ? cls[6..] : cls;
      switch (cls) {
        case "PatchOperationSequence": foreach (var li in op["operations"]?.ChildNodes.OfType<XmlElement>() ?? Enumerable.Empty<XmlElement>()) Walk(li, m, rel, needs, ok); break;
        case "PatchOperationConditional": Walk(op["match"], m, rel, needs, ok); Walk(op["nomatch"], m, rel, needs, ok); break;
        case "PatchOperationFindMod": {
          var names = op["mods"]?.ChildNodes.OfType<XmlElement>().Select(li => li.InnerText.Trim()).ToList() ?? new();
          bool found = names.Any(activeNames.Contains);
          Walk(op["match"], m, rel, needs.Append(string.Join(" or ", names)).ToList(), ok && found);
          Walk(op["nomatch"], m, rel, needs.Append("without " + string.Join(" or ", names)).ToList(), ok && !found);
          break; }
        case "PatchOperationAdd": case "PatchOperationInsert":
          if (op["xpath"]?.InnerText.Trim().TrimStart('/') == "Defs") foreach (var c in op["value"]?.ChildNodes.Cast<XmlNode>() ?? Enumerable.Empty<XmlNode>()) Candidate(c, m, rel, needs, ok);
          break;
      }
    }
    var forks = opts.ContainsKey("no-forks") ? new List<Mod>() : installed.Values.Where(IsFork).OrderBy(m => m.Name).ToList(); // --no-forks 1 leaves out ProgressionLESS projects the load does not include
    foreach (var m in forks) AllFolders(m); // fills modHint before any need is named
    foreach (var m in forks) {
      bool forkOn = active.Contains(m);
      foreach (var (dir, folderNeeds, folderOk) in AllFolders(m)) {
        var needs = forkOn ? folderNeeds : folderNeeds.Prepend(m.Name).ToList(); bool ok = forkOn && folderOk;
        foreach (var sub in new[] { "Defs", "Patches" }) {
          var d = Path.Combine(dir, sub); if (!Directory.Exists(d)) continue;
          foreach (var file in new DirectoryInfo(d).GetFiles("*.xml", SearchOption.AllDirectories)) {
            var x = new XmlDocument(); try { Load(x, file.FullName); } catch { continue; }
            var rel = file.FullName[m.Dir.Length..].TrimStart('\\');
            foreach (var c in x.DocumentElement?.ChildNodes.OfType<XmlElement>() ?? Enumerable.Empty<XmlElement>())
              if (sub == "Defs") Candidate(c, m, rel, needs, ok); else if (c.Name == "Operation") Walk(c, m, rel, needs, ok);
          }
        }
      }
    }
    var notLoaded = new Dictionary<string, List<string>>(); var forkNeeds = new Dictionary<string, List<string>>();
    foreach (var (e, needs, ok) in cands) {
      if (e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase)) continue;
      var ch = Chain(e); var defName = Field(ch, "defName"); if (defName == "") continue;
      if (ok) forkNeeds.TryAdd(defName, needs);
      if (projects.TryGetValue(defName, out var have) && !notLoaded.ContainsKey(defName)) continue;
      var why = ok || needs.Count == 0 ? "Removed or replaced by a patch in your mod list" : "Needs " + string.Join(", ", needs.Distinct());
      if (!notLoaded.TryGetValue(defName, out var alts)) { projects[defName] = Project(e, ch, defName, true); notLoaded[defName] = alts = new(); }
      if (!alts.Contains(why)) alts.Add(why);
    }
    foreach (var (d, alts) in notLoaded) projects[d]["na"] = string.Join("\nor ", alts);
    // mods a loaded fork project needs (its load folder's conditions and its own MayRequire)
    foreach (var (d, n) in forkNeeds) if (projects.TryGetValue(d, out var p) && !p.ContainsKey("na") && n.Count > 0) p["nd"] = string.Join(", ", n.Distinct());
    // --start 1 (with --refs): a "_Start" card at column -1 listing what needs no research, so its items move like any project's
    if (opts.ContainsKey("start") && opts.ContainsKey("refs")) {
      var su = new SortedDictionary<string, (string label, string kind, List<string[]> refs)>(StringComparer.Ordinal);
      void Start(XmlElement def, string key, (string label, string kind) what, string field) {
        if (what.label == "") return;
        var src = new[] { def.Name, def["defName"]?.InnerText.Trim() ?? "", field, origin.GetValueOrDefault(def).mod?.Id ?? "", "",
          defTouchedBy.TryGetValue(def, out var f) ? string.Join("|", f) : "" };
        if (!su.TryGetValue(key, out var v)) su[key] = v = (what.label, what.kind, new());
        if (!v.refs.Any(x => x.SequenceEqual(src))) v.refs.Add(src);
      }
      foreach (var (e, ch, dn) in defs) {
        if (IsThingDef(e)) {
          var me = (Label(ch), Kind(ch));
          if (Buildable(ch) && RefList(ch, "researchPrerequisites").Count == 0)
            Start(e, dn, me, "researchPrerequisites");
          var plants = ch.Select(c => Last(c, "plant")).Where(p => p != null).ToList();
          // sowable only with sow tags (PlantProperties.Sowable)
          var sowTags = plants.Select(p => p["sowTags"]).FirstOrDefault(x => x != null);
          if (me.Item2 == "plant" && sowTags != null && sowTags.ChildNodes.OfType<XmlElement>().Any(MayRequireOk)
              && RefLis(plants.Select(p => Last(p, "sowResearchPrerequisites")).FirstOrDefault(x => x != null)).Count == 0)
            Start(e, dn, (me.Item1, "plant"), "plant/sowResearchPrerequisites");
          if (Last(e, "recipeMaker")?.GetAttribute("IsNull").Equals("true", StringComparison.OrdinalIgnoreCase) != true) {
            var rm = ch.Select(c => Last(c, "recipeMaker")).Where(x => x != null).ToList();
            if (rm.Count > 0 && !rm.Any(x => !string.IsNullOrEmpty(Last(x, "researchPrerequisite")?.InnerText.Trim()))
                && RefLis(rm.Select(x => Last(x, "researchPrerequisites")).FirstOrDefault(x => x != null)).Count == 0
                && DoableAtStart("Make_" + dn, MakerUsers(ch)))
              Start(e, dn, me, "recipeMaker/researchPrerequisite");
          }
        } else if (e.Name.Contains("TerrainDef")) {
          if (Buildable(ch) && RefList(ch, "researchPrerequisites").Count == 0)
            Start(e, dn, (Label(ch), "floor"), "researchPrerequisites");
        } else if (e.Name.Contains("RecipeDef")) {
          if (Field(ch, "researchPrerequisite") != "" || RefList(ch, "researchPrerequisites").Count > 0) continue;
          if (!DoableAtStart(dn, ListField(ch, "recipeUsers"))) continue;
          var products = ch.Select(c => Last(c, "products")).FirstOrDefault(x => x != null)?.ChildNodes.OfType<XmlElement>().Where(MayRequireOk).Select(x => x.Name).ToList() ?? new();
          foreach (var p in products) if (things.TryGetValue(p, out var t)) Start(e, p, t, "researchPrerequisite");
          if (products.Count == 0 && Field(ch, "workerClass") != "") Start(e, "recipe:" + dn, (Label(ch), "surgery"), "researchPrerequisites");
        }
      }
      var sl = su.OrderBy(v => v.Value.label, StringComparer.OrdinalIgnoreCase).ToList();
      projects["_Start"] = new() {
        ["lv"] = 0, ["lvs"] = 0, ["tp"] = 0, ["an"] = 0, ["d"] = "_Start", ["l"] = "start", ["x"] = -1.0, ["y"] = 0.0, ["t"] = "Main",
        ["tl"] = "", ["c"] = "0", ["rc"] = "0", ["ds"] = "Not a research project: what needs no research at game start.",
        ["p"] = new List<string>(), ["s"] = "Game start", ["k"] = "vanilla", ["f"] = "", ["mr"] = "", ["by"] = "", ["start"] = 1,
        ["u"] = sl.Select(v => v.Value.label).ToList(), ["uk"] = sl.Select(v => v.Value.kind).ToList(), ["ud"] = sl.Select(v => v.Key).ToList(),
        ["ur"] = sl.Select(v => v.Value.refs).ToList(), ["pk"] = "", ["pr"] = new List<string>(), ["hd"] = new List<string>(), ["tag"] = "", ["bf"] = new List<string>() };
    }
    var meta = new Dictionary<string, object> {
      ["generated"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["mods"] = active.Count, ["missing"] = missing,
      ["gameVersion"] = gameVersion.ToString(), ["parseErrors"] = parseErrors,
      ["packages"] = active.Select(m => m.Id).ToList(),
      ["maxPerColumn"] = maxPerColumn,
      ["unknownOps"] = unknown.ToDictionary(k => k.Key, v => v.Value.OrderBy(s => s).ToList()), ["patchOps"] = opsRun, ["patchErrors"] = patchErrors, ["loaded"] = loaded, ["notLoaded"] = notLoaded.Count };
    if (orgTabs != null) meta["tabOrder"] = orgTabs;
    if (opts.ContainsKey("refs")) meta["tabMods"] = tabMods;
    if (cardMeta != null) meta["card"] = cardMeta;
    if (scanMeta != null) meta["scan"] = scanMeta;
    if (patchedBy != null) {
      var target = opts["patched-by"].ToLowerInvariant();
      meta["patchedBy"] = patchedBy.Where(kv => kv.Value.Contains(target) && kv.Key is XmlElement)
        .GroupBy(kv => kv.Key.Name + "|" + (((XmlElement)kv.Key)["defName"]?.InnerText.Trim() ?? ""))
        .ToDictionary(g => g.Key, g => g.SelectMany(kv => kv.Value).Distinct().ToList());
    }
    if (benches != null) { meta["benches"] = benches; meta["facilities"] = facilities; meta["work"] = work; meta["defPk"] = defPk; }
    var result = new TreeResult { Projects = projects, Tabs = tabs, Meta = meta, Doc = doc };
    log($"{loaded} research projects loaded, {notLoaded.Count} more ProgressionLESS projects not loaded; {projects.Count} total ({projects.Values.Count(p => (string)p["k"] == "fork")} ProgressionLESS) written to {outPath} ({sw.Elapsed.TotalSeconds:F0}s)");
    if (missing.Count > 0) log("active but not found: " + string.Join(", ", missing));
    foreach (var (c, mods) in unknown) log($"unhandled operation {c}: {string.Join(", ", mods)}");
    return result;
  }
}
