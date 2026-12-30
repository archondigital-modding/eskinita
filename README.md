# Eskinita (beta)

**Version 0.7.0-beta** for Cities: Skylines II 1.7 and Placemaker 2.0.3 ([what is new](CHANGELOG.md))

**[Subscribe on Paradox Mods](https://mods.paradoxplaza.com/mods/173601/Any)**. It needs Placemaker and [Eskinita Slum Assets](https://mods.paradoxplaza.com/mods/173600/Any), which are listed on the page.

An add-on to [Placemaker](https://github.com/jackwrichards/placemaker) for Cities: Skylines II. Select an area, choose **Roads > Informal settlement**, and it is filled with a dense
settlement modelled on Metro Manila: packed homes, sari-sari stores, very narrow lanes and passages.

![A settlement in the game, with a power plant behind it](docs/in-game.jpg)

*In the game, version 0.6.1-beta, with the optional RealVision stains and rust on the houses. The houses have new textures since 0.7.0-beta.*

The houses are a separate download: **[Eskinita Slum Assets](https://github.com/archondigital-modding/eskinita-slum-assets)**. Without them the mod uses small base game homes.

## Why I made this

I wanted to build a city like the sprawling urban centers of Southeast Asia, Metro Manila and Jakarta above all. One with terrible traffic and dense slum areas, where the real challenge is getting modern transit through it.

At first I planned to write my own generator, like the ones for parking lots. Then work got busy, and the project sat on the shelf for a few months. When I came back to it, I found Placemaker, which already lets you mark an area and fill it. There was no point in building that part again, so Eskinita became an add-on to Placemaker, and I could put my time into the settlements themselves.

## What it does

- **Five layouts:** Grid; Grid with slanted cross streets; Grid with a single cross street; Organic; Messy.
- **Clusters, not single houses:** blocks of 9 to 36 homes, two, three and four floors side by side, that lap over each other's edges, with loose shacks between them.
- **Corner houses:** where two lanes meet at an angle, or along a slanted edge, a house with a triangular plan stands in the point. A few per settlement, as scenery.
- **Or loose shacks:** separate houses at odd angles with crooked passages between them. **Houses stand** switches between wall to wall, loose, or both. People live in all of them; only shacks in the last gaps, where no home reaches a lane, are scenery.
- **As crowded as the real thing:** five hectares have room for about 1,000 (loose) to 3,000 (wall to wall) households. In Manila, the same space holds roughly 1,300 in [Baseco](https://www.philatlas.com/luzon/ncr/manila/barangay-649.html) and 2,300 in [Parola](https://tao-pilipinas.org/files/projectprofiles/peoplesplan/parolacdp.pdf). Households of one to nine people, usually three or four, move in over time as the city attracts them.
- **Homes that work:** residents, power, water, garbage, and access for fire engines, ambulances and police. No zoning needed.
- **Very narrow one-way lanes**, about 4 m in all, and walking alleys of 1.6 m. Every lane connects to the city, and ordinary drivers do not use them as shortcuts.
- **Hills:** lanes run along the slope and climb at an angle. Homes stand on posts where it is too steep to level the ground.
- **Out over the water:** homes on posts, with the game's own piers as alleys, as far as the area you draw and up to 10 m of water. People live up to about 48 m out from the last lane on land; beyond that the houses are scenery, because the game gives homes no access from a pier.
- **Worn ground:** concrete, cracks, oil, dirt and broken kerbs instead of a clean road. Basketball courts, too.

![Lanes along a hillside, and boardwalks from a shore](docs/hills-and-shore.jpg)

*Plans from the automated tests: a hillside, and a shore. Yellow homes stand on posts.*

![A village on posts](docs/over-the-water.jpg)

*Plan from the automated tests. People live in the red and the gold blocks; the pale houses along the piers are scenery.*

**This is a beta.** Seen working in the game with Placemaker 2.0.3: packed settlements on flat ground, homes on posts, large pier networks, corner houses, and thousands of families moving in. **Hills and loose shacks are mostly tested outside the game.**
Please try it on a copy of your city. A save refers to the homes and lanes this mod creates, and to the houses, so keep both installed: without them they are missing.

## Install

1. Install Placemaker.
2. Download `Eskinita.dll` from [Releases](https://github.com/archondigital-modding/eskinita/releases) and put it in `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\Eskinita\`.
3. Import the houses from [Eskinita Slum Assets](https://github.com/archondigital-modding/eskinita-slum-assets). Homes on posts need the `ESKTubigan` ones.

Only Placemaker is required.

### Optional: RealVision Decals

[RealVision Decals](https://github.com/MiguelRita/RealVision-Decals) (on Paradox Mods, loaded through Extra Assets Importer) gives a dirtier look. Everything works without it.

- **Lanes and basketball courts:** the mod finds the pack by itself and uses its worn paving, oil, dirt and kerb decals. Switch this off with **RealVision decals** in the settlement's options.
- **Houses:** see [Add RealVision](https://github.com/archondigital-modding/eskinita-slum-assets#optional-more-wear-with-realvision) in the asset repository.

**Sharing a city?** A save remembers the decals in it. Made with RealVision, it will miss those decals for people who do not have the pack. For a city you want to
share, turn **RealVision decals** off before you make the settlement.

Buildings of your own whose name starts with `PH` or `ESK` are used as well.

## Build

```
dotnet build Mod/Loader/Eskinita.csproj -c Release -p:ManagedPath=<game>/Cities2_Data/Managed -p:PlacemakerBin=<full path of the folder with Placemaker.dll>
dotnet test Mod/Tests -p:ManagedPath=<game>/Cities2_Data/Managed -p:PlacemakerSource=<Placemaker source>
```

## AI disclosure

The code and texts of this mod were written with AI, using my own agentic AI workflow. I am a developer by profession, and it is the same DevOps and CI/CD workflow I use for my clients. I decide what gets built and test it in the game. The source code has been
through a security review, also done with AI tools: see [SECURITY.md](SECURITY.md).

## Licensing

| Part | Terms |
|---|---|
| This mod's code | GPL-3.0, see `LICENSE`. Placemaker, which it builds on, is GPL-3.0 too |
| The houses | In their own repository: CC BY 4.0, **except the real ads on them** (GCash, Maya, Globe and others), which belong to their owners. See [the details there](https://github.com/archondigital-modding/eskinita-slum-assets#licensing) |
| RealVision Decals (optional) | Not included and not changed. The mod only refers to its decals by name when you have installed it. CC0 according to its author |

This mod contains no advertisements itself. It is a free fan project, not made or endorsed by Colossal Order, Paradox Interactive or any brand shown on the houses.

Thanks to everyone in `CREDITS.md`. If you like it: [buymeacoffee.com/archondigital](https://buymeacoffee.com/archondigital).
