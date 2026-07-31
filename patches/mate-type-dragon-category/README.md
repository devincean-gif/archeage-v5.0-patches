# mate-type-dragon-category

**Dragons summoned as battle pets, not mounts.** File: `CharacterMates.cs`.

Status: **built clean (0 err), NOT deployed** — needs a world restart.

## Symptom
The Red Dragon could be mounted, but **no mount ability bar appeared and there was no way to
dismount**. A normal horse shows the bar (Alt+W) with its skills.

## Root cause
`CharacterMates` picks `MateType.Ride` vs `MateType.Battle` **purely from the summoning item's
`CategoryId`**, and anything unlisted falls through `default:` to `Battle`:

```csharp
case 92: case 109: case 176:  ->  Ride
case 95: case 191: default:   ->  Battle    // <-- everything unknown lands here
```

The three dragons live in **category 198** — which is itself named **"Mount"**, the same display
name as category 92 — so they were never matched and became pets.

| item | name | category | name of category | result |
|---|---|---|---|---|
| 44647 | Red Dragon | **198** | "Mount" | ⛔ Battle |
| 45129 | Green Dragon | **198** | "Mount" | ⛔ Battle |
| 45130 | Black Dragon | **198** | "Mount" | ⛔ Battle |
| 4177 | Lilyut Horse | 92 | "Mount" | ✅ Ride |

⭐The dragon's own data was **fine** and was not the problem — `item_summon_mates` maps 44647 →
npc 18259, which has 5 `npc_mount_skills` that all resolve to real skills (Dragon Flight, Tempest
Wings, Wing Gale, Dragon Roar, Red Dragon's Breath), same `attach_point=1` as working mounts. The
dragon and the Lilyut Horse even share the **same summon skill 32211**, same effect, same
`impl_id=11`. The *only* meaningful difference between them is the category.

## Why it's more than cosmetic
`MateType` is not just a UI hint. The client picks the mount UI (ability bar + dismount control)
from the `MateType` byte in `SCMateSpawnedPacket`, and the **server** filters on `MateType.Ride` in:

- `CSMoveUnitPacket.cs:252` — mount movement sync
- `Skill.cs:180`, `Buffs.cs:382`, `Blink.cs`, `MoveToGround.cs`, `TeleportToUnit.cs` — dragging the
  mount along when the rider blinks/teleports

So a misclassified mount can be ridden and little else.

## Fix
Added `case 198` to the Ride list, and **de-duplicated**: `GetMateType()` and `SetMateType()` held
byte-identical switches, so the category list had to be edited in two places or they would silently
disagree — and `CharacterMates.cs:90` compares against `GetMateType()` while the mate is actually
stamped by `SetMateType()`. `SetMateType()` now just calls `GetMateType()`.

## Deliberately NOT changed — ambiguous categories
195 of 449 summon-mate items still resolve to `Battle` via `default:`. Most are correct (95 "Battle
Pet", 191 "Pets"), but these three are genuinely mixed and **cannot be decided by category alone**:

| category | name | items | why it was left |
|---|---|---|---|
| 197 | "Violet Bloomfang" | 30 | mislabeled category; mixes mounts (Fledgling Phoenix) with pets (Blobby) |
| 112 | "TEST: Uncategorized Pet" | 2 | Midnight Moonfeather Foal is a **mount**, Detection Dog is a **pet** |
| 64 | "Quest Item" | 2 | Steamfish Submarine, Arlore's Patrol Mech — vehicles |

Fixing those needs a per-item decision (or a better signal than `CategoryId`), not another `case`.
⭐If another mount ever shows "no mount bar / can't dismount", **check its item category first** —
this is now a known failure mode.

## Verify after deploy
Summon the Red Dragon and confirm the ability bar appears with its 5 skills and that dismount works.
The `MateType` is stamped at summon time, so the dragon must be **re-summoned** after the restart —
an already-active mate keeps its old type.
