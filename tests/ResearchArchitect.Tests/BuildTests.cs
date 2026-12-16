using System.Text.Json.Nodes;
using ResearchTree;

public sealed class BuildTests : IDisposable {
  readonly string dir = Path.Combine(Path.GetTempPath(), "RA-Tests-" + Guid.NewGuid().ToString("N"));

  public void Dispose() { try { Directory.Delete(dir, true); } catch (IOException) { } }

  string Write(string rel, string text) {
    var p = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); return p;
  }

  static string About(string id) => $"<?xml version=\"1.0\" encoding=\"utf-8\"?><ModMetaData><packageId>{id}</packageId><name>{id}</name></ModMetaData>";
  string ModDir => Path.Combine(dir, @"Game\Mods\Built");

  TreeResult Read(bool withMod, Project p) => TreeBuilder.Build(new TreeOptions {
    GameDir = Path.Combine(dir, "Game"), WorkshopDir = Path.Combine(dir, "Workshop"), SafeXml = true,
    ModIds = withMod ? new() { "ludeon.rimworld", "test.other", "test.built" } : new() { "ludeon.rimworld", "test.other" },
    SkipFiles = withMod ? null : new HashSet<string>(p.Written.Select(f => Path.Combine(ModDir, f.Replace('/', '\\'))), StringComparer.OrdinalIgnoreCase),
    Options = new() { ["refs"] = "1", ["start"] = "1", ["no-forks"] = "1", ["knowledge-cost"] = "1", ["details"] = "1", ["patched-by"] = "test.built" } });

  void Fixture() {
    Write(@"Game\Data\Core\About\About.xml", About("ludeon.rimworld"));
    Write(@"Game\Data\Core\Defs\Research.xml", """
      <Defs>
        <ResearchProjectDef><defName>Smithing</defName><label>smithing</label><baseCost>500</baseCost><techLevel>Medieval</techLevel><researchViewX>0</researchViewX><researchViewY>0</researchViewY></ResearchProjectDef>
        <ResearchProjectDef><defName>LongBlades</defName><label>long blades</label><baseCost>800</baseCost><techLevel>Medieval</techLevel><prerequisites><li>Smithing</li></prerequisites><researchViewX>1</researchViewX><researchViewY>0</researchViewY></ResearchProjectDef>
        <ResearchProjectDef><defName>Electricity</defName><label>electricity</label><baseCost>1600</baseCost><techLevel>Industrial</techLevel><researchViewX>0</researchViewX><researchViewY>1</researchViewY></ResearchProjectDef>
        <ResearchProjectDef><defName>Batteries</defName><label>batteries</label><baseCost>900</baseCost><techLevel>Industrial</techLevel><prerequisites><li>Electricity</li></prerequisites><hiddenPrerequisites><li>Smithing</li></hiddenPrerequisites><researchViewX>1</researchViewX><researchViewY>1</researchViewY></ResearchProjectDef>
        <ResearchProjectDef><defName>Generators</defName><label>generators</label><baseCost>700</baseCost><techLevel>Industrial</techLevel><prerequisites><li>Batteries</li></prerequisites><researchViewX>2</researchViewX><researchViewY>1</researchViewY></ResearchProjectDef>
      </Defs>
      """);
    Write(@"Game\Data\Core\Defs\Things.xml", """
      <Defs>
        <ThingDef Name="LampBase" Abstract="True"><category>Building</category><designationCategory>Furniture</designationCategory><researchPrerequisites><li>Electricity</li></researchPrerequisites></ThingDef>
        <ThingDef ParentName="LampBase"><defName>StandingLamp</defName><label>standing lamp</label></ThingDef>
        <ThingDef><defName>Anvil</defName><label>anvil</label><category>Building</category><designationCategory>Production</designationCategory><researchPrerequisites><li>Smithing</li></researchPrerequisites></ThingDef>
        <ThingDef><defName>Battery</defName><label>battery</label><category>Building</category><designationCategory>Power</designationCategory><researchPrerequisites><li>Batteries</li></researchPrerequisites></ThingDef>
        <ThingDef><defName>Generator</defName><label>generator</label><category>Building</category><designationCategory>Power</designationCategory><researchPrerequisites><li>Generators</li></researchPrerequisites></ThingDef>
        <ThingDef><defName>Sword</defName><label>sword</label><category>Building</category><designationCategory>Production</designationCategory><researchPrerequisites><li>LongBlades</li></researchPrerequisites></ThingDef>
      </Defs>
      """);
    Write(@"Game\Mods\Other\About\About.xml", About("test.other"));
    Write(@"Game\Mods\Other\Defs\Research.xml", """
      <Defs>
        <ResearchProjectDef><defName>Other_Gears</defName><label>gears</label><baseCost>400</baseCost><techLevel>Medieval</techLevel><prerequisites><li>Smithing</li></prerequisites><researchViewX>3</researchViewX><researchViewY>0</researchViewY></ResearchProjectDef>
        <ThingDef><defName>Gear</defName><label>gear</label><category>Building</category><designationCategory>Production</designationCategory><researchPrerequisites><li>Other_Gears</li></researchPrerequisites></ThingDef>
      </Defs>
      """);
    Write(@"Game\Mods\Built\About\About.xml", About("test.built"));
  }

  static JsonObject Edits() => JsonNode.Parse("""
    {
      "items": {
        "a": { "key": "StandingLamp", "from": "Electricity", "to": "Smithing", "label": "standing lamp" },
        "b": { "key": "Anvil", "from": "Smithing", "to": "_Start", "label": "anvil" },
        "c": { "key": "Battery", "from": "Batteries", "to": "Electricity", "label": "battery" },
        "d": { "key": "Gear", "from": "Other_Gears", "to": "RA_Forging", "label": "gear" }
      },
      "prereqs": { "LongBlades": { "d": "LongBlades", "list": ["Smithing"], "hidden": ["Electricity"] } },
      "costs": { "Smithing": { "d": "Smithing", "cost": 600 } },
      "cards": { "LongBlades": { "d": "LongBlades", "x": 2, "y": 0.5, "t": "Main" }, "Electricity": { "d": "Electricity", "x": 0, "y": 0, "t": "RA_Tab" } },
      "tech": { "LongBlades": { "d": "LongBlades", "tl": "Industrial" } },
      "text": { "Smithing": { "d": "Smithing", "label": "metalwork" } },
      "bench": {},
      "projects": {
        "Batteries": { "d": "Batteries", "deleted": true },
        "RA_Forging": { "d": "RA_Forging", "new": true, "label": "forging", "description": "Hammer things.", "cost": 300, "tl": "Medieval", "tab": "Main",
          "x": 2, "y": 1, "prereqs": ["Smithing"], "hidden": [], "building": "", "facilities": [], "onlyWith": ["test.other"] }
      },
      "tabs": { "RA_Tab": { "t": "RA_Tab", "label": "my tab", "new": true } }
    }
    """).AsObject();

  (BuildResult r, WritePlan plan) BuildOnce(Project p, JsonObject edits, Dictionary<string, string> emptied) {
    var tree = JsonNode.Parse(Read(false, p).ToJson()).AsObject();
    var input = new BuildInput { Tree = tree, Edits = edits, PackageId = "test.built" };
    input.Mods["test.other"] = ("test.other", "Other Mod");
    foreach (var (k, v) in emptied) input.Emptied[k] = v;
    var r = Generator.Build(input);
    Assert.Empty(r.Problems);
    var plan = ModWriter.Plan(ModDir, p, r);
    Assert.Empty(plan.Problems);
    ModWriter.Apply(ModDir, plan, true, p);
    return (r, plan);
  }

  [Fact]
  public void BuiltModGivesTheEditedTree() {
    Fixture();
    var p = new Project { PackageId = "test.built", Mod = "Built" };
    var emptied = new Dictionary<string, string> { ["Other_Gears"] = "RA_Forging" };
    var (r, _) = BuildOnce(p, Edits(), emptied);
    Assert.Contains("Common/Patches/Research_Core.xml", r.Files.Keys);
    Assert.Contains("Common/Mods/OtherMod/Patches/Research_OtherMod.xml", r.Files.Keys);
    Assert.Contains("Common/Mods/OtherMod/Defs/ResearchProjectDefs/Research_OtherMod.xml", r.Files.Keys);
    Assert.Contains("Common/Defs/ResearchTabDefs/Research_Core.xml", r.Files.Keys);
    Assert.Equal(new[] { "test.other" }, r.LoadAfter);

    var after = Read(true, p);
    var check = Generator.Check(r, JsonNode.Parse(after.ToJson()).AsObject());
    Assert.Empty(check);
    var gen = after.Projects["Generators"];
    Assert.Equal(new List<string> { "Electricity" }, gen["pr"]);
    Assert.Equal(new List<string> { "Smithing" }, gen["hd"]);
    Assert.False(after.Projects.ContainsKey("Other_Gears") && !after.Projects["Other_Gears"].ContainsKey("na"));

    var lf = File.ReadAllText(Path.Combine(ModDir, "LoadFolders.xml"));
    Assert.Contains("<li IfModActive=\"test.other\">Common/Mods/OtherMod</li>", lf);
    Assert.Contains("<li>test.other</li>", File.ReadAllText(Path.Combine(ModDir, "About", "About.xml")));
    Assert.Contains("ThingDef|Gear", ((Dictionary<string, List<string>>)after.Meta["patchedBy"]).Keys);
  }

  [Fact]
  public void SecondBuildIsIdenticalAndUndoRemovesFiles() {
    Fixture();
    var p = new Project { PackageId = "test.built", Mod = "Built" };
    var emptied = new Dictionary<string, string> { ["Other_Gears"] = "RA_Forging" };
    BuildOnce(p, Edits(), emptied);
    var first = Directory.GetFiles(ModDir, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
    var (_, plan) = BuildOnce(p, Edits(), emptied);
    Assert.Null(plan.LoadFolders);
    var second = Directory.GetFiles(ModDir, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
    Assert.Equal(first, second);

    BuildOnce(p, Project.Empty(), new());
    Assert.False(Directory.Exists(Path.Combine(ModDir, "Common")));
    Assert.Empty(p.Written);
    Assert.DoesNotContain("test.other", File.ReadAllText(Path.Combine(ModDir, "About", "About.xml")));
    Assert.DoesNotContain("Common/Mods", File.ReadAllText(Path.Combine(ModDir, "LoadFolders.xml")));
  }

  [Fact]
  public void KeepsTheModdersOwnFilesAndLines() {
    Fixture();
    Write(@"Game\Mods\Built\LoadFolders.xml", "<loadFolders><v1.7><li>/</li><li>Common</li><li IfModActive=\"test.other\">Mine/Other</li></v1.7></loadFolders>");
    var own = Write(@"Game\Mods\Built\Common\Patches\Research_Core.xml", "<Patch />");
    var p = new Project { PackageId = "test.built", Mod = "Built" };
    var tree = JsonNode.Parse(Read(false, p).ToJson()).AsObject();
    var r = Generator.Build(new BuildInput { Tree = tree, Edits = Edits(), PackageId = "test.built", Emptied = new() { ["Other_Gears"] = "RA_Forging" }, Mods = new() { ["test.other"] = ("test.other", "Other Mod") } });
    var plan = ModWriter.Plan(ModDir, p, r);
    Assert.Single(plan.Problems);
    File.Delete(own);
    plan = ModWriter.Plan(ModDir, p, r);
    Assert.Empty(plan.Problems);
    ModWriter.Apply(ModDir, plan, false, p);
    var lf = File.ReadAllText(Path.Combine(ModDir, "LoadFolders.xml"));
    Assert.Contains("Mine/Other", lf);
    Assert.Contains("Common/Mods/OtherMod", lf);
    Assert.DoesNotContain("test.other", File.ReadAllText(Path.Combine(ModDir, "About", "About.xml")));
  }

  [Fact]
  public void CheckFindsChangesThatDidntTakeAndLaterMods() {
    Fixture();
    Write(@"Game\Mods\Later\About\About.xml", About("test.later"));
    Write(@"Game\Mods\Later\Patches\Cost.xml", "<Patch><Operation Class=\"PatchOperationReplace\"><xpath>Defs/ResearchProjectDef[defName=\"Smithing\"]/baseCost</xpath><value><baseCost>999</baseCost></value></Operation></Patch>");
    var p = new Project { PackageId = "test.built", Mod = "Built" };
    var (r, _) = BuildOnce(p, Edits(), new() { ["Other_Gears"] = "RA_Forging" });
    var after = TreeBuilder.Build(new TreeOptions {
      GameDir = Path.Combine(dir, "Game"), WorkshopDir = Path.Combine(dir, "Workshop"), SafeXml = true,
      ModIds = new() { "ludeon.rimworld", "test.other", "test.built", "test.later" },
      Options = new() { ["refs"] = "1", ["start"] = "1", ["no-forks"] = "1", ["knowledge-cost"] = "1", ["details"] = "1", ["patched-by"] = "test.built" } });
    var check = Generator.Check(r, JsonNode.Parse(after.ToJson()).AsObject());
    Assert.Equal(new[] { "metalwork: cost not as built." }, check);
    Assert.Equal(new List<string> { "test.built", "test.later" }, ((Dictionary<string, List<string>>)after.Meta["patchedBy"])["ResearchProjectDef|Smithing"]);
  }

  [Fact]
  public void MovesWorkBetweenTribalsProjects() {
    Fixture();
    Write(@"Game\Mods\Other\Defs\Tribal.xml", """
      <Defs>
        <WorkTypeDef><defName>Growing</defName><labelShort>grow</labelShort></WorkTypeDef>
        <VFETribals.TribalResearchProjectDef><defName>Other_Farming</defName><label>farming</label><baseCost>100</baseCost><techLevel>Neolithic</techLevel><researchViewX>4</researchViewX><researchViewY>0</researchViewY>
          <unlocksWorkTypes><li>Growing</li></unlocksWorkTypes><unlocksWorkTags>Cooking, Hauling</unlocksWorkTags></VFETribals.TribalResearchProjectDef>
        <VFETribals.TribalResearchProjectDef><defName>Other_Fire</defName><label>fire</label><baseCost>100</baseCost><techLevel>Neolithic</techLevel><researchViewX>4</researchViewX><researchViewY>1</researchViewY></VFETribals.TribalResearchProjectDef>
      </Defs>
      """);
    var edits = Project.Empty();
    edits["items"]["a"] = JsonNode.Parse("""{ "key": "wk:types|Growing", "from": "Other_Farming", "to": "Other_Fire", "label": "grow" }""");
    edits["items"]["b"] = JsonNode.Parse("""{ "key": "wk:tags|Cooking", "from": "Other_Farming", "to": "Other_Fire", "label": "cooking" }""");
    var p = new Project { PackageId = "test.built", Mod = "Built" };
    var (r, _) = BuildOnce(p, edits, new());
    Assert.Equal(2, r.Counts["work unlocks moved"]);
    var after = JsonNode.Parse(Read(true, p).ToJson()).AsObject();
    Assert.Empty(Generator.Check(r, after));
    var fire = after["projects"].AsArray().First(x => (string)x["d"] == "Other_Fire");
    Assert.Equal("Growing", (string)fire["wk"]["types"][0]);
    Assert.Equal("Cooking", (string)fire["wk"]["tags"][0]);
  }

  [Fact]
  public void RefusesWhatCantBeBuilt() {
    Fixture();
    var p = new Project { PackageId = "test.built", Mod = "Built" };
    var tree = JsonNode.Parse(Read(false, p).ToJson()).AsObject();
    var r = Generator.Build(new BuildInput { Tree = tree, Edits = Edits(), PackageId = "test.built", Emptied = new() { ["Other_Gears"] = "" }, Mods = new() { ["test.other"] = ("test.other", "Other Mod") } });
    Assert.Contains(r.Problems, x => x.Contains("gears"));
    Assert.Empty(r.Files);
  }
}
