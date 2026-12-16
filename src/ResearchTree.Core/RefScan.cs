using System.Xml;

namespace ResearchTree;

// Finds every def field typed as a research project (or a list of them), and every project named in code.
public static class RefScan {
  const string Research = "Verse.ResearchProjectDef", Def = "Verse.Def";

  // what ResearchProjectDef.UnlockedDefs and the project's own prerequisites already cover
  static bool Covered(string defType, string path) =>
    defType.Contains("ResearchProjectDef") ? path is "prerequisites" or "hiddenPrerequisites"
    : defType.Contains("ThingDef") || defType.EndsWith(".WarcasketDef") || defType.Contains("TerrainDef") || defType.EndsWith("VehicleBuildDef")
      ? path is "researchPrerequisites" or "recipeMaker/researchPrerequisite" or "recipeMaker/researchPrerequisites" or "plant/sowResearchPrerequisites"
    : defType.Contains("RecipeDef") ? path is "researchPrerequisite" or "researchPrerequisites"
    : defType.Contains("PsychicRitualDef") && path == "researchPrerequisite";

  public sealed class Result {
    // project -> [def type, defName, field path, package ID, label]
    public Dictionary<string, List<string[]>> Other = new();
    // project -> assemblies binding it with [DefOf]
    public Dictionary<string, SortedSet<string>> Code = new();
    // project -> assemblies holding its defName as a string literal, which may name another def
    public Dictionary<string, SortedSet<string>> Strings = new();
    public int Types, Assemblies;
    public List<string> Unreadable = new();
  }

  public static Result Run(IEnumerable<string> assemblies, XmlElement root, Func<XmlElement, List<XmlElement>> chain, Func<XmlNode, bool> mayRequireOk,
      Func<XmlNode, string> packageOf, HashSet<string> projects) {
    var model = new TypeModel();
    var list = assemblies.ToList();
    foreach (var a in list) model.Add(a);
    var res = new Result { Types = model.Types.Count, Assemblies = list.Count, Unreadable = model.Unreadable };

    bool IsResearch(Sig s) => s != null && model.DerivesFrom(s.Name, Research);
    bool IsDef(Sig s) => s != null && model.DerivesFrom(s.Name, Def);
    void Report(string project, XmlElement def, string defType, string path) {
      project = project.Trim();
      if (!projects.Contains(project) || Covered(defType, path)) return;
      if (!res.Other.TryGetValue(project, out var l)) res.Other[project] = l = new();
      var row = new[] { defType, def["defName"]?.InnerText.Trim() ?? "", path, packageOf(def) ?? "",
        chain(def).Select(c => c["label"]?.InnerText.Trim()).FirstOrDefault(l => !string.IsNullOrEmpty(l)) ?? "" };
      if (!l.Any(x => x.SequenceEqual(row))) l.Add(row);
    }
    void Walk(XmlElement node, string type, string path, XmlElement def, string defType, int depth) {
      if (depth > 16 || type == null) return;
      var ns = model.Types.GetValueOrDefault(type)?.Namespace;
      foreach (var c in node.ChildNodes.OfType<XmlElement>()) {
        if (!mayRequireOk(c)) continue;
        var f = model.Field(type, c.Name); if (f == null) continue;
        Value(c, f, ns, path == "" ? c.Name : path + "/" + c.Name, def, defType, depth);
      }
    }
    void Value(XmlElement node, Sig f, string ns, string path, XmlElement def, string defType, int depth) {
      if (IsResearch(f)) { Report(node.InnerText, def, defType, path); return; }
      if (f.IsList && f.Args?.Length == 1) {
        var e = f.Args[0];
        foreach (var li in node.ChildNodes.OfType<XmlElement>().Where(x => mayRequireOk(x))) {
          if (IsResearch(e)) Report(li.InnerText, def, defType, path);
          else if (!IsDef(e) && Complex(e)) Walk(li, Class(li, ns) ?? e.Name, path, def, defType, depth + 1);
        }
        return;
      }
      if (IsDef(f) || !Complex(f)) return;
      Walk(node, Class(node, ns) ?? f.Name, path, def, defType, depth + 1);
    }
    bool Complex(Sig s) => s.Args == null && model.Types.ContainsKey(s.Name);
    string Class(XmlElement e, string ns) => e.GetAttribute("Class") is var c && c != "" ? model.Resolve(c, ns)?.FullName : null;

    foreach (var e in root.ChildNodes.OfType<XmlElement>()) {
      if (e.GetAttribute("Abstract").Equals("true", StringComparison.OrdinalIgnoreCase) || !mayRequireOk(e)) continue;
      var t = model.Resolve(e.Name); if (t == null || !model.DerivesFrom(t.FullName, Def)) continue;
      // child first: a parent's field is skipped where a child set it, except lists the child merges into (XmlInheritance)
      var replaced = new HashSet<string>();
      foreach (var part in chain(e)) {
        var set = new List<string>();
        foreach (var c in part.ChildNodes.OfType<XmlElement>()) {
          if (replaced.Contains(c.Name) || !mayRequireOk(c)) continue;
          var f = model.Field(t.FullName, c.Name); if (f == null) continue;
          Value(c, f, t.Namespace, c.Name, e, e.Name, 0);
          if (!f.IsList || c.GetAttribute("Inherit").Equals("false", StringComparison.OrdinalIgnoreCase)) set.Add(c.Name);
        }
        replaced.UnionWith(set);
      }
    }

    void Named(Dictionary<string, SortedSet<string>> into, string project, string asm) {
      if (!projects.Contains(project)) return;
      if (!into.TryGetValue(project, out var s)) into[project] = s = new(StringComparer.OrdinalIgnoreCase);
      s.Add(asm);
    }
    foreach (var t in model.Types.Values.Where(t => t.DefOf))
      foreach (var (name, type, alias) in t.StaticFields) if (IsResearch(type)) Named(res.Code, alias ?? name, t.Assembly);
    foreach (var (asm, strings) in model.UserStrings)
      foreach (var s in strings) if (res.Code.GetValueOrDefault(s)?.Contains(asm) != true) Named(res.Strings, s, asm);
    return res;
  }
}
