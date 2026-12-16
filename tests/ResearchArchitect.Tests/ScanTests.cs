using System.Xml;
using ResearchTree;

namespace Verse {
  public class Def { public string defName; }
  public class ResearchProjectDef : Def { public List<ResearchProjectDef> prerequisites; }
  public class ThingDef : Def { public List<ResearchProjectDef> researchPrerequisites; public List<CompProperties> comps; }
  public class CompProperties { }
  public class DefAliasAttribute : Attribute { public DefAliasAttribute(string defName) { } }
}

namespace RimWorld {
  using Verse;
  public class DefOf : Attribute { }
  public class CompProperties_Upgrade : CompProperties { public ResearchProjectDef researchProject; public ThingDef other; }
  public class StartDef : Def { public Holder holder; }
  public class Holder { public List<ResearchProjectDef> projects; }
  [DefOf] public static class TestResearchDefOf { public static ResearchProjectDef Bound; [DefAlias("Aliased")] public static ResearchProjectDef Renamed; }
}

public sealed class ScanTests {
  static readonly string[] Names = { "Bound", "Aliased", "Upgrade", "Start", "Prereq", "Fuel" };

  static RefScan.Result Scan(string xml) {
    var doc = new XmlDocument(); doc.LoadXml(xml);
    return RefScan.Run(new[] { typeof(ScanTests).Assembly.Location }, doc.DocumentElement, e => new() { e }, _ => true, _ => "test.mod", new(Names));
  }

  [Fact]
  public void FindsTypedFieldsAndSkipsCoveredOnes() {
    var r = Scan("""
      <Defs>
        <ThingDef><defName>Generator</defName><label>generator</label><researchPrerequisites><li>Prereq</li></researchPrerequisites>
          <comps><li Class="CompProperties_Upgrade"><researchProject>Upgrade</researchProject><other>Fuel</other></li></comps></ThingDef>
        <RimWorld.StartDef><defName>Scenario</defName><holder><projects><li>Start</li></projects></holder></RimWorld.StartDef>
      </Defs>
      """);
    Assert.Equal(new[] { "ThingDef", "Generator", "comps/researchProject", "test.mod", "generator" }, Assert.Single(r.Other["Upgrade"]));
    Assert.Equal("holder/projects", Assert.Single(r.Other["Start"])[2]);
    Assert.False(r.Other.ContainsKey("Prereq"));
    Assert.False(r.Other.ContainsKey("Fuel"));
  }

  [Fact]
  public void DefOfFieldsAreCertainAndStringsPossible() {
    var r = Scan("<Defs />");
    Assert.True(r.Code.ContainsKey("Bound"));
    Assert.True(r.Code.ContainsKey("Aliased"));
    Assert.False(r.Code.ContainsKey("Renamed"));
    Assert.True(r.Strings.ContainsKey("Fuel"));
  }

  static string Literal() => "Fuel";
}
