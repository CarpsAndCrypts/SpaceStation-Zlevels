<div class="header" align="center">
<img alt="Space Station 14" width="880" height="300" src="https://raw.githubusercontent.com/space-wizards/asset-dump/de329a7898bb716b9d5ba9a0cd07f38e61f1ed05/github-logo.svg">
</div>

# SpaceStation-Zlevels

This [Space Station 14](https://github.com/space-wizards/space-station-14) fork adds stacked maps, stairs, ladders, falling, and shuttle flight between levels. You can look through openings to see the decks below. The included **Dev** station spans five levels.

[Run the fork locally](#run-the-fork-locally) · [Install Z-levels in your own fork](#install-z-levels-in-your-own-fork) · [Contribute](#contributing)

## Run the fork locally

Install Git, Python 3.10+ and the .NET 10 SDK. Use PowerShell on Windows or a shell on Linux. If your system calls Python `python3`, use that command in place of `python`.

**1. Clone the game and build both the server and client.** The setup script initializes RobustToolbox and the other Git submodules.

```sh
git clone https://github.com/CarpsAndCrypts/SpaceStation-Zlevels.git
cd SpaceStation-Zlevels
python RUN_THIS.py
dotnet build SpaceStation14.slnx -c Tools
```

**2. Start a local server.** Leave this terminal open.

```sh
dotnet run --project Content.Server -c Tools --no-build -- --cvar net.bindto=127.0.0.1 --cvar net.port=1212 --cvar game.map=Dev --cvar game.lobbyenabled=true
```

**3. Join the server.** Once the server is ready, open a second terminal in the `SpaceStation-Zlevels` folder. Run this command to connect automatically.

```sh
dotnet run --project Content.Client -c Tools --no-build -- --connect --connect-address 127.0.0.1:1212
```

**4. Start the round.** Click **Ready** in the lobby, then type `startround` in the **server terminal**. Try the stairs to the upper room or the basement. To try flying, undock the mining shuttle at the west dock, hold the up or down arrow on its console, then release to settle at the nearest level.

## Install Z-levels in your own fork

Choose **one** method below. Start in the root of your own SS14 checkout with a clean working tree. Both methods change shared, client and server code. Build and deploy both sides together.

We developed this version against SS14 `5dbc4012ee` and RobustToolbox `97a1f89ea8`. Check your engine revision with `git rev-parse HEAD:RobustToolbox`. If your fork has changed the engine, viewport, shuttle console or base prototypes, review the [integration points](docs/_ZL/package-plan.md#host-integration-inventory) before applying changes.

### From the public game repository

This copies the [reviewed runtime](Tools/_ZL/Package/baseline.json) into your fork, including resources and the stock code changes. It leaves your Dev map, integration tests and engine pin alone. Git writes the patch next to your checkout.

```sh
git switch -c add-zlevels
git fetch https://github.com/CarpsAndCrypts/SpaceStation-Zlevels.git master
git diff --binary --output=../zlevels-runtime.patch 5dbc4012ee a70d3d600f -- . ':(exclude)Content.IntegrationTests' ':(exclude)Resources/Maps' ':(exclude)Resources/Prototypes/Maps/debug.yml'
git apply --check --index ../zlevels-runtime.patch
```

If the check fails, stop and review the conflicting files. If it succeeds, apply the patch and inspect the staged changes.

```sh
git apply --index ../zlevels-runtime.patch
git diff --cached --stat
dotnet build SpaceStation14.slnx -c Tools
```

For a quick check on a disposable local server, use `lsmap` to find two map IDs. Run `zl_znetwork_combine 3 4` with your own IDs, lowest level first. This command can anchor grids. Use fresh maps outside any existing Z-level network.

### From the Content.ZLevel source package

If you have the standalone package, extract it beside your fork so that `../Content.ZLevel/zl.py` exists. The following commands install the full profile and an optional five-level demo.

```sh
git switch -c add-zlevels
python ../Content.ZLevel/zl.py plan --demo
python ../Content.ZLevel/zl.py install --demo
git diff --cached --stat
python ../Content.ZLevel/zl.py check
dotnet build SpaceStation14.slnx -c Tools
```

Use the launch commands above with `game.map=ZLDev` to try the packaged demo. Omit `--demo` from both commands to keep only the runtime. The package README also covers `--profile core`, `--profile shuttles` and linking the sources as a Git submodule with `--link`.

After reviewing and testing either installation, commit the staged changes on your branch.

## Contributing

Report bugs and propose changes in [this fork's issue tracker](https://github.com/CarpsAndCrypts/SpaceStation-Zlevels/issues). When opening a pull request, describe what changed and how you tested it.

### AI contributions

We welcome **AI-generated or AI-assisted submissions for code only**, including C# and YAML. Review and test any code you submit.

**AI-generated art is not accepted.** This includes sprites, textures and illustrations. Audio, other assets, documentation, issue reports and pull request descriptions must also be human-created.

## Upstream SS14 resources

<div class="header" align="center">

[Website](https://spacestation14.com/) | [Discord](https://discord.ss14.io/) | [Forum](https://forum.spacestation14.com/) | [Mastodon](https://mastodon.gamedev.place/@spacestation14) | [Patreon](https://www.patreon.com/spacestation14) | [Steam](https://store.steampowered.com/app/1255460/Space_Station_14/) | [Standalone Download](https://spacestation14.com/about/nightlies/)

</div>

[SS14 documentation](https://docs.spacestation14.com/) · [Development setup](https://docs.spacestation14.com/en/general-development/setup.html) · [Attribution guide](https://docs.spacestation14.com/en/specifications/robust-generic-attribution.html) · [Sprite metadata](https://docs.spacestation14.com/en/specifications/robust-station-image.html)

## License

All code for the content repository is licensed under the [MIT license](LICENSE.TXT).

Except BEPUphysics v1 (`Content.Shared/_ZL/Physics3D/Bepu/`, from [bepu/bepuphysics1](https://github.com/bepu/bepuphysics1) at `88243f8`), which is licensed under [Apache 2.0](Content.Shared/_ZL/Physics3D/Bepu/LICENSE.md). It is modified to pass the client sandbox; `Tools/_ZL/vendor_bepu.py` records every change.

Most assets are licensed under [CC-BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/) unless stated otherwise. Assets have their license and copyright specified in the metadata file. For example, see the [metadata for a crowbar](Resources/Textures/Objects/Tools/crowbar.rsi/meta.json).

> [!NOTE]
> Some assets are licensed under the non-commercial [CC-BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/) or similar non-commercial licenses and will need to be removed if you wish to use this project commercially.
