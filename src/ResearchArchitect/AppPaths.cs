namespace ResearchArchitect;

static class AppPaths {
  public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Research Architect");
  public static string WebData => Dir("WebView");
  public static string Backups => Dir("Backups");
  public static string Logs => Dir("Logs");
  public static string Settings => Path.Combine(Dir(""), "settings.json");

  static string Dir(string sub) { var d = Path.Combine(Data, sub); Directory.CreateDirectory(d); return d; }
}
