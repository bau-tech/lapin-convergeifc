# Converge IFC for Lapin

An extension module for [Lapin](https://github.com/Ciuntuc-BIM-Studio/lapin), the open-source BIM modeller:
**File → Collaborate → Converge IFC: Send…** and **Get…** exchange IFC files with a Converge IFC server, a common data
environment after ISO 19650. Desktop app only. MIT.

User guide: [English](docs/user.md), [Română](docs/user.ro.md).

## Layout

- `manifest.json`, `module.json`: what the catalogue and Lapin's loader read (id `bau-tech.convergeifc`, contract 1.1, SDK 1.1).
- `engine/`: the engine half (C#) and its tests.
- `ui/`: the interface half (`src/`), a phrase table per language of Lapin (`i18n/`) and its tests.
- `setup.mjs`, `scripts/pack.mjs`: the build the catalogue's CI runs.

## Building

It builds against a Lapin checkout (release 0.1.2485: commit `467fffd921fd71676c43b2b92785667ad53dc572`) with
`pnpm install` done there. .NET SDK 10, Node 22 or newer. Build on a local disk, not a network share.

```sh
LAPIN_PRO=/path/to/lapin node setup.mjs
node scripts/pack.mjs --lapin-pro /path/to/lapin --out dist
```

`dist/` then holds the `.lapinext` and, beside it, its manifest with the package's SHA-256, as Lapin's developer mode
(`LAPIN_DEV_EXTENSIONS=<dist>`, Lapin 0.1.2557 or newer) reads them. The build needs only .NET and Node: Lapin's
native geometry library is not built (`-p:LapinMakeManifold=false`), since only this module's assembly goes into the package.

## Tests

```sh
dotnet test engine/Lapin.ConvergeIfc.Tests -p:LapinPro=/path/to/lapin
cd ui && node node_modules/vitest/vitest.mjs run --root .
```

## Licence

The code is MIT-licensed (`LICENSE.txt`). The Converge IFC name and logo (`ui/src/logo.ts`, shown on the sign-in screen) are
not covered by the MIT licence: all rights reserved by the author (bau-tech). A fork may keep the code but must use its own name and logo.
