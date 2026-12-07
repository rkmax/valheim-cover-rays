# Changelog

## 1.0.0 (2026-12-07)

First release.

- Beds show comfort: the level the game computes at the spawn point and each comfort piece within 14 m, marked as counting, covered by a better piece of its group, duplicate, off, or out of range by how many metres.
- The label lists every surroundings condition the game checks for the piece, each marked OK, FAIL or info with its measured value: fuel, ore, smoke, terrain and water for fires and smelters, fire heat for stations, beds and eggs, sleep conditions for beds, biome and daylight for beehives, wind and power for windmills, fermentation progress.
- New targets: windmills, wisp lures, crops and saplings, and eggs on the ground.
- Rays are coloured by whether they help or hurt the piece: blocked rays are red for beehives, windmills and wisp lures.
- Other checks are drawn too: the fire's solid-above ray, the plant's sky ray and free-space ring, the egg's heat sphere and the wisp lure's area.
- Watch messages fire when any condition flips, not only cover, and name the conditions that changed.
- Hotkey (`F8`) draws the game's 17 cover rays for the fire, fermenter, bed, crafting station, smelter or beehive under the crosshair, green when blocked and red when open, with a label showing cover, the piece's threshold, roof and state.
- The inspected piece is watched; a message names it, its new state and cover whenever that state changes.
