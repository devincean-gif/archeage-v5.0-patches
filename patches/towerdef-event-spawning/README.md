# patches/towerdef-event-spawning

Server-driven TowerDef (Crimson Rift / Crimson Omens) event system for AAFree 5.0.7.0 (13.06 from-source build).
Built + deployed 2026-06-22..24. Runs live on the Trycoo box (YOUR_SERVER_IP), auto-cycling stably.

## What it does
The trimmed AAFree dataset shipped the rift NPCs (target + flytraps) as **permanent static world spawns** at the
canonical retail spots, so every zone had an always-on rift with all wave mobs stacked on top of each other at boot
(no waves, no schedule, no cleanup). This replaces that with a proper server-driven event.

- **Scheduler** launches each Crimson Rift at its in-game `tod`: **id 3 (Cinderstone Moor)** + **id 5 (Ynystere)**
  at 12:00, **id 6 (Auroria)** at 18:00. Dedupe = 3 real hours.
- **Random spot per occurrence** (like retail): id 3 has 3 candidate spots, id 5 has 2, id 6 has 1. One is chosen
  at random each time.
- **Waves**: prep wave -> flytrap summoner waves (their OnSpawn skill -> Plot -> SpawnEffect spawns the combat mobs,
  existing engine code) -> kill targets advance the wave -> final wave spawns the 2 Hounds of Kyrios (Auroria also
  gets the 3rd boss, Anthalon, npc 8952). Ends on `force_end_time` (1h) or `/towerdef end <id>`.
- **Cleanup**: all spawned entities (target, flytraps, and SpawnEffect combat mobs) are tracked and despawned on end.

## Files
### New (source/)
- `Core/Managers/TowerDefManager.cs` — the engine (schedule, start, wave advance, kill tracking, end, spot config).
- `Models/Game/TowerDefs/ActiveTowerDefEvent.cs` — runtime per-event state.
- `Models/Game/TowerDefs/TowerDefSpot.cs` — candidate spot + per-event config (spots list + AutoStart).
- `Models/Tasks/TowerDefs/{TowerDefWaveTask,TowerDefEndTask,TowerDefScheduleTask}.cs`
- `Scripts/Commands/TowerDef.cs` (saved as TowerDef.command.cs) — GM command.

### Edits (diffs/, vs pristine 13.06)
- `GameData/TowerDefGameData.cs` — added `GetTowerDef(id)` accessor; hardened load `return`->`continue` so one
  orphan prog/target row no longer aborts the whole load.
- `Models/Game/NPChar/Npc.cs` — `DoDie` calls `TowerDefManager.OnNpcKilled(this)` for kill tracking.
- `Models/Game/NPChar/NpcSpawner.cs` — `DoSpawnEffect` calls `RegisterSpawnedEntity(npc, caster)` so Plot-spawned
  combat mobs are tracked for cleanup.
- `GameService.cs` — `TowerDefManager.Instance.Load()` at startup.

### Runtime data (NOT built; live in Game/Data/, preserved across build-deploy)
- `TowerDefSpots.seed.json` — the 6 canonical spots (id3 x3, id5 x2, id6 x1), auto-seeded from the native spawn
  coordinates. Lives at `~/aaemu-50/Game/Data/TowerDefSpots.json`. Editable in-game via `/towerdef setspot`.
- **Native spawn suppression**: 31 rift entries (target + flytrap UnitIds 8051/8052-8055, 8828/8830-8848,
  8953/8954-8958) were removed from `~/aaemu-50/Game/Data/Worlds/main_world/npc_spawns_main.json`.
  Backup: `npc_spawns_main.json.bak-towerdef-suppress-20260624-*`. (Data/ is excluded from build-deploy rsync,
  so both the seed and the suppression persist across deploys.)

## GM command `/towerdef`
- `list` — active events (id, step, entity count).
- `spots` — configured events + their candidate spots.
- `start <id> [here]` — start now at a random spot (or `here` = your position).
- `startall` — start every configured event now (simulates the noon trigger).
- `next <id> <step>` — manually advance to a wave (skip the prep timer for testing).
- `end <id>` — force-end + cleanup.
- `setspot <id> [auto]` — append your current position as a candidate spot; `auto` enables the scheduler for that event.
- `clearspots <id>` — remove all candidates for an event.

## Status
- **Server-side PROVEN** over ~9 days of auto-cycles: schedule, random-spot rotation, zone auto-resolve, wave 0->1,
  force-end cleanup, 0 errors. Runs stable.
- **Pending in-game verification** (needs players killing mobs): kill-based wave 1->2->3 advancement, visual of
  flytrap -> combat mobs, and the bosses. With nobody online, an event holds at wave 1 until the 1h force-end
  (expected — kill targets never met).
- Backups of edited sources: `~/aaemu-50-src/.towerdef-backup-2026-06-22/`.

## Notes / TODO
- Cinderstone (id 3) 3 seed spots are clustered (~30m) in the AAFree data; for true spread, `/towerdef setspot 3`
  at the 3 real map locations.
- Client-side rift marker/UI broadcast is only sent to the GM who runs `/towerdef start`; scheduled auto-starts
  spawn the NPCs but do not broadcast the rift UI to all players (v1 scope).
- Other (non-CR) TowerDef events may also have native always-on spawns not yet suppressed.
