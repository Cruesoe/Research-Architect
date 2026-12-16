using System.Text;
using System.Xml;

namespace ResearchTree;

public sealed class WritePlan {
  // path inside the mod, with / -> text
  public SortedDictionary<string, string> Files = new(StringComparer.OrdinalIgnoreCase);
  public List<string> Delete = new(), Problems = new(), Notes = new();
  public string LoadFolders;
  public List<string> FolderLines = new();
  public List<string> AboutAdd = new(), AboutRemove = new();
}

// Puts a build into the mod folder: only the files the app owns, its own LoadFolders.xml lines and About.xml loadAfter entries.
public static class ModWriter {
  const string Version = "v1.7";
  static readonly UTF8Encoding Utf8 = new(false);

  static bool Owned(string rel) {
    var name = Path.GetFileName(rel);
    var dir = Path.GetDirectoryName(rel.Replace('\\', '/'))?.Replace('\\', '/') ?? "";
    if (!name.StartsWith("Research_", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return false;
    if (!dir.StartsWith("Common/", StringComparison.OrdinalIgnoreCase)) return false;
    return dir.EndsWith("/Patches", StringComparison.OrdinalIgnoreCase) || dir.EndsWith("/Defs/ResearchProjectDefs", StringComparison.OrdinalIgnoreCase) || dir.EndsWith("/Defs/ResearchTabDefs", StringComparison.OrdinalIgnoreCase);
  }

  public static WritePlan Plan(string modDir, Project p, BuildResult r) {
    var plan = new WritePlan();
    var written = new HashSet<string>(p.Written.Select(w => w.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);
    foreach (var (rel, text) in r.Files) {
      if (!Owned(rel)) { plan.Problems.Add($"{rel} isn't a file the app may write."); continue; }
      if (File.Exists(Full(modDir, rel)) && !written.Contains(rel)) { plan.Problems.Add($"{rel} is already in your mod and wasn't written by the app, so it was left alone. Rename or move it, then build again."); continue; }
      plan.Files[rel] = text;
    }
    foreach (var w in written.OrderBy(w => w, StringComparer.OrdinalIgnoreCase))
      if (!plan.Files.ContainsKey(w) && Owned(w) && File.Exists(Full(modDir, w))) plan.Delete.Add(w);

    // ---- LoadFolders.xml ----
    var needCommon = plan.Files.Keys.Any(f => !f.StartsWith("Common/Mods/", StringComparison.OrdinalIgnoreCase));
    var lines = r.Folders.Select(f => $"{f.Value.Attr}|{string.Join(",", f.Value.Mods)}|{f.Key}").ToList();
    var lfPath = Path.Combine(modDir, "LoadFolders.xml");
    var doc = new XmlDocument();
    XmlElement v;
    if (File.Exists(lfPath)) {
      try { Load(doc, lfPath); } catch (XmlException e) { plan.Problems.Add("Your LoadFolders.xml couldn't be read: " + e.Message); return plan; }
      if (doc.DocumentElement?.Name != "loadFolders") { plan.Problems.Add("Your LoadFolders.xml has no <loadFolders> root."); return plan; }
      v = doc.DocumentElement.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.Name.Equals(Version, StringComparison.OrdinalIgnoreCase));
      if (v == null) {
        if (lines.Count == 0 && !needCommon) { plan.FolderLines = new(); return Finish(plan, p, r, modDir); }
        // copy what the game uses for 1.7 now: the newest earlier version, else default
        var from = doc.DocumentElement.ChildNodes.OfType<XmlElement>()
          .Select(e => (e, k: e.Name.TrimStart('v', 'V'))).Where(x => System.Version.TryParse(x.k, out var ver) && ver <= new System.Version(1, 7))
          .OrderByDescending(x => System.Version.Parse(x.k)).Select(x => x.e).FirstOrDefault()
          ?? doc.DocumentElement.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.Name == "default");
        v = doc.CreateElement(Version);
        if (from != null) foreach (XmlNode c in from.ChildNodes) v.AppendChild(c.CloneNode(true));
        else Defaults(doc, v, modDir);
        doc.DocumentElement.AppendChild(v);
        plan.Notes.Add($"LoadFolders.xml had no {Version} section, so one was added from the folders the game used.");
      }
    } else {
      if (lines.Count == 0) { plan.FolderLines = new(); return Finish(plan, p, r, modDir); }
      doc.AppendChild(doc.CreateXmlDeclaration("1.0", "utf-8", null));
      doc.AppendChild(doc.CreateElement("loadFolders"));
      v = doc.CreateElement(Version); doc.DocumentElement.AppendChild(v);
      Defaults(doc, v, modDir);
    }
    var before = Write(doc);
    string Key(XmlElement li) {
      var a = li.Attributes.Cast<XmlAttribute>().ToList();
      var attr = a.Count == 1 ? a[0].Name : a.Count == 0 ? "" : "*";
      return $"{attr}|{(a.Count == 1 ? a[0].Value : "")}|{li.InnerText.Trim().Trim('/')}";
    }
    var mine = new HashSet<string>(p.FolderLines, StringComparer.OrdinalIgnoreCase);
    foreach (var li in v.ChildNodes.OfType<XmlElement>().ToList()) if (mine.Contains(Key(li))) v.RemoveChild(li);
    var have = new HashSet<string>(v.ChildNodes.OfType<XmlElement>().Select(Key), StringComparer.OrdinalIgnoreCase);
    if (needCommon && !have.Contains("||Common")) lines.Insert(0, "||Common");
    foreach (var line in lines) {
      if (have.Contains(line)) continue;
      var parts = line.Split('|');
      var li = doc.CreateElement("li"); li.InnerText = parts[2];
      if (parts[0] != "") li.SetAttribute(parts[0], parts[1]);
      v.AppendChild(li);
      plan.FolderLines.Add(line);
    }
    var after = Write(doc);
    if (after != before || !File.Exists(lfPath)) plan.LoadFolders = after;
    return Finish(plan, p, r, modDir);
  }

  static WritePlan Finish(WritePlan plan, Project p, BuildResult r, string modDir) {
    var aboutPath = Path.Combine(modDir, "About", "About.xml");
    var present = new List<string>();
    try {
      var a = new XmlDocument(); Load(a, aboutPath);
      present = a.DocumentElement?["loadAfter"]?.ChildNodes.OfType<XmlElement>().Select(li => li.InnerText.Trim()).ToList() ?? new();
      if (a.DocumentElement?["loadAfterByVersion"] != null) plan.Notes.Add("About.xml has loadAfterByVersion, which the game uses instead of loadAfter for the versions it lists: check it holds the mods below.");
    } catch (Exception e) when (e is XmlException or IOException) { plan.Problems.Add("Your About.xml couldn't be read: " + e.Message); return plan; }
    var has = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);
    plan.AboutAdd = r.LoadAfter.Where(m => !has.Contains(m)).ToList();
    plan.AboutRemove = p.LoadAfterAdded.Where(m => !r.LoadAfter.Contains(m) && has.Contains(m)).ToList();
    return plan;
  }

  static void Defaults(XmlDocument doc, XmlElement v, string modDir) {
    foreach (var f in new[] { "/", "Common" }.Concat(Directory.Exists(Path.Combine(modDir, "1.7")) ? new[] { "1.7" } : Array.Empty<string>())) {
      var li = doc.CreateElement("li"); li.InnerText = f; v.AppendChild(li);
    }
  }

  // checks the mod folder can be written before anything changes
  public static string Writable(string modDir) {
    try {
      var t = Path.Combine(modDir, ".ra-write-test");
      File.WriteAllText(t, ""); File.Delete(t);
      return null;
    } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Your mod folder can't be written to: " + e.Message; }
  }

  public static void Apply(string modDir, WritePlan plan, bool about, Project p) {
    foreach (var (rel, text) in plan.Files) {
      var full = Full(modDir, rel);
      Directory.CreateDirectory(Path.GetDirectoryName(full));
      if (!File.Exists(full) || File.ReadAllText(full) != text) File.WriteAllText(full, text, Utf8);
    }
    foreach (var rel in plan.Delete) {
      var full = Full(modDir, rel);
      File.Delete(full);
      for (var d = Path.GetDirectoryName(full); d != null && d.Length > modDir.TrimEnd('\\').Length && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d))
        Directory.Delete(d);
    }
    if (plan.LoadFolders != null) File.WriteAllText(Path.Combine(modDir, "LoadFolders.xml"), plan.LoadFolders, Utf8);
    p.FolderLines = plan.FolderLines;
    p.Written = plan.Files.Keys.ToList();
    if (!about || plan.AboutAdd.Count + plan.AboutRemove.Count == 0) return;
    var aboutPath = Path.Combine(modDir, "About", "About.xml");
    var a = new XmlDocument(); Load(a, aboutPath);
    var root = a.DocumentElement;
    var la = root["loadAfter"] ?? (XmlElement)root.AppendChild(a.CreateElement("loadAfter"));
    foreach (var li in la.ChildNodes.OfType<XmlElement>().ToList())
      if (plan.AboutRemove.Contains(li.InnerText.Trim(), StringComparer.OrdinalIgnoreCase)) la.RemoveChild(li);
    foreach (var m in plan.AboutAdd) { var li = a.CreateElement("li"); li.InnerText = m; la.AppendChild(li); }
    if (!la.HasChildNodes) root.RemoveChild(la);
    File.WriteAllText(aboutPath, Write(a), Utf8);
    p.LoadAfterAdded = p.LoadAfterAdded.Except(plan.AboutRemove, StringComparer.OrdinalIgnoreCase).Concat(plan.AboutAdd).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
  }

  static string Full(string modDir, string rel) => Path.Combine(modDir, rel.Replace('/', '\\'));

  static void Load(XmlDocument d, string path) {
    d.XmlResolver = null;
    using var r = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true });
    d.Load(r);
  }

  static string Write(XmlDocument doc) {
    var sb = new StringBuilder();
    using (var w = XmlWriter.Create(sb, new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\n", OmitXmlDeclaration = true }))
      doc.DocumentElement.WriteTo(w);
    return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + sb + "\n";
  }
}
