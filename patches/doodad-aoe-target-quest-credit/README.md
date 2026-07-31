# Doodad-interaction quests never credit when the skill has an AoE radius (2026-07-30)

## Symptom
Quest objectives of type `QuestActObjInteraction` never progressed for certain doodads, even though
the interaction *looked* like it worked in the client. Reported cases:

- **626 "Citizens and Peasants"** — "Bury the book" at the Sundowne Monolith. Dig animation plays,
  ground is dug, objective stays 0/1 forever.
- **2416 "Underground Assistance"** — bomb the Stacked Rock Piles. Rock pile blows up, Stone
  Elemental spawns, objective stays 0/3 after 12+ piles.

Nothing at all was logged server-side. `PacketMarshaler - <player> is using skill=14032` appeared,
then total silence: no `InteractionEffect`, no `Interactions.Use`, no `DoodadFunc*`, no quest event.
The visible dig/explosion was client-side animation; the server applied *no* effects.

## Root cause
`Skill.ApplyEffects()` (`AAEmu.Game/Models/Game/Skills/Skill.cs`) builds `possibleTargets`:

```csharp
if (Template.TargetAreaRadius > 0)
{
    var units = WorldManager.GetAround<BaseUnit>(targetSelf, Template.TargetAreaRadius, true);
    if (Template.TargetSelection == SkillTargetSelection.Source)
        units.Add(targetSelf); // Add main target as well
    units = FilterAoeUnits(caster, units).ToList();
    possibleTargets.AddRange(units);
}
else
{
    possibleTargets.Add(targetSelf);
}
```

`WorldManager.GetAround<T>(obj, radius, ...)` passes `obj.ObjId` to `Region.GetList()` as an
**exclude** filter — it deliberately omits the reference object itself. For these skills
`targetSelf` **is** the doodad, and `TargetSelection` is `Target` (2), not `Source` (1), so the
`units.Add(targetSelf)` line never ran.

Result: for a Doodad-targeted skill with `target_area_radius > 0`, the doodad the player actually
aimed at was **absent from the effect target list**. `InteractionEffect` was therefore never applied
to it, so `Use.Execute()` → `Doodad.Use()` → `DoodadFuncFakeUse` → `QuestManager.DoDoodadInteractionEvents()`
never ran, and the quest objective never got credit. Radius-0 doodad skills took the `else` branch
and worked fine — which is why most interaction quests were unaffected.

Confirmed by diffing a working vs broken skill: they are identical in every targeting field
(`target_type_id` 8, `target_selection_id` 2, `target_relation_id` 0) **except radius**:

| skill | name | radius | worked? |
|-------|------|--------|---------|
| 17498 | (quest 4116 interaction) | 0 | yes |
| 14032 | Dig Ground | 1 | no |
| 14598 | Set Mining Explosive | 5 | no |

## Fix
Also re-add the primary target when it is a Doodad:

```csharp
if (Template.TargetSelection == SkillTargetSelection.Source || targetSelf is Doodad)
    units.Add(targetSelf); // Add main target as well
```

**Deliberately scoped to doodads.** The broader correct fix is arguably to always include the primary
target for `TargetSelection.Target` AoEs (right now an AoE aimed at a mob excludes that mob), but that
changes combat behaviour for every AoE skill on the server and must be evaluated separately — not
bundled into a quest fix on a live box.

## Quests fixed (measured against compact.sqlite3)
6 affected, 285 other interaction objectives unaffected:

| Quest | Name | Skill | radius |
|-------|------|-------|--------|
| 527  | The Crater's Contents   | Check Painted Fields Lute | 4 |
| 626  | Citizens and Peasants   | Dig Ground | 1 |
| 650  | An Undead Army          | Use Blessed Powder | 1 |
| 1808 | Contain the Corpses     | Seal Unknown Coffin | 1 |
| 2416 | Underground Assistance  | Set Mining Explosive | 5 |
| 3887 | Battle in White Arden   | Call upon the Power of the Blessed Statue of Nui | 30 |

## Verification (in-game, 2026-07-30)
Quest 626 completed on the first dig after deploy. Full chain in the log:

```
InteractionEffect, Use
InteractionEffect, Action: AAEmu.Game.Models.Game.World.Interactions.Use
Use - World interaction SkillID: 14032
DoodadFuncFakeUse: skillId 14032, nextPhase 7022, FakeSkillId 14032
QuestActObjInteraction(399).OnInteraction: Quest: 626, DoodadId 3074
QuestActObjInteraction(399).RunAct: Quest: 626, Count 1/1
QuestActConAutoComplete(502).RunAct -> FinalizeQuest
```

## NOT fixed by this
**307 "Clean Up the Streets"** is a *different* bug — its skill (Collect Trash, 13128) is radius 0.
The 456 Trash doodads (id 1001) are loaded in `main_world/doodad_spawns_add.json` at
x11016-11139 / y11931-12056, adjacent to quest giver Innkeeper Volando (npc 883) at x11192/y11993,
and `doodad_func_loot_items` 2442 drops item 1329 at 100%. Cause still open.

## Deploy gotcha found while shipping this
`scripts/build-deploy.sh` rsyncs the publish output over `~/aaemu-50/Game/` and does **not** exclude
`NLog.config`, so every deploy overwrites the live logging config with whatever the source tree has.
Same class of regression as the Login-side NLog revert that caused the 309 GB disk fill.
`--exclude=NLog.config` added in this commit.
