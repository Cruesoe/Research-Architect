using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ResearchTree;

public sealed record Sig(string Name, Sig[] Args = null) {
  public bool IsList => Name is "System.Collections.Generic.List`1" or "System.Collections.Generic.HashSet`1" or "[]";
}

public sealed class TypeInfo {
  public string FullName, Namespace, Name, Base, Assembly;
  public Dictionary<string, Sig> Fields = new();
  public List<(string name, Sig type, string alias)> StaticFields = new();
  public bool DefOf;
}

// Types read from assembly metadata only: no assembly is loaded and no code runs.
public sealed class TypeModel {
  // GenTypes.IgnoredNamespaceNames (1.7): short names resolve in these
  static readonly string[] Ignored = { "RimWorld", "Verse", "LudeonTK", "Verse.AI", "Verse.AI.Group", "Verse.Sound", "Verse.Grammar", "RimWorld.Planet", "RimWorld.BaseGen", "RimWorld.QuestGen", "RimWorld.SketchGen", "System" };
  public readonly Dictionary<string, TypeInfo> Types = new();
  readonly Dictionary<string, TypeInfo> shortNames = new();
  public readonly Dictionary<string, HashSet<string>> UserStrings = new();
  public readonly List<string> Unreadable = new();

  public void Add(string path) {
    try {
      using var fs = File.OpenRead(path);
      using var pe = new PEReader(fs);
      if (!pe.HasMetadata) return;
      var r = pe.GetMetadataReader();
      var asm = Path.GetFileName(path);
      var sp = new SigProvider();
      foreach (var th in r.TypeDefinitions) {
        var td = r.GetTypeDefinition(th);
        var full = SigProvider.DefName(r, th);
        if (Types.ContainsKey(full)) continue;
        var t = new TypeInfo { FullName = full, Namespace = r.GetString(td.Namespace), Name = r.GetString(td.Name), Assembly = asm };
        if (!td.BaseType.IsNil) t.Base = td.BaseType.Kind switch {
          HandleKind.TypeDefinition => SigProvider.DefName(r, (TypeDefinitionHandle)td.BaseType),
          HandleKind.TypeReference => SigProvider.RefName(r, (TypeReferenceHandle)td.BaseType),
          _ => r.GetTypeSpecification((TypeSpecificationHandle)td.BaseType).DecodeSignature(sp, null).Name };
        foreach (var ah in td.GetCustomAttributes())
          if (AttrType(r, r.GetCustomAttribute(ah)) == "RimWorld.DefOf") t.DefOf = true;
        foreach (var fh in td.GetFields()) {
          var f = r.GetFieldDefinition(fh);
          if ((f.Attributes & FieldAttributes.Literal) != 0) continue;
          var name = r.GetString(f.Name); var type = f.DecodeSignature(sp, null);
          if ((f.Attributes & FieldAttributes.Static) != 0) {
            if (!t.DefOf || (f.Attributes & FieldAttributes.Public) == 0) continue;
            string alias = null;
            foreach (var ah in f.GetCustomAttributes()) {
              var a = r.GetCustomAttribute(ah);
              if (AttrType(r, a) == "Verse.DefAliasAttribute" && a.DecodeValue(sp).FixedArguments is var args && args.Length > 0) alias = args[0].Value as string;
            }
            t.StaticFields.Add((name, type, alias));
          } else t.Fields.TryAdd(name, type);
        }
        Types[full] = t;
        if (t.Namespace == "" || Ignored.Contains(t.Namespace)) shortNames.TryAdd(t.Name, t);
      }
      var us = new HashSet<string>();
      for (var h = MetadataTokens.UserStringHandle(1); !h.IsNil; h = r.GetNextHandle(h)) us.Add(r.GetUserString(h));
      UserStrings[asm] = us;
    } catch (Exception e) when (e is BadImageFormatException or IOException or InvalidOperationException) { Unreadable.Add(path); }
  }

  static string AttrType(MetadataReader r, CustomAttribute a) => a.Constructor.Kind switch {
    HandleKind.MethodDefinition => SigProvider.DefName(r, r.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType()),
    HandleKind.MemberReference when r.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent is var p && p.Kind == HandleKind.TypeReference => SigProvider.RefName(r, (TypeReferenceHandle)p),
    _ => "" };

  // GenTypes.GetTypeInAnyAssembly: the full name, then the name in the context namespace, then in the ignored namespaces
  public TypeInfo Resolve(string name, string ns = null) {
    if (string.IsNullOrEmpty(name)) return null;
    if (Types.TryGetValue(name, out var t)) return t;
    if (!string.IsNullOrEmpty(ns) && Types.TryGetValue(ns + "." + name, out t)) return t;
    return shortNames.GetValueOrDefault(name);
  }

  readonly Dictionary<(string, string), bool> derives = new();
  public bool DerivesFrom(string type, string baseName) {
    if (type == null) return false;
    if (derives.TryGetValue((type, baseName), out var known)) return known;
    return derives[(type, baseName)] = Derives(type, baseName);
  }
  bool Derives(string type, string baseName) {
    for (int i = 0; type != null && i < 64; i++) {
      if (type == baseName) return true;
      type = Types.GetValueOrDefault(type)?.Base;
    }
    return false;
  }

  // DirectXmlToObject.GetFieldInfoForType searches the type and its bases
  readonly Dictionary<(string, string), Sig> fields = new();
  public Sig Field(string type, string name) {
    if (fields.TryGetValue((type, name), out var known)) return known;
    return fields[(type, name)] = FindField(type, name);
  }
  Sig FindField(string type, string name) {
    for (int i = 0; type != null && i < 64; i++) {
      var t = Types.GetValueOrDefault(type); if (t == null) return null;
      if (t.Fields.TryGetValue(name, out var s)) return s;
      type = t.Base;
    }
    return null;
  }

  sealed class SigProvider : ISignatureTypeProvider<Sig, object>, ICustomAttributeTypeProvider<Sig> {
    public static string DefName(MetadataReader r, TypeDefinitionHandle h) {
      var td = r.GetTypeDefinition(h); var name = r.GetString(td.Name);
      var outer = td.GetDeclaringType();
      return !outer.IsNil ? DefName(r, outer) + "+" + name : Join(r.GetString(td.Namespace), name);
    }
    public static string RefName(MetadataReader r, TypeReferenceHandle h) {
      var tr = r.GetTypeReference(h); var name = r.GetString(tr.Name);
      return tr.ResolutionScope.Kind == HandleKind.TypeReference ? RefName(r, (TypeReferenceHandle)tr.ResolutionScope) + "+" + name : Join(r.GetString(tr.Namespace), name);
    }
    static string Join(string ns, string name) => ns == "" ? name : ns + "." + name;
    public Sig GetPrimitiveType(PrimitiveTypeCode c) => new("prim:" + c);
    public Sig GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => new(DefName(r, h));
    public Sig GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => new(RefName(r, h));
    public Sig GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
    public Sig GetGenericInstantiation(Sig g, ImmutableArray<Sig> a) => new(g.Name, a.ToArray());
    public Sig GetSZArrayType(Sig e) => new("[]", new[] { e });
    public Sig GetArrayType(Sig e, ArrayShape s) => new("[,]", new[] { e });
    public Sig GetByReferenceType(Sig e) => e;
    public Sig GetPointerType(Sig e) => new("ptr");
    public Sig GetPinnedType(Sig e) => e;
    public Sig GetModifiedType(Sig m, Sig u, bool req) => u;
    public Sig GetFunctionPointerType(MethodSignature<Sig> s) => new("fnptr");
    public Sig GetGenericTypeParameter(object c, int i) => new("!" + i);
    public Sig GetGenericMethodParameter(object c, int i) => new("!!" + i);
    public Sig GetSystemType() => new("System.Type");
    public bool IsSystemType(Sig t) => t.Name == "System.Type";
    public Sig GetTypeFromSerializedName(string n) => new(n);
    public PrimitiveTypeCode GetUnderlyingEnumType(Sig t) => PrimitiveTypeCode.Int32;
  }
}
