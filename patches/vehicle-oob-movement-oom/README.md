# Vehicle out-of-bounds runaway → server OOM fix + map-open desummon fix (2026-06-22/23)

## Symptom
Riding a **Cogwheel Longboard** (a slave vehicle) toward Marianople, the player was suddenly
flung across the map and **everyone got disconnected**. The Game server process had been
**OOM-killed** by the kernel (`aaemu-game-50.service`, Result: oom-kill). The VM has only 14 GiB
RAM and the unit was set `Restart=no`, so the server stayed dead.

## Root cause (confirmed from logs)
The vehicle ran away — the client streamed positions that left the valid world region.
`CSMoveUnitPacket` (`VehicleMoveType` case) trusted the client `vmt.X/Y/Z` and `SetPosition`'d
the slave **with no bounds check**. The driver is parented to the slave, so the player was
dragged to ~x:-7000 y:25000 (`SusManager` logged 3,800–7,300 m/s). That produced a flood of
`WorldManager.GetZoneId(): Coordinates out of bounds` FATALs, constant region/visibility churn,
ticks ballooning to 5.7 s, and memory climbing to 14 G + 3.6 G swap → OOM. The earlier
`vehicle-world-streaming` seat-offset fix and `cinematic-vehicle-dismount` fix were both live
but did not stop it (`SlaveManager.GetIsMounted()` returned null mid-runaway, so nothing
despawned the board).

## Fix — three parts

### 1. Out-of-bounds movement guard (the real OOM fix)
- New `WorldManager.IsPositionValidForWorld(worldId, x, y)`.
- In `CSMoveUnitPacket`, both `VehicleMoveType` and `UnitMoveType` now **reject** a move whose
  resulting position leaves the valid world region (root / un-parented objects only — parented
  units use relative coords and are bounded by their parent).
- Vehicle case additionally `ForceDismount()` + `RemoveAndDespawnAllActiveOwnedSlaves()` to free
  the rider from the runaway board.
- Per-character 5 s log throttle on rejections; the `GetZoneId` out-of-bounds log is downgraded
  from `FATAL` to a 5 s-throttled `WARN` (the un-throttled flood was itself feeding the OOM).

### 2. systemd crash safety net
`aaemu-game-50.service`: `MemoryHigh=10G`, `MemoryMax=12G` (a runaway is now OOM-killed inside
its own cgroup, leaving the 14 G host responsive instead of the kernel firing host-wide),
`OOMScoreAdjust=400`, `Restart=on-failure`, `RestartSec=15`, StartLimit 5 / 300 s. Replaces the
old `Restart=no` that left the server dead after a crash.

### 3. Cinema dismount REMOVED (supersedes `../cinematic-vehicle-dismount/`)
The `cinematic-vehicle-dismount` patch hung dismount/despawn logic on the cinema-start packets.
But the client sends **`CSStartedCinema2Packet` (opcode 0x071) very frequently** — on **map open
(M)**, camera changes and other UI actions, not only real cutscenes — so it **desummoned the
player's mount on every map-open**. All dismount/despawn logic is removed from both
`CSStartedCinema2Packet` and `CSStartedCinemaPacket` (the `OnCinemaStarted` event call in the
latter is kept). Runaway/orphan recovery is now fully covered by part 1 above plus the existing
`../stuck-rider-autorecover/` "invalid target while attached → ForceDismount" path.

## Deploy note (learned the hard way)
**Always `systemctl stop` the service before copying the new `AAEmu.Game.dll`, then start.**
Hot-swapping the dll under the running process corrupts .NET lazy JIT →
`BadImageFormatException: Bad IL range` → disconnects until restart.

## Verification
Confirmed in-game by Devin 2026-06-23: clean ride into Marianople (no OOM, memory flat ~4.5 G),
and opening the map (M) no longer desummons the mount.

## Files
- `WorldManager.cs.diff` — `IsPositionValidForWorld` helper + throttled out-of-bounds log
- `CSMoveUnitPacket.cs.diff` — OOB guard for `VehicleMoveType` + `UnitMoveType`, throttle helper
- `CSStartedCinema2Packet.cs.diff` — dismount logic removed
- `CSStartedCinemaPacket.cs.diff` — dismount logic removed (event call kept)
- `aaemu-game-50.service.diff` — memory caps + auto-restart
