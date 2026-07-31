# NPC position-targeted skills fire at the caster's own feet (2026-07-30)

## Symptom
"The Overlord would try to nuke me but the nukes went off in all directions."
Reported on **Cruel Overseer (npc 1579)** in the Underground Assistance mine. Unlike the two named
NPCs fixed in `npc-ai-params-wrong-type`, this one *does* cast — it has real AI params
(`npc_ai_param_id 1127`, `ai_file_id 22 = ArcherRoaming`) — but its attacks land nowhere near the
player.

## Root cause
Its base skill is **Flamebolt (15926)**: `target_type_id = 6` (`SkillTargetType.Pos`),
`target_selection_id = 4` (Location), `plot_id = 367`. It is a position-targeted, plot-driven skill.

`Behavior.UseSkill()` (`Models/Game/AI/v2/Framework/Behavior.cs`) built the cast target like this:

```csharp
case SkillTargetType.Pos:
    var pos = Ai.Owner.Transform.World.Position;   // <-- the CASTER's own position
    skillCastTarget = new SkillCastPositionTarget()
    {
        ObjId = Ai.Owner.ObjId,
        PosX = pos.X, PosY = pos.Y, PosZ = pos.Z,
        PosRot = Ai.Owner.Transform.World.ToRollPitchYawDegrees().Z
    };
    break;
```

`Skill.SetInitialTarget()` builds the effect's target unit from **exactly** the coordinates in the
`SkillCastPositionTarget`:

```csharp
case SkillCastPositionTarget positionTarget:
    worldPosX = positionTarget.PosX; ...
positionUnit.Transform = new Transform(..., worldPosX, worldPosY, worldPosZ, ...);
```

So every npc position-skill detonated **at the npc's own feet**, oriented by `PosRot` = whatever
direction the npc happened to be facing at that instant. Two things made it look random rather than
merely self-centred:
1. The existing `Ai.Owner.LookTowards(target...)` runs **after** `skill.Use()`, so `PosRot` was the
   stale pre-turn heading.
2. Archer AI strafes and makes gaps, so that heading changes constantly.

Net effect: projectiles sprayed in arbitrary directions.

This is **not** archer-specific — `Behavior.UseSkill()` is the shared AI skill entry point, so it
affected every NPC AI family using a `TargetType.Pos` skill.

## Fix
Aim at the target's position, and face the target **before** the cast so `PosRot` is the heading
toward it:

```csharp
case SkillTargetType.Pos:
    Ai.Owner.LookTowards(target.Transform.World.Position);
    var pos = target.Transform.World.Position;
    skillCastTarget = new SkillCastPositionTarget() { ObjId = Ai.Owner.ObjId, PosX = pos.X, ... };
```

`ObjId` is left as the caster's: `SetInitialTarget()` overwrites the synthetic position unit's ObjId
with `uint.MaxValue` regardless, so it carries no meaning for position resolution.

## Verification
Fight Cruel Overseer (1579) at the mine (~x12336 y10800). Flamebolt should now land on the player.
