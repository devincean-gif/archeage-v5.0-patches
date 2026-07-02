> **CORRECTION (2026-06-16):** the PhysicsManager "skip empty worlds" change in this
> patch was **REVERTED** — it broke Transfer carriages (skipped the physics step for the
> rider's world, which non-boat vehicles still depend on). PhysicsManager.cs.diff has been
> REMOVED. The physics-slow log noise is instead silenced via an NLog drop rule
> (`*PhysicsManager*` Warn) — see the updated NLog.config here. The real tick-stall cause
> (GC pauses) is fixed separately in ../server-gc-and-stability/.

# Log-noise / performance cleanup (2026-06-16)

Eliminated a ~85,000 WARN/hour log flood on the 5.0 eval (user) that was wasting
string-formatting + disk I/O and burying real signals. Steady-state idle WARN
afterwards: **0**. Server boots clean (0 errors), all four fixes verified live.

Baseline was measured on the from-source 13.06 build, 1 player online: Server.log
= 8.1 MB / 85,019 WARN lines in ~1 h (~21/sec).

## Changes

### 1. DoodadManager spam  (~60,000/hr  ->  0)
Benign "missing doodad function data" warnings from the trimmed AAFree game data
(`No function list found for funcGroup Id`, `No coffer functions found`,
`No phase function templates found for FuncType:*`). The data is intentionally
trimmed by upstream; the doodad just no-ops. **Silenced in NLog**, not "fixed".
- `NLog.config`: added `<logger name="*DoodadManager*" minlevel="Warn" maxlevel="Warn" final="true" />`
  (drops only Warn-level DoodadManager; Info load lines + real Errors still flow).
- Also bumped the file target `minlevel` Debug -> Info (kills per-packet PacketMarshaler DEBUG spam).
- Applied to BOTH `~/aaemu-50/Game/NLog.config` (runtime) and `~/aaemu-50-src/AAEmu.Game/NLog.config` (source).

### 2. PhysicsManager threads slow  (~16,800/hr  ->  0)   -- see PhysicsManager.cs.diff
One physics thread per world (`Physics-<world>`), all targeting 25 TPS (40 ms) from
`World.json TargetPhysicsTps`. On the 4-core i5-3570K, dozens of per-world threads
(incl. EMPTY instances nobody is in) contend and run 68-74 ms late.
Two-part fix:
- **work-skip gate**: after draining pending actions, `if (_bodies.Count == 0) continue;`
  -> empty/idle worlds skip snapshot + `_physWorld.Step()` + all ship loops. Frees CPU.
- **warn-gate**: the "running slow" warn fires at the top of the loop on thread WAKE-UP
  latency, *before* the work-skip gate, so the gate alone did NOT silence it. Real fix:
  only `Logger.Warn(...)` when `_bodies.Count > 0`. An empty world being late is meaningless
  noise; a loaded world (player on a boat) falling behind still warns = the signal we want.
Full 25 TPS is preserved wherever a ship/slave exists.

### 3a. SpecialtyManager duplicate bug  (5,412/boot  ->  0)   -- see SpecialtyManager.cs.diff
NOT duplicate data (all 5,412 ids are unique). A copy-paste bug: an unconditional
`_specialtyBundleItems.Add(...)` followed by a guarded `if (!ContainsKey) Add else Warn`
-> the guard always saw the key it just added -> logged "Duplicate" once per row.
Removed the redundant unconditional Add. Also removes a latent ArgumentException crash
risk. (~92 `_specialtyBundleItemsMapped` warns remain = a *different*, real itemId/bundleId
dupe; minor, left as-is.)

### 3b. npc_mount_skills duplicate data  (1,403/boot  ->  0)   -- see npc_mount_skills-dedup.sql
Real exact-duplicate `(npc_id, mount_skill_id)` rows in the static sqlite data.
MateManager loads, warns, then skips them. De-duped `compact.sqlite3`:
2,875 rows -> 1,472 distinct pairs. Functionally a no-op; just silences the warns.

## Apply (after a fresh checkout / rebuild)
1. NLog: ensure `NLog.config` (this folder) is at `~/aaemu-50/Game/NLog.config`
   AND `~/aaemu-50-src/AAEmu.Game/NLog.config`.
2. Code: the .diff files are already baked into `~/aaemu-50-src`; rebuild via
   `scripts/build-deploy.sh` (do `rm -rf AAEmu.Game/bin AAEmu.Game/obj AAEmu.Commons/{bin,obj} /tmp/pub50`
   first -- incremental publish can silently miss source edits).
3. sqlite: `sqlite3 ~/aaemu-50/Game/Data/compact.sqlite3 < npc_mount_skills-dedup.sql`
   (rsync in build-deploy.sh excludes Data/, so the de-dup persists across rebuilds).

## Verify
Reset the log and sample idle (deleteOldFileOnStartup does NOT reliably wipe across
restart, so cumulative counts mislead -- the tell is first==last timestamps at the old boot):
`: > ~/aaemu-50/Game/Logs/Server.log; sleep 30; grep -aoE '\[(WARN|ERROR|FATAL)\]' ... | sort | uniq -c`
Expected: 0 WARN at idle.

## Open (minor, future)
Idle physics threads still wake at 25 Hz (cheap, but ~750 wakeups/sec across all empty
worlds). Could sleep longer when idle to cut scheduler churn. Not needed (load ~0.7).
