# Cinematic vehicle dismount — stop quest cutscenes orphaning your vehicle (2026-06-20)

## Symptom
Riding a slave vehicle (e.g. Cogwheel Longboard, Comet Speedster), a quest **cinematic**
fired mid-ride and the vehicle got **orphaned out from under the rider**: the slave was
removed from the world but the client stayed attached, so the player:
- couldn't dismount ("can't get off the board"),
- saw no NPCs load (input went to a ghost object → 1900+ "Invalid target NNN from <player>"),
- and a leftover phantom active slave then blocked re-summon ("too far to desummon").

## Root cause (confirmed from logs)
Not off-map travel — the seat-offset fix (see ../vehicle-world-streaming/) is working, zero
out-of-bounds. Timeline of the incident: player crossed a zone (133→185), a **cinematic
started (`StartedCinema2`)**, and ~20s later the slave became an invalid/ghost object. Quest
cinematics / zone transitions remove the slave from the world while the player is still
attached. The client-side cinematic is reported to the server up-front via
`CSStartedCinema2Packet` / `CSStartedCinemaPacket` (logged BEFORE the orphaning happens).

## Fix
In both cinema-start packet handlers, if the player is currently on a slave when a cinematic
starts, **force-dismount and despawn the owned slave cleanly** (sends proper detach + despawn
to the client). This happens before the orphaning, so the vehicle is parked away cleanly
instead of being left as a ghost. The player simply re-summons the vehicle after the cutscene.

Uses existing engine methods: `Character.ForceDismount()` +
`SlaveManager.RemoveAndDespawnAllActiveOwnedSlaves()` — no new mechanics.

## Files
- `CSStartedCinema2Packet.cs.diff`
- `CSStartedCinemaPacket.cs.diff`

## Notes / trade-off
- Intentional: if a quest cinematic is meant to play while on a vehicle, the player will be
  dismounted for it. Acceptable on this server; prevents the far worse stuck/phantom state.
- A separate defensive option (auto-recover in the movement handler when input arrives for a
  ghost vehicle) was considered as a catch-all for non-cinematic orphaning, but not applied —
  this cinematic fix addresses the observed cause. Can be added later if other causes appear.
- A server restart (or relog: EnterWorld/LeaveWorld both call
  RemoveAndDespawnAllActiveOwnedSlaves) clears any pre-existing phantom slave.

## Verified
Built clean (0 errors), deployed live on the host via build-deploy.sh, server registered, 0 boot
errors. Behavioral verification pending next quest-cinematic-while-riding.

## Revert
Originals on the host at `~/aaemu-50-src/.cinemafix-backup-2026-06-20/`.
