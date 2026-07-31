**Fix: the world is stuck full of saplings — wild trees and plants never mature (AAEmu / AAFree 5.0)**

**Symptom:** every wild grove is seedlings. A Rubber Tree shows "Time left: 4h 50m" no matter how long the shard has been up, and never becomes a choppable mature tree.

**Cause:** `Doodad.EnsurePersistentWorldState()` only marks a static world doodad persistent when a **player** interacts with it:

```cs
if (caster is not Character) return;
```

Growth is timer-driven with no caster, so a growing world doodad is never saved and respawns at its start phase every boot. Telltale sign: `world_doodads` had only **87 rows** on a shard up for weeks — those 87 are things someone chopped or harvested.

Spawn data compounds it: wild groves carry `funcGroupId: 0`, so the server falls back to the `kind = 1` start phase, which for every growable is the seedling. A Rubber Tree then needs 34m18s + 2h17m12s + 2h51m30s = **5h43m of uninterrupted uptime** to mature — longer than most shards stay up. On our world that is **138 templates / 53,498 spawns**: Oyster 6545, Lemon 4807, Coral ~7800, Cedar 2568, Olive 2448, Ginseng 2325.

Player-planted crops were never affected — `doodads` stores absolute datetimes, so those keep real-world deadlines.

**Fix:** almost everything needed already existed — `world_doodads` save/restore, `OverridePhaseTime` mid-phase resume (`timeLeft = delay - (UtcNow - PhaseTime)`), and batched saving via `_dirtyDoodads` / `FlushSaves()`. The `FuncGroupId` setter already calls `ScheduleSave()` when `IsPersistent`. So the fix is just to set the flag:

```cs
// in the FuncGroupId setter, after CurrentPhaseFuncs is assigned
if (!IsPersistent && ShouldPersistWorldGrowth())
{
    IsPersistent = true;
    SourceTemplateId = Spawner.UnitId > 0 ? Spawner.UnitId : TemplateId;
    ScheduleSave();
}
```

where `ShouldPersistWorldGrowth()` is System owner + has a spawner + a phase func with `FuncType == "DoodadFuncGrowth"`.

**⚠️ The part you must not skip:** `SpawnManager.TryBindPersistentWorldDoodad()` rebinds each persisted doodad by scanning *every* spawner. At 87 rows that is ~9M comparisons and invisible. At 53,498 rows it becomes **~5.5 billion comparisons at every boot** and startup hangs for minutes. Replace it with a `Dictionary<WorldDoodadKey, DoodadSpawner>` built once. Do not ship the flag without the index.

**Result:** boot time unchanged (49s), `world_doodads` 87 → 37,533, zero save or rebind errors. Rubber trees first persisted at boot + 34m18s exactly as their start-phase delay predicts, at phase 1743 with `growth_time = phase_time + 2h17m12s`.

**Known limitation:** promotion happens on a doodad's first *phase change*, not at spawn (`Spawner` is null when `FuncGroupId` is first set), so progress within the very first phase is still lost on restart. Deliberate — promoting at spawn would write ~53k rows in one burst instead of staggering them.

Gated behind `World.PersistWorldDoodadGrowth` (default true), live-tunable with `/reloadconfig`.
