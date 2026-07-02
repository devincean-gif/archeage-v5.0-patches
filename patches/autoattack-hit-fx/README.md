# autoattack-hit-fx — restore melee auto-attack damage number + hit FX/sound

## Symptom
Melee **auto-attack** (skill id 2) dealt damage (target HP dropped) but showed **no
floating damage number and no impact FX/sound** on the target. The attacker still
played the swing animation. Active abilities and spells were unaffected. Reported as
"I hit the target, it takes damage, but I don't see/hear the hit like with spells."
Worked in 1.2.

## Root cause
`Skill.ScheduleEffects` has two code paths:

- **Delayed** (`totalDelay > 0`, used by abilities/spells): schedules `ApplySkillTask`,
  which runs `ApplyEffects()` **then** `EndSkill()`.
- **Instant** (`totalDelay == 0`): ran `EndSkill(caster)` **then** `ApplyEffects(...)`.

Auto-attack (skill 2) has `fire_anim_id = 0`, `effect_delay = 0`, `effect_speed = 0`
in compact.sqlite3, so `totalDelay == 0` and it always took the instant path.

`EndSkill` does `SkillTlIdManager.ReleaseId(TlId); TlId = 0;` and broadcasts
`SCSkillEndedPacket`. Running it first meant the subsequent `SCUnitDamagedPacket`
(built in `ApplyEffects` from `new CastSkill(Template.Id, TlId)`) carried a dead
`TlId = 0` for an already-ended cast. The client drops the floating number + hit
FX/sound for that, while HP still updates via the separate `SCUnitPointsPacket` —
hence "damage lands but no visible hit."

The original code even had the comment `// скилл завершается до создания эффектов`
("skill ends before creating effects").

## Fix
Reorder the instant path so `ApplyEffects()` runs **before** `EndSkill()`, matching
`ApplySkillTask`. Also fixes a subtle pre-existing bug where labor/vocation was
consumed by `EndSkill` even when `ApplyEffects` later cancelled (e.g. missing reagents).

File: `AAEmu.Game/Models/Game/Skills/Skill.cs`, method `ScheduleEffects`.

## Verify
Auto-attack a mob: floating damage number + hit flash/sound now appear on every swing.
