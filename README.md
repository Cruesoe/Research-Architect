# Research Architect

A Windows app for reshaping RimWorld's research tree and building the result as a mod.

It reads the mods you play with, shows their whole research tree, and lets you change it: move items between projects, rearrange cards, edit prerequisites, costs, tech levels, labels and benches, add your own projects and tabs, and delete projects. Press **Build** and it writes plain XML patches into your mod. No C#, no extra mod needed, and the game never has to run.

## Requirements

- Windows 10 or 11.
- RimWorld 1.7 bought on Steam, installed in Steam's main library, and run at least once.
- Microsoft Edge WebView2, which comes with Windows 11 and up-to-date Windows 10.

## Install

1. Download `ResearchArchitect-win-Setup.exe` from the [latest release](https://github.com/Cruesoe/Research-Architect/releases/latest).
2. Run it. It installs for your Windows account only and needs no admin rights.
3. The first time, Windows may show "Windows protected your PC", because the app isn't signed. Choose **More info**, then **Run anyway**.

Research Architect then has a Start menu and desktop shortcut. Uninstall it from Windows Settings, Apps.

When a new version is out, the app downloads it in the background and shows a bar at the top: **What's new** lists the changes, and **Update and restart** installs it and reopens your project.

## Start a project

1. Choose **New project**.
2. **Mod list:** your active mod list (as the game or RimSort last saved it), or a saved list (`.rml` or the game's exported list).
3. **Your mod:** a new mod (the app makes its folder in RimWorld's `Mods` folder with an `About.xml`), or a mod you already have.
4. **Prefix:** a short name put in front of every project you create, such as `MRM` for `MRM_Smelting`.
5. Choose **Create**. The app reads every mod on the list, which takes a minute or two for a large list, then shows the tree.

The project file, `<YourMod>.research.json`, is saved beside your mod's folder, not inside it, so it never goes up to the Workshop with your mod. Every change is saved as you make it. Keep the project file: it holds all your changes.

## Edit

- **Move a card:** drag it. Dropping on another card swaps the two. Ctrl+click selects several to move together.
- **Select a project** to see its details on the right: what it unlocks, its prerequisites, cost, tech level, label, description and bench. Tick unlocks to move them to another project, or to Start (needs no research).
- **New project…** and **Tabs…** are in the toolbar. Delete a project from its details panel.
- **Undo** and **Redo** (Ctrl+Z, Ctrl+Y) cover every change. **Changes** lists them all, and any one can be reverted.
- **Warnings** lists problems in the tree, such as prerequisite loops or two cards on one square. Those marked "must fix" stop a build.
- **Refresh** reads the mod list again after you add or remove mods. Your changes are kept.

## Build

**Build** shows how many changes aren't built yet. When pressed, it:

1. writes patches and new projects into your mod, each change only loading when the mods it touches are active;
2. updates your mod's `LoadFolders.xml` and its `About.xml` load order (for a mod you already had, it asks first);
3. reads the mods again with your mod added, and reports any change that didn't take, and any mod loading after yours that changes the same research.

It only writes its own `Research_*.xml` files under `Common`, and never changes your own files. Test the result in game as usual.

## Good to know

- **Deleting another mod's project** removes it from the game, and every reference the app can see is pointed elsewhere. A player who also has a mod you didn't have loaded, and that mod names the deleted project, will see a red "Could not resolve cross-reference" error for it.
- **"May differ"** in the details panel marks projects that mod settings or code can change, so the game may not match what you see.
- **Work types** can be moved only between VFE Tribals projects.
- Settings, logs and backups of your project files are in `%LocalAppData%\Research Architect`. If something goes wrong, the log there helps find out why.

## Licence

MIT.
