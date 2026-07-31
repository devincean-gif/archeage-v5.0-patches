# world-doodad-growth-persistence

Static world doodads restart their growth clock on every server boot, so slow growers never mature.

## Symptom

The world is full of saplings. A wild Rubber Tree shows "Time left: 4h 50m" no matter how many days
the shard has been running, and never becomes a choppable mature tree.

## Cause

`Doodad.EnsurePersistentWorldState()` only promotes a static world doodad to `IsPersistent` when a
**Character** interacts with it:

```csharp
if (caster is not Character) return;
```

Growth is timer-driven and has no caster, so a growing world doodad is never marked persistent, never
saved, and comes back at its spawn phase on the next boot. That is why `world_doodads` held only 87
rows on a shard that had been up for weeks: those 87 are things a player chopped or harvested.

Spawn data compounds it. Wild groves carry `funcGroupId: 0` in `Data/Worlds/*/doodad_spawns*.json`,
so the server falls back to the `doodad_func_group_kind_id = 1` start phase, which for every growable
is the seedling. A Rubber Tree (template 369) then needs 34m18s + 2h17m12s + 2h51m30s = **5h43m** of
uninterrupted uptime to mature.

Measured on the live shard: 138 templates / **53,498 spawn entries** are affected — Oyster 6545,
Lemon Tree 4807, Green Coral 3931, Red Coral 3901, Cedar 2568, Olive 2448, Cultivated Ginseng 2325,
Rubber Tree 911.

Player-planted crops were never affected: they live in `doodads` with absolute `plant_time` /
`growth_time` / `phase_time` datetimes, so they keep real-world deadlines across restarts.

## Fix

Most of the machinery already existed and is reused as-is:

* `world_doodads` + `PrepareWorldSaveCommand()` already persist phase and all three timestamps.
* `SpawnManager.SpawnPersistentWorldDoodads()` already restores them.
* `Doodad.OverridePhaseTime` already resumes mid-phase — `DoodadFuncGrowth.Use()` computes
  `timeLeft = delay - (UtcNow - PhaseTime)`, so a restored doodad continues instead of restarting.
* The `FuncGroupId` setter already calls `ScheduleSave()` when `IsPersistent`, and
  `_dirtyDoodads` / `FlushSaves()` already batch writes on a 5s throttle.

So the change is only to set the flag, plus the index that makes it affordable:

1. **`Configurations.cs`** — new `World.PersistWorldDoodadGrowth`, default `true`, live-tunable via
   `/reloadconfig`.
2. **`Doodad.cs`** — in the `FuncGroupId` setter, promote to `IsPersistent` when
   `ShouldPersistWorldGrowth()`: System owner, a spawner, and a phase func whose `FuncType` is
   `DoodadFuncGrowth`. Matched by name so it does not depend on the `Funcs` namespace.
3. **`SpawnManager.cs`** — `TryBindPersistentWorldDoodad()` rebound each persisted doodad by scanning
   every spawner. At 87 rows that is ~9M comparisons and invisible; at 53,498 rows it becomes
   **53,498 x 103,628 ~= 5.5 billion** comparisons at every boot. Replaced with a
   `Dictionary<WorldDoodadKey, DoodadSpawner>` built once on first rebind. `TryAdd` keeps the first
   spawner per key, matching the old first-match scan.

Without step 3 this change turns startup into a multi-minute hang. It is not optional.

## Verification

Deployed 2026-07-31 07:51 UTC.

```
07:51:16  service start
07:51:47  Indexed 103302 doodad spawners for persistent world doodad rebinding
07:52:05  Successfully registered on LoginServer        -> 49s boot, no regression
```

`world_doodads` grew 87 -> 37,533 within the hour, with zero `Error saving doodad` and zero
`Failed to rebind`.

Rubber trees were used as a falsifiable check. Their start phase lasts 34m18s, so they should first
persist at boot + ~34m and no earlier:

```
rubber_trees      911            <- exactly the 911 spawn entries in the world JSON
current_phase_id  1743           <- advanced 1742 -> 1743
phase_time        08:26:26       <- predicted 08:25:34, difference is the ~50s spawn lag
growth_time       10:43:38       = phase_time + 2h17m12s, exactly phase 1743's delay
```

## Known limitation

Promotion happens on a doodad's **first phase change, not at spawn**, because `Spawner` is still null
when `FuncGroupId` is first set during `Create()` / `InitDoodad()`. A doodad therefore loses progress
*within its very first phase* if the server restarts before that phase completes. Once it advances
once it is in `world_doodads`, and `SpawnPersistentWorldDoodads()` sets `IsPersistent = true` on load,
so it is covered from then on.

This was confirmed rather than assumed: 8 minutes after boot the persisted templates were exactly
those with 0-2.1 minute start phases (Cucumber 0.5, Potato 0.5, Azalea 1.4, Carrot and Barley 2.1)
while Rubber Tree at 34.3 minutes had zero rows.

Promoting at spawn instead would close the gap but would write ~53k rows in one burst at startup.
Staggering them as doodads mature is the better trade, so the limitation is deliberate.

## Rollback

Set `"PersistWorldDoodadGrowth": false` in `Game/Configurations/World.json` and `/reloadconfig`.
Existing `world_doodads` rows keep loading and restoring; no new ones are written. To also discard
the accumulated state, `DELETE FROM world_doodads WHERE source_template_id > 0` while the server is
stopped — the doodads then fall back to their spawn phase.

## Tunables noticed while tracing this

* `World.GrowthRate` divides every growth delay.
* `ZoneManager.DoodadHasMatchingClimate()` multiplies the delay by 0.73 for a climate-matched doodad.
