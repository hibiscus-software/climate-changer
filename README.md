# Climate Changer

A Vintage Story 1.22.7 code mod.

## Requirements
- .NET 10 SDK (Vintage Story 1.22 runs on .NET 10)
- Vintage Story 1.22.7. The project defaults to `C:\Vintage Story\1.22.3\Vintagestory`;
  set the `VINTAGE_STORY` environment variable to use a different install.

## Build
- `dotnet build` builds into `ClimateChanger/bin/Debug/Mods/climatechanger/`.
- `dotnet build -c Release` also writes `Releases/climatechanger_<version>.zip`.

## Run / debug
`ClimateChanger/Properties/launchSettings.json` has **Client** and **Server** profiles that start the game with
`--addModPath` pointing at the build output, so you don't need to copy the mod into your Mods folder.

## Commands
A "region" is one of Vintage Story's 512×512-block map regions. Region coordinates are optional; without them,
the command uses the region you're standing in. Coordinates are required when running from the server console.

| Command | Privilege | Effect |
|---|---|---|
| `/climatechanger show [regionX regionZ]` | chat | Show a region's overrides, plus the current temperature and rainfall where you stand (natural and adjusted) |
| `/climatechanger list` | chat | List all overridden regions |
| `/climatechanger set temp <offset> [regionX regionZ]` | controlserver | Add `offset` °C to the natural temperature (−50 to 50) |
| `/climatechanger set rain <multiplier> [regionX regionZ]` | controlserver | Multiply natural rainfall (0 to 10; result capped at 100%) |
| `/climatechanger reset [regionX regionZ]` | controlserver | Restore the natural climate |

Overrides are saved with the world and sent to every connected player. They change the live climate
(temperature, rain, snow, crops) but not world generation, so terrain is never altered and `reset` fully undoes them.

## CI and releases
- **Build** (`.github/workflows/build.yml`) runs on pushes to `main`, on pull requests, and on demand. It uploads the
  mod zip as a workflow artifact.
- **Release** (`.github/workflows/release.yml`) runs when a `v*` tag is pushed. It builds the mod, checks the tag
  matches the `VERSION` file, and publishes a GitHub release with the zip attached. Versions with a
  suffix (for example `0.2.0-rc.1`) are marked as pre-releases.

CI gets the game assemblies by downloading the official Linux server package for the version in
`modinfo.json` → `dependencies.game`, and caches it per game version.

To release:
1. Update the `VERSION` file in the repository root and commit. The build inserts it into `modinfo.json`; do not add a `"version"` field there yourself (the build fails if you do).
2. `git tag v<version>` and `git push origin v<version>`.
