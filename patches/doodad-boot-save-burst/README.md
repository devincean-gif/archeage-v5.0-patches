# doodad-boot-save-burst

Two follow-ups to `world-doodad-growth-persistence`. Files: `Doodad.cs`, `SpawnManager.cs`,
`Configurations.cs`.

Status: **built clean (0 err), NOT yet deployed** — needs a world restart to land and to measure.

---

## 1. ~52k redundant doodad saves on every boot — root cause found

### Symptom
Every boot queued ~52,000 doodads for saving and spent ~35 minutes draining them at
1000 rows / ~42 s. Bounded and error-free, but almost pure waste. Baseline from the 2026-07-31
16:26 boot:

```
16:27:54 Doodad save batch: 1000 written, 0 failed, 42478 ms, 52059 still queued
...
17:04:54 Doodad save batch:   59 written, 0 failed,  2540 ms,     0 still queued
```

53,059 queued, 37 minutes to drain. Proven redundant at the time: of 53,150 rows only **173** had
actually advanced a phase.

### Root cause
`ScheduleSave()` is not only called from the `FuncGroupId` and `Data` setters — `DoPhaseFuncs()` and
`DoPhaseFunc()` also end with an **unconditional** `ScheduleSave()`. The boot path reaches it:

```
SpawnPersistentWorldDoodads()          // restores 53k rows, clears IsRestoringFromDatabase
  -> InitDoodad()
    -> PerformPhaseChange()            // 5 ms timer
      -> DoChangePhase(obj, FuncGroupId)   // "change" into the phase it is ALREADY in
        -> DoPhaseFuncs(...)
             DoodadFuncGrowth.Use() schedules the growth timer and returns false
             -> if (!_deleted) ScheduleSave();   // <-- fires for every doodad, nothing changed
```

The phase never moves, so the `FuncGroupId` setter (which is correctly guarded) never fires — but
the tail save does. One save per restored doodad, which is the whole burst.

The `IsRestoringFromDatabase` guard added in `4978bd2` could not catch this: it is deliberately
cleared *before* `InitDoodad()`, and the phase change it triggers is asynchronous (a 5 ms timer), so
the flag would be wrong either way.

### Fix
Thread an `isInitialPhaseSetup` flag from `InitDoodad()`'s `PerformPhaseChange()` through
`DoChangePhase()` into `DoPhaseFuncs()`. On that path only, the tail save fires just when the phase
actually moved away from where it started. `DoChangePhase()` already captured `previousPhase` for
this and was not using it.

Genuine changes are unaffected:

| case | still saves? | via |
|---|---|---|
| growth finished while the server was down | ✅ | `DoodadFuncGrowthTask` advances the phase → `FuncGroupId` setter |
| a phase func advances the phase during init | ✅ | `FuncGroupId != previousPhase` → tail save |
| a phase func changes `Data` during init | ✅ | `Data` setter |
| a fresh (not yet persisted) world growth doodad | ✅ | growth-promotion block in the `FuncGroupId` setter |
| player interaction (`Use`, planting) | ✅ | unchanged — flag is null, old unconditional behaviour |

Only the no-op case stops writing. Fields the setters don't cover (`Scale`, `PhaseTime`) are
re-derived identically from template + `phase_time` on the next boot, so nothing is lost.

### Hypothesis ruled out
The previous suspect was `BuildWorldDoodadKey` coordinate quantisation failing to match persisted
doodads to their JSON spawner, causing fresh duplicates. **Disproven:** the boot log has
**0** `Failed to rebind persistent world doodad` lines against 103,302 indexed spawners.

### Verify after deploy
```
grep -a 'Doodad save batch' ~/aaemu-50/Game/Logs/Server.log | tail -20
```
Expect the boot burst to be gone (a handful of rows at most instead of ~53,000 / 37 minutes).
Then confirm growth still persists — `world_doodads.growth_time` must keep advancing across a
restart rather than resetting.

### Fallback if the burst survives
`World.LogDoodadSaveOriginSamples` (new, default `0` = off) logs a stack trace for the first N
scheduled saves, naming the caller without another build. Set it to ~20 and restart.

---

## 2. `ApplyClimateSettings()` discarded the restored `growth_time`

`InitDoodad()` → `ApplyClimateSettings()` recomputed `GrowthTime = PlantTime + growTime`, throwing
away the `growth_time` `SpawnPersistentWorldDoodads()` had just read from the database — and
re-persisting the recomputed value on the next save.

**Measured impact is small**, which is worth recording so it isn't over-credited later:

- Growth phases repair it ~5 ms afterwards in `DoodadFuncGrowth.Use()`, which recomputes
  `GrowthTime` from `OverridePhaseTime` (the persisted `phase_time`). Growth resume never depended
  on `GrowthTime`.
- `DoodadFuncFinal` phases read `TimeLeft` off `PhaseTime`, not `GrowthTime`.
- So this only corrupted the `growth_time` column for phases that never touch it, and `TimeLeft` is
  a display value.

Fixed anyway because the column was being written wrong. `SpawnManager` now sets
`HasRestoredGrowthTime` on both restore paths (player doodads and world doodads), and
`ApplyClimateSettings()` returns early when it is set. Unlike `IsRestoringFromDatabase` the flag
lives for the object's lifetime, because it has to survive past the point where the restore guard is
cleared.

---

Related: `world-doodad-growth-persistence`, `doodad-save-batching`.
Still open in this area: the shutdown `forceSave` can exceed systemd's 90 s `TimeoutStopSec` and get
SIGKILLed mid-save. Fix 1 shrinks the dirty set enough that it may no longer be reachable — re-check
after this deploy before changing `TimeoutStopSec`.
