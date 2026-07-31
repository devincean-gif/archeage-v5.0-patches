# NPC respawn floors + server rates (2026-07-30)

## Symptom
"By the time I killed one named and was halfway through the next one's HP, the first respawned."
Most mobs appeared to respawn in ~2 minutes or less.

## Root cause — data, not code
NPC respawn is `Rand.Next(Template.SpawnDelayMin, Template.SpawnDelayMax)` seconds
(`NpcSpawnerNpc.cs`), read from `npc_spawners` in **`compact.server.table.sqlite3`**.

**11,774 of 15,276 spawner rows are set to exactly `spawn_delay_min = spawn_delay_max = 10.0`** —
a data placeholder, not an authored timer. The remaining ~23% have genuinely authored values
(85s, 95s, 115s, 235s ... up to 604800s = 7 days for world bosses).
Range across the table: 1s .. 604800s, avg ~1100s.

There was **no global respawn knob anywhere in the codebase**, and
`Spawner<T>.RespawnTime` defaults to 15s while `NpcSpawnerTemplate` defaults to
`SpawnDelayMin = 5 / SpawnDelayMax = 10`.

Rewriting 15k data rows was rejected: it is lost on any data refresh and cannot be tuned.

## Fix — configurable floor, applied only to placeholder spawners
New `World.json` keys (`WorldConfig` in `Models/Game/Configurations.cs`):

| key | value | meaning |
|---|---|---|
| `NpcRespawnMinSeconds` | 90 | floor for normal npcs |
| `NpcRespawnMinSecondsElite` | 300 | floor for npcs at/above the elite grade |
| `NpcRespawnEliteMinGrade` | 7 | `npc_grade_id` threshold for "elite" |
| `NpcRespawnPlaceholderThreshold` | 10.0 | authored delays above this are left alone |

Applied in `NpcSpawnerNpc.ApplyRespawnFloor(Npc)`, called right after `RespawnTime` is rolled.
Spawners whose authored `SpawnDelayMax` exceeds the placeholder threshold **return early and are
never modified**, so real boss timers survive untouched.

| npc | authored | after |
|---|---|---|
| Mine Overseer Tolus (1580, grade 7) | 10s | 300s |
| Guard Captain Hespheros (1581, grade 7) | 10s | 300s |
| trash | 10s | 90s |
| Cruel Overseer (1579) | 95s | 95s (untouched) |
| world bosses | up to 604800s | untouched |

⭐`/reloadconfig` re-reads `World.json`, so all four values are **tunable live without a restart**
once this build is deployed.

## ⚠️ Caveat: npc_grade_id is a noisy elite signal
Sampled names per grade show it is not a clean rank:
- grade 8: Kraken, Red Dragon, Leviathan (true world bosses)
- grade 7: Lineriph, Stone Giant, **but also Sharpwind / Mossy Stone Elemental** (trash)
- grade 6: **Baby Grub, Slum Resident, Diseased Deer** (plain trash)
- grade 5: Karon the Herdlord, Skeleton Lord Jamushi (named)
- grade 4: **Tarian the Grim, Jamerath the Shadowmage, Flamelord** (named!)

`show_on_boss_telescope` is only 12 npcs (Kraken, Leviathan, Thunderwing Titan, Cetus) so it only
identifies world bosses, and `npc_kind_id` is a creature family (birds, demons, horses, golems).
**There is no reliable named/elite flag in the data.** `NpcRespawnEliteMinGrade` is therefore a tuning
knob, not a correct classifier — raise it to 8 for world-boss-only behaviour. The correct long-term
fix for any specific named npc is to author a real `spawn_delay` on its spawner row.

## Also in this change — server rates
`World.json`: `MOTD` -> "Welcome to Deadly Crusaders ArcheAge", `ExpRate` 1.0 -> **4.0**,
`LootRate` 1.0 -> **8.0**. (The 5.0 server had been running stock 1.0 rates; the boosted rates in the
old notes belonged to the separate 1.2 install on the host.)

Both the live `Game/Configurations/World.json` and the source-tree
`AAEmu.Game/Configurations/World.json` were updated, so a deploy will not revert them.
