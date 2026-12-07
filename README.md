# CoverRays

Your fermenter says "Exposed" and you can't tell which wall is missing? Aim at it, press `F8`, and see what the game checks and what fails.

Works on fires, fermenters, beds, crafting stations, smelters (kiln, blast furnace and the rest), windmills, beehives, wisp lures, crops and saplings, and eggs on the ground.

## How it works

Aim at a piece and press `F8`:

- A label above it lists every check the game does for that piece, each marked `OK` or `FAIL` with the value, for example `FAIL  cover >= 70%: 59% (10/17)`. The first line is the result, for example `fermentation restarts: exposed`.
- When cover matters, you see the game's 17 cover rays. Green rays help, red rays hurt. For a fermenter, bed, station, fire or egg a ray that hits a wall is green; for a beehive, windmill or wisp lure, which want open space, it is red.
- Other checks are drawn too when they have a shape, like the fire's "something solid right above it" ray or the egg's heat sphere.
- The piece stays watched: when something changes (it got covered, the fire went out), a message tells you what changed.

Press `F8` again on the piece to stop watching it. Press `F8` while aiming at nothing to hide the rays. You can watch several pieces at once. Rays show through walls so you can see the ones that run inside them.

## What it checks

**Fermenter:** under a roof, and cover at least 70%. If not, the game restarts the fermentation every 10 s.

**Crafting station:** for stations that need it, a roof, 70% cover and a fire nearby.

**Bed:** under a roof and 80% cover (needed to claim it). To sleep: it is your bed, it is sleeping time, no enemies around, fire heat at the bed, and you are dry. It also shows your comfort level and each comfort piece in range: whether it counts, is beaten by a better piece of the same kind, is a duplicate, is unlit, or is too far (and by how much). Without shelter nothing counts and comfort stays at 1.

**Fire, hearth, braziers, torches:** lit, has fuel, not buried, nothing solid right above it, smoke can escape, not under water, wind below 0.8 or 70% cover, and dry weather or a roof. Failing the last two makes some fires burn low and others go out.

**Smelter, kiln, blast furnace and other processors:** fuel, something to process, a roof when needed, smoke can escape, and the windmill turning for the ones it drives.

**Windmill:** enough wind, and how much of the propeller is covered. Power drops with each blocked ray.

**Beehive:** right biome, open space (cover under 25%), daylight, and honey count. Honey grows when biome and space are fine; at night the bees just sleep.

**Wisp lure:** open space (cover under 60%), night, and room for more wisps.

**Crops and saplings:** right biome, cultivated ground, not too hot (Ashlands) or cold (Mountain, Deep North) without a shield, open sky above, and room to grow. Vines also need a wall.

**Eggs:** not stacked, fire heat close by, a roof, 70% cover, and the time left to hatch.

## Settings

`BepInEx/config/rkmax.coverrays.cfg`:

- `Key` (F8): the key.
- `RayDuration` (20): seconds the rays and label stay. `0` keeps them until you press the key again.
- `PollInterval` (2): seconds between checks of watched pieces.
- `MessageType` (TopLeft): where change messages show, `TopLeft` or `Center`.

## Install

Only you need it, nothing on the server. Needs [BepInExPack Valheim](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/).

Download `CoverRays-<version>.zip` from [Releases](../../releases), then:

- **r2modman / Thunderstore Mod Manager:** Settings > Import local mod, pick the zip.
- **Manual:** copy `plugins/CoverRays.dll` from the zip into `BepInEx/plugins` of your Valheim folder.

## Build

```sh
dotnet build src/CoverRays -c Release -p:Deploy=true   # close the game first
```

Valheim installed somewhere else: add `-p:ValheimDir=<path to Valheim>`. `scripts/package.sh` needs bash (Linux, macOS or WSL).

## More mods

Part of [NO fun mods](https://rkmax.github.io/valheim-no-fun-mods/), the index of my Valheim mods: each one removes something the game makes you suffer.

## Credits

Original mod: made from scratch, not based on or inspired by any other mod.

## License

[MIT](LICENSE)
