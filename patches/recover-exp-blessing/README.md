# Implement XP-recovery blessing (Temple Priestess) — RecoverExpEffect was a no-op (2026-06-24)

## Symptom
At a Temple Priestess, "receive blessing" offered to spend labor (e.g. 21 labor) to recover lost XP
(e.g. 947). Confirming/praying did **nothing**: no XP recovered, no labor consumed, and re-asking
re-offered the same box forever.

## Root cause
The Blessing skill (12084, "Priest recover exp") applies `RecoverExpEffect`, but
`RecoverExpEffect.Apply()` was an **empty stub** (just `Logger.Trace(...)`) — never implemented in
AAEmu upstream either. The skill's own `consume_lp` is 0, and the labor is meant to be charged by the
effect (`recover_exp_effects.need_labor_power = 1`), so nothing happened at all.

## Fix (`RecoverExpEffect.Apply`)
- Resolve the praying `Character` (skill is self-cast).
- If `RecoverableExp <= 0`, no-op.
- If `NeedLaborPower`: charge labor = `round(RecoverableExp / 45)` (the client shows ~45 exp per labor;
  observed 947 exp -> 21 labor). Abort with `NotEnoughLaborPower` if the player can't afford it.
- Restore XP (reverse of `Character.ApplyDeathPenalty`): `Experience += recoverable;
  RecoverableExp -= recoverable;` then send `SCExpChangedPacket` (+exp) and `SCRecoverableExpPacket`
  (recoverable now 0) so the client updates and stops re-offering.
- `NeedMoney` variant left as a TODO (not used by the priestess Blessing).

## Files
- `RecoverExpEffect.cs.diff`

## Notes
`recoverable_exp` is a real `characters` column, set on death by `ApplyDeathPenalty`. The labor ratio
(45 exp/labor) is calibrated to the client's displayed figure; if it ever looks off at other levels it's
purely cosmetic (XP is fully restored regardless). Build clean (0 errors), deployed service-stopped.
