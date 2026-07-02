# Vehicle world-streaming fix (Comet Speedster & all slave vehicles) — 2026-06-19

**Symptom (reported):** riding the Comet Speedster, the world didn't load around the
player as they drove away from the summon point ("NPCs don't load like on a mount").
Investigation also surfaced: constant chat zone enter/leave spam for far-away zones,
"You have entered a closed zone … leave immediately!" sea-zone warnings + drowning,
and a disconnect when exiting the vehicle. Mounts and ships were fine.

Two independent root causes, both fixed here.

## Root cause #1 — runaway occupant position (the big one)

When a character boards a slave vehicle, `SlaveManager` parented them to the vehicle
transform but **never reset their local (seat) offset**. The `Transform.Local` kept the
character's *pre-board world position* (~11k,12k), so the occupant effectively sat
~17 km from the vehicle origin. As the vehicle rotated while driving, the occupant's
derived world position orbited that 17 km radius → flung all over the map.

Diagnostic proof (POSDIAG, driver while seated):
```
parent=none            local=(11062,12855,160)            <- unparented: local == world (ok)
parent=Comet Speedster local=(-16566.2, 3695.5, -156.1)   <- CONSTANT, ~17km offset
                       rootWorld=(11073,12880,..)          <- vehicle correct, in Marianople
                       world=(7195,29291) (21719,24612)..  <- occupant flung out to sea & back
```
That wrong world position is what produced: out-of-bounds `GetZoneId` FATALs, rapid
zone flipping (chat spam), "closed zone" sea-zone warnings + drowning, and the exit
disconnect. NPC/region visibility also never settled because the occupant's zone was
never stable.

**Fix:** after parenting, reset the seat offset to zero — exactly what `MateManager`
(mounts) already does (`character.Transform.Local.SetPosition(0, 0, 0); // correct the
position of the character`), which is precisely why mounts always worked and vehicles
didn't. The equivalent line in `SlaveManager` existed but was commented out
(`//character.Transform.Local.SetPosition(0, 0, 2, 0, 0, 0); // hotfix … за штурвалом`).
See `SlaveManager.cs.diff`. Applies to driver + all passenger seats (the attach path is
shared).

## Root cause #2 — synchronous terrain streaming can't keep up with fast vehicles

Terrain cells load lazily and **synchronously** via `WorldCell.VerifyCellLoaded()`
(heightmap + bai read from the client pak) the first time anything touches a cell.
On the tick thread this stalls the whole tick (observed `TickManager - Tick took
300–480ms` spikes). At vehicle speed the player crosses cells faster than they load,
so the car visibly "stops every few seconds to load" and the world streams in late.
Mounts are slow enough to keep up; ships run on the physics thread. `PreLoadTerrain`
is vestigial in this build (only gates a log line — does NOT eager-load).

**Fix:** new `TerrainPreloadManager` — a dedicated background thread that pre-warms the
cells in a 2-cell (~2 km) radius around every player every 500 ms, off the tick thread.
`VerifyCellLoaded()` is idempotent and per-cell locked, so by the time the tick touches
a cell it's already `Loaded` and never stalls. See `TerrainPreloadManager.cs` (new file)
and `GameService.cs.diff` (one-line `TerrainPreloadManager.Instance.Start();` in startup).

## Files
- `SlaveManager.cs.diff` — seat-offset reset on board (fix #1)
- `TerrainPreloadManager.cs` — new background cell pre-loader (fix #2)
- `GameService.cs.diff` — start the preloader during boot (fix #2)

## Verified live (user, 2026-06-19)
Built clean via `scripts/build-deploy.sh`, 0 boot errors. Player drove the Comet
Speedster around Marianople: no drowning, no closed-zone/chat-zone spam (chat stays in
the actual zone), NPCs load while driving, driving is smooth, no disconnect on exit.
Zero `out of bounds` FATALs after the fix booted (were continuous before).

## Revert
Originals saved on the host at `~/aaemu-50-src/.vehfix-backup-2026-06-19/`. To revert:
restore `SlaveManager.cs` + `GameService.cs`, delete `TerrainPreloadManager.cs`, rebuild.
