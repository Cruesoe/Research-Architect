using Velopack;

namespace ResearchArchitect;

static class Program {
  [STAThread]
  static void Main(string[] args) {
    VelopackApp.Build().Run();
    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
    Application.ThreadException += (_, e) => Fail(e.Exception);
    AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject as Exception);
    ApplicationConfiguration.Initialize();
    Log.Write($"Started {Bridge.AppVersion}");
    Application.Run(new MainForm(args));
  }

  static void Fail(Exception e) {
    Log.Write("Unhandled: " + e);
    MessageBox.Show($"Something went wrong: {e?.Message}\n\nDetails are in the log:\n{Log.File}", "Research Architect", MessageBoxButtons.OK, MessageBoxIcon.Error);
  }
}
