# gathering-min-level-config

**Date:** 2026-06-24
**Status:** ✅ DONE + LIVE on prod (.199, `aaemu-50`)

## Problem

Players got **"your level is too low"** when trying to harvest/gather resource nodes
(stone piles, ore, herbs, etc.) even at perfectly normal levels (reported at level 21).

### Root cause

In `compact.sqlite3`, the `unit_reqs` table carries a `Level` requirement
(`kind_id=1`, `value1=53`) on **329 skills** — an anomalous spike (every other level
requirement is normally distributed across 1/10/20/30/40/50). **129 of those are
gathering/harvesting/mining skills** (Mine Stone, Mine Ore, Gather Herbs, Pick Fruit,
Harvest Crops, Collect Mineral Vein, Chop Woodlot, ...).

The server checks this in `UnitReqs.Validate()`:
```csharp
case UnitReqsKindType.Level:
    return Ret(SkillResultKeys.skill_urk_level,
        unit != null && (unit.Level >= Value1 && (Value2 == 0 || unit.Level <= Value2)));
```
`skill_urk_level` is the "your level is too low" message. So all basic gathering was
effectively gated behind level 53 — clearly not intended (you gather from level 1 in
retail AA; gathering is limited by labor/proficiency, not character level).

## Fix

A **configurable** override rather than hand-editing data, so it survives DB reimports
and is tunable without code changes.

### 1. New world-config setting — `WorldConfig.GatheringMinLevel` (default `1`)
`AAEmu.Game/Models/Game/Configurations.cs`

```jsonc
"World": {
    "GatheringMinLevel": 1
}
```
Minimum character level to use gathering skills. Default 1 (works out of the box).
Only ever **lowers** a gathering skill's level requirement — never raises a legitimately
lower one.

### 2. Apply at load — `AAEmu.Game/GameData/UnitRequirementsGameData.cs`
- `LoadGatheringSkillIds()` builds the set of gathering skills by **world-interaction
  type** (via `skill_effects → effects(actual_type='InteractionEffect') →
  interaction_effects.wi_id`), matching the gathering WI block:
  Mow(33), SkinOff(67), CrystalCollect(68), TreeproductCollect(69), DairyCollect(70),
  Catch(71), FiberCollect(72), OreMine(73), RockMine(74), MedicalingredientMine(75),
  FruitPick(76), DyeingredientCollect(77), CropHarvest(78), SeedCollect(79),
  CerealHarvest(80), SoilCollect(81), SpiceCollect(82), PlantCollect(83),
  MachinePartsCollect(91).
- In `Load()`, any `Skill` + `Level` unit_req belonging to a gathering skill whose
  `Value1 > GatheringMinLevel` is clamped down to `GatheringMinLevel`.

This is precisely scoped: of the 329 level-53 skills, only the **129 gathering** ones are
touched. Unrelated level-53 entries (Founder's Chests, fishing additives, Regrade Fruit)
and all normal combat/class abilities are untouched.

### Verification (live startup log)
```
[INFO] UnitRequirementsGameData - GatheringMinLevel=1: clamped level requirement on 129 gathering skill(s).
```

## Files
- `Configurations.cs.diff` — adds `GatheringMinLevel` to `WorldConfig`
- `UnitRequirementsGameData.cs.diff` — gather-skill detection + clamp on load

## Deploy
`scripts/build-deploy.sh` (stops services before dll swap, preserves Config/Data/game_pak).
Data-side: none — reads existing `compact.sqlite3` at load. Restart required.
