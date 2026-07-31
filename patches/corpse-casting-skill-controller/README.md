# Corpses keep casting after death — skill controllers were never interrupted (2026-07-30)

## Symptom
Dead NPCs kept channeling abilities. Confirmed earlier via `/npc info`: Thornback Spider Hatchling
(TemplateId 5152) at `Hp:0/1737 IsDead:True IsInBattle:True` still channeling "Spin Web".

## Root cause
`Unit.DoDie()` calls `InterruptSkills()` as its first statement, but that method only handled two of
the three ways a unit can be mid-cast:

```csharp
public override void InterruptSkills()
{
    ActivePlotState?.RequestCancellation();
    if (SkillTask == null)
        return;                     // <-- early return
    switch (SkillTask) { ... }
}
```

A **skill controller** is a self-driving channeled effect, tracked on `Unit.ActiveSkillController` —
not by `SkillTask` and not by `ActivePlotState`. Nothing in `InterruptSkills()` ever touched it, so
death never cancelled it and the corpse kept casting until the controller self-completed. The early
return made it worse: for a unit whose only activity was a controller, `SkillTask` is null and the
method returned immediately.

## Fix
End the controller explicitly, **before** the `SkillTask` null-check, using the same pattern already
used by `BuffTemplate` and `SkillControllerTemplate`:

```csharp
if (ActiveSkillController != null)
{
    ActiveSkillController.End();
    ActiveSkillController = null;
}
```

This is in `InterruptSkills()` rather than in `DoDie()` specifically, so it covers **every** interrupt
path (death, AI behavior transitions, `Buffs` interrupt, craft interrupt), not just death.

## Related audit done at the same time — no other broken-AI class exists
While looking for more NPCs like the ones fixed in `npc-ai-params-wrong-type`:

| check | result |
|---|---|
| npcs with `base_skill_id = 0` (no attack at all) | 0 |
| AI families with the wrong-params bug | all 4 already fixed (327 npcs) |
| `ai_file_id` values absent from the `AiParamType` enum | **1: id 28, 31 npcs** |
| `aggression = 0` | 9747 — expected (townsfolk, vendors, quest npcs) |

The 31 npcs on `ai_file_id 28` are all **vanity pets / companions** (Golden Corgi, Balloon Corgi,
Dreamwinder, Snowflake, Blobby, Raven, Kiara, Little Witch, ...). `AIUtils._aiFactory` has no entry
for that type, so they get no AI. That is an unimplemented **pet** AI feature, not broken combat mobs
— deliberately left alone. Conclusion: the 327 wrong-typed npcs were the entire "won't fight back"
population.
