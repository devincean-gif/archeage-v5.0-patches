# npc-cave-float-clamp — stop NPCs floating up through cave roofs when chasing

## Symptom
In caves/indoor areas, any NPC that aggros and chases the player **floats up through the
roof toward the surface** (e.g. Wizard Eridel + Mining Supervisors). Melee becomes
impossible because the mob ends up at surface height above the cave.

## Root cause
NPC movement resolves its Z each step via `TrackAndStoreCoordinates.GetReferenceHeight`.
Within ~`SpawnHomeXyRadius + SpawnHomeBlendBand` (~7m) of spawn it trusts the spawn Z, but
beyond that it asks `WorldManager.GetHeight(zone, x, y, refZ)`. That is *supposed* to be
cave-aware (it raycasts the `StaticGeometryIndex` collision mesh for raised floors/cave
bottoms), but on this server the cave collision/geodata isn't present:
- `main_world` is missing `server_ai_geo_data.sqlite3` (none generated; `GeoDataMode=false`).
- The trimmed 5.0 game_pak doesn't ship the cave collision mesh, so the static-geometry
  raycast returns nothing.

So `GetHeight` falls back to the **terrain heightmap = the surface above the cave**, and the
mob "climbs" to surface level. It self-reinforces tick to tick (refZ rises with it).

## Fix (Option A — heuristic clamp; proper geodata fix is Option B, TODO)
`GetReferenceHeight` now passes every terrain-derived height through `ClampGroundRise`:
if the resolved height is more than `World.SpawnHeight.MaxGroundRise` metres **above** the
NPC's current reference Z, it's treated as the surface above a cave/overhang and the NPC
**keeps its current Z** (stays on the cave floor and chases horizontally) instead of snapping
up. Gentle slopes step up far less than the threshold and pass through unchanged.

- New tunable config `World.SpawnHeight.MaxGroundRise` (default **8.0m**, 0 = disable).
  Live-tunable in `World.json` via autoReload.
- Applied to all four terrain returns in `GetReferenceHeight` (Ai-null, blend band, navmesh,
  heightmap fallback).

Files: `AAEmu.Game/Models/Game/NPChar/TrackAndStoreCoordinates.cs`,
`AAEmu.Game/Models/Game/Configurations.cs`, `Configurations/World.json`.

## Tuning
- Mobs still leak up in a cave -> lower `MaxGroundRise` (e.g. 5).
- Mobs stutter / won't climb a legit steep hill -> raise it (e.g. 12).

## Revert
Originals in user `~/aaemu-50-src/.cavefloat-backup-2026-06-17/` and repo `original/`.

## TODO (Option B, later)
Generate `server_ai_geo_data.sqlite3` for main_world (SaveGeoDataMode / a geodata pass) and
set `GeoDataMode=true` — proper cave-aware heights/pathing. Likely needs the full collision
geometry that the trimmed pak may lack; verify before investing.

## Follow-up: 2D leash (same patch)
After the float clamp, cave NPCs **reset combat the instant they were attacked**. Cause:
`BaseCombatBehavior.ShouldReturn` (used by `AttackBehavior` → `Ai.OnNoAggroTarget()`) measured
leash distance in **3D**. The NPC's `IdlePosition.Z` is resolved to the *surface* above the
cave (same missing-geodata reason), so once the clamp correctly held the NPC on the cave floor,
the vertical floor↔surface gap read as 50–200m "from home" → instant leash. (Before, the float
climbed toward that surface home Z, so it didn't trip.)
Fix: `ShouldReturn` now uses **horizontal (2D) `Vector2.Distance`** for both
distance-to-target and distance-to-idle — leashing on horizontal wander only, ignoring the
broken cave Z. File: `AAEmu.Game/Models/Game/AI/v2/Behaviors/BaseCombatBehavior.cs`.

## Option B (geodata recording) + forgiving lookup (2026-06-17)
- Enabled SaveGeoDataMode (World.json): walking a cave with /sg true records floor points (ReportClientHeight -> navmesh triangles, only where client Z differs from terrain >0.5m = caves). Persists to MySQL navigation_mesh_raw, reloaded at boot; GetCorrectNpcHeight reads it.
- Made GetCorrectNpcHeight FORGIVING: if no triangle strictly contains the point, use the nearest recorded floor within 3m whose Z is within MaxGroundRise of the ref Z (same level). Avoids needing perfect carpet coverage. Walk a cave once (lawn-mow ~1m); Supervisors/Eridel etc. need their own areas walked.

## Geodata recording workflow (build the cave-floor data for the community package)
- `SaveGeoDataMode` records a navmesh floor sample wherever a player walks and their Z differs
  from the terrain heightmap >0.5m (caves/raised floors). Toggle in-game: `/sg true` / `/sg false`.
- Now set **persistently** in World.json (`SaveGeoDataMode: true`) so it survives restarts/deploys
  and records EVERY cave anyone walks. (`/sg false` stops it for the current runtime; a restart
  re-enables it from World.json.) **⚠️ build-deploy.sh rsyncs World.json from source on every deploy
  — it does NOT exclude it — so set this in the SOURCE `AAEmu.Game/Configurations/World.json`, not
  just the live one, or it reverts to false.**
- Data persists in MySQL `navigation_mesh_raw` (+ compacted `navigation_mesh`), keyed by zone_id,
  reloaded at boot. Recorded so far: zone 144 (~12k) + zone 195 (~5.6k).
- Plan: walk every cave (SaveGeoDataMode on), then `scripts/dump-navmesh.sh` to export
  `navigation_mesh_raw`/`navigation_mesh` as SQL for the community package.
- **Before community release:** set `SaveGeoDataMode: false` again (ship the recorded DATA, not the
  always-on recorder), and apply the source patches + import the SQL dump.
