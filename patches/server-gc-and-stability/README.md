# Server GC + stability fixes (2026-06-16)

Three independent fixes found during live carriage-jitter debugging with Devin.

## 1. Server GC  (AAEmu.Game.csproj.diff)
The 5.0 build loads terrain/navmesh/spawn data for ALL worlds (incl. dozens of
empty instances) -> ~3.3 GB Large Object Heap. With default *workstation* GC a
routine collection STW-paused ~100 ms, stalling the 100 ms movement tick
(`TransferManager.TransferTick` on `TickManager.OnTick`) -> Transfer carriages
jump and the world "scenery speeds up/slows down" for riders.

Fix: `<ServerGarbageCollection>true</ServerGarbageCollection>` (+Concurrent) ->
GC parallelizes across the 4 cores. Measured (dotnet-counters): idle GC pause
~100 ms -> ~0; idle tick hitches (~120 ms every 10 s) -> 0.

NOTE: contradicts an old prod-1.2 note ("default GC best, don't set gcServer") —
that was the 1.2 regime (16 ms pauses); 5.0 is 100 ms + 3.3 GB LOH, different,
and Server GC clearly helped. Put it in the csproj (not just runtimeconfig) so a
publish regenerates runtimeconfig WITH it (a manual runtimeconfig edit gets wiped
on rebuild).

## 2. Packet crash-guard  (GameProtocolHandler.cs.diff)
A malformed packet can carry an invalid protocol `level` (e.g. 0; `level` is read
straight from `ReadByte()`, valid keys are 1-6). The old `_packets[level]`
dictionary indexer threw an unhandled `KeyNotFoundException` in `OnReceive` and
**dropped the player's whole connection** (Devin crashed out mid carriage-ride).
Fix: use `_packets.TryGetValue(level, ...)` so a bad packet is logged via
`HandleUnknownPacket` and the connection survives.

## 3. Stop the debug chat spam  (Config.json)
`Config.json` had `DebugInfo: true` + `DebugInfoLevel: 100`. `SendDebugMessage`
(Character.cs) sends to any player whose access level >= DebugInfoLevel. Devin is
admin (access 100) so he got the per-move attachment debug spam
("standing on Object / NewPos / sticking to ...") flooding chat while riding.
Fix: set `DebugInfo: false` in Config.json (build-deploy.sh excludes Config.json,
so the live edit persists across rebuilds; change it in the live
~/aaemu-50/Game/Config.json).

## Apply
- csproj + GameProtocolHandler diffs are baked into ~/aaemu-50-src; rebuild via
  scripts/build-deploy.sh (clean: rm -rf AAEmu.Game/bin AAEmu.Game/obj AAEmu.Commons/{bin,obj} /tmp/pub50).
- Config.json DebugInfo:false is a live-only edit (not rsynced by build-deploy).

## NOT fixed here (separate, deeper)
The carriage stop-and-go itself = passenger-attachment churn (multi-part transfer
5770/5772/5774, Parent re-evaluated every move packet) + out-of-bounds rider
coords. Real subsystem work; see project memory "CARRIAGE DEEP-DIVE".

## 4. gen0-budget tune  (systemd aaemu-game-50.service: DOTNET_GCgen0size)
After Server GC fixed the ~100ms full-GC pauses, a residual carriage micro-stutter
remained = frequent gen0 GCs from the 16-30 MB/s travel allocation (entity streaming
as you move), NOT heap size. (Verified Option-B LOH-reduction would NOT help: the 2GB
of heightmaps is 91% persistent continents, only ~tens of MB is empty instances.)
Fix: bigger gen0 budget so it collects rarely. A/B with dotnet-counters during a ride:
  256MB: 2 stutters/40s @ 65-83ms (rare but chunky)
  128MB: 2 stutters/40s @ 31-33ms  <- chosen (smaller pauses, ride-through stutter)
Set as Environment="DOTNET_GCgen0size=0x8000000" in aaemu-game-50.service (systemd/).
Reversible: change the value + daemon-reload + restart. Deeper future win = cut the
travel allocation (pool entity-streaming packets).
