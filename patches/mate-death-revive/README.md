# Mate Death + Revive Cooldown (5.0)

Adapted from the community "MATE-RESURRECTION-RESEARCH" doc to the 13.06 source
(the doc targeted MateAi.cs, which no longer exists in this tree).

## Behavior
- A battle pet killed by damage now **despawns** (previously it stayed in-world at 0 HP -
  the original code only despawned pets on owner self-death/fall).
- On death, the mate is stored with hp=0 and `revive_time = death + 5 min`.
- While dead, **re-summon is blocked** (ErrorMessageType.MateCannotMountBlocked).
- After 5 min, the next summon **auto-revives** at full HP/MP for free.
- Early revive: the HealPet special effect (type 56) now revives the dead pet and sends
  ErrorMessageType.MateResurrected. In the trimmed AAFree compact.sqlite3 this effect is on
  the pet-heal **potion skill 15220** (the Stable-Keeper dialog skill 12195 carries no server
  effect). The Nui-Priest interaction also offers HealPetSWounds when the player has a dead pet.

## Files
- CharacterMates.cs  - MateDb.ReviveTime, Load/Save, death cooldown, GetDeadMate/ReviveDeadMate, summon gate
- Unit.cs            - DoDie: despawn a Mate killed by damage
- HealPet.cs         - revive dead mate
- CSStartInteractionPacket.cs - Nui Priest offers pet revive when a dead pet exists
- 2026-06-15_aaemu_game_mate_revive_time.sql - adds nullable revive_time column to mates

## Apply
1. Run the SQL migration against aaemu_game_5070 (already in SQL/updates/).
2. Apply the .diff files to ~/aaemu-50-src, rebuild via scripts/build-deploy.sh.
