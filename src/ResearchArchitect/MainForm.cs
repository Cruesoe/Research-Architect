using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ResearchArchitect;

sealed class MainForm : Form {
  readonly WebView2 web = new() { Dock = DockStyle.Fill };
  readonly Settings settings = Settings.Load();
  readonly Bridge bridge;

  public MainForm(string[] args) {
    bridge = new Bridge(this, settings, args.FirstOrDefault(a => a.EndsWith(ResearchTree.Project.Extension, StringComparison.OrdinalIgnoreCase)));
    Text = "Research Architect";
    MinimumSize = new Size(900, 600);
    StartPosition = FormStartPosition.Manual;
    var b = settings.Bounds;
    var area = b is { Length: 4 } ? new Rectangle(b[0], b[1], b[2], b[3]) : Rectangle.Empty;
    if (area.Width > 0 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(area))) Bounds = area;
    else { var w = Screen.PrimaryScreen.WorkingArea; Bounds = new Rectangle(w.X + w.Width / 10, w.Y + w.Height / 10, w.Width * 8 / 10, w.Height * 8 / 10); }
    if (settings.Maximized) WindowState = FormWindowState.Maximized;
    Controls.Add(web);
    Load += async (_, _) => await Start();
    FormClosing += (_, _) => SaveWindow();
  }

  public void SaveWindow() {
    settings.Maximized = WindowState == FormWindowState.Maximized;
    var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
    settings.Bounds = new[] { r.X, r.Y, r.Width, r.Height };
    settings.Save();
  }

  public void SetTitle(string mod) => Text = mod == null ? "Research Architect" : $"{mod} - Research Architect";

  async Task Start() {
    try {
      var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebData);
      await web.EnsureCoreWebView2Async(env);
    } catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException) {
      Log.Write("WebView2 failed: " + e);
      MessageBox.Show(this, "Research Architect needs Microsoft Edge WebView2, which comes with Windows 11 and up-to-date Windows 10. Install the WebView2 Runtime from Microsoft, then start the app again.",
        "Research Architect", MessageBoxButtons.OK, MessageBoxIcon.Error);
      Close(); return;
    }
    var core = web.CoreWebView2;
    core.Settings.AreDevToolsEnabled = System.Diagnostics.Debugger.IsAttached || Environment.GetEnvironmentVariable("RA_DEVTOOLS") == "1";
    core.Settings.IsStatusBarEnabled = false;
    core.Settings.AreBrowserAcceleratorKeysEnabled = false;
    core.Settings.IsZoomControlEnabled = false;
    core.SetVirtualHostNameToFolderMapping("app.local", Path.Combine(AppContext.BaseDirectory, "web"), CoreWebView2HostResourceAccessKind.Deny);
    // the page is local; links out open in the default browser
    core.NewWindowRequested += (_, e) => { e.Handled = true; Open(e.Uri); };
    core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith("https://app.local/")) { e.Cancel = true; Open(e.Uri); } };
    core.WebMessageReceived += async (_, e) => await Receive(e.TryGetWebMessageAsString());
    core.Navigate("https://app.local/index.html");
  }

  static void Open(string uri) {
    if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http"))
      System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
  }

  async Task Receive(string text) {
    JsonNode id = null;
    try {
      var msg = JsonNode.Parse(text).AsObject();
      id = msg["id"]?.DeepClone();
      var result = await bridge.Handle((string)msg["op"], msg["args"] as JsonObject ?? new JsonObject());
      Post(new JsonObject { ["id"] = id, ["ok"] = true, ["result"] = result });
    } catch (Exception e) {
      if (e is not UserError) Log.Write("Request failed: " + e);
      Post(new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = e is UserError ? e.Message : $"Something went wrong: {e.Message}. Details are in the log ({Log.File})." });
    }
  }

  public void Event(string name, JsonNode data) {
    var msg = new JsonObject { ["event"] = name, ["data"] = data };
    if (InvokeRequired) BeginInvoke(() => Post(msg)); else Post(msg);
  }

  void Post(JsonObject msg) {
    if (IsDisposed || web.CoreWebView2 == null) return;
    web.CoreWebView2.PostWebMessageAsString(msg.ToJsonString(Json.Compact));
  }
}
