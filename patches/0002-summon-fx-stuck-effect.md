# Note 0002 — summon visual+sound stuck after slave summon (cosmetic)

Root cause: summon skill 15802 -> SkillUse(SpecialType 33) triggers skill 46240 (+2000ms)
which applies buffs 36172/36547/36548 — those buffs are MISSING from the trimmed AAFree
compact.sqlite3. Server cant track/remove them; client (has them in game_pak) loops the
FX with no remove. Cast packets (SCSkillStarted/Fired/Ended) are all correct — NOT a packet bug.
SpawnSlave (SpecialType 60) is separate -> slave still spawns.

Fix options: (a) stub the 3 buffs w/ ~2000ms duration in compact.sqlite3; (b) remove the
SkillUse effect-link from skill 15802 (no FX); (c) source an untrimmed buff dataset.
