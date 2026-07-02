# Quest spheres broken — "can't be used here" on item-use quest steps (2026-06-24)

## Symptom
Main-story (and many side) quests that require **using a quest item inside an area near an object**
(e.g. "Closing the Gate" — use *Sealing Energy* on the Sealstone) failed with **"can't be used here"**
even standing on the spot. Server log: `Skill - <player> failed requirements to use skill <id> - skill_urk_area_sphere`.
A blocker for every player who reaches these steps.

## Root cause (two separate problems)
1. **No quest-sphere geometry was loaded at all.** The server had **zero** `quest_sign_sphere.g`
   files and **no `ClientData.Sources`** configured, so `SphereQuestManager.GetSpheresForQuest()`
   always returned empty. (Quest spheres are area triggers; their geometry lives in client
   `game/worlds/<world>/level_design/zone/<zoneId>/client/quest_sign_sphere.g` files, read via
   `ClientFileManager`, not in `compact.sqlite3`.)
2. **The static `sphere_quests` mapping table is from a different data version than the `.g` files.**
   `IsInsideAreaSphere` resolved a skill's `AreaSphere` unit_req → `spheres` → `sphere_quests.quest_id`
   → `GetSpheresForQuest(quest_id)`. But **826 of 1229** `sphere_quests` rows point at quest ids that
   don't exist in the `.g` files. Example: skill 18017 → sphere 1448 "Location of Sealstone" →
   `sphere_quests[789].quest_id = 4280`, but the `.g` tags that sphere as quest **3889** (the actual
   quest), component **18562**. So even with geometry loaded, the quest-id join missed.

   Crucially, the `.g` **ComponentId** values DO match the DB `quest_components` (component 18562 is a
   real component of quest 3889 in `compact.sqlite3`). So the component is the reliable join key.

## Fix
1. **Load the geometry:** extract all `quest_sign_sphere.g` (107 files, ~300 KB) from the client pak
   into a directory source and configure it. On the server:
   - files at `aaemu-50/Game/ClientData/game/worlds/<world>/level_design/zone/<zoneId>/client/quest_sign_sphere.g`
   - `Config.json`: add `"ClientData": { "Sources": [ "ClientData" ], "PreferClientHeightMap": false }`
2. **Code (`SphereGameData.IsInsideAreaSphere`):** when a required quest ComponentId is known (it is,
   for item-use steps — derived from the player's active quest act using the item), match the `.g`
   spheres **directly by ComponentId** via `SphereQuestManager.GetQuestSpheres(componentId)` +
   position `Contains()`, bypassing the stale `sphere_quests.quest_id` mapping. Falls back to the
   original quest-id lookup when no component is known. This is version-robust and fixes all such
   quests generally, not one row.

## Files
- `SphereGameData.cs.diff` — component-first sphere matching
- (deploy) `ClientData/.../quest_sign_sphere.g` import + `Config.json` `ClientData.Sources` (not in repo; client data + secrets)

## Verification
Confirmed in-game by Devin 2026-06-24: Sealing Energy now usable at the Sealstone; "Closing the Gate"
progresses. Build clean (0 errors), deployed with service stopped (never hot-swap the dll).
