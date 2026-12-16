using System.Text.Json.Nodes;
using ResearchTree;
using Xunit;

public class ProjectTests : IDisposable {
  readonly string dir = Path.Combine(Path.GetTempPath(), "ra-tests-" + Guid.NewGuid().ToString("N"));
  public ProjectTests() => Directory.CreateDirectory(Path.Combine(dir, "My Mod"));
  public void Dispose() => Directory.Delete(dir, true);

  Project New() => new() {
    Mod = "My Mod", ModName = "My Mod", PackageId = "me.mymod", Author = "Me", Prefix = "MM",
    ModListSource = "saved", ModListName = "Test", ModIds = new() { "ludeon.rimworld", "me.mymod" },
    Path = Project.PathFor(Path.Combine(dir, "My Mod")) };

  [Fact]
  public void RoundTrips() {
    var p = New();
    p.Set("cards", "Smithing", new JsonObject { ["d"] = "Smithing", ["x"] = 4, ["y"] = 1.4, ["t"] = "Main" });
    p.Set("items", "Smithing-7c-Longsword", new JsonObject { ["key"] = "Longsword", ["from"] = "Smithing", ["to"] = "LongBlades", ["label"] = "longsword" });
    p.Set("prereqs", "Smithing", new JsonObject { ["d"] = "Smithing", ["list"] = new JsonArray("Stonecutting"), ["hidden"] = new JsonArray() });
    p.WorkshopIds["me.other"] = "123";
    p.LastRead = new DateTime(2026, 12, 16, 10, 0, 0);
    p.Save();
    Assert.Equal(Path.Combine(dir, "My Mod.research.json"), p.Path);

    var q = Project.Load(p.Path);
    Assert.Equal(p.ToJson(), q.ToJson());
    Assert.Equal(3, q.ChangeCount);
    Assert.Equal(Path.Combine(dir, "My Mod"), q.ModDir);
    Assert.Equal("LongBlades", (string)q.Edits["items"]["Smithing-7c-Longsword"]["to"]);
    Assert.Equal(new[] { "ludeon.rimworld", "me.mymod" }, q.ModIds);

    q.Set("cards", "Smithing", null);
    Assert.Equal(2, q.ChangeCount);
  }

  [Fact]
  public void SavesTheSameBytesWhateverTheOrder() {
    var a = New(); var b = New();
    a.Set("costs", "B", new JsonObject { ["d"] = "B", ["cost"] = 2 }); a.Set("costs", "A", new JsonObject { ["d"] = "A", ["cost"] = 1 });
    b.Set("costs", "A", new JsonObject { ["d"] = "A", ["cost"] = 1 }); b.Set("costs", "B", new JsonObject { ["d"] = "B", ["cost"] = 2 });
    Assert.Equal(a.ToJson(), b.ToJson());
  }

  [Fact]
  public void RefusesNewerAndForeignFiles() {
    var path = Path.Combine(dir, "x.research.json");
    File.WriteAllText(path, "{\"version\":2,\"mod\":\"My Mod\"}");
    Assert.Contains("newer version", Assert.Throws<InvalidDataException>(() => Project.Load(path)).Message);
    File.WriteAllText(path, "{\"name\":\"something else\"}");
    Assert.Throws<InvalidDataException>(() => Project.Load(path));
  }

  [Fact]
  public void FillsMissingCollections() {
    var path = Path.Combine(dir, "My Mod.research.json");
    File.WriteAllText(path, "{\"version\":1,\"mod\":\"My Mod\",\"edits\":{\"items\":{}}}");
    var p = Project.Load(path);
    foreach (var c in Project.Collections) { Assert.IsType<JsonObject>(p.Edits[c]); Assert.IsType<JsonObject>(p.Built[c]); }
  }

  [Fact]
  public void KeepsTwentyBackups() {
    var p = New(); p.Save();
    var backups = Path.Combine(dir, "Backups");
    Directory.CreateDirectory(backups);
    for (int i = 0; i < 25; i++) File.WriteAllText(Path.Combine(backups, $"My Mod 260101-0000{i:D2}.research.json"), "{}");
    p.Backup(backups);
    var left = Directory.GetFiles(backups).Select(Path.GetFileName).ToList();
    Assert.Equal(20, left.Count);
    Assert.DoesNotContain("My Mod 260101-000005.research.json", left);
    Assert.Contains("My Mod 260101-000006.research.json", left);
  }

  [Fact]
  public void ReadsBothModListFormats() {
    var cfg = Path.Combine(dir, "ModsConfig.xml");
    File.WriteAllText(cfg, "<ModsConfigData><version>1.7</version><activeMods><li>Ludeon.RimWorld</li><li>me.mymod</li></activeMods></ModsConfigData>");
    Assert.Equal(new[] { "ludeon.rimworld", "me.mymod" }, ModLists.Read(cfg));
    var rml = Path.Combine(dir, "Test.rml");
    File.WriteAllText(rml, "<savegame><meta><gameVersion>1.7</gameVersion><modIds><li>ludeon.rimworld</li><li>me.other</li></modIds><modNames><li>Core</li><li>Other</li></modNames></meta></savegame>");
    Assert.Equal(new[] { "ludeon.rimworld", "me.other" }, ModLists.Read(rml));
    var bad = Path.Combine(dir, "bad.xml");
    File.WriteAllText(bad, "<something/>");
    Assert.Throws<InvalidDataException>(() => ModLists.Read(bad));
  }
}
