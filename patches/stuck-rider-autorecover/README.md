# Stuck-rider auto-recover (orphaned vehicle safety net) — 2026-06-20

## Symptom
A vehicle gets orphaned out of the world while you ride it (slave OR carriage/transfer).
The client keeps streaming movement input for the now-gone object ("Invalid target NNN from
<player>"), so the rider doesn`t move with it, gets stuck, and frequently drowns / dies.
Seen on the cogwheel board (slave) and a carriage (Transfer, objId 104164 - drowned the player).

## Why prior fixes didn`t cover it
- vehicle-world-streaming (seat offset) + cinematic-vehicle-dismount only touch SLAVES (Parent).
- A carriage is a Transfer, attached via Transform.StickyParent - different code path.

## Fix
General catch-all in CSMoveUnitPacket: when the moved object no longer exists (targetUnit==null)
AND the player is attached to anything (Transform.Parent for slaves OR Transform.StickyParent for
carriages/transfers), force-dismount the rider (Character.ForceDismount -> DetachAll clears both
Parent and StickyParent + unbinds mate/slave) and despawn any orphaned owned slave
(RemoveAndDespawnAllActiveOwnedSlaves). Frees the player instead of leaving them stuck/drowning.
Covers slaves, carriages, transfers, mounts. Self-limiting (after dismount Parent/StickyParent null).

## Files
- CSMoveUnitPacket.cs.diff

## Status
Built clean + deployed live on the new Ryzen box (YOUR_SERVER_IP), 0 boot errors. Carriage rode
stably afterward (no orphan recurred this session), so the recover path is deployed but not yet
exercised by a real orphan. It`s a safety net; it does not prevent the orphan itself (deeper
Transfer-subsystem cause still open).

## Revert
Original at ~/aaemu-50-src/.stuckrider-backup-2026-06-20/
