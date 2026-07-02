# Stuck player input-lock from ghost-control (mount desync) — auto-recovery (2026-06-27)

## Symptom
Player fully input-locked: can't move, Esc/menus/hotkeys all dead, while the world keeps moving. Only a
force-close + relog recovers. Seen when a player rode a mount that attacked an **immortal quest giver**
(combat log = endless `CombatBuffs MeleeBlock`): the mount desynced — server dropped it, client kept
controlling it — producing a flood of `PacketMarshaler - Invalid target <objId> from <player>` and a hard
input lock.

## Root cause
`CSMoveUnitPacket`: when the controlled `_objId` doesn't resolve (`targetUnit == null`), the existing
stuck-rider recovery only ran when `Transform.Parent`/`StickyParent != null`. In this desync the mount
removal had already cleared `Parent`, so it hit the bare "Invalid target" log branch and did nothing —
the client stayed locked on the ghost object forever.

## Fix
Broaden the invalid-target recovery to fire even when not currently attached (any non-self ghost target),
throttled to once / 5s per character so the flood doesn't spam:
- `ForceDismount()` + `RemoveAndDespawnAllActiveOwnedSlaves()` (clear any lingering mount/slave state)
- **Self-teleport to the player's current position** via `SCTeleportUnitPacket` (mirrors `/teleport`:
  `DisabledSetPosition=true` then the client's `CSTeleportEnded` resets it) to force the client to
  re-anchor to the player character and drop the ghost-control input lock.

## Files
- `CSMoveUnitPacket.cs.diff` — broadened recovery + `StuckRecoveryThrottle` helper

## Status
Build clean (0 errors), deployed service-stopped. ⚠️ SPECULATIVE — needs in-game confirmation that the
self-teleport actually releases the client input-lock (reproduce: ride a mount, attack an immortal quest
giver until the mount desyncs). If the teleport alone doesn't release it, relog remains the fallback and
we iterate. See ../stuck-rider-autorecover/ (the earlier attached-only version this supersedes).

## REVERTED 2026-06-27
This self-teleport recovery misfired on NORMAL dismounts (a transient invalid-target during dismount tripped it), zoning the player and bugging their mounts. Reverted in CSMoveUnitPacket (back to the attached-only stuck-rider recovery). The rare ghost-mount lock it targeted is recovered by relog instead.
