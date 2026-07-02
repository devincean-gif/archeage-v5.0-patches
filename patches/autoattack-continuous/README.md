# autoattack-continuous — server-driven continuous auto-attack (click once, keep swinging)

## Symptom
Basic melee/ranged attack only swung **once** per click — the player had to re-click the
target for every swing. Real auto-attack (engage once, keep swinging until the target dies /
leaves range / combat ends) never happened. Worked in 1.2.

## Root cause
The server-side continuous-auto-attack mechanism existed but was **never switched on**:
- `Character.StartAutoSkill` + `UseAutoAttackSkillTask` (the repeat task) + the `IsAutoAttack`
  flag were all present but **nothing ever called them**.
- `AutoAttack.cs` (the special effect meant to kick it off) is an empty `// TODO` stub.
- `CSStartSkillPacket.ResolveExecutionMode` had a ready `AutoAttack` mode, but it only triggers
  `if (player.IsAutoAttack ...)`, which was never set.

So each `CSStartSkillPacket` for a basic attack (skill 2/3/4) fired one isolated swing.
1.2 wired this in `CSStartSkillPacket` (`IsAutoAttack = true; StartAutoSkill(skill)`).

## Fix (mirrors 1.2)
1. **`CSStartSkillPacket.HandleCommonSkill`** — after a successful basic attack (skill id 2/3/4
   cast by the player), set `IsAutoAttack = true` and call `StartAutoSkill(skill)` to start the
   repeat task. `StartAutoSkill` is a no-op if a task already runs, so re-clicks are absorbed
   (routed to `SkillExecutionMode.AutoAttack`).
2. **`UseAutoAttackSkillTask.cs`** — replaced 5.0's crude version with the polished 1.2 port:
   pauses (doesn't cancel) during other casts/GCD and when the target is out of range, fires
   the offhand swing for dual-wield, and re-paces to weapon speed via `GetAttackDelay`.
3. **`SCSkillFiredPacket.cs`** — the skill-2 branch previously sent `result = TooFarRange`
   ("no strike") whenever `IsAutoAttack` was true, which would suppress the hit FX + damage
   number on every auto-attack swing. Collapsed it to always send a real strike (animation
   timing + fire anim id), independent of `IsAutoAttack`. Preserves the earlier
   `autoattack-hit-fx` visual fix.

Cooldown note: the forced ~1000ms cooldown on skill 2/3/4 (`Skill.Cast`) is **display-only**
(server never gates use on it), so the repeat paces at `GetAttackDelay` (~1/sec for melee).
Left as-is; tune `GetAttackDelay` / that cooldown later if a faster cadence is wanted.

## Backup / revert
Pre-change originals saved on the host at `~/aaemu-50-src/.autoattack-backup-2026-06-17/`
(CSStartSkillPacket.cs, UseAutoAttackSkillTask.cs, SCSkillFiredPacket.cs, Skill.cs).
Revert = copy those back + rebuild/redeploy, or `git revert` this commit.

## Verify
Click an enemy once → character keeps swinging at ~1/sec with damage numbers + hit sound,
follows the target, pauses when you step out of range and resumes when back in, stops when
the target dies. Re-clicking does not stack extra swings.

## Refinements (2026-06-17, same patch)
- **Weapon-speed pacing:** `SkillManager.GetAttackDelay` now paces basic attacks (2/3/4) by the
  equipped weapon's `Holdable.Speed` (ms) scaled by haste, instead of a flat 1000ms. Falls back
  to the old flat delay for fists/no-weapon; the NPC caller (additionalDelay=0) is untouched.
- **No shield swing:** `UseAutoAttackSkillTask.ResolveOffhandSkill` excludes the offhand when its
  holdable `SlotTypeId == EquipmentItemSlotType.Shield (20)` — shields are also WeaponTemplate/
  Holdable here, so the type check alone let the shield "swing". Dual-wield still fires for real
  offhand weapons.
