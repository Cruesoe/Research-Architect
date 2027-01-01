using ResearchTree;

public sealed class ReaderTests : IDisposable {
  readonly string dir = Path.Combine(Path.GetTempPath(), "RA-Tests-" + Guid.NewGuid().ToString("N"));

  public void Dispose() { try { Directory.Delete(dir, true); } catch (IOException) { } }

  string Write(string rel, string text) {
    var p = Path.Combine(dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); return p;
  }

  static string About(string id) => $"<?xml version=\"1.0\" encoding=\"utf-8\"?><ModMetaData><packageId>{id}</packageId><name>{id}</name></ModMetaData>";

  TreeResult Read(Dictionary<string, string> opts = null, HashSet<string> skip = null, string mod = "test.mod") {
    Write(@"Game\Data\Core\About\About.xml", About("ludeon.rimworld"));
    Write(@"Config\ModsConfig.xml", $"<ModsConfigData><activeMods><li>ludeon.rimworld</li><li>{mod}</li></activeMods></ModsConfigData>");
    return TreeBuilder.Build(new TreeOptions {
      GameDir = Path.Combine(dir, "Game"), WorkshopDir = Path.Combine(dir, "Workshop"), ModsConfigPath = Path.Combine(dir, @"Config\ModsConfig.xml"),
      Options = opts ?? new(), SafeXml = true, SkipFiles = skip });
  }

  [Fact]
  public void ReadsProjectsAndAppliesPatches() {
    Write(@"Game\Data\Core\Defs\Research.xml", "<Defs><ResearchProjectDef><defName>Smithing</defName><label>smithing</label><baseCost>500</baseCost><techLevel>Medieval</techLevel></ResearchProjectDef></Defs>");
    Write(@"Game\Mods\Test\About\About.xml", About("test.mod"));
    Write(@"Game\Mods\Test\Patches\Cost.xml", "<Patch><Operation Class=\"PatchOperationReplace\"><xpath>Defs/ResearchProjectDef[defName=\"Smithing\"]/baseCost</xpath><value><baseCost>800</baseCost></value></Operation></Patch>");
    var p = Read().Projects["Smithing"];
    Assert.Equal("smithing", p["l"]);
    Assert.Equal("800", p["c"]);
  }

  [Fact]
  public void KnowledgeCostOnlyWithOption() {
    Write(@"Game\Data\Core\Defs\Research.xml", "<Defs><ResearchProjectDef><defName>Study</defName><knowledgeCost>12</knowledgeCost></ResearchProjectDef></Defs>");
    Write(@"Game\Mods\Test\About\About.xml", About("test.mod"));
    Assert.Equal("", Read().Projects["Study"]["c"]);
    Assert.Equal("12", Read(new() { ["knowledge-cost"] = "1" }).Projects["Study"]["c"]);
  }

  const string Guns = """
    <Defs>
      <ResearchProjectDef><defName>Old</defName></ResearchProjectDef><ResearchProjectDef><defName>New</defName></ResearchProjectDef><ResearchProjectDef><defName>On</defName></ResearchProjectDef><ResearchProjectDef><defName>Off</defName></ResearchProjectDef>
      <ThingDef><defName>Rifle</defName><label>rifle</label><costList><Steel>60</Steel></costList>
        <statBases><AccuracyLong>0.9</AccuracyLong><Mass>3</Mass><MarketValue>200</MarketValue></statBases>
        <verbs><li><verbClass>Verb_Shoot</verbClass><range>20</range></li></verbs>
        <recipeMaker><researchPrerequisite>Old</researchPrerequisite></recipeMaker></ThingDef>
      <ThingDef><defName>Bow</defName><label>bow</label></ThingDef>
    </Defs>
    """;

  const string GunPatches = """
    <Patch>
      <Operation Class="CombatExtended.PatchOperationMakeGunCECompatible"><defName>Rifle</defName>
        <statBases><!-- heavier --><Mass>4</Mass></statBases><costList><WoodLog>5</WoodLog></costList>
        <Properties><verbClass>CombatExtended.Verb_ShootCE</verbClass><range>55</range></Properties>
        <AmmoUser><magazineSize>5</magazineSize></AmmoUser><researchPrerequisite>New</researchPrerequisite></Operation>
      <Operation Class="CombatExtended.PatchOperationMakeGunCECompatible"><defName>Bow</defName><researchPrerequisite>New</researchPrerequisite></Operation>
      <Operation Class="CombatExtended.PatchOperationSettingsConditional"><settingName>realWeaponNames</settingName>
        <match Class="PatchOperationAdd"><xpath>Defs/ResearchProjectDef[defName="On"]</xpath><value><label>match</label></value></match>
        <nomatch Class="PatchOperationAdd"><xpath>Defs/ResearchProjectDef[defName="On"]</xpath><value><label>nomatch</label></value></nomatch></Operation>
      <Operation Class="CombatExtended.PatchOperationSettingsConditional"><settingName>genericAmmo</settingName>
        <match Class="PatchOperationAdd"><xpath>Defs/ResearchProjectDef[defName="Off"]</xpath><value><label>match</label></value></match>
        <nomatch Class="PatchOperationAdd"><xpath>Defs/ResearchProjectDef[defName="Off"]</xpath><value><label>nomatch</label></value></nomatch></Operation>
    </Patch>
    """;

  [Fact]
  public void AppliesCombatExtendedPatches() {
    Write(@"Game\Data\Core\Defs\Guns.xml", Guns);
    Write(@"Game\Mods\Test\About\About.xml", About("ceteam.combatextended"));
    Write(@"Game\Mods\Test\Patches\Guns.xml", GunPatches);
    var r = Read(mod: "ceteam.combatextended");
    Assert.Equal("match", r.Projects["On"]["l"]);
    Assert.Equal("nomatch", r.Projects["Off"]["l"]);
    string At(string xpath) => r.Doc.SelectSingleNode("Defs/ThingDef[defName='Rifle']/" + xpath)?.InnerText;
    Assert.Equal("New", At("recipeMaker/researchPrerequisite"));
    Assert.Equal("New", r.Doc.SelectSingleNode("Defs/ThingDef[defName='Bow']/recipeMaker/researchPrerequisite")?.InnerText);
    Assert.Equal("5", At("costList")); Assert.Null(At("costList/Steel"));
    Assert.Equal("4", At("statBases/Mass")); Assert.Equal("200", At("statBases/MarketValue")); Assert.Null(At("statBases/AccuracyLong"));
    Assert.Equal("55", At("verbs/li[@Class='CombatExtended.VerbPropertiesCE']/range")); Assert.Null(At("verbs/li[verbClass='Verb_Shoot']"));
    Assert.Equal("5", At("comps/li[@Class='CombatExtended.CompProperties_AmmoUser']/magazineSize"));
  }

  [Fact]
  public void CombatExtendedPatchesNeedCombatExtended() {
    Write(@"Game\Data\Core\Defs\Guns.xml", Guns);
    Write(@"Game\Mods\Test\About\About.xml", About("test.mod"));
    Write(@"Game\Mods\Test\Patches\Guns.xml", GunPatches);
    var r = Read();
    Assert.Equal("Old", r.Doc.SelectSingleNode("Defs/ThingDef[defName='Rifle']/recipeMaker/researchPrerequisite")?.InnerText);
    Assert.NotEqual("match", r.Projects["On"]["l"]);
    Assert.NotEqual("nomatch", r.Projects["Off"]["l"]);
  }

  [Fact]
  public void SkippedFilesAreNotRead() {
    Write(@"Game\Mods\Test\About\About.xml", About("test.mod"));
    var own = Write(@"Game\Mods\Test\Defs\Mine.xml", "<Defs><ResearchProjectDef><defName>Mine</defName><baseCost>10</baseCost></ResearchProjectDef></Defs>");
    var built = Write(@"Game\Mods\Test\Defs\Built.xml", "<Defs><ResearchProjectDef><defName>Built</defName><baseCost>10</baseCost></ResearchProjectDef></Defs>");
    var r = Read(skip: new(StringComparer.OrdinalIgnoreCase) { built });
    Assert.True(r.Projects.ContainsKey("Mine"));
    Assert.False(r.Projects.ContainsKey("Built"));
  }

  [Fact]
  public void DetailsOnlyWithOption() {
    Write(@"Game\Data\Core\Defs\Things.xml", """
      <Defs>
        <ThingDef><defName>HiTechResearchBench</defName><label>hi-tech research bench</label><thingClass>Building_ResearchBench</thingClass>
          <comps><li Class="CompProperties_AffectedByFacilities"><linkableFacilities><li>MultiAnalyzer</li></linkableFacilities></li></comps></ThingDef>
        <ThingDef><defName>MultiAnalyzer</defName><label>multi-analyzer</label></ThingDef>
        <WorkTypeDef><defName>Growing</defName><labelShort>grow</labelShort></WorkTypeDef>
      </Defs>
      """);
    Write(@"Game\Data\Core\Defs\Research.xml", """
      <Defs>
        <ResearchProjectDef><defName>Fabrication</defName><requiredResearchBuilding>HiTechResearchBench</requiredResearchBuilding>
          <requiredResearchFacilities><li>MultiAnalyzer</li></requiredResearchFacilities><requireGravEngineInspected>true</requireGravEngineInspected>
          <hideWhen><turretsDisabled>true</turretsDisabled></hideWhen><customUnlockTexts><li>Lets you do more.</li></customUnlockTexts></ResearchProjectDef>
        <VFETribals.TribalResearchProjectDef><defName>Farming</defName><unlocksWorkTypes><li>Growing</li></unlocksWorkTypes>
          <unlocksWorkTags>PlantWork, Mining</unlocksWorkTags></VFETribals.TribalResearchProjectDef>
      </Defs>
      """);
    Write(@"Game\Mods\Test\About\About.xml", About("test.mod"));
    Assert.False(Read().Projects["Fabrication"].ContainsKey("rb"));
    var r = Read(new() { ["details"] = "1" });
    var f = r.Projects["Fabrication"];
    Assert.Equal("HiTechResearchBench", f["rb"]);
    Assert.Equal(new[] { "MultiAnalyzer" }, (List<string>)f["rf"]);
    Assert.Equal(new[] { "grav", "hideWhen" }, (List<string>)f["sp"]);
    Assert.Equal(new[] { "Lets you do more." }, (List<string>)((Dictionary<string, object>)f["ro"])["unlockTexts"]);
    var wk = (Dictionary<string, object>)r.Projects["Farming"]["wk"];
    Assert.Equal(new[] { "Growing" }, (List<string>)wk["types"]);
    Assert.Equal(new[] { "PlantWork", "Mining" }, (List<string>)wk["tags"]);
    var bench = (Dictionary<string, object>)((Dictionary<string, object>)r.Meta["benches"])["HiTechResearchBench"];
    Assert.Equal("hi-tech research bench", bench["l"]);
    Assert.Equal(new[] { "MultiAnalyzer" }, (List<string>)bench["f"]);
    Assert.Equal("multi-analyzer", ((Dictionary<string, object>)r.Meta["facilities"])["MultiAnalyzer"]);
    Assert.Equal("grow", ((Dictionary<string, object>)r.Meta["work"])["Growing"]);
  }

  [Fact]
  public void DtdIsIgnored() {
    Write(@"Game\Mods\Test\About\About.xml", About("test.mod"));
    Write(@"Game\Mods\Test\Defs\Dtd.xml", "<?xml version=\"1.0\"?><!DOCTYPE Defs [<!ENTITY x \"expanded\">]><Defs><ResearchProjectDef><defName>Plain</defName><label>plain</label></ResearchProjectDef></Defs>");
    Assert.Equal("plain", Read().Projects["Plain"]["l"]);
  }
}
