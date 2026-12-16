using Microsoft.Win32;

namespace ResearchTree;

public sealed class GamePaths {
  public string SteamDir, GameDir, WorkshopDir, ModsDir, ModsConfigPath;

  public static string ConfigDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config");

  // Steam's default library only; RimWorld must be installed there.
  public static GamePaths Find() {
    var steam = OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null;
    steam = string.IsNullOrEmpty(steam) ? null : ActualCase(Path.GetFullPath(steam.Replace('/', '\\')));
    var game = steam == null ? null : Path.Combine(steam, @"steamapps\common\RimWorld");
    return new GamePaths {
      SteamDir = steam,
      GameDir = game,
      WorkshopDir = steam == null ? null : Path.Combine(steam, @"steamapps\workshop\content\294100"),
      ModsDir = game == null ? null : Path.Combine(game, "Mods"),
      ModsConfigPath = Path.Combine(ConfigDir, "ModsConfig.xml"),
    };
  }

  // Steam stores its path in lower case; this gives the folder names as they are on disk
  static string ActualCase(string path) {
    var dir = new DirectoryInfo(path);
    if (!dir.Exists || dir.Parent == null) return dir.Exists ? path.ToUpperInvariant() : path;
    var parent = ActualCase(dir.Parent.FullName);
    var name = new DirectoryInfo(parent).EnumerateDirectories(dir.Name).FirstOrDefault()?.Name ?? dir.Name;
    return Path.Combine(parent, name);
  }

  public string Problem() =>
    SteamDir == null ? "Steam isn't installed, or hasn't been run on this Windows account."
    : !File.Exists(Path.Combine(GameDir, @"Data\Core\About\About.xml")) ? $"RimWorld wasn't found in Steam's library ({GameDir})."
    : !File.Exists(ModsConfigPath) ? "RimWorld hasn't been run yet, so it has no active mod list. Start the game once, then try again."
    : null;
}
