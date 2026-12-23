# Contributing to Smithing Suite

Thank you for your interest in contributing to the Smithing Suite mod for Mount & Blade II:
Bannerlord! This document covers setup, build and the conventions the codebase follows.

## Prerequisites

- **Visual Studio 2022 or later** (MSBuild for the old-style csproj)
- **.NET Framework 4.8 SDK** (mod DLL)
- **.NET SDK** matching `net10.0` (engine-free unit tests)
- **Mount & Blade II: Bannerlord**, v1.5.7 (War Sails)

## Initial setup

### 1. Clone the repository

```
git clone git@github.com:SchattenwolfMods/BannerlordSmithingSuite.git
```

### 2. Configure your environment

The build resolves your Bannerlord install path via `Directory.Build.props`, which auto-detects
common Steam library locations. If auto-detection fails, point it at your install explicitly:

```
cd BannerlordSmithingSuite/src
copy paths.props.user.template paths.props.user
```

Then edit `paths.props.user` and set `BannerlordPath`:

```xml
<BannerlordPath>YOUR_PATH_HERE\Mount &amp; Blade II Bannerlord</BannerlordPath>
```

`paths.props.user` is gitignored and never committed — it holds a path specific to your machine.

## Build and deployment

Build `src/SmithingSuite.csproj` with MSBuild:

```
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" src\SmithingSuite.csproj /p:Configuration=Debug /p:Platform=x64
```

- **Debug** is what you build against while developing.
- **Release** (`/p:Configuration=Release /p:Platform=x64`) is the configuration to ship.

A post-build step deploys the DLL, PDB, `SubModule.xml`, the UI prefab XML files and the
English language files into `<BannerlordPath>\Modules\SmithingSuite\`, matching the structure
Bannerlord expects:

```
Modules\SmithingSuite\
    SubModule.xml
    bin\Win64_Shipping_Client\
        SmithingSuite.dll
        SmithingSuite.pdb
    GUI\Prefabs\
        AdvisorButtons.xml
        DesignMissingPanel.xml
        SmithingSuiteBulkHint.xml
        SmithingSuiteOverview.xml
        SmithingSuiteOverviewButton.xml
    ModuleData\Languages\
        language_data.xml
        std_smithingsuite_strings.xml
```

The PDB ships so that error logs carry file and line numbers. The csproj maps the source folder to
`SmithingSuite` (`PathMap`), so no build PC path ends up in it. Before a release, check the shipped files:

```
powershell -NoProfile -File tests\Check-NoUserPaths.ps1 -Path src\bin\x64\Release
```

Exit code 0 means no `C:\Users\...` path was found; 1 means one was found (do not ship).

## Running the tests

The engine-free logic layers (`src/Logic`, `src/Advisor`) are unit-tested with xUnit on the host
.NET SDK — no game install required:

```
dotnet test tests/SmithingSuite.Tests/SmithingSuite.Tests.csproj
```

Per workspace convention, run only the tests affected by your change during development, not the
whole suite on every keystroke.

## The layering rule (read this before adding a file)

`src/Logic` and `src/Advisor` are **engine-free**: plain C# using only `System.*`, no
`TaleWorlds.*` reference. The test project compiles these files directly by source
(`<Compile Include>` linking, not a project reference), which is what lets the tests run without a
game install.

**A `TaleWorlds` reference anywhere in `src/Logic` or `src/Advisor` breaks every test in the
suite** — the test project cannot resolve it and fails to compile. Anything that needs the engine
belongs in `src/Integration` or `src/UI` instead, behind the existing connector interfaces
(`ISmithingConnector`, `IDesignEvaluator`).

## Adding a new file

The mod project (`src/SmithingSuite.csproj`) is an **old-style csproj**: new `.cs` files are not
picked up automatically. Add an explicit `<Compile Include="...">` entry in the relevant
`<ItemGroup>`, or MSBuild will silently not compile the file. The same applies to
`tests/SmithingSuite.Tests/SmithingSuite.Tests.csproj` when adding new engine-free source that the
tests should cover.

## Language constraint

The mod targets **C# 7.3** (`LangVersion` in the csproj, matching Bannerlord's own Unity/Mono
toolchain). Avoid newer C# syntax (e.g. records, pattern-matching features beyond 7.x, top-level
statements) in `src/` — it will fail to build even though the test project's modern SDK accepts it.

## Releasing

Releases are made by `.github/workflows/release.yml`. Work happens on `develop`; merging a pull request into
`main` publishes. Pull requests and pushes to `develop` only build, test and package (the zip is attached
to the workflow run).

1. Set the new version in all places: `ModVersion` in `src/SmithingSuite.csproj`, `<Version value="vX.Y.Z"/>`
   in `src/SubModule.xml`, and `AssemblyVersion` / `AssemblyFileVersion` in `src/Properties/AssemblyInfo.cs`.
2. Add a `## [X.Y.Z]` section to `CHANGELOG.md`; it becomes the release notes.
3. Open a pull request from `develop` to `main` and merge it.

The push to `main` uploads the zip to Nexus Mods and then creates the GitHub Release `vX.Y.Z`. If the tag
`vX.Y.Z` already exists, nothing is published; a version lower than an existing tag or than the newest version on
Nexus Mods fails the run. If Nexus Mods already has this version but there is no tag (manual upload, or the
release step failed), nothing is published either: create the release by hand with tag `vX.Y.Z`, the CHANGELOG
section and the file that is on Nexus Mods (normally the zip artifact of the run). The workflow needs the repository secret `NEXUSMODS_API_KEY`
([Nexus Mods API key](https://www.nexusmods.com/settings/api-keys)).
What a run really published is listed under "Deployments" on the repository as `NexusMods` and `GitHub Release`.

CI builds without the game, against NuGet reference assemblies. To do the same locally:

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -UseReferenceAssemblies -OutDir <folder>
```

After a game, MCM or UIExtenderEx update, change the package versions in `src/SmithingSuite.csproj`.

### Steam Workshop

The Workshop is updated by hand from your own PC. The script takes the zip of a GitHub Release, so the release
has to exist (`-ZipPath` checks a local zip, only together with `-DryRun`). It uses
[SteamCMD](https://developer.valvesoftware.com/wiki/SteamCMD):

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-steam.ps1 -Account <steam account> -SteamCmd <path to steamcmd.exe>
```

SteamCMD asks for the password and Steam Guard code itself. `-Version X.Y.Z` picks an older release, `-DryRun`
shows what would be uploaded. The Workshop item has to be created once first (`tools/package.ps1` writes
`WorkshopCreate.xml` for the official uploader); then put its id into `docs/release/steam-item-id.txt` or pass
`-ItemId`. According to third-party reports SteamCMD does not set the game version tags, so update those on the
Workshop page by hand.

After the upload the script lists it under "Deployments" as `Steam Workshop`. That needs the
[GitHub CLI](https://cli.github.com) with a sign-in for the account `SchattenwolfMods` (`gh auth login`). The
script always uses that account, whichever one is active; without it nothing is written on GitHub and the script
only warns.

## License

By contributing to this project, you agree that your contributions will be licensed under the
same license as the project (MIT).

---

Thank you for contributing to Smithing Suite!
