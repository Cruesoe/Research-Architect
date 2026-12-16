using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using ResearchTree;

namespace ResearchArchitect;

// Requests from the editor page, { id, op, args }, each answered with { id, ok, result | error }; events go out as { event, data }.
sealed class Bridge {
  readonly MainForm form;
  readonly Settings settings;
  Project project;
  bool reading;
  DateTime lastBackup;

  public Bridge(MainForm form, Settings settings, string startPath) {
    this.form = form; this.settings = settings; StartPath = startPath;
  }

  public string StartPath { get; private set; }
  public Project Current => project;

  public async Task<JsonNode> Handle(string op, JsonObject a) {
    switch (op) {
      case "env": return Env();
      case "settings":
        if (a["panelWidth"] is JsonValue w) settings.PanelWidth = (int)w.GetValue<double>();
        if (a["panelHidden"] is JsonValue h) settings.PanelHidden = h.GetValue<bool>();
        settings.Save(); return null;
      case "pickModList": return PickModList();
      case "pickModFolder": return PickModFolder();
      case "pickProject": return PickProject();
      case "create": return Create(a);
      case "open": return Open((string)a["path"]);
      case "close": project = null; form.SetTitle(null); return null;
      case "read": return await Read();
      case "apply":
        if (project == null) throw new UserError("No project is open.");
        var undo = new List<(string, string, JsonNode)>();
        try {
          foreach (var c in a["changes"].AsArray()) {
            string coll = (string)c["coll"], id = (string)c["id"];
            undo.Add((coll, id, project.Get(coll, id)));
            project.Set(coll, id, c["value"]);
          }
          Save();
        } catch {
          for (int i = undo.Count - 1; i >= 0; i--) project.Set(undo[i].Item1, undo[i].Item2, undo[i].Item3);
          throw;
        }
        return null;
      case "openLog": System.Diagnostics.Process.Start("explorer.exe", AppPaths.Logs); return null;
      default: throw new UserError("Unknown request: " + op);
    }
  }

  JsonNode Env() {
    var g = GamePaths.Find();
    var problem = g.Problem();
    int workshop = 0, active = 0;
    if (problem == null) {
      workshop = Directory.Exists(g.WorkshopDir) ? Directory.GetDirectories(g.WorkshopDir).Length : 0;
      try { active = ModLists.Read(g.ModsConfigPath).Count; } catch (Exception e) when (e is XmlException or IOException or InvalidDataException) { problem = "The game's active mod list couldn't be read: " + e.Message; }
    }
    var start = StartPath; StartPath = null;
    return JsonSerializer.SerializeToNode(new {
      version = AppVersion, problem, gameDir = g.GameDir, modsDir = g.ModsDir, workshop, active, start,
      recent = settings.Recent.Select(p => new { path = p, name = Path.GetFileName(p)[..^Project.Extension.Length], exists = File.Exists(p) }),
      settings = new { settings.PanelWidth, settings.PanelHidden } }, Json.Compact);
  }

  // the YYMMDD release version, set with -p:InformationalVersion at publish; a local build keeps 0.0.0
  public static string AppVersion => typeof(Bridge).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).FirstOrDefault() is System.Reflection.AssemblyInformationalVersionAttribute a && a.InformationalVersion != "0.0.0" ? a.InformationalVersion : "development build";

  JsonNode PickModList() {
    using var dlg = new OpenFileDialog { Title = "Choose a saved mod list", Filter = "Mod lists (*.rml; *.xml)|*.rml;*.xml|All files|*.*" };
    var lists = Path.Combine(Path.GetDirectoryName(GamePaths.ConfigDir), "ModLists");
    if (Directory.Exists(lists)) dlg.InitialDirectory = lists;
    if (dlg.ShowDialog(form) != DialogResult.OK) return null;
    var ids = ModLists.Read(dlg.FileName);
    return JsonSerializer.SerializeToNode(new { path = dlg.FileName, name = Path.GetFileNameWithoutExtension(dlg.FileName), count = ids.Count }, Json.Compact);
  }

  JsonNode PickModFolder() {
    using var dlg = new FolderBrowserDialog { Description = "Choose your mod's folder (the one holding About\\About.xml)", UseDescriptionForTitle = true };
    var g = GamePaths.Find();
    if (Directory.Exists(g.ModsDir)) dlg.InitialDirectory = g.ModsDir;
    if (dlg.ShowDialog(form) != DialogResult.OK) return null;
    var m = ModLists.About(dlg.SelectedPath) ?? throw new UserError("That folder has no About\\About.xml with a package ID, so it isn't a mod folder.");
    return JsonSerializer.SerializeToNode(new { dir = m.Dir, packageId = m.PackageId, name = m.Name, author = m.Author }, Json.Compact);
  }

  JsonNode PickProject() {
    using var dlg = new OpenFileDialog { Title = "Open a Research Architect project", Filter = "Research Architect projects (*.research.json)|*.research.json" };
    var g = GamePaths.Find();
    if (Directory.Exists(g.ModsDir)) dlg.InitialDirectory = g.ModsDir;
    return dlg.ShowDialog(form) == DialogResult.OK ? Open(dlg.FileName) : null;
  }

  JsonNode Create(JsonObject a) {
    var g = GamePaths.Find();
    if (g.Problem() is { } problem) throw new UserError(problem);
    var p = new Project();
    var list = a["list"]?.AsObject();
    if ((string)list?["source"] == "saved") {
      var file = (string)list["path"];
      p.ModListSource = "saved"; p.ModListName = Path.GetFileNameWithoutExtension(file); p.ModIds = ModLists.Read(file);
    }
    var mod = a["mod"].AsObject();
    string dir;
    if ((string)mod["kind"] == "existing") {
      var m = ModLists.About((string)mod["dir"]) ?? throw new UserError("That folder has no About\\About.xml with a package ID.");
      dir = m.Dir; p.ModName = m.Name; p.PackageId = m.PackageId; p.Author = m.Author;
    } else {
      p.ModName = ((string)mod["name"] ?? "").Trim(); p.PackageId = ((string)mod["packageId"] ?? "").Trim().ToLowerInvariant(); p.Author = ((string)mod["author"] ?? "").Trim();
      if (p.ModName == "") throw new UserError("Give your mod a name.");
      if (!ModLists.PackageIdFormat.IsMatch(p.PackageId)) throw new UserError("A package ID is letters and numbers in at least two parts joined by dots, such as yourname.modname, at most 60 characters.");
      var folder = string.Concat(p.ModName.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
      if (folder == "") throw new UserError("Give your mod a name that can be a folder name.");
      dir = Path.Combine(g.ModsDir, folder);
      if (Directory.Exists(dir)) throw new UserError($"A folder named \"{folder}\" is already in the Mods folder. Pick \"A mod I already have\" to build into it, or choose another name.");
      if (ModLists.Installed(g).TryGetValue(p.PackageId, out var taken)) throw new UserError($"The package ID {p.PackageId} is already used by {taken.Name}.");
    }
    p.Prefix = ((string)a["prefix"] ?? "").Trim();
    if (p.Prefix == "" || !ModLists.DefNameFormat.IsMatch(p.Prefix)) throw new UserError("The prefix can hold only letters, numbers, - and _.");
    p.Mod = Path.GetFileName(dir);
    p.Path = Project.PathFor(dir);
    if (File.Exists(p.Path)) throw new UserError($"There's already a project for this mod ({Path.GetFileName(p.Path)}). Open it instead.");
    if ((string)mod["kind"] != "existing") WriteAbout(dir, p);
    p.Save();
    Log.Write($"Created project {p.Path}");
    return Opened(p);
  }

  static void WriteAbout(string dir, Project p) {
    Directory.CreateDirectory(Path.Combine(dir, "About"));
    using var w = XmlWriter.Create(Path.Combine(dir, "About", "About.xml"), new XmlWriterSettings { Indent = true, IndentChars = "  ", Encoding = new System.Text.UTF8Encoding(false) });
    w.WriteStartElement("ModMetaData");
    w.WriteElementString("name", p.ModName);
    w.WriteElementString("author", p.Author == "" ? "Unknown" : p.Author);
    w.WriteElementString("packageId", p.PackageId);
    w.WriteStartElement("supportedVersions"); w.WriteElementString("li", "1.7"); w.WriteEndElement();
    w.WriteElementString("description", "");
    w.WriteEndElement();
  }

  JsonNode Open(string path) {
    if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new UserError("That project file isn't there any more.");
    Project p;
    try { p = Project.Load(path); }
    catch (JsonException e) { throw new UserError("That project file couldn't be read: " + e.Message + ". Earlier copies are in " + AppPaths.Backups + "."); }
    catch (InvalidDataException e) { throw new UserError(e.Message); }
    if (!Directory.Exists(p.ModDir)) throw new UserError($"The mod folder \"{p.Mod}\" should be beside the project file, in {Path.GetDirectoryName(p.Path)}. Move them back together, then open it again.");
    p.Backup(AppPaths.Backups); lastBackup = DateTime.Now;
    return Opened(p);
  }

  JsonNode Opened(Project p) {
    project = p;
    settings.AddRecent(p.Path);
    form.SetTitle(p.ModName);
    Log.Write($"Opened {p.Path}");
    return JsonSerializer.SerializeToNode(new {
      path = p.Path, modName = p.ModName, packageId = p.PackageId, prefix = p.Prefix, modDir = p.ModDir,
      list = p.ModListSource == "saved" ? p.ModListName : null, lastRead = p.LastRead, lastBuilt = p.LastBuilt,
      edits = p.Edits, built = p.Built }, Json.Compact);
  }

  void Save() {
    try {
      if ((DateTime.Now - lastBackup).TotalMinutes >= 5) { project.Backup(AppPaths.Backups); lastBackup = DateTime.Now; }
      project.Save();
    } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Save failed: " + e.Message); throw new UserError("The project couldn't be saved: " + e.Message); }
  }

  async Task<JsonNode> Read() {
    if (project == null) throw new UserError("No project is open.");
    if (reading) throw new UserError("The mods are already being read.");
    var g = GamePaths.Find();
    if (g.Problem() is { } problem) throw new UserError(problem);
    reading = true;
    var p = project;
    try {
      var started = DateTime.Now;
      var (json, ids, missing, workshop, installed) = await Task.Run(() => {
        var r = TreeBuilder.Build(new TreeOptions {
          GameDir = g.GameDir, WorkshopDir = g.WorkshopDir, ModsConfigPath = g.ModsConfigPath, SafeXml = true,
          ModIds = p.ModListSource == "saved" ? p.ModIds : null,
          SkipFiles = new HashSet<string>(p.Written.Select(f => Path.GetFullPath(Path.Combine(p.ModDir, f))), StringComparer.OrdinalIgnoreCase),
          Options = new() { ["refs"] = "1", ["start"] = "1", ["no-forks"] = "1", ["scan"] = "1", ["knowledge-cost"] = "1", ["details"] = "1" },
          Log = line => { Log.Write(line); form.Event("progress", JsonValue.Create(line)); } });
        var ids = ((List<string>)r.Meta["packages"]).ToList();
        var installed = ModLists.Installed(g);
        var ws = ids.Where(i => installed.TryGetValue(i, out var m) && m.WorkshopId != null).ToDictionary(i => i, i => installed[i].WorkshopId);
        return (r.ToJson(), ids, (List<string>)r.Meta["missing"], ws, installed);
      });
      var before = p.LastReadIds ?? new();
      var added = p.LastRead == null ? new List<string>() : ids.Except(before).ToList();
      var removed = p.LastRead == null ? new List<string>() : before.Except(ids).ToList();
      foreach (var (k, v) in workshop) p.WorkshopIds[k] = v;
      p.LastReadIds = ids; p.LastRead = started;
      if (project == p) Save();
      Log.Write($"Read {ids.Count} mods in {(DateTime.Now - started).TotalSeconds:F0}s; {added.Count} added, {removed.Count} removed, {missing.Count} missing");
      var res = new JsonObject {
        ["tree"] = json, ["lastRead"] = started.ToString("o"),
        ["added"] = Named(added, p, installed), ["removed"] = Named(removed, p, installed), ["missing"] = Named(missing, p, installed),
        ["mods"] = Named(ids.Except(missing).ToList(), p, installed) };
      return res;
    } finally { reading = false; }
  }

  // package IDs with their names where installed, and Workshop IDs where known
  static JsonArray Named(List<string> ids, Project p, Dictionary<string, ModLists.ModInfo> installed) {
    return new JsonArray(ids.Select(i => (JsonNode)new JsonObject {
      ["id"] = i, ["name"] = installed.TryGetValue(i, out var m) ? m.Name : null, ["workshop"] = p.WorkshopIds.GetValueOrDefault(i) }).ToArray());
  }
}

sealed class UserError(string message) : Exception(message);
