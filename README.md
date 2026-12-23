# ExileBuilder

**A modern Windows build planner for Path of Exile 1 and 2, powered by Path of Building's engine.**

[![Latest release](https://img.shields.io/github/v/release/llIcantprogramll/ExileBuilder?label=download)](https://github.com/llIcantprogramll/ExileBuilder/releases/latest)
[![Licence: MIT](https://img.shields.io/badge/licence-MIT-amber)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue)

ExileBuilder doesn't guess at Path of Exile's maths. It runs
[Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding)'s own calculation engine
(and [Path of Building (PoE2)](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) for Path of Exile 2 builds),
unmodified, so every number (DPS, life, effective hit pool, resistances, all of it) matches Path of Building exactly.
On top of that engine it puts a new, modern interface and a few things PoB doesn't do.

![The passive tree, coloured by what each passive would add to Life](docs/screenshots/tree.png)

## Download

1. Download **ExileBuilder-win-Setup.exe** from the [latest release](https://github.com/llIcantprogramll/ExileBuilder/releases/latest).
2. Run it. It installs for your Windows user with Start menu and desktop shortcuts: no administrator rights and no
   .NET needed. Windows may show "Windows protected your PC" because the installer isn't code-signed: choose
   **More info**, then **Run anyway**.
3. The first time you open a build, ExileBuilder downloads Path of Building's engine from PoB's GitHub page
   (a few hundred MB, once). The first time you open a Path of Exile 2 build, it downloads Path of Building (PoE2)
   the same way (about 500 MB, once).

ExileBuilder checks for new versions when it starts and installs them in one click (Settings > Updates).

## Features

**Builds**
- Open PoB build codes, pobb.in and pastebin links, or your saved builds. ExileBuilder uses the same builds folder and
  file format as Path of Building, so both apps see the same builds.
- Import a character from a public Path of Exile profile.
- Several tree, item, skill and config sets in one build, PoB loadouts, and notes with PoB's colours.
- Undo and redo on every page, and Share code to copy a build for PoB or pobb.in.

**Passive tree**
- Allocate with PoB's pathing; hover any passive to see exactly what it would change.
- Class, ascendancy, bloodline and level (or PoB's Auto).
- Node power: colour the tree by what each passive adds to any stat.
- Jewel radius, cluster jewel passives, and PoB's Timeless jewel seed finder with one-click socketing.

**Items**
- Your gear laid out like the in-game equipment screen, with every mod's prefix/suffix, tier and roll range
  (PoB itself doesn't show these).
- Paste any item to see what it would change in each slot it fits.
- Unique database, sorted by what each unique would do for your build.
- Craft rares and cluster jewels; anoint, enchant and corrupt items; add or remove modifiers.
- PoB's weighted trade search for any slot, opened on the trade site.

![Equipment, with affix tiers](docs/screenshots/items.png)

**Skills, config and the numbers**
- Gems and socket groups: levels, quality, supports, Full DPS.
- All of PoB's configuration options, showing only those that matter for the build.
- A stats sidebar where every number opens PoB's breakdown of how it's calculated, plus a full Calcs page.

**Path of Exile 2** (new in 1.1, being built out)
- Open PoE2 build codes, pobb.in, poe.ninja / poe2.ninja, Maxroll, pob.codes and poe2db links, or your PoE2 builds
  folder (Builds page: *Path of Exile 2*). ExileBuilder recognises a PoE2 build and switches to Path of Building (PoE2)
  by itself; a **PoE2** badge shows next to the build's name.
- Start new PoE2 builds, edit the PoE2 passive tree (all classes, ascendancies and PoE2's curved connections), gems,
  items and configuration, with the stats sidebar, breakdowns, Calcs and Compare.
- Not yet for PoE2: tree pictures (the tree is drawn plain), the Timeless jewel finder, character import, and
  PoE2-specific item and skill pages (charms, runes, supports without levels). These are planned for 1.2 and 1.3.

**Compare builds**
- Paste a guide's build next to yours: the key numbers side by side, every difference ranked by what it would do for
  *your* build (one click to adopt it), and their passive tree drawn underneath yours.

![Comparing a build with a guide](docs/screenshots/compare.png)

## How it works

```
ExileBuilder (C#, Avalonia)  --JSON lines-->  engine host process
                                              LuaJIT (PoB's own runtime)
                                                engine/bridge.lua
                                                  Path of Building's calculation code and game data, unmodified
```

`engine/bridge.lua` starts Path of Building without its window and answers requests ("load this build",
"allocate this passive", "what would this item change"). Wherever it can, it calls PoB's own functions rather than
re-implementing them. Every change is checked against PoB's unmodified test harness: PoB's sample builds plus a set
of real builds (20 during development) must match PoB on every calculated value. Path of Exile 2 builds are checked the
same way against Path of Building (PoE2), with the builds in `tests/builds-poe2` (`ExileBuilder.Spike --poe2 --regression`).

| Folder | What's in it |
| --- | --- |
| `src/ExileBuilder.App` | The app (Avalonia UI) |
| `src/ExileBuilder.Engine` | Starting and talking to the engine, build codes, character import, settings |
| `src/ExileBuilder.EngineHost` | The small program that runs PoB's engine |
| `src/ExileBuilder.Spike` | Command-line tool, including the `--regression` check |
| `engine/` | `bridge.lua`, `reference.lua` (PoB's own harness, for the regression check), `natives.lua`, and the pinned PoB versions (`pob-version.txt` for PoE1, `pob2-version.txt` for PoE2) |
| `tools/` | `ExileBuilder.Snapshot` (renders the UI to a PNG, for testing) and `release.sh` (builds the installer) |
| `tests/` | Unit tests, `tests/builds` for regression builds, and `tests/builds-poe2` for Path of Exile 2 regression builds |

## Building from source

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Git.

```powershell
git clone https://github.com/llIcantprogramll/ExileBuilder.git
cd ExileBuilder
powershell -ExecutionPolicy Bypass -File .\setup.ps1     # downloads Path of Building's engine, once

dotnet build ExileBuilder.sln
dotnet test
dotnet run --project src\ExileBuilder.Spike -- --regression   # must say every build matches
dotnet run --project src\ExileBuilder.App
```

To add your own builds to the regression check, put `.xml` files, or a `links.txt` with one build code or
pobb.in link per line, in `tests\builds`.

### Making a release

```bash
dotnet tool install -g vpk
tools/release.sh 1.0.1
```

Then create a GitHub release tagged `v1.0.1` and attach every file from `dist/release/installer`. Installed copies of
ExileBuilder offer the update the next time they start.

### Updating Path of Building

1. Change the tag in `engine/pob-version.txt` (for example `v2.70.0`).
2. Run `setup.ps1` again.
3. Run `--regression`, and only release if every build passes.

## Licence and credits

ExileBuilder is free and open source under the [MIT licence](LICENSE).

It is built on [Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding), © its
contributors, MIT licence. ExileBuilder downloads it unchanged and doesn't include it; see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Passive tree pictures come from that download, and item icons are
ExileBuilder's own.

ExileBuilder is an unofficial fan tool. It is not affiliated with or endorsed by Grinding Gear Games.
Path of Exile is a trademark of Grinding Gear Games.
