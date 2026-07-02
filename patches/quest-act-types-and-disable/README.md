# Quest act types: fix ReportNpcGroup, implement ItemGroup gather/use, disable broken quests (2026-06-27)

## Background
Players were getting **fully input-locked** (no move/Esc/menus, relog-only) when a quest used a quest
**act type AAEmu never implemented** (classes parked in `Models/Game/Quests/UnusedActs/`). An audit found
**52 quests** depending on 8 such act types (see memory `project_archeage_broken_quests`).

## Changes
1. **`QuestActConReportNpcGroup` — bug fix.** The group turn-in act only had a `RunAct` checking
   `CurrentTarget`; it was **missing the `OnReportNpc` event handler** the single-NPC `QuestActConReportNpc`
   has, so group turn-ins never registered and the quest could never complete (client stuck in the report
   dialog). Added the `InitializeQuest`/`FinalizeQuest`/`OnReportNpc` handling, matched against the NPC
   group (`CheckGroupNpc`) instead of a single id, and made `RunAct` honor `OverrideObjectiveCompleted`.

2. **Implemented `QuestActObjItemGroupGather` + `QuestActObjItemGroupUse`** (were logic-stubs in
   UnusedActs, though already loaded with their `item_group_id`/`count` data). Mirror the working single
   `ItemGather`/`ItemUse` acts but match **any item in the quest item group** (`GetGroupItems` /
   `CheckGroupItem`). This recovers **~28 regular quests** (Hiram line, Battle Support, etc.) instead of
   disabling them.

3. **`WorldConfig.DisabledQuestIds` + AddQuest guard.** New configurable list of quest ids to refuse at
   accept; `CharacterQuests.AddQuest` rejects them cleanly with `SendErrorMessage` (so the offer cutscene
   dismisses, no freeze; GM `forcibly` bypasses). Pre-populated with the **24 quests still broken** after
   the ItemGroup implementation (mostly `EffectFire` event/festival quests + a few `SendMail`/`AcceptBuff`/
   misc): 150,1388,1484,5277,5653,5980,6774,6793,8165,8291,8296,8342,8693,8761,8770,8791,8822,8952,9002,
   9003,9004,9008,9065,9075. This list is also the on/off switch for the planned holiday/event system.

## Files
- `QuestActConReportNpcGroup.cs.diff`, `QuestActObjItemGroupGather.cs.diff`, `QuestActObjItemGroupUse.cs.diff`,
  `Configurations.cs.diff`, `CharacterQuests.cs.diff`

## Status
Build clean (0 errors), deployed service-stopped. Disabled quests now reject cleanly (no freeze).
ItemGroup gather/use implementations pending in-game confirmation on an affected quest.
Still unimplemented (would need building to re-enable their quests): EffectFire, SendMail, AcceptBuff,
Condition, DoodadPhaseCheck, SupplySkill, etc.
