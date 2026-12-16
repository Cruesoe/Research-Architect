using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ResearchTree;

// <ModFolder>.research.json, kept beside the mod folder: the Workshop upload sends everything inside the mod folder.
public sealed class Project {
  public const int CurrentVersion = 1;
  public const string Extension = ".research.json";
  public static readonly string[] Collections = { "items", "prereqs", "costs", "cards", "tech", "text", "bench", "projects", "tabs" };

  public int Version { get; set; } = CurrentVersion;
  // the mod folder's name; the folder sits beside this file
  public string Mod { get; set; }
  public string ModName { get; set; }
  public string PackageId { get; set; }
  public string Author { get; set; }
  public string Prefix { get; set; }
  // "active" reads the game's active list at each read; "saved" keeps a copy of the list in ModIds
  public string ModListSource { get; set; } = "active";
  public string ModListName { get; set; }
  public List<string> ModIds { get; set; }
  // as last read: package IDs and, where known, their Workshop IDs
  public List<string> LastReadIds { get; set; } = new();
  public Dictionary<string, string> WorkshopIds { get; set; } = new();
  public DateTime? LastRead { get; set; }
  // each collection maps a change's id to its value, as the editor page stores them
  public JsonObject Edits { get; set; } = Empty();
  public JsonObject Built { get; set; } = Empty();
  // files the last build wrote, relative to the mod folder
  public List<string> Written { get; set; } = new();
  public DateTime? LastBuilt { get; set; }
  // the app wrote About.xml, so Build may change it without asking
  public bool OwnsAbout { get; set; }
  // LoadFolders.xml lines and About.xml loadAfter entries the app added, as "attribute|mods|folder" and package IDs
  public List<string> FolderLines { get; set; } = new();
  public List<string> LoadAfterAdded { get; set; } = new();

  [JsonIgnore] public string Path { get; set; }
  [JsonIgnore] public string ModDir => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path), Mod);

  static readonly JsonSerializerOptions options = new() {
    WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

  public static JsonObject Empty() => new(Collections.Select(c => KeyValuePair.Create(c, (JsonNode)new JsonObject())));

  public static string PathFor(string modDir) =>
    System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(modDir)), System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(modDir)) + Extension);

  public static Project Load(string path) {
    var text = File.ReadAllText(path);
    var node = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("This isn't a Research Architect project file.");
    var version = node["version"]?.GetValue<int>() ?? 0;
    if (version < 1 || node["mod"] == null) throw new InvalidDataException("This isn't a Research Architect project file.");
    if (version > CurrentVersion) throw new InvalidDataException("This project was saved by a newer version of Research Architect. Update the app, then open it again.");
    var p = node.Deserialize<Project>(options);
    p.Path = System.IO.Path.GetFullPath(path);
    foreach (var set in new[] { p.Edits ??= Empty(), p.Built ??= Empty() })
      foreach (var c in Collections) if (set[c] is not JsonObject) set[c] = new JsonObject();
    return p;
  }

  public string ToJson() {
    var node = JsonSerializer.SerializeToNode(this, options).AsObject();
    foreach (var k in new[] { "edits", "built" }) node[k] = Sorted(node[k]);
    return node.ToJsonString(options);
  }

  static JsonNode Sorted(JsonNode n) => n switch {
    JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, Sorted(p.Value)))),
    JsonArray a => new JsonArray(a.Select(Sorted).ToArray()),
    null => null,
    _ => n.DeepClone() };

  // written beside the target, then swapped in, so a crash never leaves half a file
  public void Save() {
    var tmp = Path + ".tmp";
    File.WriteAllText(tmp, ToJson(), new System.Text.UTF8Encoding(false));
    // a virus scanner or indexer can hold the file for a moment just after a save
    for (int attempt = 1; ; attempt++) {
      try { if (File.Exists(Path)) File.Replace(tmp, Path, null); else File.Move(tmp, Path); return; }
      catch (Exception e) when (attempt < 5 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100 * attempt); }
    }
  }

  public JsonNode Get(string collection, string id) =>
    Edits.TryGetPropertyValue(collection, out var c) && c is JsonObject o && o.TryGetPropertyValue(id, out var v) ? v?.DeepClone() : null;

  // one change: a null value removes it
  public void Set(string collection, string id, JsonNode value) {
    if (!Collections.Contains(collection)) throw new ArgumentException("Unknown change collection: " + collection);
    var c = Edits[collection].AsObject();
    if (value == null) c.Remove(id); else c[id] = value.DeepClone();
  }

  public int ChangeCount => Collections.Sum(c => Edits[c].AsObject().Count);

  // the last 20 copies of this project, newest kept
  public void Backup(string dir) {
    if (!File.Exists(Path)) return;
    Directory.CreateDirectory(dir);
    var name = System.IO.Path.GetFileName(Path);
    File.Copy(Path, System.IO.Path.Combine(dir, $"{name[..^Extension.Length]} {DateTime.Now:yyMMdd-HHmmss}{Extension}"), true);
    foreach (var old in new DirectoryInfo(dir).GetFiles(name[..^Extension.Length] + " *" + Extension).OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(20)) old.Delete();
  }
}
