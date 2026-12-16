namespace ResearchArchitect;

static class Log {
  static readonly object gate = new();
  public static string File => Path.Combine(AppPaths.Logs, $"{DateTime.Now:yyMMdd}.log");

  public static void Write(string text) {
    lock (gate) {
      try { System.IO.File.AppendAllText(File, $"{DateTime.Now:HH:mm:ss} {text}{Environment.NewLine}"); } catch (IOException) { }
    }
  }
}
