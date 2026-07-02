# Transfers (ferries/airships) stuck, sunken, or flying — missing paths + cell offset (2026-06-24)

## Symptom
Public transports were broken and **blocking gameplay**: "Birchkeep Rowboat" ferries parked where
carriages collided with them, the "Austera Extension 2"/White Arden airships sat in the ground on top
of quest NPCs, and after a first fix attempt ships appeared **flying high / clipping through town**,
making cities impassable.

## Root cause (two layers)
1. **Transfer route files weren't loaded.** `TransferManager` reads routes from client files
   `game/worlds/<world>/level_design/zone/<zoneId>/client/transfer_path.xml` via `ClientFileManager`,
   and none were present (startup logged **270** `TransferSpawner - PathName: <x> not found`). With no
   path a transfer can't travel, so it sits stuck at its spawn point.
2. **The per-path cell offset was never applied.** `transfer_path.xml` `Pos` values are relative to the
   path's own cell — given by the `cellX`/`cellY` attributes on each `<Transfer>` node — not the zone
   origin. The loader read `cellX`/`cellY` into `TransferRoads` but `ZoneManager.ConvertToWorldCoordinates`
   only adds the zone origin, so every transfer was offset by `(cellX,cellY) * 1024` units, dropping
   ships onto the wrong terrain (flying / clipping / stuck). (Quest spheres don't hit this — their `.g`
   files carry no cell attributes and are already zone-origin-relative.)

   Verified: zone 244 (White Arden), birchvil_ferryboat point Pos `(1276,1627,155)` with `cellX=1 cellY=1`.
   Without offset → world `(9468,11868)` (~1km off, on land). With offset → `(10492,12892)` — on the
   water by the dock, next to the player at `(10259,12599)`.

## Fix
1. (data) Imported all **162 `transfer_path.xml`** (~750KB) from the client extract into the existing
   `~/aaemu-50/Game/ClientData/game/worlds/.../` source (same `ClientData.Sources` used for spheres).
   Missing-path warnings dropped **270 → 27** (the 27 left are dev/test routes: `hwang_test_*`,
   `TransferPath1`, `lute01/02`, `andelph_inner*`, etc. — harmless).
2. (code, `TransferManager.cs`) After `ConvertToWorldCoordinates`, add `transferRoad.CellX * 1024f` to X
   and `transferRoad.CellY * 1024f` to Y, so path points land at their true world position.

## Files
- `TransferManager.cs.diff` — apply per-path cell offset
- (deploy) `transfer_path.xml` import into `ClientData/` (not in repo; client data)

## Status
Build clean (0 errors), deployed service-stopped. In-game: the stuck ferries cleared out of the city
(now on their water routes). Pending full confirmation of every route; the "Austera Extension 2" airship
may still need its spawn disabled if its route doesn't resolve.
