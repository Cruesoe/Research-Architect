using System.Text.Encodings.Web;
using System.Text.Json;

namespace ResearchArchitect;

static class Json {
  public static readonly JsonSerializerOptions Options = new() {
    WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    IncludeFields = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
  public static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };

  // written beside the target, then swapped in, so a crash never leaves half a file
  public static void WriteAtomic(string path, string text) {
    var tmp = path + ".tmp";
    File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
  }
}
