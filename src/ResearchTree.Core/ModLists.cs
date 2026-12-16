using System.Text.RegularExpressions;
using System.Xml;

namespace ResearchTree;

public static class ModLists {
  // ModMetaData.PackageIdFormatRegex (1.7)
  public static readonly Regex PackageIdFormat = new(@"(?=.{1,60}$)^(?!\.)(?=.*?[.])(?!.*([.])\1+)[a-zA-Z0-9.]{1,}[a-zA-Z0-9]{1}$");
  // Def.AllowedDefNamesRegex (1.7)
  public static readonly Regex DefNameFormat = new(@"^[a-zA-Z0-9\-_]*$");

  static XmlDocument Load(string path) {
    var d = new XmlDocument { XmlResolver = null };
    using var r = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
    d.Load(r);
    return d;
  }

  // ModsConfig.xml (activeMods) or a saved list: the game's .rml (meta/modIds), as RimSort also writes it
  public static List<string> Read(string path) {
    var d = Load(path);
    var nodes = d.SelectNodes("/ModsConfigData/activeMods/li");
    if (nodes == null || nodes.Count == 0) nodes = d.SelectNodes("/savegame/meta/modIds/li");
    var ids = nodes?.Cast<XmlNode>().Select(n => n.InnerText.Trim().ToLowerInvariant()).Where(s => s != "").Distinct().ToList() ?? new();
    if (ids.Count == 0) throw new InvalidDataException("No mods were found in that file. Choose the game's ModsConfig.xml or a saved .rml list.");
    return ids;
  }

  public sealed record ModInfo(string PackageId, string Name, string Author, string Dir, string WorkshopId);

  public static ModInfo About(string modDir) {
    var p = Path.Combine(modDir, "About", "About.xml");
    if (!File.Exists(p)) return null;
    var root = Load(p).DocumentElement;
    var id = root?["packageId"]?.InnerText.Trim();
    if (string.IsNullOrEmpty(id)) return null;
    var ws = Path.GetFileName(modDir.TrimEnd('\\'));
    return new ModInfo(id.ToLowerInvariant(), root["name"]?.InnerText.Trim() ?? id, root["author"]?.InnerText.Trim() ?? "", modDir, ws.All(char.IsDigit) ? ws : null);
  }

  // installed mods by package ID: the local Mods folder first, then the Workshop, as the reader finds them
  public static Dictionary<string, ModInfo> Installed(GamePaths g) {
    var res = new Dictionary<string, ModInfo>();
    foreach (var root in new[] { g.ModsDir, g.WorkshopDir }.Where(Directory.Exists))
      foreach (var d in Directory.GetDirectories(root)) {
        try { if (About(d) is { } m) res.TryAdd(m.PackageId, m); } catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException) { }
      }
    return res;
  }
}
