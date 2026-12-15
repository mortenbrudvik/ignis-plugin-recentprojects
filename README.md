# Recent Projects

An [Ignis](https://brudvik.com/ignis) plugin (`ignis.recentprojects`) that lists the folders and solutions you opened lately in VS Code, Visual Studio and JetBrains IDEs, and opens one in its editor. It needs Ignis 2.2.0 or later.

## Using it

Type `proj` in Ignis. The list shows the 20 newest projects. Add words after `proj` to narrow it: a project is shown only if its name or path contains every word (case does not matter), up to 50 rows, newest first.

```
proj                 the 20 most recent
proj ignis           folders and solutions with "ignis" in the name or path
proj code api        "code" and "api" both somewhere in the name or path
```

A row shows the folder or solution name (for JetBrains, the project's display name when it has one), and under it the editor and the path, for example `Rider · C:\code\app\app.sln`. The same folder in two editors is two rows, one for each editor, because Enter opens that editor.

| Key | Action |
| --- | --- |
| Enter | Open the project in its editor ("Open in VS Code", "Open in Rider" and so on) |
| Alt+O | Show the folder in Explorer (for a solution file, the folder it is in) |
| Alt+C | Copy the path |

When Ignis cannot find the editor's program, Enter shows the folder in Explorer instead ("Open folder"). Visual Studio solutions are opened with the program Windows has chosen for them.

Only projects that still exist on this PC are shown. Remote ones (SSH, WSL, dev containers, virtual file systems) and anything on a network path (`\\server\share`, `\\wsl$`, `\\wsl.localhost`) are skipped without being touched, so nothing waits for a share or wakes WSL. Of the single files VS Code lists, only `.code-workspace` files are shown.

## Where the lists come from

Nothing is written, and an editor that is not installed simply gives no rows.

| Editor | What is read | Start the editor with |
| --- | --- | --- |
| VS Code, VS Code Insiders, Cursor | `%APPDATA%\Code\User\globalStorage\state.vscdb` (the `history.recentlyOpenedPathsList` row; `Code - Insiders` and `Cursor` in place of `Code`), or `storage.json` of older versions | `Code.exe` in `%LOCALAPPDATA%\Programs\Microsoft VS Code` or `%ProgramFiles%\Microsoft VS Code` (and the same for Insiders and `cursor\Cursor.exe`) |
| Visual Studio 2019 and later | `%LOCALAPPDATA%\Microsoft\VisualStudio\<version>.0_<id>\ApplicationPrivateSettings.xml`, the `CodeContainers.Offline` list (experimental `...Exp` instances are not read) | `devenv.exe` under `%ProgramFiles%\Microsoft Visual Studio\<year>\<edition>\Common7\IDE` (the newest); without it a solution opens with the program Windows has for `.sln` files ("Open solution") and a folder in Explorer |
| JetBrains IDEs (IntelliJ IDEA, PyCharm, WebStorm, Rider, CLion, GoLand, DataGrip, DataSpell, PhpStorm, RubyMine, RustRover, Aqua) | `%APPDATA%\JetBrains\<Product><version>\options\recentProjects.xml` and `recentSolutions.xml`, the newest version of each product | The product's `bin\<name>64.exe` found in `%ProgramFiles%\JetBrains\*`, `%LOCALAPPDATA%\Programs\*` or the Toolbox's `apps` folder (the newest build) |

How "newest" is decided: Visual Studio and JetBrains write a time for each project. VS Code writes only the order, so its time for a folder is the last write of that folder's `state.vscdb` in `User\workspaceStorage` (else of its storage folder). A VS Code entry with no such folder is placed after all the others of VS Code, one minute apart in the list's order, never newer than a real time.

The lists are read when you search and kept for 30 seconds, so typing does not read the files again at every key. A file that is damaged or locked is skipped and logged once in the plugin's log, as `Skipped <what>: <kind of error>` (for example `Skipped Rider2025.3\options\recentSolutions.xml: XmlException`; for VS Code, `Skipped VS Code's recent list: IOException`). The line never holds a path from inside a file or any of its content. The other editors still answer.

VS Code's database is opened read-only through the SQLite that ships with Windows (`winsqlite3.dll`), so it works while VS Code is running and nothing extra comes with the plugin.

## Permissions

- `launch`: to start the editor's program with the project's path (Enter). Showing a folder in Explorer and copying a path need no permission.

## What it reads or changes on the PC

It reads the editors' recent lists named above, and looks for the editors' programs in the folders named above. It changes nothing, keeps no data of its own and uses no network.

## Limits

- Programs are found in their usual places only. A JetBrains IDE or VS Code installed somewhere else is shown with "Open folder" instead of "Open in ...".
- Only `devenv.exe` under `%ProgramFiles%` is looked for (not `Program Files (x86)`, where Visual Studio 2019 lives).
- Only Visual Studio 2019 and later, and the VS Code family, are read (Visual Studio Code builds that keep the list somewhere other than the files above show nothing).

## Building

The plugin is built with the Ignis Plugin SDK (`Ignis.Plugins.Sdk` 1.1.0) as a Native AOT executable.

```
dotnet build
dotnet test tests/Ignis.Plugin.RecentProjects.Tests
dotnet publish -c Release
```

The tests write sample files in the formats above into a temporary folder; they never read your real editor data or start an editor.
