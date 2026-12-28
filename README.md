# Total War Modding Tool

A Windows program for making mods for Total War: WARHAMMER III.

## What it can do

- **Browse packs:** see the packs of the game, the data folder and the workshop, and open tables, loc files and texts in tabs.
- **Mod projects:** create a project or import an existing pack as one. Tables and loc files are kept as readable text files.
- **Edit tables and loc files** in a grid that checks every value, with copy and paste and one undo history for all tabs.
- **Object view:** see a row and everything that belongs to it on one page, for example a building with its effects, units and texts. You edit it as text and get suggestions while you type.
- **New objects:** create new buildings and traits with a wizard, or copy an existing object under a new key.
- **Catalog and search:** find out what can be attached to an object, and search keys and game texts in your project, your mods and the game.
- **Build and install:** turn your project into a pack and put it into the data folder of the game.
- **Playsets:** keep ordered lists of mods and projects and start the game with one of them. Your projects are checked before the start.
- **Crash report:** when the game crashes at the start with a database error, see which pack, table and row caused it.

The program is in English and German. `Readme\Changelog.txt` lists what is new in each version.

## Install

You need 64-bit Windows. .NET is included, you do not have to install it.

1. Download `TotalWarModTool-<version>-win-x64.zip` from the [release page](https://github.com/flogi1/Total-War-Modding-Tool-Release/releases).
2. Unpack it into a new folder in your user profile, for example `C:\Users\<your name>\TotalWarModTool`. Do not use `Program Files`: the program cannot update itself there.
3. Start `TotalWarModTool.exe`.

Windows may show a warning at the first start, because the program is not signed with a purchased certificate. Only continue if you downloaded it from the release page above.

The program finds the game through Steam. If it does not, choose the game folder in the settings.

## Your own texts and languages

Put your language files into `%APPDATA%\TotalWarModTool\locales`. Create the folder if it does not exist. An update never touches it.

- **Change texts:** create `en.json` or `de.json` there with only the texts you want to change, for example `{ "app.title": "My title" }`. The keys are in the files in the `locales` folder of the program. All other texts stay as they are.
- **Add a language:** create a file named after its code, for example `fr.json`. Texts that are missing appear in English.

Save the files as UTF-8 and restart the program. If a file of the chosen language is broken, the settings tell you where. Files whose name begins with `_` are ignored.

## Updates

When it starts, the program asks GitHub whether there is a new version, at most once a day. If GitHub cannot be reached, it tries again at the next start. You can switch this off under **Settings**, **General**, **Check for updates when the app starts**. **Help**, **Check for updates** always works.

The request contains the name of this program and its version, and no usage data. As with every web request, GitHub sees your IP address.

A new version is only downloaded when you click **Update now**. The program checks the signature of the download before it unpacks or replaces anything. Then it asks whether it may restart. If the new version does not start, the old one is put back and tells you why. If that fails too, a message tells you what to do.

**An update replaces the files of the program, including the folders `locales`, `profiles` and `schemas`. If you changed or added files in `profiles` or `schemas`, save them somewhere else before you update.** Other files of yours in the program folder stay. Language files of your own, also ones you changed in the program folder before, belong in the folder described under [Your own texts and languages](#your-own-texts-and-languages), which an update never touches.

The program does not update itself when it runs as administrator or when its folder is write-protected. It then offers the release page. Unpack the new version by hand into a **new, empty** folder and copy your own files over.

## If the program does not start after a crash during an update

If the computer crashes or loses power while files are being replaced, `TotalWarModTool.exe` can be missing afterwards.

1. Download the release again and unpack it into a **new, empty** folder.
2. Copy only your own files over, for example a file you added to `profiles`. Look in the old program folder and in `.update-backup` inside it. Files in `%APPDATA%\TotalWarModTool`, such as your own language files, stay where they are.
3. Start the program from the new folder. When everything works, you can delete the old one.

Do not move files from `.update-backup` back into the old folder. That mixes two versions, and later updates may be refused.

Your settings and projects are not lost. They are not in the program folder, unless you put a project there yourself.

## What it writes

| Where | What |
|---|---|
| Your project folders | The project file, the files under `pack` and the finished pack under `build`. You choose the folder when you create or import a project. |
| `data` folder of the game | The packs of your own projects, when you install them or start the game with them. The program only replaces or removes packs that it installed itself. |
| Game folder | `used_mods.txt`, the list of active mods. It is replaced each time you start the game from this program. If the file is locked, the list is written to `my_mods.txt`. |
| `%APPDATA%\TotalWarModTool` | Settings, open tabs, playsets and the list of your projects. The folder `locales` in it is only read. |
| `%LocalAppData%\TotalWarModTool` | Logs, caches, deleted project files (kept for 30 days), a small pack for the start options, downloaded updates, and backups of unsaved changes. |
| Program folder | Only during an update, and the clean-up after it. |

The packs of the game, the workshop folders and mods of others are never changed.

## Build and test

- `build.bat` builds the whole solution.
- `test.bat` runs all tests of the solution. Some of them open windows; do not click or type until they are finished.
- `run.bat` starts the app.

Some tests read the real game files. They run only when these environment variables are set in the same shell as `test.bat`; without them they are skipped:

- `TWMT_WH3_DIR`: the Total War: WARHAMMER III install folder (the one that contains `data`).
- `TWMT_RPFM_CLI`: the full path of `rpfm_cli.exe`, used by tests that compare against RPFM.

## License

MIT, see `LICENSE`. The software of others in this program is listed in `THIRD-PARTY-NOTICES.md`.
