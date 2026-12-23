# Uma Musume Global mount

An s&box mount for the Steam release of [Umamusume: Pretty Derby](https://store.steampowered.com/app/3224770) (ident `umamusume`). It is its own s&box project in [`UmaMusume/`](UmaMusume/).

Uma Musume downloads its assets after it is installed: launch it and finish the asset download (initial download is required, full download is recommended), then **close the game** before mounting, as both games can't access the character database at the same time.

| Feature | State | Notes |
| --- | --- | --- |
| Characters | ✅ | Models with toon materials, wet and muddy skins, face, eye and finger posing, ragdolls, hitboxes. NPCs that can hold weapons |
| Physics | ⚠️ | Hair, skirt, tail and bust spring bones. No wind or world collision. `uma.spring_bones 0` turns it off |
| Maps | ⚠️ | Racecourses with the game's seasons, weather and times of day, set in Server Settings |
| Props | ⚠️ | Most props are available, props are rigged automatically |
| Game version | ⚠️ | Global (English) release only. The Japanese release isn't supported |

### Installing a release

1. Install Uma Musume from Steam, launch it, finish the asset download and close it.
2. Extract `UmaMusume.zip` into the `mounts` folder of s&box, so that you get `sbox\mounts\UmaMusume\package.local.umamusume.dll`. Steam keeps s&box in `steamapps\common\sbox` of your Steam library: right-click s&box in Steam, then **Manage → Browse local files**.
3. Start s&box and enable the **Uma Musume Global** mount.

To update, delete the old `mounts\UmaMusume` folder first. To uninstall, delete it.

### Building the mount

The Steam version of s&box comes with everything needed, you don't have to download sbox-public.

1. Open PowerShell in the root of this repo and set your paths: replace the placeholder with your own folder.

```powershell
$Sbox = "<path to s&box>"                        # Steam's s&box folder, for example C:\Program Files (x86)\Steam\steamapps\common\sbox
$Repo = (Get-Location).Path                      # this repo
$Out = "$Repo\Release\UmaMusume"                 # the built mount
```

2. Build it, in the same PowerShell window. This compiles the shaders and the code, and puts both in `Release\UmaMusume`. The first build takes a few minutes, later ones only recompile shaders that changed. The compilers have to be started from the s&box folder.

```powershell
Push-Location $Sbox
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
.\bin\managed\ShaderCompiler.exe -slang -assets "$Repo\UmaMusume"
.\bin\managed\ProjectBuild.exe --project "$Repo\UmaMusume\.sbproj" --out "$Out"
robocopy "$Repo\UmaMusume\Assets" "$Out\Assets" *_c /S /NJH /NJS
Pop-Location
```

`Release\UmaMusume` should now have `package.local.umamusume.dll` and two `.shader_c` files in `Assets\shaders\unity`. If a shader is missing, the shader compiler crashed: run the build again.

3. Use the build.

To install it into the Steam copy of s&box, with the game closed:

```powershell
if (Test-Path "$Sbox\mounts\UmaMusume") { Remove-Item "$Sbox\mounts\UmaMusume" -Recurse -Force }
Copy-Item $Out "$Sbox\mounts\UmaMusume" -Recurse
```

To pack it as a release, `Release\UmaMusume.zip` in this repo:

```powershell
Compress-Archive -Path $Out -DestinationPath "$Repo\Release\UmaMusume.zip" -Force
```

# sbox-mounts
This is the home of the game mounts included with [s&box](https://sbox.game/).

Mounts let s&box load content from Steam games you own and have installed, converting their models, maps, materials, sounds, and more into s&box resources at runtime.
Players can then use that content in the Sandbox mode and other workshop games.

See the full [Mount API docs](https://sbox.game/dev/doc/game-mounts/) to learn more.

## Supported games

**We support 58 of the 152,290 games released on Steam. Only 152,232 to go.** ([SteamDB, 4 December 2026](https://steamdb.info/stats/releases/))

✅ supported · ⚠️ partial · ❌ not supported · ➖ not applicable · ❔ unverified

Games are ordered within each engine by the share of applicable features supported, with partial support breaking ties.

### Source 2

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Aperture Desk Job](https://store.steampowered.com/app/1902490) | `deskjob` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Artifact Classic](https://store.steampowered.com/app/583950) | `artifact` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Artifact Foundry](https://store.steampowered.com/app/1269260) | `artifactfoundry` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [CATLINES](https://store.steampowered.com/app/5300870) | `catlines` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike 2](https://store.steampowered.com/app/730) | `cs2` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Deadlock](https://store.steampowered.com/app/1422450) | `deadlock` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Dota 2](https://store.steampowered.com/app/570) | `dota2` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Dota Underlords](https://store.steampowered.com/app/1046930) | `underlords` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Alyx](https://store.steampowered.com/app/546560) | `hlalyx` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [SteamVR Home](https://store.steampowered.com/app/250820) | `steamvrhome` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [The Lab - Robot Repair](https://store.steampowered.com/app/450390) | `robotrepair` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |

### Source 1

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Counter-Strike: Source](https://store.steampowered.com/app/240) | `css` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Garry's Mod](https://store.steampowered.com/app/4000) | `gmod` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life&nbsp;2 (+&nbsp;Episodes)](https://store.steampowered.com/app/220) | `hl2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress 2](https://store.steampowered.com/app/440) | `tf2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat: Source](https://store.steampowered.com/app/300) | `dods` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Titanfall 2](https://store.steampowered.com/app/1237970) | `r2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Bloody Good Time](https://store.steampowered.com/app/2450) | `bgt` | ❔ | ✅ | ⚠️ | ✅ | ✅ | ✅ | ✅ |
| [Left 4 Dead](https://store.steampowered.com/app/500) | `l4d` | ⚠️ | ❌ | ✅ | ⚠️ | ⚠️ | ⚠️ | ⚠️ |
| [Counter-Strike: Global Offensive](https://store.steampowered.com/app/4465480) | `csgo` | ⚠️ | ⚠️ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Left 4 Dead 2](https://store.steampowered.com/app/550) | `l4d2` | ⚠️ | ❌ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Jabroni Brawl: Episode 3](https://store.steampowered.com/app/869480) | `jbep3` | ⚠️ | ❔ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Portal](https://store.steampowered.com/app/400) | `portal` | ⚠️ | ❌ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Alien Swarm](https://store.steampowered.com/app/630) | `alienswarm` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Black Mesa](https://store.steampowered.com/app/362890) | `bms` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Deathmatch](https://store.steampowered.com/app/320) | `hl2dm` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode One](https://store.steampowered.com/app/380) | `ep1` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode Two](https://store.steampowered.com/app/420) | `ep2` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Lost Coast](https://store.steampowered.com/app/340) | `lostcoast` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life Deathmatch: Source](https://store.steampowered.com/app/360) | `hldms` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Portal 2](https://store.steampowered.com/app/620) | `portal2` | ⚠️ | ⚠️ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Dota 2 (Source 1)](https://store.steampowered.com/app/570) | `dota` | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life: Source](https://store.steampowered.com/app/280) | `hls` | ❔ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |

### GoldSrc

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Half-Life](https://store.steampowered.com/app/70) | `hl1` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike: Condition&nbsp;Zero](https://store.steampowered.com/app/80) | `czero` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike](https://store.steampowered.com/app/10) | `cstrike` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat](https://store.steampowered.com/app/30) | `dod` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Deathmatch Classic](https://store.steampowered.com/app/40) | `dmc` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Cry of Fear](https://store.steampowered.com/app/223710) | `cof` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Blue&nbsp;Shift](https://store.steampowered.com/app/130) | `bshift` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Opposing&nbsp;Force](https://store.steampowered.com/app/50) | `opfor` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Ricochet](https://store.steampowered.com/app/60) | `ricochet` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Sven Co-op](https://store.steampowered.com/app/225840) | `svencoop` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress Classic](https://store.steampowered.com/app/20) | `tfc` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike Nexon](https://store.steampowered.com/app/273110) | `csnz` | ❌ | ⚠️ | ❌ | ⚠️ | ⚠️ | ⚠️ | ⚠️ |

### Phoenix

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Overgrowth](https://store.steampowered.com/app/25000) | `overgrowth` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

### Spark

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Natural Selection 2](https://store.steampowered.com/app/4920) | `ns2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

### Unity

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Little Kitty, Big City](https://store.steampowered.com/app/1177980) | `littlekitty` | ✅ | ✅ | ➖ | ✅ | ✅ | ⚠️ | ✅ |
| [Umamusume: Pretty Derby](https://store.steampowered.com/app/3224770) | `umamusume` | ⚠️ | ✅ | ➖ | ✅ | ⚠️ | ❌ | ✅ |
| [Rust](https://store.steampowered.com/app/252490) | `rust` | ❌ | ❌ | ❌ | ⚠️ | ❔ | ❌ | ⚠️ |

### id Tech 1 (Doom engine)

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [DOOM + DOOM II](https://store.steampowered.com/app/2280) | `doom` | ✅ | ✅ | ✅ | ➖ | ✅ | ✅ | ✅ |

### Serious Engine 3

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Serious Sam HD: The First Encounter](https://store.steampowered.com/app/41000) | `ss_hd_tfe` | ✅ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |
| [Serious Sam HD: The Second Encounter](https://store.steampowered.com/app/41010) | `ss_hd_tse` | ✅ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |

### id Tech 2 (Quake engine)

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Quake](https://store.steampowered.com/app/2310) | `quake` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

### id Tech 3

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Quake III Arena](https://store.steampowered.com/app/2200) | `quake3` | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |
| [Return to Castle Wolfenstein](https://store.steampowered.com/app/9010) | `rtcw` | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |
| [Wolfenstein: Enemy&nbsp;Territory](https://store.steampowered.com/app/1873030) | `wolfet` | ✅ | ⚠️ | ❌ | ✅ | ⚠️ | ✅ | ✅ |

### Unreal Engine 2

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [POSTAL 2 (+ Paradise Lost and Share the Pain)](https://store.steampowered.com/app/223470) | `postal2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

## Development
You will need a copy of s&box to develop mounts. You can get it on [Steam](https://store.steampowered.com/app/590830/sbox/) and switch to the [staging branch](https://sbox.game/dev/doc/getting-started/staging-branch), or  [build it from source](https://github.com/Facepunch/sbox-public).

The mounts in this repo are grouped by engine into projects. Open an `.sbproj` in the s&box editor to start working.

#### Testing in the client
To test changes in the game client, run `BuildMounts.bat` to build and package the contents of this repo.

The output will be copied to `game/mounts/` in your s&box installation directory, and the mounts will be available in your client. This is useful for testing the real user experience, like the mounting flow, or map selection.

## Contributing
Anyone can contribute. Pull requests adding support for new engines and games, improving import accuracy, or fixing bugs are welcome!

Please follow the s&box contribution and style [guidelines](https://github.com/Facepunch/sbox-public/blob/master/CONTRIBUTING.md), and review your own changes before opening a PR.

For help or to show off what you're working on, join the discussion on the s&box [discord](https://discord.gg/sbox) or on the [forums](https://sbox.game/f).
