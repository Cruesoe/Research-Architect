using System.Text.Json;

namespace ResearchArchitect;

sealed class Settings {
  // x, y, width, height of the window when not maximised
  public int[] Bounds;
  public bool Maximized = true;
  public int PanelWidth = 460;
  public bool PanelHidden;
  public List<string> Recent = new();

  public static Settings Load() {
    try { if (File.Exists(AppPaths.Settings)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.Settings), Json.Options) ?? new(); }
    catch (Exception e) when (e is JsonException or IOException) { Log.Write("Settings unreadable, using defaults: " + e.Message); }
    return new();
  }

  public void Save() {
    try { Json.WriteAtomic(AppPaths.Settings, JsonSerializer.Serialize(this, Json.Options)); }
    catch (IOException e) { Log.Write("Settings not saved: " + e.Message); }
  }

  public void AddRecent(string path) {
    Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
    Recent.Insert(0, path);
    if (Recent.Count > 10) Recent.RemoveRange(10, Recent.Count - 10);
    Save();
  }
}
