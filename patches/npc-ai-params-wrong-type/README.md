# NPCs never fight back — AI params fall back to the wrong type (2026-07-30)

## Symptom
Named/elite NPCs entered combat but **never attacked**. Reported: **Mine Overseer Tolus (1580)** and
**Guard Captain Hespheros (1581)** in the Underground Assistance mine — "didn't even fight, they just
stood there". `/npc info` showed them alive at full HP (`12562/12562`, `IsDead:False`), so they were
not dead, not stuck at 0 HP, and not despawned — they simply never acted.

## Root cause
1. `npc_ai_params` (in **`compact.server.table.sqlite3`**) has **no row with id 0**, so
   `AiGameData.GetAiParamsForId(0)` returns null.
2. `NpcManager.LoadAiParams()`:
   ```csharp
   npc.AiParams = AiGameData.Instance.GetAiParamsForId((uint)npc.NpcAiParamId);
   npc.AiParams ??= new DefaultAiParams("");   // non-null, but the WRONG TYPE
   ```
   **13,025 npcs have `npc_ai_param_id = 0`**, so all of them get a `DefaultAiParams`.
3. The attack behaviors set `Ai.Param = Ai.Owner.Template.AiParams` in `Enter()` →
   `InitializeCombatState()`, then in `Tick()`:
   ```csharp
   Ai.Param ??= new BigMonsterAiParams("");        // no-op: Ai.Param is already non-null
   if (Ai.Param is not BigMonsterAiParams aiParams)
       return;                                      // bails on EVERY tick
   ```
   The npc flips to combat stance and `IsInBattle = true`, but **never reaches skill selection**.

`??=` only replaces null. It cannot replace a non-null value of the wrong type — which is exactly
what the `DefaultAiParams` fallback produces.

## Affected — 327 npc templates
| ai_file_id | AI type | npcs with param_id 0 | of total |
|---|---|---|---|
| 18 | Flytrap | 113 | 283 |
| 19 | BigMonsterHoldPosition | 68 | 610 |
| 20 | BigMonsterRoaming | 29 | 442 |
| 21 | ArcherHoldPosition | 107 | 203 |
| 22 | ArcherRoaming | 3 | 90 |
| 27 | AlmightyNpc | 7 | 525 |

`WildBoar` (23/24) was **not** affected — see below.

## Fix
`WildBoarAttackBehavior` already had the correct idiom:
```csharp
_aiParams = Ai.Param as WildBoarAiParams ?? new WildBoarAiParams("");
```
Applied the same coercion to the four broken behaviors
(`BigMonster/`, `Archer/`, `Flytrap/`, `Common/AlmightyAttackBehavior.cs`):
```csharp
if (Ai.Param is not XAiParams aiParams)
{
    aiParams = new XAiParams("");
    Ai.Param = aiParams;
}
```
Empty params leave `CombatSkills` empty, so `PickSkill()` falls back to the template's
**`BaseSkillId`** (2 = basic melee for 1580/1581) — the correct degraded behaviour for an npc with no
authored AI params.

## Latent second bug found here — NOT fixed (currently inert)
`AiGameData.Load()` builds its type map as `fileTypeToId.TryAdd(npc_ai_param_id, ai_file_id)` — keyed
by **param id, not by npc**. Param id 0 is used by **15 different `ai_file_id`s**; `TryAdd` keeps the
first (15 = HoldPosition) and silently discards the rest. Only 4 of 2979 param ids are ambiguous, and
id 0 has no row, so nothing misparses today — but any `npc_ai_params` row whose id is shared across AI
types would be parsed as the **wrong AI type**. Fix by keying per-npc if odd AI behaviour appears.

## Not this bug
**Cruel Overseer (1579)** — "tries to nuke me but the nukes go off in all directions". It has real
params (`npc_ai_param_id 1127`, `ai_file_id 22 = ArcherRoaming`, `base_skill_id 15926`) and does cast,
so it is unaffected by the wrong-type bug. Separate aiming/projectile issue, still open.
