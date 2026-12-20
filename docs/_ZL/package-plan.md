# Z-levels source package and migration plan

## Implementation record

The source module now has its own local Git repository, `C:\project\Content.ZLevel`. The three source roots are `Content.ZLevel.Common`, `Content.ZLevel.Server` and `Content.ZLevel.Client`. The host can compile these sources in place or copy them into its projects. SpaceStation-Zlevels stays the reference game. Use the module repository's README for current commands. The design below records the original proposal.

**Stage 1 · 20 December 2026.** [The inventory](../../Tools/_ZL/Package/baseline.json) pins all 219 paths and the 20 integration contracts. Running `python Tools/_ZL/Package/baseline.py` reconstructed Git tree `0b04efd5fe7db89235a5340874ca5014bc0eb3f2` exactly from stock. [The seed tool](../../Tools/_ZL/Package/seed.py) exports that snapshot only into a new directory. Future edits and releases belong in the module repository.

The Tools build and 116 Z-level integration tests passed on Windows. The headless client joined the five-level Dev map after `startround` and stayed in gameplay for 184 seconds. Startup included dropped acknowledgement warnings before the lobby. No application errors or state drops appeared in gameplay. This check did not inspect rendered frames.

### Local package verification

The local release candidate is `Content.ZLevel` 0.3.0, tagged `v0.3.0` at `239676e`. Its setup guide is in the module's `README.md`. The offline archive is `dist/Content.ZLevel-0.3.0.zip` beside its SHA-256 file. No public remote is configured for the module.

| Stage | Installed host on Windows | Verified result |
| --- | --- | --- |
| 2 | Full copy with tests | 116 tests passed. Repeating the install produced no changes. Conflict fixtures left the index and files intact. |
| 3 | Full Git submodule with tests | 644 tests passed. The host built in Tools and Release. Upgrading and reverting preserved independent host edits. |
| 4 | Submodule with `--demo --tests` | All three affected map checks passed after removing gallery-only prototypes and adding a free docking port to the sample. The stock Dev map and test pool matched the stock commit. |
| 5 | `core` and `shuttles` copies | 72 and 115 tests passed respectively. Both installs reverted to the original stock tree. |
| 5 | `full` submodule with demo and tests | Tools and Release built with warnings and no errors. All 655 tests passed (116 Z-level and 539 stock, none skipped), including the demo map, stock shuttle, salvage, procedural and map checks. The YAML linter passed. |

Each stage and each final profile ran a local headless client and server with spatial PVS. The client joined from the lobby after `startround` and stayed in gameplay for at least 183 seconds. In the full demo round, server teleports took the connected player upstairs, back to the main deck, downstairs and back. The player's map ID matched each destination. No installed run logged application errors or dropped states. Tests covered fifth-level visibility, sixth-level exclusion, late joins, and the 20 KiB per deck and 60 KiB combined compressed state limits on the test grids.

A linked install uses a project import to compile the module's sources and sync its resources. A compatible source update only needs a new submodule pin and rebuild. Verify with `python Content.ZLevel/zl.py check`. Review changes to host hooks separately. A copied install uses `plan` and `upgrade` to compute the delta from the receipt. The final archive reproduced byte for byte and passed upgrade and rollback checks from 0.1.0, 0.1.1 and 0.2.0.

**Before a public release**, run the installer workflow on Linux and complete the graphical play checks below, including manual piloting and an expedition round trip. Test larger stations separately. The last installer-only change preserved binary artwork without changing the tested game payload. The Windows checks cover the pinned engine and stock revision. The installer also checks the host context before applying changes on a fork.

[Installer experience](#proposed-install-experience) · [Stock edits](#host-integration-inventory) · [Migration steps](#migration-sequence) · [Release checks](#release-checks)

## What another fork should be able to do

A maintainer downloads one versioned ZIP, extracts it outside their SS14 checkout, and runs one command on a clean feature branch. They review the staged diff, build both sides of their game, and commit the installation. Players join through that fork's normal client. The maintainer can keep merging upstream SS14 without merging the history of SpaceStation-Zlevels.

**Ship a source package first.** Keep this fork as the working reference and generate each release from a tested commit. Let the host build Z-levels in its existing Shared, Client and Server projects. There is one copy of the gameplay code to maintain.

Two examples explain the choice. [ScalingViewport](../../Content.Client/_ZL/Core/ScalingViewport.ZLZLevels.cs) and [AtmosphereSystem](../../Content.Server/_ZL/Atmos/AtmosphereSystem.ZL.cs) extend stock classes through C# partials. Those declarations must compile with the host classes. The feature also changes base YAML prototypes and needs textures, locales and shaders. A DLL alone cannot supply those edits. The proposed package uses the host’s existing engine and project references. It needs no runtime patching or CarpFinder checkout.

### Proposed install experience

From the target fork's root, with the package extracted to a sibling directory, use Git and Python 3 with the standard library. On Windows, `py -3` can replace `python3`.

```sh
python3 ../zlevels/zl.py plan
python3 ../zlevels/zl.py install
git diff --cached --stat
```

`plan` is optional and read-only. `install` always runs the same checks. A successful install stages the files and a small receipt in `Tools/_ZL/installed.json`. The installer never commits, pushes, changes the engine, downloads dependencies or starts the game.

A successful install leaves map rotation and the host's `Dev` map alone. Use `zl_znetwork_combine` with two disposable maps, lowest first, to try the feature. Run it on a test server because combining maps can anchor grids. The future demo provides a ready-made five-level station.

A fork with a custom navigation screen might see this report.

```text
BLOCKED  shuttles.nav  Content.Client/Shuttles/UI/NavScreen.xaml.cs
         Could not match SetConsole. Bind ZLShuttleLevelControls to the fork's console.
         See integrations/shuttles.nav.md. No changes staged or written.
```

A maintainer can resolve that integration on a separate branch using the documented hook and rerun the check. The installer must recognize a verified existing hook exactly once or report it for review. A matching comment alone cannot establish compatibility.

## What ships together

The inventory compares [stock SS14 5dbc4012ee](https://github.com/space-wizards/space-station-14/commit/5dbc4012eee6b6bb2cb3417ab528543bd443ed61) with [SpaceStation-Zlevels a70d3d600f](https://github.com/CarpsAndCrypts/SpaceStation-Zlevels/commit/a70d3d600f3c0c987c0b10eae7b0835f43a4c52c). Both pin RobustToolbox `97a1f89ea85ab75e9be82f040a6431d84a755ff9`. This is the first compatibility target. The counts describe this snapshot only.

| Group | Added files | Stock files edited | First release |
| --- | ---: | ---: | --- |
| Runtime | 176 | 18 | Default install |
| Integration tests | 18 | 1 | Validation checkout only |
| Five-level Dev map | 5 | 1 | Reference fork only |
| **Total** | **199** | **20** | **219 paths in the reference diff** |

The 176 runtime files are 57 Shared, 42 Server and 22 Client files, plus 12 prototype files, two locale files and 41 texture or shader files including attribution. Use explicit path lists. A search for `_ZL` alone misses `Resources/Textures/_CE/Shaders/{zblur.swsl,zfog.swsl,attributions.yml}`.

**Version 0.1 ships one runtime.** Include linked decks, vertical flight and the expedition integration. Preserve `zl.expedition_levels = false`. The switch disables expedition gameplay, while the announcement hook is still required to compile this distribution. Existing maps keep their IDs. Preserve `ZL` component and prototype names, `Content.*.ZL.*` namespaces, `zl.` settings, `zl_` commands, `zl-` locale keys and resource paths.

### Host integration inventory

Each row becomes a named integration in the release manifest. Bundle the exact upstream-relative paths, the purpose of each edit, its before and after context, and a short adaptation guide. Keep stock edits small and marked `SpaceStation-Zlevels`. These are counts of files, not counts of individual patch hunks.

| Owner | Host files at the reference commit | Required behavior |
| --- | --- | --- |
| Core view · 2 | `Content.Client/Viewport/ScalingViewport.cs`, `Content.Client/Parallax/ParallaxOverlay.cs` | Render the stack and avoid painting space over lower levels or transit maps. |
| Core tiles · 3 | `Content.Shared/Maps/ContentTileDefinition.cs`, `Resources/Prototypes/Tiles/{space,plating}.yml` | Supply transparency, weather and edge fields. Space and lattice reveal the floor below. |
| Core movement · 2 | `Content.Shared/Movement/Systems/SharedMoverController.Input.cs`, `Content.Shared/Throwing/ThrownItemSystem.cs` | Preserve camera rotation between linked maps and defer landing while airborne. |
| Core bodies · 5 | Under `Resources/Prototypes/Entities/`, `Mobs/base.yml`, `Mobs/Player/observer.yml`, `Objects/base_item.yml`, `Structures/base_structure.yml`, `Structures/Furniture/chairs.yml` | Add vertical physics to the correct base prototypes. Keep observer movement and gravity exceptions. |
| Core weather · 3 | `Content.Shared/Weather/SharedWeatherSystem.cs`, `Content.Client/Light/EntitySystems/GridStencilSystem.cs`, `Content.Client/Overlays/StencilOverlay.Weather.cs` | Agree on roof coverage, including empty tiles. |
| Core air · 1 | `Content.Server/Atmos/EntitySystems/AtmosphereSystem.Utils.cs` | Let railed stair openings seal the room. |
| Shuttles · 1 | `Content.Client/Shuttles/UI/NavScreen.xaml.cs` | Attach the controls once and forward console changes. |
| Expeditions · 1 | `Content.Server/Salvage/SalvageSystem.Runner.cs` | Include the sky level in expedition announcements. |
| Tests · 1 | `Content.IntegrationTests/PoolManager.Cvars.cs` | Currently disables ledge grace for the whole test pool. Scope this to Z-level tests before offering them separately. |
| Demo · 1 | `Resources/Prototypes/Maps/debug.yml` | Currently replaces Dev. Offer a separate `ZLDev` prototype instead. |

## Building and maintaining releases

Keep the exporter, installer source, manifest schema and integration descriptions in `Tools/_ZL/Package/`. Generate ZIPs in release automation. Do not check a second tree of C# or generated patches into this fork.

| Proposed ZIP entry | Purpose |
| --- | --- |
| `zl.py` | Offline commands `plan`, `install`, `check` and `upgrade`. |
| `manifest.json` | Schema version, package version, source commit, supported SS14 and engine pins, payload paths and hashes, hook IDs, supported upgrade origins and patch digests. |
| `changes/install.patch` | A Git binary patch with full blob IDs for owned additions and contextual edits to host files. Include binary art and preserve paths. |
| `changes/from-<version>.patch` | Delta between two released package states, excluding unrelated changes made by SS14 between the releases. |
| `integrations/`, `README.md`, `LICENSE.TXT`, `NOTICES.md` | Host contracts, setup, mapping example, release compatibility, credits and asset terms. |

Generate the runtime patch from an explicit allowlist of tracked files and reviewed host hunks. Reject unclassified changes. Preserve source headers, including Monolith and erisws, CrystallEdge and eshhhed, and CarpFinder and birdie412 where credited. Carry the repository license, RSI metadata and per-asset attributions into the distribution. In particular, keep the [two CrystallEdge shaders and their CC-BY-SA-4.0 attribution](../../Resources/Textures/_CE/Shaders/attributions.yml) together. Record attribution in the installed tree as well as the ZIP. Keep release generation independent of local `.agents/` files.

### Installer rules

1. **Identify the host.** Check the Git root, expected projects, `Resources`, engine pin, host revision and any receipt. The stock pin is the tested baseline. Descendants with matching hooks can proceed with a compatibility warning. An unknown engine or incompatible host layout gets a report before installation.
2. **Check the entire change before writing.** Require a clean index and working tree for installation. Validate the manifest against the patch paths, including binary additions. Reject paths outside the checkout, symlink escapes, case collisions, unexpected deletions and conflicting files, including ignored ones. Detect duplicate prototype IDs and existing Z-level implementations. Match YAML changes to the intended prototype ID, including `Lattice` inside `plating.yml`.
3. **Classify each integration.** Report `ready`, `present` or `conflict` with its file and reason. A fork-specific implementation needs an explicit reviewed mapping and a check for its behavior. A conflict blocks the complete install. Never silently omit the shuttle hook, replace a host file wholesale or apply partial rejects.
4. **Stage once.** Assemble one patch including the receipt. Run `git apply --check --index` and then `git apply --index` on the same bytes. Avoid `--reject` and automatic three-way resolutions. Check the staged path list and postconditions. A second install of the same version on a matching checkout must produce an empty diff.
5. **Track ownership.** Record the release, profile, source and engine pins, owned file blob IDs, host hook IDs and approved adaptations in the receipt. Use Git-normalized contents for text so Windows checkouts compare correctly. Track the relevant hunks in stock files, allowing unrelated fork edits elsewhere. `check` reports missing resources, modified owned files, stale hooks and version drift without changing anything.

### Existing forks, updates and rollback

- **Existing manual port.** Inventory first. If every owned file and integration matches a known release, offer an explicit receipt-only adoption. Otherwise produce a reconciliation report. Never install a second copy over a partial port. Keep this reference fork on its native source tree.
- **Upgrade.** Run the new ZIP's `plan` against the installed receipt. Apply only a supported delta from the recorded version. Preserve unrelated host changes. Stop on locally modified owned files, changed hook context or missing upgrade steps. Delete a retired file only when the receipt proves ownership and its content still matches. Include any map, prototype or network migration in the release notes.
- **Rollback.** Keep each install or upgrade in a dedicated commit. Before committing, use Git's path-specific restore for the reviewed staged paths. After committing, revert the package commit on a branch and rebuild both sides. Remove references from dependent maps first, or restore the matching map revision. Back up persistent data before a migration. Reverting code cannot undo a data conversion.
- **Deployment.** Build and deploy client and server from the same package revision and profile. Treat changes to networked components or messages as a coordinated update.

## Migration sequence

Each step can land independently. Keep the current fork playable throughout.

| Step | Work | Evidence required to move on |
| --- | --- | --- |
| 1. Freeze the reference | Commit the path inventory, stock pins and hook descriptions. Separate runtime, tests and demo in the exporter. | Reconstruct the reference diff on the pinned stock tree with all three groups. Compare all 219 paths and Git blob IDs. No engine changes. |
| 2. Package the runtime | Build the offline installer and export only the 176 runtime files and 18 host edits, plus packaging metadata. | A clean stock checkout installs on Windows and Linux. A second install is a no-op. A changed `NavScreen`, occupied shader path or wrong YAML target blocks the install with zero partial changes. |
| 3. Prove the installed result | In a disposable installed checkout, add the test group for validation. Build and play that checkout. Exercise an upgrade and a revert with unrelated host edits. | Pass the release checks below and recover the original tree after rollback. Publish the first runtime ZIP only after this step. |
| 4. Separate examples and tests | Give the demo its own `ZLDev` game map under `Resources/Prototypes/_ZL/`. Keep its `Dev` station key aligned with `BecomesStation` in `dev_ground.yml`. Scope ledge-grace overrides to Z-level fixtures. | The host's `Dev` and pool defaults stay identical. The optional five-level map loads, players can join, and the tests pass without the two global edits. |
| 5. Separate optional gameplay | Break the dependencies below. Export and validate the smaller profiles from the same source. | Each advertised profile builds and runs independently. No missing types, prototypes, shaders or UI bindings when features are omitted. |

### Reproduce the baseline

Run these read-only commands in a checkout of this fork with both commits available. The first is the exporter's initial inventory. The other two should report the same engine commit.

```sh
git diff --name-status 5dbc4012ee a70d3d600f
git ls-tree 5dbc4012ee RobustToolbox
git ls-tree a70d3d600f RobustToolbox
```

Record one owner and destination per path. For example, the navigation screen belongs to `shuttles.nav`. Its checks must cover the controls field, insertion in `RightDisplayNav` and forwarding in `SetConsole`. A fork can replace the layout while preserving those behaviors. Check all three before marking the integration present.

### How to make shuttles optional

The [core viewport](../../Content.Client/_ZL/Core/ScalingViewport.ZLZLevels.cs) reads `ZLShuttleClimbComponent.Progress` and calls [ZLShuttleClimbProjection.LevelShift](../../Content.Client/_ZL/Shuttles/ZLShuttleClimbProjection.cs). Two tests under `Core/` also use shuttle classes. Omitting the `Shuttles/` directories today would break compilation.

Move the screen-Y offset math into the core renderer. Keep timed climb logic with shuttles. Let core code read normalized transit progress through a small client-side event or provider keyed by the [transit map's primary grid](../../Content.Shared/_ZL/Core/Components/ZLZTransitMapComponent.cs). Shuttles answer from the existing replicated climb component. Keep one authoritative progress value. Split flight cases out of `ZLZGridNetworkTest` and assign `ZLZGridNetworkViewTest` to the shuttle profile. Keep the pure grid network, connector, synchronization and visibility tests in core.

| Future profile | Contents | Current stock edits to retain |
| --- | --- | ---: |
| `core` | Stacked maps, traversal, gravity, rendering, roof and weather behavior, grid networks and mapping | 16 |
| `core + shuttles` | Core plus controls, linked flight, landing and takeoff | 17 |
| `core + shuttles + expeditions` | Adds sky arrival and the salvage announcement hook. Keep the feature off until enabled. | 18 |

These counts are targets based on today's hooks. Require shuttles for the expedition gameplay loop so a crew arriving in the sky can land. Move the expedition setting with its system when splitting the profiles. Preserve the full profile for existing installations unless the maintainer explicitly migrates.

## Release checks

- **Installer checks** cover a clean install, repeated install, custom host edits away from a hook, conflicting edits at a hook, a pre-existing `_CE` attribution file, an incomplete manual port, an upgrade and rollback. Compare the working tree and index before and after each blocked operation.
- **Build and test** the installed host. Run full Tools and Release builds. Lint YAML and load prototypes, shaders and locale resources. Run the `Tests.ZL.` integration suite plus affected stock shuttle, salvage, procedural and map-loading tests. Treat skipped tests and logged errors as unresolved.
- **Play a round.** Start a real client and server, connect, use `startround` in the lobby and join as a player. Check stairs, falls, a railed opening, weather and the view below. Fly a stock shuttle in zero gravity, hold both vertical directions in turn, release to settle, split linked decks and check a late join. Check that camera scale stays fixed. With expeditions enabled, verify sky arrival, landing, return and cleanup. Repeat on an ordinary single-level map with expeditions off.
- **Measure network usage.** Enable spatial PVS. Verify the fifth lower level arrives and the sixth stays outside view. Check the linked-deck tests against the project's compressed size targets of under 20 KiB per deck and 60 KiB combined. Review both logs for dropped states and errors. Measure larger stations separately before claiming support.

**Start with the manifest and a stock-tree comparison report.** These can be reviewed before changing any gameplay code.
