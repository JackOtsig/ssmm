# SSMM: Slay the Spire Mod Menu

[Get it on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3852639375).

![The Control Panel](workshop/previews/2-control-panel.jpg)

A Slay the Spire 2 mod that replaces the game's modding page. It's a fork of
[Spire Mod Manager](https://github.com/jciurc/spire-mod-manager) by symphony (jciurc), used under the MIT license.

## What this fork adds

- **Control Panel:** runs things your mods offer, such as copying your unmodded progress. It's on the modding page and
  in the pause menu.
- **Mod settings:** a settings page for any mod that has one, from switches to dropdowns and searchable checklists, saved as JSON in that
  mod's own folder. Settings made with BaseLib, ModConfig, JmcModLib, KitLib or RitsuLib are there too.
- **Mod report:** copies your game version, mods and their errors, to paste when you ask for help.

The Control Panel and mod settings work with a controller.

Mod authors add settings and buttons with one class and no dependency, or point SSMM at the settings class they already
have: [docs/MOD-PAGES.md](docs/MOD-PAGES.md).

## What comes from Spire Mod Manager

Profiles you can share, categories, tags and notes, search, load order with automatic sorting, undo and redo, relaunching
in place, subscribing to a shared profile's missing mods, and recovery when a mod stops the game from starting.

Use one of the two, not both: they change the same page.

## Building and testing

You need the .NET 10 SDK and the game. [CONTRIBUTING.md](CONTRIBUTING.md) is the original's and still applies, with
`SSMM` as the mod id. The source folder and namespace keep the original name so its updates can be merged.

- `dotnet run build.cs --no-install` builds into `out/`. Without `--no-install` it copies into the game's `mods` folder.
- `dotnet run tools/dev.cs test --window` runs the tests in a separate copy of the game with its own saves.
- `bash tools/workspace.sh` makes the Workshop upload in `workshop/`.

## License

MIT, see [LICENSE](LICENSE).
