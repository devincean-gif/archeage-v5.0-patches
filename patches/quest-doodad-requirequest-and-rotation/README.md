# Quest 307 Trash: RequireQuest gate + rotating doodad spawns (2026-07-31)

Two related changes: a bug fix that made quest 307 possible at all, and a spawn-rotation feature so
the fix does not carpet Marianople in 456 sacks.

## Part 1 - the bug: quest doodads deleted themselves 120 s after every boot

`DoodadFuncRequireQuest.Use()` returns `true` = STOP phase execution, `false` = CONTINUE:

```csharp
if (caster is Character character) {
    if (character.Quests.HasQuest(QuestId)) return false; // on quest -> continue
    return true;                                          // not on quest -> stop
}
return false;   // <-- no player: "allow execution as we can't check"
```

At **world spawn there is no player**, so it returned *continue*. That let doodad 1001 "Trash"
(quest 307 "Clean Up the Streets") run the rest of its start phase, which is
`DoodadFuncTimer(delay 120000 -> next_phase 4348)`, and phase 4348 holds
`DoodadFuncFinal(after=0, respawn=0)` -> immediate `Delete()` with no respawn.

**All 456 Trash spawned correctly and then permanently destroyed themselves 120 s after every server
boot.** The quest was impossible; `/findobject doodad 1001` returned nothing at any time a player
could reasonably look.

Fix: the final `return false;` becomes `return true;` - "only proceed for a player holding this
quest; with no player, stop."

**Blast radius measured before changing it:** 1057 phase groups contain RequireQuest.
878 (83%) have it alone -> no behaviour change. 71 pair it with a Timer (the self-delete pattern,
fixed). 5 pair it with a Final directly (also fixed). The rest are Clout / Animate / RequireItem /
CraftDirect / RatioChange, all player-driven, so correctly skipped when nothing triggered them.

### How it was found
Static analysis cleared everything and was wrong. Two temporary `Logger.Info` diagnostics settled it:
1. In the `SpawnManager` doodad loop -> `[TRASHDIAG] Spawn(0) OK objId=... funcGrp=1301 world=0
   vis=True` x456, proving they spawn fine and something removes them later.
2. In `WorldManager.RemoveObject()` with `Environment.StackTrace` -> named the killer exactly:
   `DoodadFuncTimerTask.Execute -> Doodad.DoPhaseFuncs -> DoodadFuncFinal.Use -> Doodad.Delete`.

A stack-trace diagnostic beat hours of reading. Note also that **phase funcs live in
`doodad_phase_funcs`, not `doodad_funcs`** - querying only the latter hides Timer/Final/RequireQuest
entirely, which is what made this invisible for so long.

## Part 2 - rotating doodad spawns

With the fix, all 456 hand-placed sacks became permanent, which lines every street in Marianople.
The model is a 2-3 sack pile per object, so it reads as a landfill.

New `WorldConfig` settings:

| key | value | meaning |
|---|---|---|
| `RotatingDoodads` | `{ "1001": 10 }` | templateId -> how many instances stay live at once |
| `RotatingDoodadIntervalSeconds` | 180 | how often the live set is reshuffled |

`SpawnManager` holds those templates' spawners in `_rotatingDoodadPool` instead of spawning them at
boot, and `RotateDoodads()` (driven by the recurring `DoodadRotationTask`) retires about a third of
the live ones and tops back up to the configured count from unused spawn points. It also self-heals
after players loot doodads, since looted ones simply stop existing and get topped up next cycle.

Both values are read through `AppConfiguration`, so **`/reloadconfig` retunes them with no restart**.
Adding more template ids to the map rotates those too.

Verified live:
```
in world 0 Doodads spawned: 98413      (was 98870 - the 456 Trash are pooled, not spawned)
RotateDoodads: template 1001 now 10/10 live (pool 456)
```

## Deploy gotcha fixed here too
`scripts/build-deploy.sh` rsynced the publish output's `Configurations/World.json` over the live one,
silently reverting live server settings (rates, MOTD, respawn floors, this rotation config) whenever
the publish predated a config edit. Added `--exclude=Configurations/World.json`, same treatment
`NLog.config` already got.

## Not done
Devin also wants the trash **visible only to players on the quest**. The current gate is on the Use
interaction (`wi_id 19`), which is what the data encodes; the doodad is visible to everyone. True
per-player visibility needs `AddVisibleObject`/`RemoveVisibleObject` plus refresh hooks on quest
accept/complete - the same machinery the Deltokin encounter needs, so it should be built once for
both.
